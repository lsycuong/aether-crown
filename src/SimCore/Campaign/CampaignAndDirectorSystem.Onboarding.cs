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
    public byte ActiveObjectiveStep { get; private set; }
    public byte ActiveObjectiveMask { get; private set; }
    public float ObjectiveTargetX { get; private set; }
    public float ObjectiveTargetY { get; private set; }
    public int ObjectiveTargetBldIdx { get; private set; } = -1;
    public int ObjectiveStarterFarmBaseline { get; private set; }
    public int ObjectiveStarterKitchenBaseline { get; private set; }
    public int ObjectiveStarterDanceBaseline { get; private set; }
    public int ObjectiveStarterRouteBaseline { get; private set; }
    public int ObjectiveStarterSettBaseline { get; private set; }

    public void InitializeOnboardingOnMatchStart(SimWorld world)
    {
        if (Mode == GamePlayMode.CreativeSandbox)
        {
            ActiveObjectiveStep = 0;
            ActiveObjectiveMask = 0;
            ObjectiveTargetBldIdx = -1;
            return;
        }

        int team = PlayerTeamId;
        var ss = world.Colony.Settlements;
        int fCnt = 0, kCnt = 0, dCnt = 0, sCnt = 0;
        float homeX = 0f, homeY = 0f;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != team) continue;
            sCnt++;
            if (homeX == 0f) { homeX = ss.PosX[sid]; homeY = ss.PosY[sid]; }
        }
        for (int b = 0; b < ss.BuildingCount; b++)
        {
            ref readonly var cb = ref ss.Buildings[b];
            if (cb.Active == 0 || cb.TeamId != team) continue;
            if (cb.Kind == ColonyBuildingKind.Farm4Season) fCnt++;
            else if (cb.Kind == ColonyBuildingKind.Kitchen) kCnt++;
            else if (cb.Kind == ColonyBuildingKind.DanceFloor) dCnt++;
        }
        int rCnt = 0;
        for (int r = 0; r < world.Colony.RouteCount; r++)
            if (world.Colony.Routes[r].Active != 0 && world.Colony.Routes[r].OwnerTeam == team) rCnt++;

        ObjectiveStarterFarmBaseline = fCnt;
        ObjectiveStarterKitchenBaseline = kCnt;
        ObjectiveStarterDanceBaseline = dCnt;
        ObjectiveStarterRouteBaseline = rCnt;
        ObjectiveStarterSettBaseline = sCnt;

        Onboarding.UnlockedDrawerMask |= 0b00010; // Society F7 available & highlighted from 00:00
        if (!Onboarding.HasFlag(OnboardingTutorialFlags.VeteranSkipped) && homeX > 0f)
            PushDispatch(PendingDirectorDispatchKind.OnboardingStep, 65, (byte)team, 1, homeX, homeY);

        EvaluateActiveObjective(world);
    }

    public void NotifyPlayerBuiltColonyBuilding(int teamId, ColonyBuildingKind kind)
    {
        if (teamId != PlayerTeamId) return;
        if (kind == ColonyBuildingKind.Farm4Season) Onboarding.SetFlag(OnboardingTutorialFlags.PlayerFarmBuilt);
        else if (kind == ColonyBuildingKind.Kitchen) Onboarding.SetFlag(OnboardingTutorialFlags.PlayerKitchenBuilt);
        else if (kind == ColonyBuildingKind.DanceFloor) Onboarding.SetFlag(OnboardingTutorialFlags.PlayerDanceBuilt);
    }

    public void NotifyPlayerLinkedConvoy(int teamId)
    {
        if (teamId == PlayerTeamId)
            Onboarding.SetFlag(OnboardingTutorialFlags.PlayerConvoyLinked);
    }

    public void EvaluateActiveObjective(SimWorld world)
    {
        if (Mode == GamePlayMode.CreativeSandbox || Onboarding.HasFlag(OnboardingTutorialFlags.VeteranSkipped))
        {
            ActiveObjectiveStep = 0;
            ActiveObjectiveMask = 0;
            ObjectiveTargetBldIdx = -1;
            return;
        }

        int team = PlayerTeamId;
        var ss = world.Colony.Settlements;
        int farmCount = 0, kitchenCount = 0, danceCount = 0, settCount = 0;
        int hallBldIdx = -1, danceBldIdx = -1;
        float homeX = 0f, homeY = 0f, danceX = 0f, danceY = 0f;
        bool festActiveNow = false;

        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != team) continue;
            settCount++;
            if (ss.FestivalTimerSec[sid] > 0f) festActiveNow = true;
            if (homeX == 0f)
            {
                homeX = ss.PosX[sid];
                homeY = ss.PosY[sid];
                hallBldIdx = ss.HallBuildingIdx[sid];
            }
        }
        for (int b = 0; b < ss.BuildingCount; b++)
        {
            ref readonly var cb = ref ss.Buildings[b];
            if (cb.Active == 0 || cb.TeamId != team) continue;
            if (cb.Kind == ColonyBuildingKind.Farm4Season) farmCount++;
            else if (cb.Kind == ColonyBuildingKind.Kitchen) kitchenCount++;
            else if (cb.Kind == ColonyBuildingKind.DanceFloor)
            {
                danceCount++;
                if (danceBldIdx < 0) { danceBldIdx = b; danceX = cb.PosX; danceY = cb.PosY; }
            }
        }

        int routeCount = 0;
        for (int r = 0; r < world.Colony.RouteCount; r++)
            if (world.Colony.Routes[r].Active != 0 && world.Colony.Routes[r].OwnerTeam == team) routeCount++;

        bool farmOk = Onboarding.HasFlag(OnboardingTutorialFlags.PlayerFarmBuilt) || farmCount > ObjectiveStarterFarmBaseline;
        bool kitOk = Onboarding.HasFlag(OnboardingTutorialFlags.PlayerKitchenBuilt) || kitchenCount > ObjectiveStarterKitchenBaseline || (ObjectiveStarterKitchenBaseline == 0 && kitchenCount > 0);
        bool danceOk = Onboarding.HasFlag(OnboardingTutorialFlags.PlayerDanceBuilt) || danceCount > ObjectiveStarterDanceBaseline || (ObjectiveStarterDanceBaseline == 0 && danceCount > 0);
        bool festOk = festActiveNow || Onboarding.HasFlag(OnboardingTutorialFlags.FirstDance);
        bool towerOk = Onboarding.HasFlag(OnboardingTutorialFlags.WatchtowerBuilt);
        bool hiveOk = Onboarding.HasFlag(OnboardingTutorialFlags.Hive1Cleared);
        bool convoyOk = Onboarding.HasFlag(OnboardingTutorialFlags.PlayerConvoyLinked) || routeCount > ObjectiveStarterRouteBaseline || settCount > ObjectiveStarterSettBaseline;
        bool era2Ok = Onboarding.HasFlag(OnboardingTutorialFlags.Era2Ascended) || world.Empire.GetTeamEra(team) >= 2;

        byte mask = 0;
        if (farmOk) mask |= 1 << 0;
        if (kitOk) mask |= 1 << 1;
        if (danceOk) mask |= 1 << 2;
        if (festOk) mask |= 1 << 3;
        if (towerOk) mask |= 1 << 4;
        if (hiveOk) mask |= 1 << 5;
        if (convoyOk) mask |= 1 << 6;
        if (era2Ok) mask |= 1 << 7;
        ActiveObjectiveMask = mask;

        if (!farmOk || !kitOk)
        {
            ActiveObjectiveStep = 1;
            ObjectiveTargetX = homeX;
            ObjectiveTargetY = homeY;
            ObjectiveTargetBldIdx = hallBldIdx;
            return;
        }
        if (!danceOk || !festOk)
        {
            ActiveObjectiveStep = 2;
            bool pointToDance = danceOk && danceBldIdx >= 0;
            ObjectiveTargetX = pointToDance ? danceX : homeX;
            ObjectiveTargetY = pointToDance ? danceY : homeY;
            ObjectiveTargetBldIdx = pointToDance ? danceBldIdx : hallBldIdx;
            return;
        }
        if (!towerOk || !hiveOk)
        {
            ActiveObjectiveStep = 3;
            if (!towerOk)
            {
                ObjectiveTargetX = homeX;
                ObjectiveTargetY = homeY;
                ObjectiveTargetBldIdx = hallBldIdx;
            }
            else if (TryFindNearestActiveHive(world, homeX, homeY, out float hx, out float hy))
            {
                ObjectiveTargetX = hx;
                ObjectiveTargetY = hy;
                ObjectiveTargetBldIdx = -1;
            }
            else
            {
                ObjectiveTargetX = homeX;
                ObjectiveTargetY = homeY;
                ObjectiveTargetBldIdx = hallBldIdx;
            }
            return;
        }
        if (!convoyOk || !era2Ok)
        {
            ActiveObjectiveStep = 4;
            ObjectiveTargetX = homeX;
            ObjectiveTargetY = homeY;
            ObjectiveTargetBldIdx = hallBldIdx;
            return;
        }

        EvaluatePostOnboardingObjective(world, team, homeX, homeY);
    }

    private void EvaluatePostOnboardingObjective(SimWorld world, int team, float homeX, float homeY)
    {
        ObjectiveTargetBldIdx = -1;
        ObjectiveTargetX = homeX;
        ObjectiveTargetY = homeY;

        if (Campaign.Enabled != 0 && Campaign.Completed == 0)
        {
            byte ch = (byte)Math.Clamp((int)Campaign.CurrentChapter, 1, 5);
            ActiveObjectiveStep = (byte)(4 + ch);
            byte era = world.Empire.GetTeamEra(team);
            byte cMask = 0;

            switch (ch)
            {
                case 1:
                    if (Campaign.Has(CampaignStoryFlags.Ch1VillageSaved)) cMask |= 1 << 0;
                    if (AreRing1HivesCleared(world)) cMask |= 1 << 1;
                    if (TryFindNearestActiveHive(world, homeX, homeY, out float h1x, out float h1y))
                    { ObjectiveTargetX = h1x; ObjectiveTargetY = h1y; }
                    break;
                case 2:
                    if (Campaign.Has(CampaignStoryFlags.Ch2OutpostCleared)) cMask |= 1 << 0;
                    if (Campaign.Has(CampaignStoryFlags.AlliedElfAndDwarf) || Campaign.Has(CampaignStoryFlags.ConqueredElfAndDwarf)) cMask |= 1 << 1;
                    if (!Campaign.Has(CampaignStoryFlags.Ch2OutpostCleared) &&
                        TryFindLivingTaggedUnit(world, UnitStore.CustomFlagCampaignCh2Malakor, homeX, homeY, out float m2x, out float m2y))
                    { ObjectiveTargetX = m2x; ObjectiveTargetY = m2y; }
                    break;
                case 3:
                    if (Campaign.Has(CampaignStoryFlags.Ch3KragResolved)) cMask |= 1 << 0;
                    if (Campaign.Has(CampaignStoryFlags.MalakorDefeated) && era >= 3) cMask |= 1 << 1;
                    uint f3 = !Campaign.Has(CampaignStoryFlags.Ch3KragResolved)
                        ? UnitStore.CustomFlagCampaignCh3Krag
                        : UnitStore.CustomFlagCampaignCh3MalakorFort;
                    if (TryFindLivingTaggedUnit(world, f3, homeX, homeY, out float m3x, out float m3y))
                    { ObjectiveTargetX = m3x; ObjectiveTargetY = m3y; }
                    break;
                case 4:
                    if (CountHarmoniousRaces(world, team) >= 3) cMask |= 1 << 0;
                    bool hasFlag = world.Titans.CountTeamTitans(team) > 0 || world.Empire.CountActiveDragons(team) > 0;
                    if (era >= 4 && hasFlag) cMask |= 1 << 1;
                    break;
                case 5:
                    if (Crisis.ObjectiveAliveMask == 0) cMask |= 1 << 0;
                    if (Campaign.Has(CampaignStoryFlags.VaelNyxDefeated) && !IsCrisisBossAlive(world)) cMask |= 1 << 1;
                    if (IsCrisisBossAlive(world))
                    { ObjectiveTargetX = world.Store.PosX[Campaign.BossUnitSlot]; ObjectiveTargetY = world.Store.PosY[Campaign.BossUnitSlot]; }
                    else if (TryFindLivingTaggedUnit(world, UnitStore.CustomFlagCrisisWave, homeX, homeY, out float bx, out float by))
                    { ObjectiveTargetX = bx; ObjectiveTargetY = by; }
                    break;
            }
            ActiveObjectiveMask = cMask;
            return;
        }

        if (TryFindNearestHostileKeep(world, team, homeX, homeY, out float ex, out float ey))
        {
            ActiveObjectiveStep = 10;
            ActiveObjectiveMask = 0;
            ObjectiveTargetX = ex;
            ObjectiveTargetY = ey;
            return;
        }

        ActiveObjectiveStep = 0;
        ActiveObjectiveMask = 0;
    }

    private static bool TryFindLivingTaggedUnit(SimWorld world, uint customFlag, float ox, float oy, out float tx, out float ty)
    {
        tx = ox; ty = oy;
        UnitStore store = world.Store;
        float bestD2 = float.MaxValue;
        bool found = false;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.CustomFlags[s] & customFlag) == 0 || (store.Flags[s] & UnitFlags.Dead) != 0) continue;
            float dx = store.PosX[s] - ox, dy = store.PosY[s] - oy;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; tx = store.PosX[s]; ty = store.PosY[s]; found = true; }
        }
        return found;
    }

    private static bool TryFindNearestHostileKeep(SimWorld world, int myTeam, float ox, float oy, out float ex, out float ey)
    {
        ex = ox; ey = oy;
        UnitStore store = world.Store;
        int myAlliance = world.Economy.GetTeam(myTeam).Alliance;
        float bestD2 = float.MaxValue;
        bool found = false;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & (UnitFlags.Dead | UnitFlags.Building)) != UnitFlags.Building) continue;
            int tm = store.TeamId[s];
            if ((uint)tm >= (uint)EconomyAndBuildSystem.MaxTeams || tm == myTeam || world.Economy.GetTeam(tm).Alliance == myAlliance) continue;
            if (!world.Economy.GetTeam(tm).IsAi) continue;
            float d2 = (store.PosX[s] - ox) * (store.PosX[s] - ox) + (store.PosY[s] - oy) * (store.PosY[s] - oy);
            if (d2 < bestD2) { bestD2 = d2; ex = store.PosX[s]; ey = store.PosY[s]; found = true; }
        }
        return found;
    }

    private static bool TryFindNearestActiveHive(SimWorld world, float ox, float oy, out float hx, out float hy)
    {
        hx = ox;
        hy = oy;
        float bestD2 = float.MaxValue;
        bool found = false;
        for (int i = 0; i < world.Ecology.HiveCount; i++)
        {
            ref readonly var h = ref world.Ecology.Hives[i];
            if (h.Active == 0) continue;
            float dx = h.PosX - ox, dy = h.PosY - oy;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                hx = h.PosX;
                hy = h.PosY;
                found = true;
            }
        }
        return found;
    }

    private void StepOnboarding1Hz(SimWorld world, long tick)
    {
        if (Mode == GamePlayMode.CreativeSandbox) return;
        int team = PlayerTeamId;
        var ss = world.Colony.Settlements;
        bool hasKitchen = false, hasDance = false, hasSpire = false, hasFarm = false;
        int playerSettCount = 0;
        int totalPop = 0;
        float homeX = 0f, homeY = 0f;

        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != team) continue;
            playerSettCount++;
            if (homeX == 0f) { homeX = ss.PosX[sid]; homeY = ss.PosY[sid]; }
            totalPop += ss.Cohorts[sid].TotalPopulation;
            if (ss.FestivalTimerSec[sid] > 0f && !Onboarding.HasFlag(OnboardingTutorialFlags.FirstDance))
            {
                Onboarding.SetFlag(OnboardingTutorialFlags.FirstDance);
                GrantOnboardingTokens(world, team, 2);
                PushDispatch(PendingDirectorDispatchKind.OnboardingStep, 66, (byte)team, 2, ss.PosX[sid], ss.PosY[sid]);
            }
        }

        for (int b = 0; b < ss.BuildingCount; b++)
        {
            ref readonly var cb = ref ss.Buildings[b];
            if (cb.Active == 0 || cb.TeamId != team) continue;
            if (cb.Kind == ColonyBuildingKind.Farm4Season) hasFarm = true;
            else if (cb.Kind == ColonyBuildingKind.Kitchen) hasKitchen = true;
            else if (cb.Kind == ColonyBuildingKind.DanceFloor) hasDance = true;
            else if (cb.Kind is ColonyBuildingKind.GrandSanctum or ColonyBuildingKind.Wayshrine) hasSpire = true;
        }

        if (tick == 0 && !Onboarding.HasFlag(OnboardingTutorialFlags.VeteranSkipped) && homeX > 0f)
        {
            Onboarding.UnlockedDrawerMask |= 0b00010;
            PushDispatch(PendingDirectorDispatchKind.OnboardingStep, 65, (byte)team, 1, homeX, homeY);
        }

        if (hasFarm) Onboarding.SetFlag(OnboardingTutorialFlags.FarmBuilt);
        if (hasKitchen && !Onboarding.HasFlag(OnboardingTutorialFlags.KitchenBuilt))
        {
            Onboarding.SetFlag(OnboardingTutorialFlags.KitchenBuilt);
            Onboarding.UnlockedDrawerMask |= 0b00010; // Society
        }
        if (hasDance && !Onboarding.HasFlag(OnboardingTutorialFlags.DanceFloorBuilt))
            Onboarding.SetFlag(OnboardingTutorialFlags.DanceFloorBuilt);

        bool hasWatchtower = false;
        for (int i = 0; i < world.Store.ActiveCount; i++)
        {
            int s = world.Store.ActiveIndices[i];
            if (world.Store.TeamId[s] != team || (world.Store.Flags[s] & UnitFlags.Building) == 0) continue;
            RwUnitDef? d = world.Registry?.GetUnitById(world.Store.TypeId[s]);
            if (d == null) continue;
            if (d.Core.Name.Equals("bld_watchtower", StringComparison.OrdinalIgnoreCase)) hasWatchtower = true;
            if (d.Core.Name.Equals("bld_aether_sanctum", StringComparison.OrdinalIgnoreCase)) hasSpire = true;
        }
        if (hasWatchtower) Onboarding.SetFlag(OnboardingTutorialFlags.WatchtowerBuilt);
        if (hasSpire && !Onboarding.HasFlag(OnboardingTutorialFlags.SpireBuilt))
        {
            Onboarding.SetFlag(OnboardingTutorialFlags.SpireBuilt);
            Onboarding.UnlockedDrawerMask |= 0b10000;
        }
        if (world.Colony.VisualBirthCount > 0)
            Onboarding.SetFlag(OnboardingTutorialFlags.FirstBirth);

        if (tick < 27000L)
        {
            var cs = world.Commanders.Store;
            for (int c = 0; c < cs.CommanderCount; c++)
                if (cs.Commanders[c].Active != 0 && cs.Commanders[c].TeamId == team && cs.Commanders[c].WoundedTimerSec > 45f)
                    cs.Commanders[c].WoundedTimerSec = 45f;
        }

        if (tick >= 11700L && tick <= 18000L && !Onboarding.HasFlag(OnboardingTutorialFlags.SafetyNetUsed) && !Onboarding.HasFlag(OnboardingTutorialFlags.VeteranSkipped))
        {
            if (!hasKitchen || totalPop < 4)
            {
                Onboarding.SetFlag(OnboardingTutorialFlags.SafetyNetUsed);
                if (playerSettCount > 0)
                {
                    ss.StockRations[0] += 150f;
                    ss.Cohorts[0].AdultsCount += 4;
                    for (int k = 0; k < 4; k++)
                        world.Colony.SpawnVisualCitizen((byte)team, 0, (k & 1) == 0 ? CitizenGender.Male : CitizenGender.Female, 20, homeX + (k - 1.5f) * 18f, homeY + 34f, 0);
                }
                PushDispatch(PendingDirectorDispatchKind.SafetyNetRelief, 70, (byte)team, 0, homeX, homeY);
            }
        }

        if (tick >= 6750L && !Onboarding.HasFlag(OnboardingTutorialFlags.Night1Spawned) && !Onboarding.HasFlag(OnboardingTutorialFlags.VeteranSkipped))
        {
            Onboarding.SetFlag(OnboardingTutorialFlags.Night1Spawned);
            if (homeX > 0f)
                SpawnOnboardingRaidWave(world, homeX + 260f, homeY - 220f, homeX, homeY, 4, "aby_stalker", "aby_imp");
        }
        if (tick >= 8550L && Onboarding.HasFlag(OnboardingTutorialFlags.Night1Spawned) && !Onboarding.HasFlag(OnboardingTutorialFlags.Night1Survived))
        {
            Onboarding.SetFlag(OnboardingTutorialFlags.Night1Survived);
            if (hasKitchen && !Onboarding.HasFlag(OnboardingTutorialFlags.SafetyNetUsed))
            {
                GrantOnboardingTokens(world, team, 2);
                if (playerSettCount > 0) ss.StockRations[0] += 120f;
            }
            Onboarding.StageIndex = Math.Max(Onboarding.StageIndex, (byte)OnboardingStage.DanceAndHive);
            Onboarding.UnlockedDrawerMask |= 0b00100;
        }

        if (!Onboarding.HasFlag(OnboardingTutorialFlags.Hive1Cleared))
        {
            for (int i = 0; i < world.Ecology.HiveCount; i++)
            {
                if (world.Ecology.Hives[i].HiveId > 0 && world.Ecology.Hives[i].Active == 0)
                {
                    Onboarding.SetFlag(OnboardingTutorialFlags.Hive1Cleared);
                    Onboarding.SetFlag(OnboardingTutorialFlags.VaelenJoined);
                    GrantOnboardingTokens(world, team, 2);
                    world.Empire.GrantEgg(team, BeastSpeciesId.Wolf, 1);
                    EnsureStarterCommander(world, team, CommanderArchetype.Vaelen, homeX + 40f, homeY + 40f);
                    Onboarding.StageIndex = Math.Max(Onboarding.StageIndex, (byte)OnboardingStage.Era2AndConvoy);
                    Onboarding.UnlockedDrawerMask |= 0b00101;
                    break;
                }
            }
        }

        if (!Onboarding.HasFlag(OnboardingTutorialFlags.ConvoyActive))
        {
            for (int r = 0; r < world.Colony.RouteCount; r++)
            {
                if (world.Colony.Routes[r].Active != 0 && world.Colony.Routes[r].OwnerTeam == team && world.Colony.Routes[r].TripsCompleted >= 1)
                {
                    Onboarding.SetFlag(OnboardingTutorialFlags.ConvoyActive);
                    GrantOnboardingTokens(world, team, 2);
                    EnsureStarterCommander(world, team, CommanderArchetype.Lyra, homeX - 40f, homeY + 40f);
                    Onboarding.SetFlag(OnboardingTutorialFlags.LyraJoined);
                    break;
                }
            }
        }

        if (world.Empire.GetTeamEra(team) >= 2 && !Onboarding.HasFlag(OnboardingTutorialFlags.Era2Ascended))
        {
            Onboarding.SetFlag(OnboardingTutorialFlags.Era2Ascended);
            GrantOnboardingTokens(world, team, 2);
            EnsureStarterCommander(world, team, CommanderArchetype.Mira, homeX + 10f, homeY + 55f);
            Onboarding.SetFlag(OnboardingTutorialFlags.MiraJoined);
            Onboarding.StageIndex = Math.Max(Onboarding.StageIndex, (byte)OnboardingStage.GachaAndEclipse);
            Onboarding.UnlockedDrawerMask |= 0b11111;
            PushDispatch(PendingDirectorDispatchKind.OnboardingStep, 67, (byte)team, 3, homeX, homeY);
        }

        if (tick >= 50400L && !Onboarding.HasFlag(OnboardingTutorialFlags.MiniEclipseSpawned) && !Onboarding.HasFlag(OnboardingTutorialFlags.VeteranSkipped))
        {
            Onboarding.SetFlag(OnboardingTutorialFlags.MiniEclipseSpawned);
            if (homeX > 0f)
                SpawnOnboardingRaidWave(world, homeX - 320f, homeY - 260f, homeX, homeY, 8, "aby_drake", "aby_knight");
            PushDispatch(PendingDirectorDispatchKind.OnboardingStep, 68, (byte)team, 4, homeX, homeY);
        }
        if (tick >= 54000L && Onboarding.HasFlag(OnboardingTutorialFlags.MiniEclipseSpawned) && !Onboarding.HasFlag(OnboardingTutorialFlags.MiniEclipseCleared))
        {
            Onboarding.SetFlag(OnboardingTutorialFlags.MiniEclipseCleared);
            world.Ecology.TeamLoot[team].RelicShards += 250;
            world.Ecology.TeamLoot[team].CrystalCores += 1;
            Onboarding.StageIndex = (byte)OnboardingStage.OpenWorldUnlocked;
        }

        EvaluateActiveObjective(world);
    }
}
