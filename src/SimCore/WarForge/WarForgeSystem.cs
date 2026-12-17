using System;
using System.IO;
using AetherCrown.Units;

namespace AetherCrown.SimCore.WarForge;

public sealed partial class WarForgeSystem
{
    public const int MaxFactions = 8;
    public const int MaxSlotsPerFaction = 16;
    public const int MaxPendingDispatches = 12;
    public const int MaxBossCoreUnitsPerTeam = 2;
    public const int RuntimeTypeIdBase = 1024;
    public const int MaxReclaimProgressPerMinute = 50;

    public readonly CustomPatternBlueprint[,] Patterns = new CustomPatternBlueprint[MaxFactions, MaxSlotsPerFaction];
    public readonly ulong[] UnlockedPartsMask = new ulong[MaxFactions];
    public readonly byte[,] ReverseProgress = new byte[MaxFactions, 40];
    public readonly byte[] ReclaimMinuteProgress = new byte[MaxFactions];
    public readonly long[] ReclaimWindowStartTick = new long[MaxFactions];
    public readonly byte[] ActiveBossCoreUnits = new byte[MaxFactions];
    public readonly PendingWarForgeDispatch[] PendingDispatches = new PendingWarForgeDispatch[MaxPendingDispatches];
    public int PendingDispatchCount { get; private set; }

    public int MatchSeed { get; private set; } = 4242;

    public void Reset(int matchSeed = 4242)
    {
        MatchSeed = matchSeed;
        Array.Clear(Patterns);
        Array.Clear(UnlockedPartsMask);
        Array.Clear(ReverseProgress);
        Array.Clear(ReclaimMinuteProgress);
        Array.Clear(ReclaimWindowStartTick);
        Array.Clear(ActiveBossCoreUnits);
        Array.Clear(PendingDispatches);
        PendingDispatchCount = 0;

        for (int f = 0; f < MaxFactions; f++)
        {
            ulong defaultMask = BuildDefaultUnlockedMask(f);
            UnlockedPartsMask[f] = defaultMask;

            int raceIdx = f % 4;
            for (int s = 0; s < 3; s++)
            {
                CustomPatternBlueprint preset = WarForgeCatalogs.FactionPresets[raceIdx, s];
                preset.PatternUid = (ushort)(f * MaxSlotsPerFaction + s);
                preset.FactionOwnerId = (byte)raceIdx;
                preset.TacticalTagMask = ComputeWarForgeTags(in preset);
                Patterns[f, s] = preset;
            }
        }
    }

    private static ulong BuildDefaultUnlockedMask(int factionIdx)
    {
        int raceIdx = factionIdx % 4;
        ulong mask = 0UL;
        // Exclusive faction chassis (2 per race) + starter cores (CR_01, CR_08) + starter weapons (WP_01, 02, 06, 10, 11)
        for (int i = 0; i < WarForgeCatalogs.MaxChassis; i++)
        {
            ref readonly var ch = ref WarForgeCatalogs.Chassis[i];
            if (!ch.IsExclusiveLock || ch.FactionOwnerId == raceIdx)
            {
                if (!ch.IsExclusiveLock) continue;
                mask |= 1UL << i;
            }
        }
        for (int c = 0; c < WarForgeCatalogs.MaxCores; c++)
        {
            if (WarForgeCatalogs.Cores[c].UnlockedByDefault)
                mask |= 1UL << (WarForgeCatalogs.MaxChassis + c);
        }
        for (int w = 0; w < WarForgeCatalogs.MaxWeapons; w++)
        {
            if (WarForgeCatalogs.Weapons[w].UnlockedByDefault)
                mask |= 1UL << (WarForgeCatalogs.MaxChassis + WarForgeCatalogs.MaxCores + w);
        }
        return mask;
    }

