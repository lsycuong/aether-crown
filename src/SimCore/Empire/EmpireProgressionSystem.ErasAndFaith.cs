using System;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Empire;

public sealed partial class EmpireProgressionSystem
{
    public const int MaxFaith = 500;
    public const int MinorMiracleCost = 90;
    public const int MajorMiracleCost = 240;
    public const ushort MinorMiracleCdTicks = 90 * 30;  // 90s
    public const ushort GlobalMajorMiracleCdTicks = 240 * 30; // 240s
    public const uint DeitySwapCdTicks = 20 * 60 * 30; // 20 min

    public byte GetTeamEra(int teamId)
        => (uint)teamId < MaxTeams ? Math.Max((byte)1, ErasAndFaith[teamId].CurrentEra) : (byte)1;

    public int GetIncubatorNestCap(int teamId)
    {
        if ((uint)teamId >= MaxTeams) return 2;
        byte era = GetTeamEra(teamId);
        int nests = era >= 3 ? 4 : 2;
        if ((ForgeStates[teamId].BlueprintUnlockedMask & (1 << (int)BlueprintId.CrystalIncubator)) != 0)
            nests += 2; // BP06 -> max 6
        return Math.Clamp(nests, 2, IncubatorsPerTeam);
    }

    public int CountMilestonesForNextEra(SimWorld world, int teamId, out byte bitMask)
    {
        bitMask = 0;
        if ((uint)teamId >= MaxTeams) return 0;
        byte era = GetTeamEra(teamId);
        if (era >= 4) return 3;

        var ss = world.Colony.Settlements;
        int t2Count = 0, t3Count = 0, popTotal = 0;
        float fuelTotal = 0f;
        int sanctumOrWayshrine = 0;
        float capX = 0f, capY = 0f;

        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            if (capX == 0f) { capX = ss.PosX[sid]; capY = ss.PosY[sid]; }
            if (ss.Tier[sid] >= SettlementTier.MarketTownT2) t2Count++;
            if (ss.Tier[sid] >= SettlementTier.CitadelT3) t3Count++;
            popTotal += ss.Cohorts[sid].TotalPopulation;
            fuelTotal += ss.StockFuel[sid];
        }

        for (int b = 0; b < ss.BuildingCount; b++)
        {
            ref readonly var cb = ref ss.Buildings[b];
            if (cb.Active == 0 || cb.TeamId != teamId) continue;
            if (cb.Kind is ColonyBuildingKind.GrandSanctum or ColonyBuildingKind.Wayshrine)
                sanctumOrWayshrine++;
        }
        for (int w = 0; w < world.Waygates.WaygateCount; w++)
        {
            ref readonly var wg = ref world.Waygates.Waygates[w];
            if (wg.ActiveSlot != 0 && wg.OwnerFactionId == teamId && wg.Tier >= Exploration.WaygateTier.CitadelT2)
                sanctumOrWayshrine++;
        }
        int codexSets = 0;
        byte cMask = world.Waygates.TeamProgress[teamId].CompletedSetsMask;
        for (int c = 0; c < 6; c++) if ((cMask & (1 << c)) != 0) codexSets++;

        int clearedTotal = 0, bossesOrHighHives = 0;
        var eco = world.Ecology;
        for (int i = 0; i < eco.HiveCount; i++)
        {
            if (eco.Hives[i].Active == 0 && eco.Hives[i].HiveId > 0)
            {
                clearedTotal++;
                if (eco.Hives[i].Tier >= 3) bossesOrHighHives++;
            }
        }
        clearedTotal += eco.TeamLoot[teamId].EquipmentDrops;
        bossesOrHighHives += eco.TeamLoot[teamId].MythicMaterials;

