using System;
using AetherCrown.IO;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Campaign;

public sealed partial class CampaignAndDirectorSystem
{
    public void ApplyCampaignChoice(SimWorld world, int teamId, byte choiceKind, byte optionIndex)
    {
        if (Campaign.PendingChoiceKind == choiceKind)
            Campaign.PendingChoiceKind = 0;

        switch (choiceKind)
        {
            case 1: // Ch2: Ally Elf/Dwarf (0) vs Conquer (1)
                if (optionIndex == 0)
                {
                    Campaign.Set(CampaignStoryFlags.AlliedElfAndDwarf);
                    world.Empire.AddRaceHarmony(world, teamId, 1, 30);
                    world.Empire.AddRaceHarmony(world, teamId, 2, 30);
                }
                else
                {
                    Campaign.Set(CampaignStoryFlags.ConqueredElfAndDwarf);
                    world.Economy.GetTeam(teamId).Credits += 400;
                }
                break;
            case 2: // Ch3: Persuade Krag (0)
                if (optionIndex == 0)
                {
                    Campaign.Set(CampaignStoryFlags.PersuadedKrag);
                    world.Empire.AddRaceHarmony(world, teamId, 3, 35);
                }
                break;
            case 3: // Ch5: Harmony vs Hegemony Chronicle
                Campaign.Set(optionIndex == 0 ? CampaignStoryFlags.HarmonyEnding : CampaignStoryFlags.HegemonyEnding);
                break;
        }
    }

    private void StepEndgameCrisis1Hz(SimWorld world, long tick)
    {
        if (Mode == GamePlayMode.CreativeSandbox) return;

        // Auto-trigger check when Dormant
        if (Crisis.CrisisTrack == (byte)EndgameCrisisTrack.None)
        {
            byte era = world.Empire.GetTeamEra(PlayerTeamId);
            int playerSetts = 0, totalSetts = 0;
            var ss = world.Colony.Settlements;
            for (int i = 0; i < ss.SettlementCount; i++)
            {
                if (!ss.Active[i]) continue;
                totalSetts++;
                if (ss.OwnerTeam[i] == PlayerTeamId) playerSetts++;
            }
            float controlRatio = totalSetts > 0 ? (float)playerSetts / totalSetts : 0f;
            bool thresholdMet = (totalSetts >= 3 && controlRatio >= 0.60f) ||
                                (era >= 4 && world.Combat.KillCount >= 20 && tick >= 21600L);
            if (thresholdMet)
            {
                // Track B if player is aggressive (Conquered Elf/Dwarf or multiple dead AI kingdoms), else Track A
                EndgameCrisisTrack track = Campaign.Has(CampaignStoryFlags.ConqueredElfAndDwarf)
                    ? EndgameCrisisTrack.GrandCoalition
                    : EndgameCrisisTrack.AbyssalAwakening;
                TriggerEndgameCrisis(world, track, skipWarning: false);
            }
            return;
        }

        if (Crisis.PhaseIndex == 5) return; // Already resolved

        if (Crisis.PhaseIndex == 0) // 12-minute Warning phase
        {
            if (Crisis.WarningTicksRemaining > 30)
            {
                Crisis.WarningTicksRemaining -= 30;
                return;
            }
            Crisis.WarningTicksRemaining = 0;
            Crisis.PhaseIndex = 1;
            Crisis.WaveTimerTicks = 30; // Spawn wave 1 immediately
            SpawnCrisisObjectives(world);
            return;
        }

        // Active crisis waves 1..4
        if (Crisis.WaveTimerTicks > 30)
            Crisis.WaveTimerTicks -= 30;
        else if (Crisis.WavesSpawned < 4 && Crisis.RemainingCrisisSupply > 0)
        {
            SpawnNextCrisisWave(world);
            Crisis.WaveTimerTicks = 10800; // 6 min between waves
        }

        // Check resolution
        if (Crisis.CrisisTrack == (byte)EndgameCrisisTrack.AbyssalAwakening)
        {
            UpdateAbyssalObjectiveMask(world);
            if (Crisis.ObjectiveAliveMask == 0 && Crisis.WavesSpawned >= 1 && !IsCrisisBossAlive(world))
            {
                ResolveEndgameCrisisVictory(world);
            }
        }
        else // GrandCoalition
        {
            if (Crisis.CoalitionExhaustionPct >= 100 || (Crisis.WavesSpawned >= 4 && Crisis.RemainingCrisisSupply == 0 && !HasLivingCrisisForces(world)))
            {
                ResolveEndgameCrisisVictory(world);
            }
        }
    }

