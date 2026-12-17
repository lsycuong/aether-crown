using System;
using System.IO;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Governance;
using AetherCrown.SimCore.Terraforming;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private float _s13Cx;
    private float _s13Cy;
    private int _s13DamSlot = -1;
    private int _s13SpireSlot = -1;

    private void StepSession13Qa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_S13] {fileName} fps={Engine.GetFramesPerSecond()} structs={_simWorld.Terraforming.StructureCount} season={_simWorld.Ecology.Season.CurrentSeason} tribunal={_simWorld.Governance.TeamLaws[0].Tribunal.CaseId} tick={_simWorld.TickNumber}");
        }

        switch (_qaStage)
        {
            case 0:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                DisplayServer.WindowSetSize(new Vector2I(1280, 720));
                LaunchConfiguredMatch(new MatchLaunchConfig
                {
                    UseProceduralWorld = true,
                    WorldWidth = 1024,
                    WorldHeight = 1024,
                    MatchSeed = 132026,
                    IsSandboxMode = true,
                    FogEnabled = false,
                    FogMode = FogMode.NoFog,
                    StartingCredits = 150000
                });
                _qaStage = 1;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 1:
                if (_qaFrames < 4) return;
                SetupSession13Showcase();
                _camera.FocusWorldPoint(new Vector2(_s13Cx, _s13Cy), zoom: 1.05f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.TacticalRts, immediate: true);
                _qaStage = 2;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 2:
                if (_qaElapsed < 1.20) return;
                // Trigger Dam Flood Wavefront + Brittle Ice crack + Tribunal Dispatch
                if (_s13DamSlot >= 0)
                    _simWorld.Terraforming.TryTriggerDamSluice(_simWorld, 0, _s13DamSlot, bypassCdForTest: true);
                if (_s13SpireSlot >= 0)
                    _simWorld.Terraforming.TryActivateGeoEngineSpire(_simWorld, 0, _s13SpireSlot, GeoEngineMode.EmpTempest, (int)(_s13Cx / 20f) + 6, (int)(_s13Cy / 20f));
                _simWorld.Ecology.DamageBrittleIceInRadius(_simWorld, _s13Cx - 80f, _s13Cy + 40f, 90f, 65f);
                _simWorld.Governance.TryOpenTribunal(_simWorld, 0, TribunalCaseId.TRB_02_CapturedCommander, 1, bypassCooldownForTest: true);
                _qaStage = 3;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 3:
                if (_qaElapsed < 4.80) return; // Wait past 4s Dam horn so Flood Wavefront is actively sweeping + Tribunal DSP_12 visible on Dispatch Feed!
                Snap("s13_01_flood_ice_dam_geospire_dispatch.png");
                // Click/Resolve Tribunal via Drawer 1 Tab 2 (Edicts & Tribunal)
                _simWorld.Governance.TryToggleLaw(_simWorld, 0, 0, true);
                _simWorld.Governance.TryToggleLaw(_simWorld, 0, 7, true);
                _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.RoyalCourt, 1);
                _qaStage = 4;
                _qaFrames = 0;
                break;

            case 4:
                if (_qaFrames < 6) return;
                Snap("s13_02_drawer1_edicts_and_tribunal.png");
                _simWorld.Governance.ResolveTribunal(_simWorld, 0, 2); // Resolve verdict C cleanly
                _inGameHud.CloseActiveDrawer();
                _inGameHud.SetOverlayLens(MapOverlayLens.SeasonAndDisaster);
                _camera.FocusWorldPoint(new Vector2(_s13Cx, _s13Cy), zoom: 0.55f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.EmpireAtlas, immediate: true);
                _qaStage = 5;
                _qaFrames = 0;
                break;

            case 5:
                if (_qaFrames < 6) return;
                Snap("s13_03_lens_f5_season_disaster.png");
                GetTree().Quit(0);
                break;
        }
    }

    private void SetupSession13Showcase()
    {
        _aiBrain.GlobalPaused = true;
        _simWorld.InstantBuildEnabled = true;
        _simWorld.Empire.ErasAndFaith[0].CurrentEra = 4;
        _simWorld.Ecology.SetSeason(_simWorld, SeasonKind.Winter, immediateVisual: true);

        var (ax, ay) = _simWorld.FindMapSpawnAnchor(0);
        _s13Cx = ax;
        _s13Cy = ay;
        int tx = Math.Clamp((int)(ax / 20f), 24, _simWorld.CurrentMap!.Width - 24);
        int ty = Math.Clamp((int)(ay / 20f), 24, _simWorld.CurrentMap.Height - 24);

        // Paint a frozen river patch nearby so Brittle Ice & Dam Flood are visually unmistakable
        for (int dy = -3; dy <= 3; dy++)
        {
            for (int dx = -8; dx <= 8; dx++)
            {
                int idx = (ty + 2 + dy) * _simWorld.CurrentMap.Width + (tx - 4 + dx);
                _simWorld.CurrentMap.TerrainGrid[idx] |= TileTerrainFlags.Water;
                _simWorld.CurrentMap.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Frozen);
            }
        }

        _s13DamSlot = _simWorld.Terraforming.TryBuildStructure(_simWorld, 0, TerraformKind.TER_09_HydroAetherDam, tx - 3, ty);
        _s13SpireSlot = _simWorld.Terraforming.TryBuildStructure(_simWorld, 0, TerraformKind.TER_12_GeoEngineSpire, tx + 5, ty - 2);
        _simWorld.Terraforming.TryBuildStructure(_simWorld, 0, TerraformKind.TER_02_ThermalBrazier, tx - 6, ty - 3);
        _simWorld.Terraforming.TryBuildStructure(_simWorld, 0, TerraformKind.TER_04_FloodLevee, tx + 2, ty + 4);
        _simWorld.Terraforming.TryBuildStructure(_simWorld, 0, TerraformKind.TER_05_StoneArchBridge, tx - 1, ty + 3);
        _simWorld.Terraforming.TryBuildStructure(_simWorld, 0, TerraformKind.TER_08_HeatedGlasshouse, tx - 8, ty - 2);
        _simWorld.Terraforming.TryScheduleCataclysm(_simWorld, CataclysmKind.CAT_01_TectonicFissure, tx + 10, ty + 3, warnTicksOverride: 30, bypassGuardsForSandbox: true);

        if (_unitRegistry.GetUnit("hum_steamwagon") is { } wagDef)
        {
            _simWorld.Economy.SpawnFromDef(_simWorld, wagDef, ax - 70f, ay + 40f, 1, builtInstant: true);
            _simWorld.Economy.SpawnFromDef(_simWorld, wagDef, ax + 50f, ay + 15f, 1, builtInstant: true);
        }
    }
}
