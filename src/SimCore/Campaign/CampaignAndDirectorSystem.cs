using System;
using System.IO;
using AetherCrown.IO;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Campaign;

/// <summary>
/// Deterministic 30Hz zero-allocation controller for Phase 10 &amp; Phase 11:
/// - 30-Minute Tribal Onboarding (00:00..30:00, 10 Starter Tokens, Veteran Skip, Safety Net)
/// - 5-Chapter Campaign ("The Sundered Reach": Vaelen, Lyra, Mira, Brok, Krag, Malakor, Vael-Nyx)
/// - Open Conquest Seed (multi-win conditions &amp; Ascension I..X scaling)
/// - Creative Sandbox (F11 palette controls &amp; achievement lockout)
/// - EventDirector (20 Dynamic Events, 8 Contracts, 240s CD, 8-slot anti-repeat, 4-token daily firewall)
/// - Endgame Crisis (Abyssal Awakening / Grand Coalition)
/// </summary>
public sealed partial class CampaignAndDirectorSystem
{
    public const int TicksPerSecond = 30;
    public const int TicksPerCampaignDay = 21600; // 12 min @ 30Hz
    public const uint EventGlobalCooldownTicks = 7200; // 240s @ 30Hz
    public const uint CrisisWarningTicks = 21600; // 12 min @ 30Hz
    public const byte DailyContractGloryTokenCap = 4;
    public const int MaxPendingDispatches = 16;

    public GamePlayMode Mode { get; set; } = GamePlayMode.OpenConquestSeed;
    public WinConditionMode WinCondition { get; set; } = WinConditionMode.ConquerCapitals;
    public SeasonPressurePreset SeasonPressure { get; set; } = SeasonPressurePreset.Standard;
    public MonsterDensityPreset MonsterDensity { get; set; } = MonsterDensityPreset.Standard;
    public byte ActiveAscensionTier { get; set; }
    public byte StartingHouseId { get; set; } // 0=Human, 1=Elf, 2=Dwarf, 3=Orc
    public bool HasModdedCombatStats { get; set; }
    public bool IsSandboxGodMode { get; set; }
    public byte SandboxForceCitizenState { get; set; } // 0=Normal, 1=Flower, 2=Festival, 3=Hungry, 4=Strike

    public OnboardingDirectorState Onboarding;
    public EventDirectorState Events;
    public EndgameCrisisState Crisis;
    public CampaignChapterState Campaign;

    public readonly PendingDirectorDispatch[] PendingDispatches = new PendingDirectorDispatch[MaxPendingDispatches];
    public int PendingDispatchCount { get; private set; }
    public int MatchSeed { get; private set; } = 4242;
    public int PlayerTeamId { get; set; }
    public bool IsCreativeSandbox => Mode == GamePlayMode.CreativeSandbox;

    public CampaignAndDirectorSystem()
    {
        Reset(4242);
    }

