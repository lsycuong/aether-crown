using System;
using System.IO;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.SimCore.Empire;

public enum PendingEmpireDispatchKind : byte
{
    None = 0,
    EraAscended = 1,          // DSP_57
    BeastHatched = 2,         // DSP_58
    BeastHungry = 3,          // DSP_59
    MiracleReady = 4,         // DSP_60
    RaceJoined = 5,           // DSP_61
    AuxUnlocked = 6,          // DSP_62
    UnityFestivalRelic = 7,   // DSP_63
    RacialUnrest = 8          // DSP_64
}

public struct PendingEmpireDispatch
{
    public PendingEmpireDispatchKind Kind;
    public byte TeamId;
    public short TargetId;
    public byte ExtraArg;
    public float WorldX;
    public float WorldY;
}

/// <summary>
/// Deterministic 30Hz zero-allocation controller for Session #9 systems:
/// 4 Eras (Tribal->Magitech), Dragon Hatchery &amp; F1 Crossbreeding, 6 Guardian Deities,
/// 5-Tier Loot &amp; Runic Forge, 3-Banner Astral Summoning &amp; Dynasty, and Multiracial Enclaves.
/// </summary>
public sealed partial class EmpireProgressionSystem
{
    public const int MaxTeams = EconomyAndBuildSystem.MaxTeams;
    public const int IncubatorsPerTeam = 6;
    public const int BeastsPerTeam = 32;
    public const int InventoryCapacity = 256;
    public const int OverflowCapacity = 32;
    public const int MaxBanners = 3;
    public const int MaxPendingDispatches = 16;

    public readonly TeamEraAndFaithState[] ErasAndFaith = new TeamEraAndFaithState[MaxTeams];
    public readonly EggIncubatorSlot[] Incubators = new EggIncubatorSlot[MaxTeams * IncubatorsPerTeam];
    public readonly TamedBeastSlot[] TamedBeasts = new TamedBeastSlot[MaxTeams * BeastsPerTeam];
    public readonly TeamForgeAndSummonState[] ForgeStates = new TeamForgeAndSummonState[MaxTeams];
    public readonly BannerRuntimeState[] Banners = new BannerRuntimeState[MaxTeams * MaxBanners];
    public readonly ItemInstance[] Inventory = new ItemInstance[MaxTeams * InventoryCapacity];
    public readonly ItemInstance[] Overflow = new ItemInstance[MaxTeams * OverflowCapacity];
    public readonly TeamMultiracialState[] Multiracial = new TeamMultiracialState[MaxTeams];
    public readonly byte[] HeroStars = new byte[MaxTeams * EmpireCatalogs.MaxHeroPool];
    public readonly byte[] TeamRuneStock = new byte[MaxTeams * 36]; // 12 runes x 3 tiers
    public readonly byte[] TeamPrimaryRace = new byte[MaxTeams];
    public readonly PendingEmpireDispatch[] PendingDispatches = new PendingEmpireDispatch[MaxPendingDispatches];

    public int MatchSeed { get; private set; } = 4242;
    public uint NextItemUid { get; private set; } = 1;
    public int PendingDispatchCount { get; private set; }
    public bool IsStasisFrozen { get; set; }

    public byte GetTeamPrimaryRace(int teamId)
        => (uint)teamId < MaxTeams ? TeamPrimaryRace[teamId] : (byte)0;

    public void SetTeamPrimaryRace(int teamId, byte raceId)
    {
        if ((uint)teamId < MaxTeams && raceId < 4) TeamPrimaryRace[teamId] = raceId;
    }

    public EmpireProgressionSystem()
    {
        Reset(4242);
    }

    public void Reset(int matchSeed)
    {
        MatchSeed = matchSeed;
        NextItemUid = 1;
        PendingDispatchCount = 0;
        IsStasisFrozen = false;

        Array.Clear(ErasAndFaith);
        Array.Clear(Incubators);
        Array.Clear(TamedBeasts);
        Array.Clear(ForgeStates);
        Array.Clear(Banners);
        Array.Clear(Inventory);
        Array.Clear(Overflow);
        Array.Clear(Multiracial);
        Array.Clear(HeroStars);
        Array.Clear(TeamRuneStock);
        Array.Clear(TeamPrimaryRace);
        Array.Clear(PendingDispatches);

        for (int t = 0; t < MaxTeams; t++)
        {
            ErasAndFaith[t].CurrentEra = (byte)EmpireEra.Tribal;
            ErasAndFaith[t].AutoFeedEnabled = 1;
            ForgeStates[t].AutoSalvageMask = 0;
            ForgeStates[t].WeeklyResetTicks = 65535;
            Multiracial[t].ImperialLaw = ImperialRaceLaw.AutonomyLaw19;
            Multiracial[t].MaxAuxSupply = 10;

            // Starter heroes Vaelen/Lyra/Mira start at 1★
            HeroStars[t * EmpireCatalogs.MaxHeroPool + 0] = 1;
            HeroStars[t * EmpireCatalogs.MaxHeroPool + 1] = 1;
            HeroStars[t * EmpireCatalogs.MaxHeroPool + 2] = 1;

            for (int b = 0; b < MaxBanners; b++)
            {
                int bIdx = t * MaxBanners + b;
                Banners[bIdx].RngState = SplitMix64((ulong)(uint)matchSeed ^ ((ulong)(t + 1) * 0x9E3779B97F4A7C15UL) ^ ((ulong)(b + 1) * 0xBF58476D1CE4E5B9UL));
                Banners[bIdx].WishlistTargetId = b == 0 ? (ushort)3 : (ushort)0; // Soren Veyr default wishlist
            }
        }
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f || world.CurrentMap == null || IsStasisFrozen) return;