        if (era == 1)
        {
            if (t2Count >= 1) bitMask |= 1 << 0;
            if (popTotal >= 60) bitMask |= 1 << 1;
            if (clearedTotal >= 2) bitMask |= 1 << 2;
        }
        else if (era == 2)
        {
            if (t3Count >= 1) bitMask |= 1 << 0;
            if (clearedTotal >= 2 || eco.TeamLoot[teamId].CrystalCores >= 2 || codexSets >= 2) bitMask |= 1 << 1;
            if (fuelTotal >= 300f) bitMask |= 1 << 2;
        }
        else // era == 3 -> 4
        {
            if (t3Count >= 1 && popTotal >= 90) bitMask |= 1 << 0;
            if (bossesOrHighHives >= 1) bitMask |= 1 << 1;
            if (sanctumOrWayshrine >= 1 || world.Store.ActiveCount >= 12) bitMask |= 1 << 2;
        }

        return ((bitMask & 1) != 0 ? 1 : 0) + ((bitMask & 2) != 0 ? 1 : 0) + ((bitMask & 4) != 0 ? 1 : 0);
    }

    public bool CanAdvanceEra(SimWorld world, int teamId, bool usePeacefulFallback, out int reqAlloy, out int reqCrowns, out int reqFuel)
    {
        reqAlloy = 0; reqCrowns = 0; reqFuel = 0;
        if ((uint)teamId >= MaxTeams) return false;
        byte era = GetTeamEra(teamId);
        if (era >= 4) return false;

        ref readonly var spec = ref EmpireCatalogs.GetEraSpec((EmpireEra)(era + 1));
        int done = CountMilestonesForNextEra(world, teamId, out byte mask);
        ErasAndFaith[teamId].MilestoneFlags = (byte)((ErasAndFaith[teamId].MilestoneFlags & ~0x07) | mask);

        bool metCriteria;
        float costMult = 1.0f;
        if (done >= 2)
        {
            metCriteria = true;
        }
        else if (usePeacefulFallback && done >= 1 && world.TickNumber >= spec.PeacefulFallbackTicks)
        {
            metCriteria = true;
            costMult = 1.50f; // +50% Peaceful Time-Fallback fee (PHASE_25 §2.1)
        }
        else
        {
            metCriteria = false;
        }

        reqAlloy = (int)MathF.Ceiling(spec.AlloyCost * costMult);
        reqCrowns = (int)MathF.Ceiling(spec.CrownsCost * costMult);
        reqFuel = (int)MathF.Ceiling(spec.FuelCost * costMult);

        if (!metCriteria) return false;
        if (world.InstantBuildEnabled) return true;

        GetTeamSettlementStocks(world, teamId, out float alloy, out float fuel);
        double crowns = world.Economy.GetTeam(teamId).Credits;
        return alloy >= reqAlloy && crowns >= reqCrowns && fuel >= reqFuel;
    }

    public bool TryAdvanceEra(SimWorld world, int teamId, bool usePeacefulFallback, bool instantAscend = false)
    {
        if (!CanAdvanceEra(world, teamId, usePeacefulFallback, out int reqAlloy, out int reqCrowns, out int reqFuel))
            return false;

        if (!world.InstantBuildEnabled)
        {
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.Alloy, reqAlloy);
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.AetherFuel, reqFuel);
            world.Economy.GetTeam(teamId).Credits -= reqCrowns;
        }

        ref var ef = ref ErasAndFaith[teamId];
        if (instantAscend || world.InstantBuildEnabled)
        {
            CompleteEraAscension(world, teamId);
        }
        else
        {
            ef.EraAscendTicksLeft = 15 * 30; // 15s ascension morph
        }
        return true;
    }

    public void ForceAdvanceToEra(SimWorld world, int teamId, byte targetEra)
    {
        if ((uint)teamId >= MaxTeams) return;
        byte clamped = Math.Clamp(targetEra, (byte)1, (byte)4);
        while (ErasAndFaith[teamId].CurrentEra < clamped)
            CompleteEraAscension(world, teamId);
    }

    private void CompleteEraAscension(SimWorld world, int teamId)
    {
        ref var ef = ref ErasAndFaith[teamId];
        if (ef.CurrentEra >= 4) return;
        ef.CurrentEra++;
        ef.MilestoneFlags &= unchecked((byte)~0x07);
        ef.EraAscendTicksLeft = 0;
        ef.EraEnteredTick = (uint)world.TickNumber;

        GetTeamCapitalPos(world, teamId, out float cx, out float cy);
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShieldHit, cx, cy, cx, cy, 160f, teamId, 1.4f));
        world.Combat.RecentSounds.Add(new SoundEvent("unit_ready", cx, cy));
        PushDispatch(PendingEmpireDispatchKind.EraAscended, (byte)teamId, ef.CurrentEra, cx, cy, ef.CurrentEra);
    }

    public bool SelectPatronDeity(SimWorld world, int teamId, GuardianDeityId deity, bool freeFirstOrLaw13 = false)
    {
        if ((uint)teamId >= MaxTeams || deity == GuardianDeityId.None) return false;
        ref var ef = ref ErasAndFaith[teamId];

        if (deity == GuardianDeityId.OuroborosZul)
        {
            bool unlocked = (ef.MilestoneFlags & (1 << 3)) != 0 || world.Ecology.TeamLoot[teamId].MythicMaterials > 0;
            if (!unlocked && !world.InstantBuildEnabled) return false;
        }

        if (ef.PatronDeityId != 0 && ef.PatronDeityId != (byte)deity && !freeFirstOrLaw13 && !world.InstantBuildEnabled)
        {
            if (world.TickNumber - ef.LastDeitySwapTick < DeitySwapCdTicks)
                return false;
            ef.Faith = (ushort)(ef.Faith / 2); // -50% Faith on deity swap
        }

        ef.PatronDeityId = (byte)deity;
        ef.LastDeitySwapTick = (uint)world.TickNumber;
        return true;
    }

    public void AddFaith(int teamId, int amount, float wx = 0f, float wy = 0f)
    {
        if ((uint)teamId >= MaxTeams || amount <= 0) return;
        ref var ef = ref ErasAndFaith[teamId];
        ushort prev = ef.Faith;
        ef.Faith = (ushort)Math.Clamp(ef.Faith + amount, 0, MaxFaith);
        if (prev < MajorMiracleCost && ef.Faith >= MajorMiracleCost && ef.PatronDeityId != 0)
            PushDispatch(PendingEmpireDispatchKind.MiracleReady, (byte)teamId, ef.PatronDeityId, wx, wy, ef.PatronDeityId);
    }

    public bool TryCastMiracle(SimWorld world, int teamId, int miracleSlot, float targetX, float targetY)
    {
        if ((uint)teamId >= MaxTeams || miracleSlot is < 0 or > 1) return false;
        ref var ef = ref ErasAndFaith[teamId];
        if (ef.PatronDeityId == 0) return false;

        var deity = (GuardianDeityId)ef.PatronDeityId;
        int cost = miracleSlot == 0 ? MinorMiracleCost : MajorMiracleCost;
        if (ef.Faith < cost && !world.InstantBuildEnabled) return false;
        if (miracleSlot == 0 && ef.MiracleCdTicks0 > 0) return false;
        if (miracleSlot == 1 && (ef.MiracleCdTicks1 > 0 || ef.GlobalMiracleCdTicks > 0)) return false;

        if (!world.InstantBuildEnabled) ef.Faith = (ushort)Math.Max(0, ef.Faith - cost);
        if (miracleSlot == 0) ef.MiracleCdTicks0 = MinorMiracleCdTicks;
        else
        {
            ef.MiracleCdTicks1 = GlobalMajorMiracleCdTicks;
            ef.GlobalMiracleCdTicks = GlobalMajorMiracleCdTicks;
        }

        ExecuteDeityMiracle(world, teamId, deity, miracleSlot == 1, targetX, targetY);
        return true;
    }

    private void ExecuteDeityMiracle(SimWorld world, int teamId, GuardianDeityId deity, bool isMajor, float tx, float ty)
    {
        ref readonly var spec = ref EmpireCatalogs.GetDeitySpec(deity);
        float radPx = (isMajor ? spec.MajorRadiusTiles : spec.MinorRadiusTiles) * 20f;
        UnitStore store = world.Store;
        int myAlly = world.Economy.GetTeam(teamId).Alliance;

        // Offensive Miracles (Kaelgor/Veyra-Lux Major) emit a fair 1.5s Telegraph Decal first! (PHASE_25 §4.2)
        if (isMajor && spec.MajorHasOffensiveTelegraph)
        {
            uint col = deity == GuardianDeityId.Kaelgor ? 0xFF6020FFu : 0x44CCFFFFu;
            float dmg = deity == GuardianDeityId.Kaelgor ? 380f : 310f;
            DamageType dType = deity == GuardianDeityId.Kaelgor ? DamageType.Siege : DamageType.Arcane;
            UnitStatusFlags st = deity == GuardianDeityId.Kaelgor ? UnitStatusFlags.Burn : UnitStatusFlags.Shock;
            world.Ecology.EmitTelegraph(
                TelegraphShape.Circle, -1, 0u, (byte)deity,
                tx, ty, 0f, radPx, 0f, 0f, 1.5f, dmg, dType, st, col);
            world.Combat.RecentSounds.Add(new SoundEvent("vfx_inferno_whoosh", tx, ty, AlwaysPlay: true));
        }

        if (deity == GuardianDeityId.Aurelia && isMajor)
        {
            int sid = FindNearestTeamSettlement(world, teamId, tx, ty);
            if (sid >= 0) world.Ecology.TryCastWinterMiracle(world, sid);
        }

        if (deity == GuardianDeityId.Aurelia && !isMajor)
        {
            var col = world.Colony;
            for (int i = 0; i < col.VisualCitizenCount; i++)
            {
                if (col.Citizens[i].Alive != 0 && col.Citizens[i].TeamId == teamId)
                    col.Citizens[i].DiseaseId = CitizenDisease.None;
            }
        }

        Span<int> hits = stackalloc int[64];
        int n = world.SpatialGrid.QueryRadius(store, tx, ty, radPx, SpatialHashGrid.PlaneGround, hits);
        for (int i = 0; i < n; i++)
        {
            int s = hits[i];
            if ((store.Flags[s] & UnitFlags.Dead) != 0) continue;
            bool friendly = world.Economy.GetTeam(store.TeamId[s]).Alliance == myAlly;
            if (friendly)
            {
                if (deity == GuardianDeityId.Thormir)
                {
                    float bonus = isMajor ? 450f : store.MaxHp[s] * 0.30f;
                    store.MaxShield[s] = MathF.Max(store.MaxShield[s], bonus);
                    store.Shield[s] = MathF.Min(store.MaxShield[s], store.Shield[s] + bonus);
                    if (!isMajor && (store.Flags[s] & UnitFlags.Building) != 0)
                        store.Hp[s] = MathF.Min(store.MaxHp[s], store.Hp[s] + store.MaxHp[s] * 0.30f);
                }
                else if (deity == GuardianDeityId.Aurelia || deity == GuardianDeityId.Sylvara)
                {
                    store.Hp[s] = MathF.Min(store.MaxHp[s], store.Hp[s] + store.MaxHp[s] * (isMajor ? 0.35f : 0.18f));
                }
                else if (deity == GuardianDeityId.Kaelgor && !isMajor)
                {
                    store.ActiveBuffMask[s] |= 1;
                }
                else if (deity == GuardianDeityId.OuroborosZul && !isMajor)
                {
                    store.ActiveBuffMask[s] |= 2;
                }
            }
            else
            {
                if (deity == GuardianDeityId.Sylvara && !isMajor)
                    store.CurrentThrottle[s] *= 0.25f;
                else if (deity == GuardianDeityId.VeyraLux && !isMajor)
                    store.Shield[s] = 0f;
            }
        }

        if (deity == GuardianDeityId.VeyraLux && isMajor)
        {
            var cs = world.Commanders.Store;
            for (int c = 0; c < cs.CommanderCount; c++)
            {
                if (cs.Commanders[c].Active != 0 && cs.Commanders[c].TeamId == teamId)
                    cs.Commanders[c].Energy = 100f;
            }
        }

        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShieldHit, tx, ty, tx, ty, radPx * 0.5f, teamId, 1.1f));
        world.Combat.RecentSounds.Add(new SoundEvent("unit_ready", tx, ty));
    }

    private void StepErasAndFaith1Hz(SimWorld world, long tick)
    {
        var ss = world.Colony.Settlements;
        for (int t = 0; t < MaxTeams; t++)
        {
            ref var ef = ref ErasAndFaith[t];
            if (ef.EraAscendTicksLeft > 0)
            {
                ef.EraAscendTicksLeft = ef.EraAscendTicksLeft > 30 ? (ushort)(ef.EraAscendTicksLeft - 30) : (ushort)0;
                if (ef.EraAscendTicksLeft == 0) CompleteEraAscension(world, t);
            }
            if (ef.MiracleCdTicks0 > 0) ef.MiracleCdTicks0 = ef.MiracleCdTicks0 > 30 ? (ushort)(ef.MiracleCdTicks0 - 30) : (ushort)0;
            if (ef.MiracleCdTicks1 > 0) ef.MiracleCdTicks1 = ef.MiracleCdTicks1 > 30 ? (ushort)(ef.MiracleCdTicks1 - 30) : (ushort)0;
            if (ef.GlobalMiracleCdTicks > 0) ef.GlobalMiracleCdTicks = ef.GlobalMiracleCdTicks > 30 ? (ushort)(ef.GlobalMiracleCdTicks - 30) : (ushort)0;

            CountMilestonesForNextEra(world, t, out byte mask);
            ef.MilestoneFlags = (byte)((ef.MilestoneFlags & ~0x07) | mask);
        }

        // Wayshrines & Grand Sanctums grant steady Faith every 15s (450 ticks)
        if ((tick % 450L) == 0L)
        {
            for (int b = 0; b < ss.BuildingCount; b++)
            {
                ref readonly var cb = ref ss.Buildings[b];
                if (cb.Active == 0) continue;
                if (cb.Kind == ColonyBuildingKind.Wayshrine) AddFaith(cb.TeamId, 2, cb.PosX, cb.PosY);
                else if (cb.Kind == ColonyBuildingKind.GrandSanctum) AddFaith(cb.TeamId, 4, cb.PosX, cb.PosY);
            }
        }
    }

    public static void GetTeamSettlementStocks(SimWorld world, int teamId, out float alloy, out float fuel)
    {
        alloy = 0f; fuel = 0f;
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            alloy += ss.StockAlloy[sid];
            fuel += ss.StockFuel[sid];
        }
    }

    public static bool DeductTeamSettlementStock(SimWorld world, int teamId, ColonyResourceKind kind, float amount)
    {
        if (amount <= 0f) return true;
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount && amount > 0f; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            float cur = kind == ColonyResourceKind.Alloy
                ? ss.StockAlloy[sid]
                : (kind == ColonyResourceKind.Rations ? ss.StockRations[sid] : ss.StockFuel[sid]);
            float take = MathF.Min(cur, amount);
            if (kind == ColonyResourceKind.Alloy) ss.StockAlloy[sid] -= take;
            else if (kind == ColonyResourceKind.Rations) ss.StockRations[sid] -= take;
            else ss.StockFuel[sid] -= take;
            amount -= take;
        }
        return amount <= 0.01f;
    }

    private static int FindNearestTeamSettlement(SimWorld world, int teamId, float x, float y)
    {
        var ss = world.Colony.Settlements;
        int best = -1;
        float bestD2 = float.MaxValue;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            float dx = ss.PosX[sid] - x, dy = ss.PosY[sid] - y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; best = sid; }
        }
        return best;
    }

    private static void GetTeamCapitalPos(SimWorld world, int teamId, out float cx, out float cy)
    {
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == teamId)
            {
                cx = ss.PosX[sid]; cy = ss.PosY[sid]; return;
            }
        }
        cx = world.CurrentMap != null ? world.CurrentMap.WorldWidth * 0.5f : 500f;
        cy = world.CurrentMap != null ? world.CurrentMap.WorldHeight * 0.5f : 500f;
    }
}