    public unsafe void Reset(
        int matchSeed,
        GamePlayMode mode = GamePlayMode.OpenConquestSeed,
        byte ascensionTier = 0,
        WinConditionMode winCondition = WinConditionMode.ConquerCapitals,
        SeasonPressurePreset seasonPressure = SeasonPressurePreset.Standard,
        MonsterDensityPreset monsterDensity = MonsterDensityPreset.Standard,
        byte startingHouseId = 0)
    {
        MatchSeed = matchSeed;
        Mode = mode;
        ActiveAscensionTier = Math.Clamp(ascensionTier, (byte)0, (byte)10);
        WinCondition = mode == GamePlayMode.Campaign5Chapter ? WinConditionMode.CampaignStory : winCondition;
        SeasonPressure = seasonPressure;
        MonsterDensity = monsterDensity;
        StartingHouseId = startingHouseId;
        HasModdedCombatStats = false;
        IsSandboxGodMode = false;
        SandboxForceCitizenState = 0;
        PendingDispatchCount = 0;
        Array.Clear(PendingDispatches);

        Onboarding = new OnboardingDirectorState
        {
            StageIndex = (byte)OnboardingStage.FireAndKitchen,
            TutorialFlags = 0u,
            UnlockedDrawerMask = mode == GamePlayMode.CreativeSandbox ? (byte)0b11111 : (byte)0b00010,
            ContractsCompletedToday = 0,
            GloryTokensFromContractsToday = 0,
            CampaignDayIndex = 0,
            ElapsedTicks = 0
        };

        Events = default;
        Events.CooldownTicksRemaining = 1800; // Initial 60s grace before first random world event
        Events.EventPrngState = SplitMix64((ulong)(uint)matchSeed ^ 0xD1B54A32D192ED03UL);

        Crisis = default;
        Campaign = new CampaignChapterState
        {
            Enabled = (byte)(mode == GamePlayMode.Campaign5Chapter ? 1 : 0),
            CurrentChapter = (byte)(mode == GamePlayMode.Campaign5Chapter ? 1 : 0),
            StoryFlags = 0u,
            PendingChoiceKind = 0,
            BossUnitSlot = -1,
            BossUnitGen = 0,
            Completed = 0
        };
    }