    public static int PartBitForChassis(byte chassisId) => Math.Clamp((int)chassisId - 1, 0, 9);
    public static int PartBitForCore(byte coreId) => WarForgeCatalogs.MaxChassis + Math.Clamp((int)coreId - 1, 0, 7);
    public static int PartBitForWeapon(byte weaponId) => WarForgeCatalogs.MaxChassis + WarForgeCatalogs.MaxCores + Math.Clamp((int)weaponId - 1, 0, 15);

    public bool IsPartUnlocked(int teamId, int partBit)
    {
        if ((uint)teamId >= MaxFactions || (uint)partBit >= 40) return false;
        return (UnlockedPartsMask[teamId] & (1UL << partBit)) != 0;
    }

    public void UnlockPart(int teamId, int partBit, bool emitDispatch = false)
    {
        if ((uint)teamId >= MaxFactions || (uint)partBit >= 40) return;
        ulong bit = 1UL << partBit;
        bool wasUnlocked = (UnlockedPartsMask[teamId] & bit) != 0;
        UnlockedPartsMask[teamId] |= bit;
        ReverseProgress[teamId, partBit] = 100;
        if (!wasUnlocked && emitDispatch)
            PushDispatch(PendingWarForgeDispatchKind.DecodeComplete, (byte)teamId, (byte)partBit, 0f, 0f);
    }

    public void UnlockBlueprintByCode(int teamId, string bpCode)
    {
        switch (bpCode)
        {
            case "BP03": UnlockPart(teamId, PartBitForWeapon((byte)WarForgeWeaponId.WP_09_TwinTierSteamCannon), true); break;
            case "BP04": UnlockPart(teamId, PartBitForChassis((byte)WarForgeChassisId.CH_09_ArachnidCragWalker), true); break;
            case "BP09": UnlockPart(teamId, PartBitForCore((byte)WarForgeCoreId.CR_07_JetSkiffThruster), true); break;
        }
    }

    public int DrainPendingDispatches(Span<PendingWarForgeDispatch> dst)
    {
        int n = Math.Min(PendingDispatchCount, dst.Length);
        for (int i = 0; i < n; i++) dst[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++) PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else PendingDispatchCount = 0;
        return n;
    }

    private void PushDispatch(PendingWarForgeDispatchKind kind, byte teamId, byte partIdx, float wx, float wy)
    {
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingWarForgeDispatch
        {
            Kind = kind, TeamId = teamId, PartIndex = partIdx, WorldX = wx, WorldY = wy
        };
    }