        long tick = world.TickNumber;
        if ((tick % 30L) == 0L)
        {
            StepErasAndFaith1Hz(world, tick);
            StepHatchery1Hz(world, tick);
            StepForgeWeekly1Hz(world);
        }

        if ((tick % 300L) == 0L)
        {
            StepMultiracial01Hz(world, tick);
        }
    }

    public void PushDispatch(PendingEmpireDispatchKind kind, byte teamId, short targetId, float wx = 0f, float wy = 0f, byte extraArg = 0)
    {
        for (int i = 0; i < PendingDispatchCount; i++)
        {
            if (PendingDispatches[i].Kind == kind && PendingDispatches[i].TeamId == teamId && PendingDispatches[i].TargetId == targetId)
                return;
        }
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++)
                PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingEmpireDispatch
        {
            Kind = kind,
            TeamId = teamId,
            TargetId = targetId,
            ExtraArg = extraArg,
            WorldX = wx,
            WorldY = wy
        };
    }

    public int DrainPendingDispatches(Span<PendingEmpireDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++) dest[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++)
                PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else PendingDispatchCount = 0;
        return n;
    }

    public void ExportState(BinaryWriter bw, System.Collections.Generic.IReadOnlyDictionary<int, int>? slotToIdx = null)
    {
        bw.Write(NextItemUid);
        bw.Write(IsStasisFrozen);
        for (int t = 0; t < MaxTeams; t++)
        {
            ref readonly var ef = ref ErasAndFaith[t];
            bw.Write(ef.CurrentEra);
            bw.Write(ef.MilestoneFlags);
            bw.Write(ef.PatronDeityId);
            bw.Write(ef.AutoFeedEnabled);
            bw.Write(ef.Faith);
            bw.Write(ef.EraAscendTicksLeft);
            bw.Write(ef.MiracleCdTicks0);
            bw.Write(ef.MiracleCdTicks1);
            bw.Write(ef.GlobalMiracleCdTicks);
            bw.Write(ef.LastDeitySwapTick);
            for (int e = 0; e < 15; e++) bw.Write(ef.GetEggCount(e));

            ref readonly var fs = ref ForgeStates[t];
            bw.Write(fs.AutoSalvageMask);
            bw.Write(fs.FirstStarterPullDone);
            bw.Write(fs.BlueprintUnlockedMask);
            bw.Write(fs.AetherCrests);
            bw.Write(fs.SelectedWarForgeChassis);
            bw.Write(fs.SelectedWarForgeRune);

            ref readonly var mr = ref Multiracial[t];
            bw.Write((byte)mr.ImperialLaw);
            bw.Write(mr.Policy0); bw.Write(mr.Policy1); bw.Write(mr.Policy2); bw.Write(mr.Policy3);
            bw.Write(mr.ActiveAuxSupply);
            bw.Write(mr.MaxAuxSupply);
            bw.Write(mr.UnlockedEnclaveMask);
            bw.Write(mr.CosmoRelicMask);
            bw.Write((byte)mr.ActiveHybridDoctrine);
            bw.Write(mr.NativeEnvoyMask);

            for (int b = 0; b < MaxBanners; b++)
            {
                ref readonly var bn = ref Banners[t * MaxBanners + b];
                bw.Write(bn.RngState);
                bw.Write(bn.TotalPulls);
                bw.Write(bn.HighPityCounter);
                bw.Write(bn.MidPityCounter);
                bw.Write(bn.GuaranteedWishlist);
                bw.Write(bn.WishlistTargetId);
                bw.Write(bn.WeeklyPullsUsed);
            }
            for (int h = 0; h < EmpireCatalogs.MaxHeroPool; h++)
                bw.Write(HeroStars[t * EmpireCatalogs.MaxHeroPool + h]);
        }

        int activeInc = 0;
        for (int i = 0; i < Incubators.Length; i++) if (Incubators[i].Active != 0) activeInc++;
        bw.Write(activeInc);
        for (int i = 0; i < Incubators.Length; i++)
        {
            if (Incubators[i].Active == 0) continue;
            bw.Write(i);
            bw.Write(Incubators[i].SpeciesId);
            bw.Write(Incubators[i].FedCount);
            bw.Write(Incubators[i].ParentBSpecies);
            bw.Write(Incubators[i].Flags);
            bw.Write(Incubators[i].ProgressTicks);
            bw.Write(Incubators[i].TargetTicks);
            bw.Write(Incubators[i].FeedTimerTicks);
            bw.Write(Incubators[i].Seed);
        }

        int activeBeasts = 0;
        for (int i = 0; i < TamedBeasts.Length; i++) if (TamedBeasts[i].Active != 0) activeBeasts++;
        bw.Write(activeBeasts);
        for (int i = 0; i < TamedBeasts.Length; i++)
        {
            ref readonly var b = ref TamedBeasts[i];
            if (b.Active == 0) continue;
            bw.Write(i);
            bw.Write(b.SpeciesId);
            bw.Write(b.HybridSubId);
            bw.Write((byte)b.Role);
            bw.Write(b.Bond);
            bw.Write((byte)b.TraitId);
            bw.Write((byte)b.RuneId);
            bw.Write((byte)b.Flags);
            bw.Write(b.TeamId);
            short mappedAssigned = b.AssignedId;
            if (b.Role == BeastRoleKind.CombatSquadron && slotToIdx != null)
                mappedAssigned = b.AssignedId >= 0 && slotToIdx.TryGetValue(b.AssignedId, out int uIdx) ? (short)uIdx : (short)-1;
            bw.Write(mappedAssigned);
            bw.Write(b.JuvenileTicksLeft);
            bw.Write(b.RecoverTicks);
            bw.Write(b.Seed);
        }

        int activeItems = 0;
        for (int i = 0; i < Inventory.Length; i++) if (Inventory[i].ItemUid != 0) activeItems++;
        bw.Write(activeItems);
        for (int i = 0; i < Inventory.Length; i++)
        {
            ref readonly var it = ref Inventory[i];
            if (it.ItemUid == 0) continue;
            bw.Write(i);
            bw.Write(it.ItemUid);
            bw.Write(it.CatalogId);
            bw.Write(it.SlotType);
            bw.Write(it.RarityAndLevel);
            bw.Write(it.SetId);
            bw.Write((byte)it.Flags);
            bw.Write(it.AffixId0); bw.Write(it.AffixId1); bw.Write(it.AffixId2);
            bw.Write(it.AffixRoll0); bw.Write(it.AffixRoll1); bw.Write(it.AffixRoll2);
            bw.Write(it.EquippedByCommander);
        }
    }

    public void ImportState(BinaryReader br, UnitHandle[]? spawnedHandles = null)
    {
        NextItemUid = br.ReadUInt32();
        IsStasisFrozen = br.ReadBoolean();
        for (int t = 0; t < MaxTeams; t++)
        {
            ref var ef = ref ErasAndFaith[t];
            ef.CurrentEra = br.ReadByte();
            ef.MilestoneFlags = br.ReadByte();
            ef.PatronDeityId = br.ReadByte();
            ef.AutoFeedEnabled = br.ReadByte();
            ef.Faith = br.ReadUInt16();
            ef.EraAscendTicksLeft = br.ReadUInt16();
            ef.MiracleCdTicks0 = br.ReadUInt16();
            ef.MiracleCdTicks1 = br.ReadUInt16();
            ef.GlobalMiracleCdTicks = br.ReadUInt16();
            ef.LastDeitySwapTick = br.ReadUInt32();
            for (int e = 0; e < 15; e++)
            {
                ushort cnt = br.ReadUInt16();
                ef.AddEggCount(e, cnt - ef.GetEggCount(e));
            }

            ref var fs = ref ForgeStates[t];
            fs.AutoSalvageMask = br.ReadByte();
            fs.FirstStarterPullDone = br.ReadByte();
            fs.BlueprintUnlockedMask = br.ReadUInt16();
            fs.AetherCrests = br.ReadUInt16();
            fs.SelectedWarForgeChassis = br.ReadByte();
            fs.SelectedWarForgeRune = br.ReadByte();

            ref var mr = ref Multiracial[t];
            mr.ImperialLaw = (ImperialRaceLaw)br.ReadByte();
            mr.Policy0 = br.ReadByte(); mr.Policy1 = br.ReadByte(); mr.Policy2 = br.ReadByte(); mr.Policy3 = br.ReadByte();
            mr.ActiveAuxSupply = br.ReadUInt16();
            mr.MaxAuxSupply = br.ReadUInt16();
            mr.UnlockedEnclaveMask = br.ReadByte();
            mr.CosmoRelicMask = br.ReadByte();
            mr.ActiveHybridDoctrine = (HybridDoctrineId)br.ReadByte();
            mr.NativeEnvoyMask = br.ReadByte();

            for (int b = 0; b < MaxBanners; b++)
            {
                ref var bn = ref Banners[t * MaxBanners + b];
                bn.RngState = br.ReadUInt64();
                bn.TotalPulls = br.ReadUInt16();
                bn.HighPityCounter = br.ReadByte();
                bn.MidPityCounter = br.ReadByte();
                bn.GuaranteedWishlist = br.ReadByte();
                bn.WishlistTargetId = br.ReadUInt16();
                bn.WeeklyPullsUsed = br.ReadByte();
            }
            for (int h = 0; h < EmpireCatalogs.MaxHeroPool; h++)
                HeroStars[t * EmpireCatalogs.MaxHeroPool + h] = br.ReadByte();
        }

        Array.Clear(Incubators);
        int activeInc = br.ReadInt32();
        for (int k = 0; k < activeInc; k++)
        {
            int idx = br.ReadInt32();
            var slot = new EggIncubatorSlot
            {
                Active = 1,
                SpeciesId = br.ReadByte(),
                FedCount = br.ReadByte(),
                ParentBSpecies = br.ReadByte(),
                Flags = br.ReadByte(),
                ProgressTicks = br.ReadUInt16(),
                TargetTicks = br.ReadUInt16(),
                FeedTimerTicks = br.ReadUInt16(),
                Seed = br.ReadUInt32()
            };
            if ((uint)idx < Incubators.Length) Incubators[idx] = slot;
        }

        Array.Clear(TamedBeasts);
        int activeBeasts = br.ReadInt32();
        for (int k = 0; k < activeBeasts; k++)
        {
            int idx = br.ReadInt32();
            byte sp = br.ReadByte(), hs = br.ReadByte();
            var role = (BeastRoleKind)br.ReadByte();
            byte bond = br.ReadByte();
            var tr = (BeastTraitId)br.ReadByte();
            var rn = (RuneId)br.ReadByte();
            var fl = (BeastFlags)br.ReadByte();
            byte tm = br.ReadByte();
            short assignedRaw = br.ReadInt16();
            short assignedFinal = assignedRaw;
            if (role == BeastRoleKind.CombatSquadron && spawnedHandles != null)
                assignedFinal = (uint)assignedRaw < (uint)spawnedHandles.Length && spawnedHandles[assignedRaw].IsValid
                    ? (short)spawnedHandles[assignedRaw].Index : (short)-1;
            var slot = new TamedBeastSlot
            {
                Active = 1,
                SpeciesId = sp,
                HybridSubId = hs,
                Role = role,
                Bond = bond,
                TraitId = tr,
                RuneId = rn,
                Flags = fl,
                TeamId = tm,
                AssignedId = assignedFinal,
                JuvenileTicksLeft = br.ReadUInt16(),
                RecoverTicks = br.ReadUInt16(),
                Seed = br.ReadUInt32()
            };
            if ((uint)idx < TamedBeasts.Length) TamedBeasts[idx] = slot;
        }

        Array.Clear(Inventory);
        int activeItems = br.ReadInt32();
        for (int k = 0; k < activeItems; k++)
        {
            int idx = br.ReadInt32();
            var item = new ItemInstance
            {
                ItemUid = br.ReadUInt32(),
                CatalogId = br.ReadUInt16(),
                SlotType = br.ReadByte(),
                RarityAndLevel = br.ReadByte(),
                SetId = br.ReadByte(),
                Flags = (ItemFlags)br.ReadByte(),
                AffixId0 = br.ReadByte(),
                AffixId1 = br.ReadByte(),
                AffixId2 = br.ReadByte(),
                AffixRoll0 = br.ReadByte(),
                AffixRoll1 = br.ReadByte(),
                AffixRoll2 = br.ReadByte(),
                EquippedByCommander = br.ReadInt16()
            };
            if ((uint)idx < Inventory.Length) Inventory[idx] = item;
        }
    }

    private static ulong SplitMix64(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    private static uint NextXorshift32(ref ulong state)
    {
        if (state == 0) state = 0x517CC1B727220A95UL;
        state ^= state << 13;
        state ^= state >> 7;
        state ^= state << 17;
        return (uint)(state >> 32);
    }
}
