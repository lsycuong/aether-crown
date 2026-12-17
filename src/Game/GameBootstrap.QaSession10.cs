using System;
using System.IO;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Campaign;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private float _s10Cx;
    private float _s10Cy;

    private void StepSession10Qa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_S10] {fileName} era={_simWorld.Empire.GetTeamEra(0)} tick={_simWorld.TickNumber} active={_simWorld.Store.ActiveCount}");
        }

        switch (_qaStage)
        {
            case 0:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                DisplayServer.WindowSetSize(new Vector2I(1280, 720));
                _qaStage = 1;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 1:
                if (_qaElapsed < 1.0) return;
                Snap("s10_01_title_screen.png");
                LaunchConfiguredMatch(new MatchLaunchConfig
                {
                    UseProceduralWorld = true,
                    WorldWidth = 1024,
                    WorldHeight = 1024,
                    MatchSeed = 101026,
                    PlayMode = GamePlayMode.Campaign5Chapter,
                    IsSandboxMode = true,
                    FogEnabled = false,
                    FogMode = FogMode.NoFog,
                    StartingCredits = 100000
                });
                _qaStage = 2;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 2:
                if (_qaFrames < 4) return;
                SetupSession10Showcase();
                _camera.FocusWorldPoint(new Vector2(_s10Cx, _s10Cy + 20f), zoom: 1.65f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.VillageLife, immediate: true);
                _inGameHud.ToggleDrawer(EmpireDrawerKind.Society);
                _qaStage = 3;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 3:
                if (_qaElapsed < 1.20) return;
                Snap("s10_02_village_rig_careers.png");
                _inGameHud.CloseActiveDrawer();
                SetupSession10Era34Battle();
                _camera.FocusWorldPoint(new Vector2(_s10Cx + 360f, _s10Cy - 180f), zoom: 1.15f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.TacticalRts, immediate: true);
                _qaStage = 4;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 4:
                if (_qaElapsed < 1.40) return;
                Snap("s10_03_era3_4_battle.png");
                SetupSession10WorldBossAndDragon();
                _camera.FocusWorldPoint(new Vector2(_s10Cx - 380f, _s10Cy - 120f), zoom: 1.25f);
                _qaStage = 5;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 5:
                if (_qaElapsed < 1.30) return;
                Snap("s10_04_world_boss_dragon.png");
                _simWorld.Empire.TryPullBanner(_simWorld, 0, SummonBannerKind.HallOfCrowns, 10);
                _inGameHud.ToggleDrawer(EmpireDrawerKind.AstralSpire);
                _camera.FocusWorldPoint(new Vector2(_s10Cx, _s10Cy + 20f), zoom: 1.45f);
                _qaStage = 6;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 6:
                if (_qaFrames < 6) return;
                Snap("s10_05_astral_summon_spire.png");
                _inGameHud.CloseActiveDrawer();
                _inGameHud.ToggleSandboxPalette();
                _simWorld.Director.TriggerDynamicEventById(_simWorld, 6, _s10Cx, _s10Cy);
                _simWorld.Director.TriggerEndgameCrisis(_simWorld, EndgameCrisisTrack.AbyssalAwakening, skipWarning: false);
                _qaStage = 7;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 7:
                if (_qaFrames < 8) return;
                Snap("s10_06_campaign_ch1_5_sandbox.png");
                GetTree().Quit(0);
                break;
        }
    }

    private void SetupSession10Showcase()
    {
        _aiBrain.GlobalPaused = true;
        var emp = _simWorld.Empire;
        var ss = _simWorld.Colony.Settlements;
        float cx = ss.SettlementCount > 0 ? ss.PosX[0] : 5000f;
        float cy = ss.SettlementCount > 0 ? ss.PosY[0] : 5000f;
        _s10Cx = cx;
        _s10Cy = cy;

        if (ss.SettlementCount > 0)
        {
            ss.Tier[0] = SettlementTier.CitadelT3;
            ss.Cohorts[0].AdultsCount = 96;
            ss.StockAlloy[0] = 8000f;
            ss.StockFuel[0] = 3000f;
            ss.StockRations[0] = 5000f;
            _simWorld.Colony.TryConstructColonyBuilding(_simWorld, 0, ColonyBuildingKind.Kitchen);
            _simWorld.Colony.TryConstructColonyBuilding(_simWorld, 0, ColonyBuildingKind.DanceFloor);
            _simWorld.Colony.TryConstructColonyBuilding(_simWorld, 0, ColonyBuildingKind.Hatchery);
            _simWorld.Colony.TryConstructColonyBuilding(_simWorld, 0, ColonyBuildingKind.GrandSanctum);
            for (int i = 0; i < 6; i++)
                _simWorld.Colony.SpawnVisualCitizen(0, 0, (i & 1) == 0 ? CitizenGender.Male : CitizenGender.Female, (byte)(18 + i), cx - 70f + i * 28f, cy + 55f, 0);
        }

        _simWorld.Ecology.TeamLoot[0].CrystalCores = 20;
        _simWorld.Ecology.TeamLoot[0].GloryTokens = 30;
        _simWorld.Ecology.TeamLoot[0].RelicShards = 4000;
        emp.ForceAdvanceToEra(_simWorld, 0, 4);
        emp.AddFaith(0, 500, cx, cy);
        emp.SelectPatronDeity(_simWorld, 0, GuardianDeityId.Aurelia, freeFirstOrLaw13: true);
    }

    private void SetupSession10Era34Battle()
    {
        float bx = _s10Cx + 360f;
        float by = _s10Cy - 180f;

        UnitHandle Spawn(string name, float x, float y, int team)
        {
            RwUnitDef? d = _unitRegistry.GetUnit(name);
            return d != null ? _simWorld.Economy.SpawnFromDef(_simWorld, d, x, y, team, builtInstant: true) : UnitHandle.Invalid;
        }

        string[] allies = { "hum_paladin_mech", "hum_paladin_mech", "hum_steamwagon", "hum_arbalest", "hum_arbalest", "hum_knight", "hum_skyclipper" };
        for (int i = 0; i < allies.Length; i++)
        {
            UnitHandle h = Spawn(allies[i], bx - 120f + (i % 3) * 32f, by - 40f + (i / 3) * 36f, 0);
            if (h.IsValid) _simWorld.IssueAttackMoveOrder(new[] { h.Index }, bx + 110f, by);
        }
        Spawn("bld_sky_spear", bx - 170f, by - 80f, 0);
        Spawn("bld_inferno_tower", bx - 170f, by + 60f, 0);

        string[] foes = { "aby_drake", "aby_knight", "aby_spitter", "aby_spitter", "aby_stalker", "aby_stalker" };
        for (int i = 0; i < foes.Length; i++)
        {
            UnitHandle h = Spawn(foes[i], bx + 120f + (i % 2) * 34f, by - 50f + (i / 2) * 34f, EcologySystem.AbyssalTeamId);
            if (h.IsValid) _simWorld.IssueAttackMoveOrder(new[] { h.Index }, bx - 80f, by);
        }
    }

    private void SetupSession10WorldBossAndDragon()
    {
        float wx = _s10Cx - 380f;
        float wy = _s10Cy - 120f;
        _simWorld.Ecology.SpawnWorldBoss(_simWorld, WorldBossKind.VaelNyx, wx + 95f, wy - 10f);

        var emp = _simWorld.Empire;
        emp.GrantEgg(0, BeastSpeciesId.DragonFire, 1);
        int nid = emp.InsertEggIntoIncubator(_simWorld, 0, BeastSpeciesId.DragonFire);
        if (nid >= 0)
        {
            emp.TryInstantHatchForTestOrSandbox(_simWorld, 0, nid);
            emp.TamedBeasts[0].JuvenileTicksLeft = 0;
            emp.TamedBeasts[0].Role = BeastRoleKind.AdultIdle;
            emp.TryNurtureBeast(_simWorld, 0, 0, 95);
            UnitHandle drg = emp.TryDeployBeastCombat(_simWorld, 0, 0, wx - 90f, wy + 20f);
            if (drg.IsValid)
                _simWorld.IssueAttackMoveOrder(new[] { drg.Index }, wx + 80f, wy - 10f);
        }
        _simWorld.Commanders.SpawnHeroCommander(_simWorld, 0, CommanderArchetype.Vaelen, wx - 110f, wy - 20f);
    }
}