    public static WarForgeComputedStats EvaluateBlueprint(in CustomPatternBlueprint bp)
    {
        var st = new WarForgeComputedStats();
        if (bp.ChassisId < 1 || bp.ChassisId > WarForgeCatalogs.MaxChassis ||
            bp.CoreId < 1 || bp.CoreId > WarForgeCatalogs.MaxCores ||
            bp.WeaponId0 < 1 || bp.WeaponId0 > WarForgeCatalogs.MaxWeapons)
        {
            st.ErrorCode = 6;
            return st;
        }

        ref readonly var ch = ref WarForgeCatalogs.GetChassis(bp.ChassisId);
        ref readonly var cr = ref WarForgeCatalogs.GetCore(bp.CoreId);

        if (ch.IsExclusiveLock && bp.FactionOwnerId != ch.FactionOwnerId)
        {
            st.ErrorCode = 4;
            return st;
        }
        if (cr.AirHoverOnly && ch.MoveType != Map.MovementType.Air && ch.MoveType != Map.MovementType.Hover)
        {
            st.ErrorCode = 5;
            return st;
        }

        Span<byte> wIds = stackalloc byte[3] { bp.WeaponId0, bp.WeaponId1, bp.WeaponId2 };
        int pDraw = cr.PowerDelta < 0 ? -cr.PowerDelta : 0;
        int pBonus = cr.PowerDelta > 0 ? cr.PowerDelta : 0;
        int weight = cr.Weight;
        int costA = ch.CostAlloy + cr.CostAlloy;
        int costC = ch.CostCrowns + cr.CostCrowns;
        int costF = ch.CostFuel + cr.CostFuel;
        float totalDps = 0f;
        float maxRange = 0f;

        for (int slot = 0; slot < 3; slot++)
        {
            byte wid = wIds[slot];
            if (wid == 0) continue;
            if (slot >= ch.HardpointCount)
            {
                st.ErrorCode = 3;
                return st;
            }
            if (wid > WarForgeCatalogs.MaxWeapons)
            {
                st.ErrorCode = 6;
                return st;
            }
            ref readonly var wp = ref WarForgeCatalogs.GetWeapon(wid);
            if (wp.Size > ch.GetHardpointSize(slot))
            {
                st.ErrorCode = 3;
                return st;
            }
            if (wp.WaterSubHoverOnly && ch.MoveType != Map.MovementType.Water && ch.MoveType != Map.MovementType.Hover)
            {
                st.ErrorCode = 5;
                return st;
            }
            pDraw += wp.PowerDraw;
            weight += wp.Weight;
            costA += wp.CostAlloy;
            costC += wp.CostCrowns;
            costF += wp.CostFuel;
            totalDps += wp.Dps;
            if (wp.RangeTiles > maxRange) maxRange = wp.RangeTiles;
        }

        // Identical heavy weapon thermal tax (+12% PowerDraw per extra copy)
        for (int a = 0; a < 3; a++)
        {
            if (wIds[a] == 0) continue;
            ref readonly var wa = ref WarForgeCatalogs.GetWeapon(wIds[a]);
            if (wa.Size != HardpointSize.Heavy) continue;
            int dupCount = 0;
            for (int b = a + 1; b < 3; b++)
                if (wIds[b] == wIds[a]) dupCount++;
            if (dupCount > 0)
            {
                pDraw += dupCount * (int)MathF.Ceiling(wa.PowerDraw * 0.12f);
                break;
            }
        }

        if (bp.AugmentId >= 1 && bp.AugmentId <= WarForgeCatalogs.MaxAugments)
        {
            ref readonly var aug = ref WarForgeCatalogs.GetAugment(bp.AugmentId);
            if (aug.PowerDraw >= 0) pDraw += aug.PowerDraw;
            else pBonus += -aug.PowerDraw;
            weight += aug.Weight;
            costA += aug.CostAlloy;
            costC += aug.CostCrowns;
            costF += aug.CostFuel;
        }

        int maxPower = ch.PowerCap + pBonus;
        float weightRatio = weight / MathF.Max(1f, ch.WeightCap);
        float speedMult;
        float scatterAdd;
        float buildSec;
        bool overloaded = weightRatio > 1.00f;
        float baseSec = MathF.Max(8f, (costA + costC * 0.8f + costF * 2f) / 145f);

        if (weightRatio <= 1.00f)
        {
            speedMult = 1.00f - MathF.Max(0f, weightRatio - 0.85f) * 0.40f;
            scatterAdd = 0f;
            buildSec = baseSec * (0.90f + 0.25f * weightRatio);
        }
        else
        {
            speedMult = MathF.Max(0.49f, 0.94f - (weightRatio - 1.00f) * 1.80f);
            scatterAdd = (weightRatio - 1.00f) * 32.0f;
            buildSec = baseSec * (1.15f + (weightRatio - 1.00f) * 0.80f);
        }

        if (bp.WeaponId0 == (byte)WarForgeWeaponId.WP_12_CrownSiegeMortar ||
            bp.WeaponId1 == (byte)WarForgeWeaponId.WP_12_CrownSiegeMortar ||
            bp.WeaponId2 == (byte)WarForgeWeaponId.WP_12_CrownSiegeMortar)
        {
            speedMult *= 0.70f;
        }

        float maxHp = ch.BaseHp * cr.HpMult;
        float maxShield = cr.ShieldRatio > 0f ? ch.BaseHp * cr.ShieldRatio : 0f;
        float dr = ch.BaseArmorDrPct + (cr.Id == WarForgeCoreId.CR_02_ReactiveMithrilPlate ? 0.12f : 0f);
        float ehp = (maxHp + maxShield) / MathF.Max(0.4f, 1f - dr);
        int totalVal = (int)MathF.Round(costA + 0.8f * costC + 2.0f * costF);

        st.PowerUsed = pDraw;
        st.PowerMax = maxPower;
        st.WeightUsed = weight;
        st.WeightCap = ch.WeightCap;
        st.WeightRatio = weightRatio;
        st.IsOverloaded = overloaded;
        st.MaxHp = maxHp;
        st.MaxShield = maxShield;
        st.TotalEhp = ehp;
        st.TotalDps = totalDps * cr.FireRateMult;
        st.MaxRangeTiles = maxRange;
        st.SpeedTilesPerSec = ch.BaseSpeedTiles * cr.SpeedMult * speedMult;
        st.ScatterAddDeg = scatterAdd;
        st.BuildTimeSec = buildSec;
        st.CostAlloy = costA;
        st.CostCrowns = costC;
        st.CostFuel = costF;
        st.TotalValue = totalVal;
        st.SupplyCost = (byte)Math.Clamp(ch.BaseSupply + (int)MathF.Ceiling(weight / 45.0f), 3, 10);
        st.ArmorClass = cr.ArmorClass;
        st.TacticalTagMask = ComputeWarForgeTags(in bp);

        if (pDraw > maxPower)
        {
            st.ErrorCode = 1;
            st.CanSave = false;
        }
        else if (weightRatio > 1.25f)
        {
            st.ErrorCode = 2;
            st.CanSave = false;
        }
        else
        {
            st.ErrorCode = 0;
            st.CanSave = true;
        }
        return st;
    }