    public unsafe void TriggerEndgameCrisis(SimWorld world, EndgameCrisisTrack track, bool skipWarning)
    {
        if (Crisis.CrisisTrack != 0) return;
        AscensionModifiers mods = DynastyVaultStore.GetAscensionModifiers(ActiveAscensionTier);
        ushort baseSupply = track == EndgameCrisisTrack.AbyssalAwakening ? (ushort)2400 : (ushort)2000;
        Crisis.CrisisTrack = (byte)track;
        Crisis.PhaseIndex = (byte)(skipWarning ? 1 : 0);
        Crisis.RemainingCrisisSupply = (ushort)MathF.Round(baseSupply * mods.CrisisPoolMult);
        Crisis.WarningTicksRemaining = skipWarning ? 0u : CrisisWarningTicks;
        Crisis.ObjectiveAliveMask = 0b111;
        Crisis.CoalitionExhaustionPct = 0;
        Crisis.Flags = (byte)(track == EndgameCrisisTrack.AbyssalAwakening ? 0b110 : 0b100);
        Crisis.WaveTimerTicks = skipWarning ? 30u : 0u;
        Crisis.WavesSpawned = 0;

        PushDispatch(PendingDirectorDispatchKind.EndgameCrisisWarning,
            track == EndgameCrisisTrack.AbyssalAwakening ? (ushort)80 : (ushort)81,
            (byte)PlayerTeamId, (ushort)track);

        if (skipWarning)
            SpawnCrisisObjectives(world);
    }

    private unsafe void SpawnCrisisObjectives(SimWorld world)
    {
        if (world.CurrentMap == null || world.Registry == null) return;
        float mw = world.CurrentMap.WorldWidth;
        float mh = world.CurrentMap.WorldHeight;

        if (Crisis.CrisisTrack == (byte)EndgameCrisisTrack.AbyssalAwakening)
        {
            var ss = world.Colony.Settlements;
            float homeX = mw * 0.25f, homeY = mh * 0.75f;
            for (int s = 0; s < ss.SettlementCount; s++)
            {
                if (ss.Active[s] && ss.OwnerTeam[s] == PlayerTeamId) { homeX = ss.PosX[s]; homeY = ss.PosY[s]; break; }
            }
            FindCampaignRegionPoint(world, homeX, homeY, targetRing: 4, preferBiome: Map.BiomeId.AbyssalScar, minDistPx: MathF.Min(mw, mh) * 0.48f, out float scarX, out float scarY);

            RwUnitDef? pillarDef = world.Registry.GetUnit("obj_void_pylon") ?? world.Registry.GetUnit("hive_rift");
            if (pillarDef != null)
            {
                for (int i = 0; i < 3; i++)
                {
                    float ang = i * (MathF.Tau / 3f);
                    float px = Math.Clamp(scarX + MathF.Cos(ang) * 165f, 120f, mw - 120f);
                    float py = Math.Clamp(scarY + MathF.Sin(ang) * 165f, 120f, mh - 120f);
                    UnitHandle h = world.Economy.SpawnFromDef(world, pillarDef, px, py, EcologySystem.AbyssalTeamId, builtInstant: true);
                    if (h.IsValid)
                    {
                        world.Store.CustomFlags[h.Index] |= UnitStore.CustomFlagCrisisWave;
                        Crisis.PillarUnitSlots[i] = h.Index;
                        Crisis.PillarUnitGens[i] = h.Generation;
                    }
                }
            }
            int bIdx = world.Ecology.SpawnWorldBoss(world, WorldBossKind.VaelNyx, scarX, scarY);
            if (bIdx >= 0)
            {
                Campaign.BossUnitSlot = world.Ecology.Bosses[bIdx].BossSlot;
                Campaign.BossUnitGen = world.Ecology.Bosses[bIdx].BossGen;
                world.Store.CustomFlags[Campaign.BossUnitSlot] |= UnitStore.CustomFlagCrisisWave;
            }
        }
    }

    private void SpawnNextCrisisWave(SimWorld world)
    {
        if (world.CurrentMap == null || world.Registry == null) return;
        var ss = world.Colony.Settlements;
        float tx = world.CurrentMap.WorldWidth * 0.5f, ty = world.CurrentMap.WorldHeight * 0.5f;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (ss.Active[i] && ss.OwnerTeam[i] == PlayerTeamId) { tx = ss.PosX[i]; ty = ss.PosY[i]; break; }
        }

        ushort waveSupply = (ushort)Math.Min((int)Crisis.RemainingCrisisSupply, 600);
        Crisis.RemainingCrisisSupply -= waveSupply;
        Crisis.WavesSpawned++;
        Crisis.PhaseIndex = Crisis.WavesSpawned;

        float sx = Math.Clamp(tx + ((Crisis.WavesSpawned & 1) == 0 ? -460f : 460f), 100f, world.CurrentMap.WorldWidth - 100f);
        float sy = Math.Clamp(ty - 380f, 100f, world.CurrentMap.WorldHeight - 100f);

