using System;
using System.IO;
using Godot;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Progression;
using AetherCrown.SimCore.Titans;
using AetherCrown.UI;

namespace AetherCrown;

public partial class GameBootstrap
{
    private void StepSession15Qa()
    {
        if (_qaStage == 0 && _qaElapsed >= 1.2)
        {
            _qaStage = 1;
            _qaElapsed = 0.0;
            LaunchConfiguredMatch(new MatchLaunchConfig
            {
                UseProceduralWorld = true,
                WorldWidth = 1280,
                WorldHeight = 1280,
                MatchSeed = 15151,
                FogEnabled = false,
                FogMode = FogMode.NoFog,
                IsSandboxMode = true,
                StartingCredits = 100000,
                EnableVoidLeviathans = false
            });
            SetupSession15Showcase();
            _qaFrames = 0;
        }
        else if (_qaStage == 1 && _qaFrames >= 12)
        {
            string shot1 = Path.Combine(_qaCaptureDir!, "session15_academy_drawer2_tab2.png");
            GetViewport().GetTexture().GetImage().SavePng(shot1);
            GD.Print($"[QA_S15] saved={shot1}");

            _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.Society, 2);
            _qaStage = 2;
            _qaElapsed = 0.0;
            _qaFrames = 0;
        }
        else if (_qaStage == 2 && _qaFrames >= 10)
        {
            string shot2 = Path.Combine(_qaCaptureDir!, "session15_dynasty_monuments_tab3.png");
            GetViewport().GetTexture().GetImage().SavePng(shot2);
            GD.Print($"[QA_S15] saved={shot2}");

            _inGameHud.CloseActiveDrawer();
            _inGameHud.ToggleChronicleBook();
            _qaStage = 3;
            _qaElapsed = 0.0;
            _qaFrames = 0;
        }
        else if (_qaStage == 3 && _qaFrames >= 10)
        {
            string shot3 = Path.Combine(_qaCaptureDir!, "session15_chronicle_timelapse_f12.png");
            GetViewport().GetTexture().GetImage().SavePng(shot3);
            GD.Print($"[QA_S15] saved={shot3}");

            _inGameHud.ToggleChronicleBook();
            DisplayServer.WindowSetSize(new Vector2I(1280, 576)); // 20:9 Mobile preview ratio
            _inGameHud.ConfigureMobileAdaptive(forcePreview: true);
            _qaStage = 4;
            _qaElapsed = 0.0;
            _qaFrames = 0;
        }
        else if (_qaStage == 4 && _qaFrames >= 12)
        {
            string shot4 = Path.Combine(_qaCaptureDir!, "session15_mobile_20_9_preview.png");
            GetViewport().GetTexture().GetImage().SavePng(shot4);
            GD.Print($"[QA_S15] saved={shot4}");

            double fps = Engine.GetFramesPerSecond();
            GD.Print($"[QA_SESSION15_OK] academyActive={_simWorld.Academy.TeamStates[0].AcademyBuildingSlot >= 0} expeditions={_simWorld.Academy.CountTeamActiveExpeditions(0)} dynasty={_simWorld.Progression.DynastyNodeCount} monuments={_simWorld.Progression.MonumentCount} chronicles={_simWorld.Progression.ChronicleCount} mobileCap={_simWorld.Colony.EffectiveVisualCitizenCap} fps={fps:F1}");
            GetTree().Quit(0);
        }
    }

    private void SetupSession15Showcase()
    {
        var map = _simWorld.CurrentMap;
        if (map == null) return;

        float cx = map.WorldWidth * 0.50f;
        float cy = map.WorldHeight * 0.50f;
        _aiBrain.GlobalPaused = false;
        _simWorld.Economy.GetTeam(0).Credits = 80000;
        _simWorld.Empire.TryAdvanceEra(_simWorld, 0, usePeacefulFallback: true);

        // 1. Academy, Mentorship & Expedition
        _simWorld.Academy.TryBuildAcademy(_simWorld, 0, 900, cx + 60f, cy - 30f, bypassCost: true);
        if (_unitRegistry.GetUnit("hum_knight") is { } knDef)
        {
            var vet = _simWorld.SpawnUnitByDef(knDef, cx - 50f, cy + 25f, 0, builtInstant: true);
            if (vet.IsValid)
            {
                _simWorld.Store.VeterancyRank[vet.Index] = 5;
                int offId = _simWorld.Commanders.CommissionOfficerFromUnit(_simWorld, vet.Index, bypassLv5ForSandbox: true);
                if (offId >= 0)
                {
                    _simWorld.Commanders.Store.Commanders[0].StarRank = 4;
                    _simWorld.Academy.TryStartMentorship(_simWorld, 0, 0, offId, bypassCost: true);
                    _simWorld.Academy.TryDispatchExpedition(_simWorld, 0, ExpeditionId.EXP_01_ProbeAncientVault, offId, ReadOnlySpan<int>.Empty, bypassCost: true);
                }
            }
        }

        // 2. Dynasty Succession, Monuments & Timelapse
        _simWorld.Academy.ExecuteDynastySuccessionFull(_simWorld, 0, 0);
        _simWorld.Progression.TryConsecrateMonument(_simWorld, MonumentTypeId.MON_01_DragonFossil, 0, cx - 140f, cy - 90f, 950, 420);
        _simWorld.Progression.TryConsecrateMonument(_simWorld, MonumentTypeId.MON_03_WarObelisk, 0, cx + 180f, cy + 90f, 680, 340);
        _simWorld.Progression.CaptureDailyTimelapseSnapshot(_simWorld, 1);

        // 3. Aether Gauntlet Active Run
        _simWorld.Gauntlet.StartNewRun(15151UL, heatLevel: 3, factionId: 0, TitanArchetypeId.Rail, isWeeklySeed: true);
        _simWorld.Gauntlet.TryAddOrReplaceMutator(GauntletMutatorId.RM_01_EchoQ);
        _simWorld.Gauntlet.TryAddOrReplaceMutator(GauntletMutatorId.RM_25_BloodBattleMeteor);

        _camera.FocusWorldPoint(new Vector2(cx, cy), zoom: 1.40f);
        _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.Society, 1);
    }
}