    public static ushort ComputeWarForgeTags(in CustomPatternBlueprint bp)
    {
        ushort mask = 0;
        if (bp.ChassisId >= 1 && bp.ChassisId <= WarForgeCatalogs.MaxChassis)
        {
            ref readonly var ch = ref WarForgeCatalogs.GetChassis(bp.ChassisId);
            if (ch.MoveType == Map.MovementType.Air) mask |= (ushort)TacticalTagMask.OverCliff;
            if (ch.MoveType == Map.MovementType.OverCliff) mask |= (ushort)TacticalTagMask.OverCliff;
            if (ch.MoveType == Map.MovementType.Hover) mask |= (ushort)TacticalTagMask.Amphibious;
            if (ch.DetectsStealthNearby || ch.Submersible) mask |= (ushort)TacticalTagMask.Detector;
            if (ch.Submersible) mask |= (ushort)TacticalTagMask.Stealth;
            if (ch.Id is WarForgeChassisId.CH_06_IroncladBoreCrawler or WarForgeChassisId.CH_08_ScrapBoilerRamwagon)
                mask |= (ushort)TacticalTagMask.Siege;
            if (ch.BaseHp >= 1900f) mask |= (ushort)TacticalTagMask.Frontline;
        }
        if (bp.CoreId >= 1 && bp.CoreId <= WarForgeCatalogs.MaxCores)
            mask |= WarForgeCatalogs.GetCore(bp.CoreId).TacticalTags;

        Span<byte> w = stackalloc byte[3] { bp.WeaponId0, bp.WeaponId1, bp.WeaponId2 };
        for (int i = 0; i < 3; i++)
        {
            if (w[i] >= 1 && w[i] <= WarForgeCatalogs.MaxWeapons)
                mask |= WarForgeCatalogs.GetWeapon(w[i]).TacticalTags;
        }
        if (bp.AugmentId >= 1 && bp.AugmentId <= WarForgeCatalogs.MaxAugments)
            mask |= WarForgeCatalogs.GetAugment(bp.AugmentId).TacticalTags;
        return mask;
    }