        string unitA = Crisis.CrisisTrack == (byte)EndgameCrisisTrack.AbyssalAwakening ? "aby_drake" : "hum_paladin_mech";
        string unitB = Crisis.CrisisTrack == (byte)EndgameCrisisTrack.AbyssalAwakening ? "aby_knight" : "hum_steamwagon";
        SpawnOnboardingRaidWave(world, sx, sy, tx, ty, 8, unitA, unitB);
        PushDispatch(PendingDirectorDispatchKind.EndgameCrisisWave, 82, (byte)PlayerTeamId, Crisis.WavesSpawned, sx, sy);
    }

    private unsafe void UpdateAbyssalObjectiveMask(SimWorld world)
    {
        ushort mask = 0;
        for (int i = 0; i < 3; i++)
        {
            int s = Crisis.PillarUnitSlots[i];
            uint g = Crisis.PillarUnitGens[i];
            if ((uint)s < UnitStore.Capacity && world.Store.IsAlive(new UnitHandle(s, g)))
                mask |= (ushort)(1 << i);
        }
        Crisis.ObjectiveAliveMask = mask;
    }

    private bool IsCrisisBossAlive(SimWorld world)
    {
        if (Campaign.BossUnitSlot < 0) return false;
        return world.Store.IsAlive(new UnitHandle(Campaign.BossUnitSlot, Campaign.BossUnitGen));
    }

    private bool HasLivingCrisisForces(SimWorld world)
    {
        for (int i = 0; i < world.Store.ActiveCount; i++)
        {
            int s = world.Store.ActiveIndices[i];
            if ((world.Store.CustomFlags[s] & UnitStore.CustomFlagCrisisWave) != 0)
                return true;
        }
        return false;
    }

    public void AddCoalitionExhaustion(byte delta)
    {
        int next = Math.Min(100, Crisis.CoalitionExhaustionPct + delta);
        Crisis.CoalitionExhaustionPct = (byte)next;
    }

    private void ResolveEndgameCrisisVictory(SimWorld world)
    {
        Crisis.PhaseIndex = 5;
        if ((Crisis.Flags & 1) == 0)
        {
            Crisis.Flags |= 1;
            world.Ecology.TeamLoot[PlayerTeamId].GloryTokens += 5;
            world.Ecology.TeamLoot[PlayerTeamId].CrystalCores += 2;
            Campaign.Set(CampaignStoryFlags.VaelNyxDefeated);
            PushDispatch(PendingDirectorDispatchKind.EndgameCrisisResolved, 83, (byte)PlayerTeamId, Crisis.CrisisTrack);
        }
    }

    private void EvaluateMultiWinConditions1Hz(SimWorld world)
    {
        if (world.Triggers.SuspendWinLose || Mode == GamePlayMode.CreativeSandbox) return;
        if (world.Triggers.Outcome != MatchOutcome.Ongoing) return;

        switch (WinCondition)
        {
            case WinConditionMode.CampaignStory:
                if (Campaign.Completed != 0)
                    world.Triggers.ForceVictory(PlayerTeamId);
                break;
            case WinConditionMode.SlayVaelNyx:
                if (Campaign.Has(CampaignStoryFlags.VaelNyxDefeated) || Crisis.PhaseIndex == 5)
                    world.Triggers.ForceVictory(PlayerTeamId);
                break;
            case WinConditionMode.EconomicCouncil:
                if (world.Empire.GetTeamEra(PlayerTeamId) >= 4 && world.Economy.GetTeam(PlayerTeamId).Credits >= 12000)
                    world.Triggers.ForceVictory(PlayerTeamId);
                break;
        }
    }

    private static void EnsureEnemyStoryEncounter(
        SimWorld world,
        float sx,
        float sy,
        float tx,
        float ty,
        string unitName,
        int count,
        uint customFlag = 0u,
        int teamId = 1,
        bool holdPosition = false)
    {
        if (world.Registry == null || world.CurrentMap == null) return;
        sx = Math.Clamp(sx, 80f, world.CurrentMap.WorldWidth - 80f);
        sy = Math.Clamp(sy, 80f, world.CurrentMap.WorldHeight - 80f);
        RwUnitDef? def = world.Registry.GetUnit(unitName) ?? world.Registry.GetUnit("t1_spear");
        if (def == null) return;
        Span<int> slots = stackalloc int[12];
        int n = 0;
        for (int i = 0; i < Math.Min(count, 12); i++)
        {
            UnitHandle h = world.Economy.SpawnFromDef(world, def, sx + (i % 3) * 28f, sy + (i / 3) * 28f, teamId, builtInstant: true);
            if (h.IsValid)
            {
                if (customFlag != 0u) world.Store.CustomFlags[h.Index] |= customFlag;
                slots[n++] = h.Index;
            }
        }
        if (n > 0)
        {
            if (holdPosition) world.IssueHoldPositionOrder(slots[..n]);
            else world.IssueAttackMoveOrder(slots[..n], tx, ty, waitForFlowField: true);
        }
    }
}
