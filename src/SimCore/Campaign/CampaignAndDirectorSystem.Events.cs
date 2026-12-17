using System;
using System.IO;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Campaign;

public sealed partial class CampaignAndDirectorSystem
{
    private void StepEventDirector1Hz(SimWorld world, long tick)
    {
        if (Mode == GamePlayMode.CreativeSandbox) return;

        // Tick down active yellow event choice timer
        if (Events.PendingChoiceEventId != 0)
        {
            if (Events.PendingChoiceTicksLeft > 30)
                Events.PendingChoiceTicksLeft -= 30;
            else
                ResolveDynamicEventChoice(world, PlayerTeamId, Events.PendingChoiceEventId, choiceIndex: 1); // safe default
        }

        if (Events.CooldownTicksRemaining > 30)
        {
            Events.CooldownTicksRemaining -= 30;
            return;
        }
        Events.CooldownTicksRemaining = 0;

        // Combat & Crisis Grace (Watchlist #7): suppress life events when settlement UnderSiege or active crisis battle
        bool underSiege = world.Combat.IsTeamUnderAttack(PlayerTeamId, tick) || Crisis.PhaseIndex is >= 1 and <= 4;
        byte era = world.Empire.GetTeamEra(PlayerTeamId);

        var ss = world.Colony.Settlements;
        int playerSid = -1;
        float homeX = 0f, homeY = 0f;
        bool hasDance = false, hasSanctum = false;
        for (int s = 0; s < ss.SettlementCount; s++)
        {
            if (ss.Active[s] && ss.OwnerTeam[s] == PlayerTeamId)
            {
                playerSid = s;
                homeX = ss.PosX[s];
                homeY = ss.PosY[s];
                break;
            }
        }
        if (playerSid < 0) return;

        for (int b = 0; b < ss.BuildingCount; b++)
        {
            if (ss.Buildings[b].Active == 0 || ss.Buildings[b].TeamId != PlayerTeamId) continue;
            if (ss.Buildings[b].Kind == ColonyBuildingKind.DanceFloor) hasDance = true;
            if (ss.Buildings[b].Kind is ColonyBuildingKind.GrandSanctum or ColonyBuildingKind.Wayshrine) hasSanctum = true;
        }

        // Try up to 12 deterministic picks avoiding 8-slot anti-repeat buffer
        for (int attempt = 0; attempt < 12; attempt++)
        {
            int idx = (int)(NextPrngUInt() % (uint)EventAndContractCatalog.Events.Length);
            ref readonly DynamicEventSpec spec = ref EventAndContractCatalog.Events[idx];
            if (era < spec.MinEra) continue;
            if (underSiege && spec.IsLifeEvent) continue;
            if (spec.EventId == 1 && !hasDance) continue;
            if (spec.EventId == 12 && !hasSanctum) continue;
            if (IsRecentEvent(spec.EventId)) continue;

            TriggerDynamicEvent(world, in spec, homeX, homeY);
            return;
        }
    }

    public bool TriggerDynamicEventById(SimWorld world, ushort eventId, float wx = 0f, float wy = 0f)
    {
        for (int i = 0; i < EventAndContractCatalog.Events.Length; i++)
        {
            if (EventAndContractCatalog.Events[i].EventId == eventId)
            {
                TriggerDynamicEvent(world, in EventAndContractCatalog.Events[i], wx, wy);
                return true;
            }
        }
        return false;
    }

    private unsafe void TriggerDynamicEvent(SimWorld world, in DynamicEventSpec spec, float wx, float wy)
    {
        Events.CooldownTicksRemaining = EventGlobalCooldownTicks; // >= 240s (7,200 ticks)
        Events.RecentEventIds[Events.RecentWriteCursor & 7] = spec.EventId;
        Events.RecentWriteCursor = (byte)((Events.RecentWriteCursor + 1) & 7);
        Events.PendingChoiceEventId = spec.EventId;
        Events.PendingChoiceTicksLeft = (uint)(spec.GraceSec * TicksPerSecond);
        Events.PendingChoiceWorldX = wx;
        Events.PendingChoiceWorldY = wy;
        Events.TotalEventsTriggered++;

        ushort cardId = (ushort)(90 + (spec.EventId - 1));
        PushDispatch(PendingDirectorDispatchKind.DynamicEvent, cardId, (byte)PlayerTeamId, spec.EventId, wx, wy);
    }