    public bool TrySavePattern(SimWorld world, int teamId, int slotIdx, CustomPatternBlueprint bp, out string error, bool bypassUnlockCheck = false)
    {
        error = "";
        if ((uint)teamId >= MaxFactions || (uint)slotIdx >= MaxSlotsPerFaction)
        {
            error = "Invalid team or slot";
            return false;
        }
        int raceIdx = teamId % 4;
        bp.FactionOwnerId = (byte)raceIdx;
        bp.PatternUid = (ushort)(teamId * MaxSlotsPerFaction + slotIdx);

        WarForgeComputedStats stats = EvaluateBlueprint(in bp);
        if (!stats.CanSave)
        {
            error = stats.ErrorCode switch
            {
                1 => $"Power exceeded ({stats.PowerUsed}/{stats.PowerMax})",
                2 => $"Weight > 1.25x ({stats.WeightUsed}/{stats.WeightCap})",
                3 => "Weapon size exceeds hardpoint",
                4 => "Exclusive faction chassis locked",
                5 => "Core/Weapon incompatible with chassis",
                _ => "Invalid War-Forge assembly"
            };
            return false;
        }

        if (!bypassUnlockCheck && !world.UnlockAllTech)
        {
            if (!IsPartUnlocked(teamId, PartBitForChassis(bp.ChassisId)) ||
                !IsPartUnlocked(teamId, PartBitForCore(bp.CoreId)) ||
                !IsPartUnlocked(teamId, PartBitForWeapon(bp.WeaponId0)) ||
                (bp.WeaponId1 > 0 && !IsPartUnlocked(teamId, PartBitForWeapon(bp.WeaponId1))) ||
                (bp.WeaponId2 > 0 && !IsPartUnlocked(teamId, PartBitForWeapon(bp.WeaponId2))))
            {
                error = "Contains undecoded parts (Reclaim enemy wrecks first)";
                return false;
            }
        }

        bp.TacticalTagMask = stats.TacticalTagMask;
        bp.Flags = (byte)WarForgeBlueprintFlags.IsActiveInFactory;
        if (stats.IsOverloaded) bp.Flags |= (byte)WarForgeBlueprintFlags.IsOverloaded;
        if (bp.AugmentId >= 12) bp.Flags |= (byte)WarForgeBlueprintFlags.HasBossCore;

        Patterns[teamId, slotIdx] = bp;

        if (world.Registry != null)
        {
            RwUnitDef def = CompileToUnitDef(teamId, slotIdx, in bp, in stats);
            world.Registry.RegisterDynamicDef(def);
            AttachToFactionFactories(world.Registry, def.Core.Name);
        }
        return true;
    }

    public bool ToggleFactoryBuildSlot(int teamId, int slotIdx, bool enabled)
    {
        if ((uint)teamId >= MaxFactions || (uint)slotIdx >= MaxSlotsPerFaction) return false;
        if (Patterns[teamId, slotIdx].ChassisId == 0) return false;
        if (enabled) Patterns[teamId, slotIdx].Flags |= (byte)WarForgeBlueprintFlags.IsActiveInFactory;
        else Patterns[teamId, slotIdx].Flags &= unchecked((byte)~(byte)WarForgeBlueprintFlags.IsActiveInFactory);
        return true;
    }

    public bool DeleteOrArchivePattern(int teamId, int slotIdx)
    {
        if ((uint)teamId >= MaxFactions || (uint)slotIdx >= MaxSlotsPerFaction) return false;
        if (slotIdx < 3) return false; // Keep 3 default faction presets intact
        Patterns[teamId, slotIdx] = default;
        return true;
    }