    public void PushDispatch(
        PendingDirectorDispatchKind kind,
        ushort cardId,
        byte teamId,
        ushort sourceId = 0,
        float wx = 0f,
        float wy = 0f,
        byte extraArg = 0)
    {
        for (int i = 0; i < PendingDispatchCount; i++)
        {
            if (PendingDispatches[i].Kind == kind &&
                PendingDispatches[i].DispatchCardId == cardId &&
                PendingDispatches[i].SourceEventOrContractId == sourceId)
                return;
        }
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++)
                PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingDirectorDispatch
        {
            Kind = kind,
            DispatchCardId = cardId,
            SourceEventOrContractId = sourceId,
            TeamId = teamId,
            ExtraArg = extraArg,
            WorldX = wx,
            WorldY = wy
        };
    }

    public int DrainPendingDispatches(Span<PendingDirectorDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++) dest[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++)
                PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else
        {
            PendingDispatchCount = 0;
        }
        return n;
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f || world.CurrentMap == null) return;
        Onboarding.ElapsedTicks++;

        // God Mode & Sandbox Forced Citizen States
        if (IsCreativeSandbox)
        {
            ApplySandboxContinuousEffects(world);
        }

        // Daily campaign boundary (every 12 min = 21,600 ticks)
        int day = (int)(world.TickNumber / TicksPerCampaignDay);
        if (day > Onboarding.CampaignDayIndex)
        {
            Onboarding.CampaignDayIndex = day;
            Onboarding.ContractsCompletedToday = 0;
            Onboarding.GloryTokensFromContractsToday = 0;
        }

        if ((world.TickNumber % 30L) != 0L)
            return;

        StepOnboarding1Hz(world, world.TickNumber);
        if (Campaign.Enabled != 0)
            StepCampaign5Chapters1Hz(world, world.TickNumber);
        StepEventDirector1Hz(world, world.TickNumber);
        StepContracts1Hz(world, world.TickNumber);
        StepEndgameCrisis1Hz(world, world.TickNumber);
        EvaluateMultiWinConditions1Hz(world);
    }

    public void ApplyVeteranSkip(SimWorld world, int teamId)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams) return;
        Onboarding.SetFlag(OnboardingTutorialFlags.VeteranSkipped);
        Onboarding.SetFlag(OnboardingTutorialFlags.KitchenBuilt);
        Onboarding.SetFlag(OnboardingTutorialFlags.DanceFloorBuilt);
        Onboarding.SetFlag(OnboardingTutorialFlags.Era2Ascended);
        Onboarding.SetFlag(OnboardingTutorialFlags.VaelenJoined);
        Onboarding.SetFlag(OnboardingTutorialFlags.LyraJoined);
        Onboarding.SetFlag(OnboardingTutorialFlags.MiraJoined);
        Onboarding.StageIndex = (byte)OnboardingStage.GachaAndEclipse;
        Onboarding.UnlockedDrawerMask = 0b11111;
        ActiveObjectiveStep = 0;

        var ss = world.Colony.Settlements;
        int sid = -1;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (ss.Active[i] && ss.OwnerTeam[i] == teamId) { sid = i; break; }
        }
        if (sid >= 0)
        {
            if (ss.Tier[sid] < SettlementTier.MarketTownT2)
                ss.Tier[sid] = SettlementTier.MarketTownT2;
            ss.Cohorts[sid].AdultsCount = Math.Max((ushort)60, ss.Cohorts[sid].AdultsCount);
            ss.StockRations[sid] = MathF.Max(ss.StockRations[sid], 420f);
            ss.StockAlloy[sid] = MathF.Max(ss.StockAlloy[sid], 450f);
            world.Colony.TryConstructColonyBuilding(world, sid, ColonyBuildingKind.Kitchen);
            world.Colony.TryConstructColonyBuilding(world, sid, ColonyBuildingKind.DanceFloor);
            float hx = ss.PosX[sid], hy = ss.PosY[sid];
            EnsureStarterCommander(world, teamId, CommanderArchetype.Vaelen, hx - 30f, hy + 50f);
            EnsureStarterCommander(world, teamId, CommanderArchetype.Lyra, hx + 30f, hy + 50f);
            EnsureStarterCommander(world, teamId, CommanderArchetype.Mira, hx, hy + 70f);
            PushDispatch(PendingDirectorDispatchKind.OnboardingStep, 69, (byte)teamId, 0, hx, hy);
        }

        if (world.Empire.GetTeamEra(teamId) < 2)
            world.Empire.ForceAdvanceToEra(world, teamId, 2);
        world.Ecology.TeamLoot[teamId].GloryTokens = Math.Max(world.Ecology.TeamLoot[teamId].GloryTokens, 10);
    }

    public void ApplyDynastyVaultLoadout(SimWorld world, int teamId, DynastyVaultData vault)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams || Mode == GamePlayMode.CreativeSandbox) return;
        AscensionModifiers mods = DynastyVaultStore.GetAscensionModifiers(ActiveAscensionTier);

        int heirloomsAdded = 0;
        for (int i = 0; i < vault.StoredHeirlooms.Length && heirloomsAdded < mods.MaxStoredHeirlooms; i++)
        {
            HeirloomRecord? hr = vault.StoredHeirlooms[i];
            if (hr == null || hr.CatalogId == 0) continue;
            int slot = world.Empire.GrantVaultHeirloom(teamId, hr.CatalogId, (ItemRarity)hr.Rarity, hr.TemperLevel, (RuneId)hr.RuneId);
            if (slot >= 0) heirloomsAdded++;
        }

        int heirsAdded = 0;
        var ss = world.Colony.Settlements;
        float hx = 500f, hy = 500f;
        for (int s = 0; s < ss.SettlementCount; s++)
        {
            if (ss.Active[s] && ss.OwnerTeam[s] == teamId) { hx = ss.PosX[s]; hy = ss.PosY[s]; break; }
        }
        for (int i = 0; i < vault.StoredHeirs.Length && heirsAdded < mods.MaxStoredHeirs; i++)
        {
            HeirTransferRecord? ht = vault.StoredHeirs[i];
            if (ht == null) continue;
            int cmdId = world.Commanders.SpawnHeroCommander(
                world, (byte)teamId, (CommanderArchetype)ht.Archetype,
                hx + (heirsAdded == 0 ? -48f : 48f), hy + 64f,
                createCorps: true, level: 1, starRank: Math.Clamp(ht.StarRank, (byte)1, (byte)5));
            if (cmdId >= 0)
            {
                world.Commanders.Store.Commanders[cmdId].TraitMask |= 1u << (ht.TraitId & 31);
                world.Commanders.Store.Commanders[cmdId].GenerationNumber = 2;
                heirsAdded++;
            }
        }

        if (mods.AllowLegacyEgg && vault.StoredDragonEggId > 0)
        {
            var sp = (BeastSpeciesId)(vault.StoredDragonEggId - 1);
            world.Empire.GrantEgg(teamId, sp, 1);
        }
        if (mods.AllowStartingBlueprint && vault.StoredBlueprintId > 0)
        {
            world.Empire.ForgeStates[teamId].BlueprintUnlockedMask |= (ushort)(1 << (vault.StoredBlueprintId - 1));
        }
    }

    private void GrantOnboardingTokens(SimWorld world, int teamId, int amount)
    {
        if ((uint)teamId < EconomyAndBuildSystem.MaxTeams && amount > 0)
            world.Ecology.TeamLoot[teamId].GloryTokens += amount;
    }

    private static void EnsureStarterCommander(SimWorld world, int teamId, CommanderArchetype arch, float x, float y)
    {
        var cs = world.Commanders.Store;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            if (cs.Commanders[i].Active != 0 && cs.Commanders[i].TeamId == teamId && cs.Commanders[i].Archetype == arch)
                return;
        }
        world.Commanders.SpawnHeroCommander(world, (byte)teamId, arch, x, y, createCorps: true, level: 1, starRank: 1);
    }

    private static void SpawnOnboardingRaidWave(SimWorld world, float sx, float sy, float tx, float ty, int count, string unitA, string unitB)
    {
        if (world.Registry == null) return;
        Span<int> slots = stackalloc int[16];
        int n = 0;
        int cap = Math.Min(count, 16);
        for (int i = 0; i < cap; i++)
        {
            string name = (i & 1) == 0 ? unitA : unitB;
            RwUnitDef? def = world.Registry.GetUnit(name) ?? world.Registry.GetUnit("t1_spear");
            if (def == null) continue;
            UnitHandle h = world.Economy.SpawnFromDef(world, def, sx + (i % 4) * 26f, sy + (i / 4) * 26f, EcologySystem.AbyssalTeamId, builtInstant: true);
            if (h.IsValid)
            {
                world.Store.CustomFlags[h.Index] |= UnitStore.CustomFlagCrisisWave;
                slots[n++] = h.Index;
            }
        }
        if (n > 0)
            world.IssueAttackMoveOrder(slots[..n], tx, ty, waitForFlowField: true);
    }

    private void ApplySandboxContinuousEffects(SimWorld world)
    {
        if (IsSandboxGodMode)
        {
            for (int i = 0; i < world.Store.ActiveCount; i++)
            {
                int s = world.Store.ActiveIndices[i];
                if (world.Store.TeamId[s] == PlayerTeamId)
                    world.Store.Hp[s] = world.Store.MaxHp[s];
            }
        }
        if (SandboxForceCitizenState != 0)
        {
            for (int i = 0; i < world.Colony.VisualCitizenCount; i++)
            {
                ref var cit = ref world.Colony.Citizens[i];
                if (cit.Alive == 0) continue;
                switch (SandboxForceCitizenState)
                {
                    case 1: cit.State = CitizenState.GiftFlower; break;
                    case 2: cit.State = CitizenState.Dance; cit.Mood = 100f; break;
                    case 3: cit.Hunger = 92f; break;
                    case 4: cit.Mood = 12f; cit.State = CitizenState.Strike; break;
                }
            }
        }
    }

    private static ulong SplitMix64(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    private uint NextPrngUInt()
    {
        ulong x = Events.EventPrngState;
        if (x == 0) x = 0x9E3779B97F4A7C15UL;
        x ^= x << 13;
        x ^= x >> 7;
        x ^= x << 17;
        Events.EventPrngState = x;
        return (uint)(x >> 32);
    }
}