    public bool ResolveDynamicEventChoice(SimWorld world, int teamId, ushort eventId, byte choiceIndex)
    {
        if (eventId == 0) return false;
        if (Events.PendingChoiceEventId == eventId)
        {
            Events.PendingChoiceEventId = 0;
            Events.PendingChoiceTicksLeft = 0;
        }

        var ss = world.Colony.Settlements;
        int sid = -1;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (ss.Active[i] && ss.OwnerTeam[i] == teamId) { sid = i; break; }
        }
        TeamState team = world.Economy.GetTeam(teamId);
        ref var loot = ref world.Ecology.TeamLoot[teamId];

        switch (eventId)
        {
            case 1: // Bards
                if (choiceIndex == 0 && team.Credits >= 80)
                {
                    team.Credits -= 80;
                    world.Empire.AddFaith(teamId, 40, Events.PendingChoiceWorldX, Events.PendingChoiceWorldY);
                    if (sid >= 0) ss.FestivalTimerSec[sid] = MathF.Max(ss.FestivalTimerSec[sid], 45f);
                }
                else
                {
                    world.Empire.AddFaith(teamId, 15, Events.PendingChoiceWorldX, Events.PendingChoiceWorldY);
                }
                break;
            case 2: // Spring Blossom
                if (choiceIndex == 0 && sid >= 0 && ss.StockRations[sid] >= 60f)
                {
                    ss.StockRations[sid] -= 60f;
                    ss.Cohorts[sid].ChildrenCount += 2;
                }
                break;
            case 3: // Elder Funeral
                if (choiceIndex == 0 && team.Credits >= 50)
                {
                    team.Credits -= 50;
                    if (sid >= 0) ss.Cohorts[sid].TombstoneCount++;
                }
                break;
            case 4: // Pre-Winter Frost
                if (choiceIndex == 0 && sid >= 0 && ss.StockRations[sid] >= 100f)
                    ss.StockRations[sid] -= 100f;
                else if (choiceIndex == 1 && sid >= 0 && ss.StockAlloy[sid] >= 80f)
                    ss.StockAlloy[sid] -= 80f;
                break;
            case 5: // Granary Damp
                if (choiceIndex == 0 && sid >= 0 && ss.StockAlloy[sid] >= 60f)
                    ss.StockAlloy[sid] -= 60f;
                else if (sid >= 0)
                    ss.StockRations[sid] *= 0.90f;
                break;
            case 6: // Elf Caravan
                if (choiceIndex == 0)
                    world.Empire.AddRaceHarmony(world, teamId, 1, 25);
                else if (sid >= 0 && ss.StockRations[sid] >= 120f)
                {
                    ss.StockRations[sid] -= 120f;
                    world.Empire.AddRaceHarmony(world, teamId, 1, 10);
                }
                break;
            case 7: // Dwarf Forge
                if (choiceIndex == 0 && team.Credits >= 200)
                {
                    team.Credits -= 200;
                    world.Empire.AddRaceHarmony(world, teamId, 2, 20);
                }
                else if (sid >= 0 && ss.StockAlloy[sid] >= 150f)
                {
                    ss.StockAlloy[sid] -= 150f;
                    loot.RelicShards += 60;
                }
                break;
            case 8: // Orc Honor Duel
                if (choiceIndex == 0)
                {
                    world.Empire.AddRaceHarmony(world, teamId, 3, 25);
                    GrantContractGloryTokens(world, teamId, 1);
                }
                else if (sid >= 0 && ss.StockRations[sid] >= 100f)
                {
                    ss.StockRations[sid] -= 100f;
                    world.Empire.AddRaceHarmony(world, teamId, 3, 8);
                }
                break;
            case 9: // Refugees
                if (choiceIndex == 0 && sid >= 0)
                    ss.Cohorts[sid].AdultsCount += 6;
                else if (sid >= 0)
                    ss.Cohorts[sid].AdultsCount += 2;
                break;
            case 11: // Riverbank Egg
                if (choiceIndex == 0)
                    world.Empire.GrantEgg(teamId, BeastSpeciesId.DragonFire, 1);
                else
                {
                    team.Credits += 220;
                    loot.RelicShards += 60;
                }
                break;
            case 12: // Sanctum Omen
                if (choiceIndex == 0 && sid >= 0 && ss.StockRations[sid] >= 120f)
                {
                    ss.StockRations[sid] -= 120f;
                    world.Empire.AddFaith(teamId, 80, Events.PendingChoiceWorldX, Events.PendingChoiceWorldY);
                }
                else
                    world.Empire.AddFaith(teamId, 30, Events.PendingChoiceWorldX, Events.PendingChoiceWorldY);
                break;
            case 14: // Aether Vein
                if (choiceIndex == 0 && sid >= 0)
                    ss.StockFuel[sid] += 260f;
                else
                    loot.RelicShards += 40;
                break;
            case 20: // Meteor Shower
                loot.RelicShards += 80;
                if (sid >= 0) ss.StockFuel[sid] += 60f;
                break;
            default:
                if (choiceIndex == 0)
                {
                    loot.RelicShards += 60;
                    if (sid >= 0) ss.StockAlloy[sid] += 100f;
                }
                else
                {
                    team.Credits += 80;
                }
                break;
        }
        return true;
    }

    private unsafe bool IsRecentEvent(ushort eventId)
    {
        for (int i = 0; i < 8; i++)
        {
            if (Events.RecentEventIds[i] == eventId) return true;
        }
        return false;
    }

    private void StepContracts1Hz(SimWorld world, long tick)
    {
        if (Mode == GamePlayMode.CreativeSandbox) return;
        byte era = world.Empire.GetTeamEra(PlayerTeamId);

        if (Events.Contract0.Active == 0)
            AssignNextContract(world, ref Events.Contract0, era);
        if (Events.Contract1.Active == 0 && era >= 2)
            AssignNextContract(world, ref Events.Contract1, era);

        UpdateContractSlot(world, ref Events.Contract0, tick);
        UpdateContractSlot(world, ref Events.Contract1, tick);
    }

    private void AssignNextContract(SimWorld world, ref ActiveContractSlot slot, byte era)
    {
        int startIdx = (int)(NextPrngUInt() % (uint)EventAndContractCatalog.Contracts.Length);
        for (int i = 0; i < EventAndContractCatalog.Contracts.Length; i++)
        {
            ref readonly ContractSpec spec = ref EventAndContractCatalog.Contracts[(startIdx + i) % EventAndContractCatalog.Contracts.Length];
            if (era < spec.MinEra) continue;
            if (Events.Contract0.Active != 0 && Events.Contract0.ContractId == spec.ContractId) continue;
            if (Events.Contract1.Active != 0 && Events.Contract1.ContractId == spec.ContractId) continue;

            slot = new ActiveContractSlot
            {
                Active = 1,
                ContractId = spec.ContractId,
                TicksRemaining = spec.DurationTicks,
                TargetValue = 1f
            };
            PushDispatch(PendingDirectorDispatchKind.ContractAssigned, 110, (byte)PlayerTeamId, spec.ContractId);
            return;
        }
    }

    private void UpdateContractSlot(SimWorld world, ref ActiveContractSlot slot, long tick)
    {
        if (slot.Active == 0) return;
        if (slot.TicksRemaining > 30) slot.TicksRemaining -= 30;
        else
        {
            slot.Active = 0;
            slot.Failed = 1;
            PushDispatch(PendingDirectorDispatchKind.ContractFailed, 112, (byte)PlayerTeamId, slot.ContractId);
            return;
        }

        bool done = false;
        switch (slot.ContractId)
        {
            case 1: // CTR_01: Kitchen + survive
                done = Onboarding.HasFlag(OnboardingTutorialFlags.KitchenBuilt) && tick >= 7200L;
                break;
            case 2: // CTR_02: Clear a hive
                for (int i = 0; i < world.Ecology.HiveCount; i++)
                    if (world.Ecology.Hives[i].HiveId > 0 && world.Ecology.Hives[i].Active == 0) { done = true; break; }
                break;
            case 3: // CTR_03: Convoy completed >= 2 trips without suspension
                for (int r = 0; r < world.Colony.RouteCount; r++)
                    if (world.Colony.Routes[r].Active != 0 && world.Colony.Routes[r].OwnerTeam == PlayerTeamId &&
                        world.Colony.Routes[r].TripsCompleted >= 2 && (world.Colony.Routes[r].Flags & SupplyRouteFlags.Suspended) == 0)
                    { done = true; break; }
                break;
            default:
                done = world.Combat.KillCount >= 8 && world.Colony.TotalConvoyDeliveries >= 1;
                break;
        }

        if (done)
        {
            ref readonly ContractSpec spec = ref EventAndContractCatalog.Contracts[Math.Clamp(slot.ContractId - 1, 0, EventAndContractCatalog.Contracts.Length - 1)];
            GrantContractGloryTokens(world, PlayerTeamId, spec.GloryReward);
            world.Economy.GetTeam(PlayerTeamId).Credits += spec.CrownsReward;
            world.Ecology.TeamLoot[PlayerTeamId].RelicShards += spec.ShardsReward;
            Onboarding.ContractsCompletedToday++;
            slot.Active = 0;
            slot.Completed = 1;
            PushDispatch(PendingDirectorDispatchKind.ContractCompleted, 111, (byte)PlayerTeamId, slot.ContractId);
        }
    }

    public int GrantContractGloryTokens(SimWorld world, int teamId, byte requestedTokens)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams || requestedTokens == 0) return 0;
        int remainingCap = Math.Max(0, DailyContractGloryTokenCap - Onboarding.GloryTokensFromContractsToday);
        int granted = Math.Min(requestedTokens, remainingCap);
        int overflow = requestedTokens - granted;
        if (granted > 0)
        {
            Onboarding.GloryTokensFromContractsToday += (byte)granted;
            world.Ecology.TeamLoot[teamId].GloryTokens += granted;
        }
        if (overflow > 0)
        {
            // Economic Firewall: convert overflow tokens into Crowns + Relic Shards
            world.Economy.GetTeam(teamId).Credits += overflow * 120.0;
            world.Ecology.TeamLoot[teamId].RelicShards += overflow * 40;
        }
        return granted;
    }

    public unsafe void ExportState(BinaryWriter bw)
    {
        bw.Write((byte)Mode);
        bw.Write((byte)WinCondition);
        bw.Write((byte)SeasonPressure);
        bw.Write((byte)MonsterDensity);
        bw.Write(ActiveAscensionTier);
        bw.Write(StartingHouseId);
        bw.Write(HasModdedCombatStats);
        bw.Write(IsSandboxGodMode);
        bw.Write(SandboxForceCitizenState);

        bw.Write(Onboarding.StageIndex);
        bw.Write(Onboarding.TutorialFlags);
        bw.Write(Onboarding.UnlockedDrawerMask);
        bw.Write(Onboarding.ContractsCompletedToday);
        bw.Write(Onboarding.GloryTokensFromContractsToday);
        bw.Write(Onboarding.CampaignDayIndex);
        bw.Write(Onboarding.ElapsedTicks);

        bw.Write(Events.CooldownTicksRemaining);
        bw.Write(Events.EventPrngState);
        for (int i = 0; i < 8; i++) bw.Write(Events.RecentEventIds[i]);
        bw.Write(Events.RecentWriteCursor);
        bw.Write(Events.PendingChoiceEventId);
        bw.Write(Events.PendingChoiceTicksLeft);
        bw.Write(Events.PendingChoiceWorldX);
        bw.Write(Events.PendingChoiceWorldY);
        bw.Write(Events.TotalEventsTriggered);
        WriteContract(bw, in Events.Contract0);
        WriteContract(bw, in Events.Contract1);

        bw.Write(Crisis.CrisisTrack);
        bw.Write(Crisis.PhaseIndex);
        bw.Write(Crisis.RemainingCrisisSupply);
        bw.Write(Crisis.WarningTicksRemaining);
        bw.Write(Crisis.ObjectiveAliveMask);
        bw.Write(Crisis.CoalitionExhaustionPct);
        bw.Write(Crisis.Flags);
        bw.Write(Crisis.WaveTimerTicks);
        bw.Write(Crisis.WavesSpawned);

        bw.Write(Campaign.Enabled);
        bw.Write(Campaign.CurrentChapter);
        bw.Write(Campaign.StoryFlags);
        bw.Write(Campaign.PendingChoiceKind);
        bw.Write(Campaign.Completed);
    }

    private static void WriteContract(BinaryWriter bw, in ActiveContractSlot c)
    {
        bw.Write(c.Active);
        bw.Write(c.ContractId);
        bw.Write(c.Completed);
        bw.Write(c.Failed);
        bw.Write(c.TicksRemaining);
        bw.Write(c.TargetSettlementId);
        bw.Write(c.ProgressValue);
        bw.Write(c.TargetValue);
    }

    private static ActiveContractSlot ReadContract(BinaryReader br) => new()
    {
        Active = br.ReadByte(),
        ContractId = br.ReadByte(),
        Completed = br.ReadByte(),
        Failed = br.ReadByte(),
        TicksRemaining = br.ReadInt32(),
        TargetSettlementId = br.ReadInt16(),
        TargetUnitSlot = -1,
        TargetUnitGen = 0,
        ProgressValue = br.ReadSingle(),
        TargetValue = br.ReadSingle()
    };

    public unsafe void ImportState(BinaryReader br)
    {
        Mode = (GamePlayMode)br.ReadByte();
        WinCondition = (WinConditionMode)br.ReadByte();
        SeasonPressure = (SeasonPressurePreset)br.ReadByte();
        MonsterDensity = (MonsterDensityPreset)br.ReadByte();
        ActiveAscensionTier = br.ReadByte();
        StartingHouseId = br.ReadByte();
        HasModdedCombatStats = br.ReadBoolean();
        IsSandboxGodMode = br.ReadBoolean();
        SandboxForceCitizenState = br.ReadByte();

        Onboarding.StageIndex = br.ReadByte();
        Onboarding.TutorialFlags = br.ReadUInt32();
        Onboarding.UnlockedDrawerMask = br.ReadByte();
        Onboarding.ContractsCompletedToday = br.ReadByte();
        Onboarding.GloryTokensFromContractsToday = br.ReadByte();
        Onboarding.CampaignDayIndex = br.ReadInt32();
        Onboarding.ElapsedTicks = br.ReadUInt32();

        Events.CooldownTicksRemaining = br.ReadUInt32();
        Events.EventPrngState = br.ReadUInt64();
        for (int i = 0; i < 8; i++) Events.RecentEventIds[i] = br.ReadUInt16();
        Events.RecentWriteCursor = br.ReadByte();
        Events.PendingChoiceEventId = br.ReadUInt16();
        Events.PendingChoiceTicksLeft = br.ReadUInt32();
        Events.PendingChoiceWorldX = br.ReadSingle();
        Events.PendingChoiceWorldY = br.ReadSingle();
        Events.TotalEventsTriggered = br.ReadInt32();
        Events.Contract0 = ReadContract(br);
        Events.Contract1 = ReadContract(br);

        Crisis.CrisisTrack = br.ReadByte();
        Crisis.PhaseIndex = br.ReadByte();
        Crisis.RemainingCrisisSupply = br.ReadUInt16();
        Crisis.WarningTicksRemaining = br.ReadUInt32();
        Crisis.ObjectiveAliveMask = br.ReadUInt16();
        Crisis.CoalitionExhaustionPct = br.ReadByte();
        Crisis.Flags = br.ReadByte();
        Crisis.WaveTimerTicks = br.ReadUInt32();
        Crisis.WavesSpawned = br.ReadByte();

        Campaign.Enabled = br.ReadByte();
        Campaign.CurrentChapter = br.ReadByte();
        Campaign.StoryFlags = br.ReadUInt32();
        Campaign.PendingChoiceKind = br.ReadByte();
        Campaign.Completed = br.ReadByte();
    }
}