    /// <summary>
    /// Reverse-Engineering on Reclaim (Watchlist #1, #4):
    /// Blocks summoned/same-team units, caps +50%/min, and locks cross-faction Exclusive Chassis (CH_01..08 -> 0%, redirects +20% to weapon/core).
    /// </summary>
    public bool OnWreckReclaimed(SimWorld world, int reclaimerTeam, RwUnitDef? victimDef, int victimTeam, bool isTitan = false, bool isSummoned = false)
    {
        if ((uint)reclaimerTeam >= MaxFactions || victimDef == null) return false;
        if (isSummoned || victimTeam == reclaimerTeam) return false;

        long tick = world.TickNumber;
        if (tick - ReclaimWindowStartTick[reclaimerTeam] >= 1800L)
        {
            ReclaimWindowStartTick[reclaimerTeam] = tick;
            ReclaimMinuteProgress[reclaimerTeam] = 0;
        }
        if (ReclaimMinuteProgress[reclaimerTeam] >= MaxReclaimProgressPerMinute)
            return false;

        int baseGain = isTitan ? 40 : (victimDef.Core.TechLevel >= 4 ? 35 : (victimDef.Core.TechLevel >= 3 ? 25 : 15));
        int allowedGain = Math.Min(baseGain, MaxReclaimProgressPerMinute - ReclaimMinuteProgress[reclaimerTeam]);
        if (allowedGain <= 0) return false;

        // If victim is a War-Forge unit carrying an exclusive chassis of another race: 0% chassis, +20% weapon/core redirect
        int targetBit = -1;
        if (victimDef.Core.WarForgeChassisId >= 1 && victimDef.Core.WarForgeChassisId <= WarForgeCatalogs.MaxChassis)
        {
            ref readonly var ch = ref WarForgeCatalogs.GetChassis(victimDef.Core.WarForgeChassisId);
            int reclaimerRace = reclaimerTeam % 4;
            if (ch.IsExclusiveLock && ch.FactionOwnerId != reclaimerRace)
            {
                allowedGain = Math.Min(20, MaxReclaimProgressPerMinute - ReclaimMinuteProgress[reclaimerTeam]);
                int wBit = victimDef.Core.WarForgeWeapon0 > 0 ? PartBitForWeapon(victimDef.Core.WarForgeWeapon0) : -1;
                int cBit = victimDef.Core.WarForgeCoreId > 0 ? PartBitForCore(victimDef.Core.WarForgeCoreId) : -1;
                if (wBit >= 0 && !IsPartUnlocked(reclaimerTeam, wBit)) targetBit = wBit;
                else if (cBit >= 0 && !IsPartUnlocked(reclaimerTeam, cBit)) targetBit = cBit;
            }
            else
            {
                int chBit = PartBitForChassis(victimDef.Core.WarForgeChassisId);
                if (!IsPartUnlocked(reclaimerTeam, chBit)) targetBit = chBit;
            }
        }

        if (targetBit < 0)
        {
            int seedPick = (int)(((uint)MatchSeed * 1664525u + (uint)tick * 1013904223u + victimDef.RuntimeTypeId) % (uint)WarForgeCatalogs.TotalPartsCount);
            for (int k = 0; k < WarForgeCatalogs.TotalPartsCount; k++)
            {
                int cand = (seedPick + k) % WarForgeCatalogs.TotalPartsCount;
                if (cand < WarForgeCatalogs.MaxChassis)
                {
                    ref readonly var ch = ref WarForgeCatalogs.Chassis[cand];
                    if (ch.IsExclusiveLock && ch.FactionOwnerId != (reclaimerTeam % 4)) continue;
                }
                if (!IsPartUnlocked(reclaimerTeam, cand))
                {
                    targetBit = cand;
                    break;
                }
            }
        }

        if (targetBit < 0) return false;
        ReclaimMinuteProgress[reclaimerTeam] = (byte)(ReclaimMinuteProgress[reclaimerTeam] + allowedGain);
        int nextProg = ReverseProgress[reclaimerTeam, targetBit] + allowedGain;
        if (nextProg >= 100)
        {
            UnlockPart(reclaimerTeam, targetBit, emitDispatch: true);
        }
        else
        {
            ReverseProgress[reclaimerTeam, targetBit] = (byte)nextProg;
        }
        return true;
    }
}
