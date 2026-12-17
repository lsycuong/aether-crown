using System;
using System.IO;
using System.Linq;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.UI;

namespace AetherCrown;

public partial class GameBootstrap
{
    private void StepAetherQa()
    {
        if (_qaFrames < 6) return;
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_AETHER] {fileName} vp={GetViewport().GetVisibleRect().Size} zoom={_camera.Zoom.X:F2} tier={_camera.CurrentZoomTier}");
        }

        switch (_qaStage)
        {
            case 0:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                DisplayServer.WindowSetSize(new Vector2I(1280, 720));
                _qaStage = 1;
                _qaFrames = 0;
                break;
            case 1:
                Snap("01_title_screen.png");
                _menuScreens.ShowScreen(AetherMenuScreens.ScreenId.NewConquest);
                _qaStage = 2;
                _qaFrames = 0;
                break;
            case 2:
                Snap("02_new_conquest.png");
                _menuScreens.ShowScreen(AetherMenuScreens.ScreenId.Sandbox);
                _qaStage = 3;
                _qaFrames = 0;
                break;
            case 3:
                Snap("03_sandbox_menu.png");
                _menuScreens.ShowScreen(AetherMenuScreens.ScreenId.Load);
                _qaStage = 4;
                _qaFrames = 0;
                break;
            case 4:
                Snap("04_load_menu.png");
                _menuScreens.ShowScreen(AetherMenuScreens.ScreenId.Settings);
                _qaStage = 5;
                _qaFrames = 0;
                break;
            case 5:
                Snap("05_settings_menu.png");
                LaunchConfiguredMatch(new MatchLaunchConfig
                {
                    UseProceduralWorld = true,
                    WorldWidth = 2560,
                    WorldHeight = 2560,
                    MatchSeed = 4242,
                    IsSandboxMode = true,
                    FogEnabled = false,
                    FogMode = FogMode.NoFog,
                    StartingCredits = 100000
                });
                _qaStage = 6;
                _qaFrames = 0;
                break;
            case 6:
                _inGameHud.Snapshot.PushDispatch(5, DispatchSeverity.Yellow, DispatchActionType.PumpRations, 0, 180f, _camera.Position.X, _camera.Position.Y);
                _inGameHud.Snapshot.PushDispatch(16, DispatchSeverity.Red, DispatchActionType.JumpCamera, 0, 0f, _camera.Position.X, _camera.Position.Y);
                _camera.SetStrategicZoomTier(StrategicZoomTier.TacticalRts, immediate: true);
                _qaStage = 7;
                _qaFrames = 0;
                break;
            case 7:
                Snap("06_hud_zoom_t2_rts_dispatch.png");
                _camera.FocusWorldPoint(new Vector2(_simWorld.Colony.Settlements.PosX[0], _simWorld.Colony.Settlements.PosY[0]), zoom: 1.65f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.VillageLife, immediate: true);
                if (_simWorld.Commanders.Store.CommanderCount > 0)
                {
                    int vSlot = _simWorld.Commanders.Store.Commanders[0].UnitSlot;
                    if (vSlot >= 0)
                    {
                        _simWorld.Store.Flags[vSlot] |= UnitFlags.Selected;
                        _simWorld.IssueMoveOrderSelected(_simWorld.Colony.Settlements.PosX[0] + 45f, _simWorld.Colony.Settlements.PosY[0] + 58f);
                        _simWorld.Commanders.TryCastSkill(_simWorld, 0, SimCore.Command.CommanderSkillSlot.SkillQ, _simWorld.Colony.Settlements.PosX[0], _simWorld.Colony.Settlements.PosY[0]);
                    }
                }
                _qaStage = 8;
                _qaFrames = 0;
                break;
            case 8:
                Snap("07_hud_zoom_t1_village.png");
                _camera.SetStrategicZoomTier(StrategicZoomTier.EmpireAtlas, immediate: true);
                _inGameHud.SetOverlayLens(MapOverlayLens.DiplomacyAndRaces);
                _qaStage = 9;
                _qaFrames = 0;
                break;
            case 9:
                Snap("08_hud_zoom_t3_empire_atlas.png");
                _camera.SetStrategicZoomTier(StrategicZoomTier.TacticalRts, immediate: true);
                _inGameHud.ToggleDrawer(EmpireDrawerKind.Society);
                _qaStage = 10;
                _qaFrames = 0;
                break;
            case 10:
                Snap("09_empire_drawer_society.png");
                _inGameHud.ToggleDrawer(EmpireDrawerKind.RoyalCourt);
                _qaStage = 11;
                _qaFrames = 0;
                break;
            case 11:
                Snap("10_empire_drawer_royal_court.png");
                _inGameHud.CloseActiveDrawer();
                GetTree().Quit(0);
                break;
        }
    }

    private void StepOpenWorldQa()
    {
        if (_qaFrames < 18) return;
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            var snap = RwFrameProfiler.CaptureSnapshot();
            GD.Print($"[QA_WORLD] {fileName} loadedChunks={_mapRenderer.LoadedChunkCount} props={_simWorld.Props.ActiveCount} phase={_simWorld.Clock.CurrentPhase} zoom={_camera.Zoom.X:F2} fps={snap.Fps:F1} avgMs={snap.AvgMs:F2}");
        }

        Vector2 FindBiomeCenter(Map.BiomeId targetBiome)
        {
            var map = _simWorld.CurrentMap!;
            for (int i = 0; i < map.Regions.Count; i++)
            {
                if (map.Regions[i].Biome == targetBiome)
                    return new Vector2(map.Regions[i].CenterTileX * map.TileWidth, map.Regions[i].CenterTileY * map.TileHeight);
            }
            return new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);
        }

        switch (_qaStage)
        {
            case 0:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                DisplayServer.WindowSetSize(new Vector2I(1280, 720));
                RwFrameProfiler.Enabled = true;
                LaunchConfiguredMatch(new MatchLaunchConfig
                {
                    UseProceduralWorld = true,
                    WorldWidth = 2560,
                    WorldHeight = 2560,
                    MatchSeed = 4242,
                    IsSandboxMode = true,
                    FogEnabled = true,
                    FogMode = FogMode.LosFog,
                    StartingCredits = 100000
                });
                _qaStage = 1;
                _qaFrames = 0;
                break;
            case 1:
                _simWorld.Clock.SetTimeOfDay(0.30f); // Day
                _camera.FocusWorldPoint(FindBiomeCenter(Map.BiomeId.WindmillHeartlands), zoom: 1.25f);
                _qaStage = 2;
                _qaFrames = 0;
                break;
            case 2:
                Snap("w01_heartlands_day_closeup.png");
                // Reveal Fog as explorer flies across the continent
                _simWorld.Fog.FogEnabled = false;
                _mapRenderer.UpdateFogOverlay(_simWorld.Fog, 0);
                _camera.FocusWorldPoint(FindBiomeCenter(Map.BiomeId.MycelialCanopy), zoom: 1.0f);
                _qaStage = 3;
                _qaFrames = 0;
                break;
            case 3:
                Snap("w02_mycelial_canopy_day.png");
                _simWorld.Clock.SetTimeOfDay(0.84f); // Night
                _qaStage = 4;
                _qaFrames = 0;
                break;
            case 4:
                Snap("w03_mycelial_canopy_night_glow.png");
                _camera.FocusWorldPoint(FindBiomeCenter(Map.BiomeId.AbyssalScar), zoom: 1.0f);
                _qaStage = 5;
                _qaFrames = 0;
                break;
            case 5:
                Snap("w04_abyssal_scar_night_lava.png");
                _simWorld.Clock.SetTimeOfDay(0.64f); // Dusk
                _camera.FocusWorldPoint(FindBiomeCenter(Map.BiomeId.PrismfrostTundra), zoom: 0.95f);
                _qaStage = 6;
                _qaFrames = 0;
                break;
            case 6:
                Snap("w05_prismfrost_tundra_dusk.png");
                _simWorld.Clock.SetTimeOfDay(0.30f); // Day
                _camera.FocusWorldPoint(new Vector2(_simWorld.CurrentMap!.WorldWidth * 0.5f, _simWorld.CurrentMap.WorldHeight * 0.5f), zoom: 0.04f);
                _qaStage = 7;
                _qaFrames = 0;
                break;
            case 7:
                Snap("w06_strategic_continent_zoom.png");
                GetTree().Quit(0);
                break;
        }
    }

    private void StepLivingAiQa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_AI] {fileName} units={_simWorld.Store.ActiveCount} settlements={_simWorld.Colony.Settlements.SettlementCount} routes={_simWorld.Colony.RouteCount} kills={_simWorld.Combat.KillCount}");
        }

        switch (_qaStage)
        {
            case 0:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                DisplayServer.WindowSetSize(new Vector2I(1280, 720));
                var cfg = new MatchLaunchConfig
                {
                    UseProceduralWorld = true,
                    WorldWidth = 2560,
                    WorldHeight = 2560,
                    MatchSeed = 6060,
                    IsSandboxMode = false,
                    FogEnabled = false,
                    FogMode = FogMode.NoFog,
                    StartingCredits = 12000,
                    AiDifficulty = 1
                };
                for (int i = 0; i < 5; i++)
                {
                    cfg.Slots[i].IsOccupied = true;
                    cfg.Slots[i].IsAi = i != 0;
                    cfg.Slots[i].Alliance = i;
                }
                LaunchConfiguredMatch(cfg);
                // Seed multi-kingdom diplomacy + trade + war + espionage + living battles
                _simWorld.Economy.GetTeam(1).Credits = 16000;
                _simWorld.Economy.GetTeam(2).Credits = 16000;
                _simWorld.Economy.GetTeam(3).Credits = 16000;
                _simWorld.Economy.GetTeam(4).Credits = 18000;
                _aiBrain.Diplomacy.ModifyRelation(0, 1, +25, 0, 0, AI.DiplomaticReasonKind.ReliefAidSent, _aiBrain.States);
                _aiBrain.Diplomacy.SignTreaty(_simWorld, 0, 1, AI.DiplomaticTreatyMask.TradePact, _aiBrain.States);
                _aiBrain.Diplomacy.ModifyRelation(0, 2, +15, 0, 0, AI.DiplomaticReasonKind.TradePartners, _aiBrain.States);
                _aiBrain.Diplomacy.DeclareWar(_simWorld, 4, 0, _aiBrain.States);
                _aiBrain.Diplomacy.DeclareWar(_simWorld, 4, 3, _aiBrain.States);
                _aiBrain.Diplomacy.SignTreaty(_simWorld, 1, 2, AI.DiplomaticTreatyMask.TradePact, _aiBrain.States);
                _aiBrain.Espionage.ToggleSpymaster(0, 4);
                _aiBrain.Espionage.SpyNetwork[0 * AI.EspionageSystem.MaxTeams + 4] = 62f;
                _aiBrain.Diplomacy.PushDispatch(AI.PendingDiploDispatchKind.TradeOffer, 2, 0);
                _aiBrain.Diplomacy.PushDispatch(AI.PendingDiploDispatchKind.WinterRaidDemand, 4, 0);
                _qaStage = 1;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 1:
                // Let AI kingdoms develop, build villages, convoys, walls, armies, and clash across open world
                _aiBrain.CameraFocusX = _aiBrain.Intel.Teams[1].Alive ? _aiBrain.Intel.Teams[1].CenterX : _simWorld.CurrentMap!.WorldWidth * 0.5f;
                _aiBrain.CameraFocusY = _aiBrain.Intel.Teams[1].Alive ? _aiBrain.Intel.Teams[1].CenterY : _simWorld.CurrentMap!.WorldHeight * 0.5f;
                for (int k = 0; k < 750; k++)
                {
                    _simWorld.Step(1f / 30f);
                    _aiBrain.Tick(_simWorld, _unitRegistry, 1f / 30f, 60f);
                }
                {
                    float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                    for (int t = 0; t <= 4; t++)
                    {
                        var sn = _aiBrain.Intel.Teams[t];
                        if (!sn.Alive) continue;
                        if (sn.CenterX < minX) minX = sn.CenterX;
                        if (sn.CenterX > maxX) maxX = sn.CenterX;
                        if (sn.CenterY < minY) minY = sn.CenterY;
                        if (sn.CenterY > maxY) maxY = sn.CenterY;
                    }
                    if (minX > maxX) { minX = maxX = _simWorld.CurrentMap!.WorldWidth * 0.5f; minY = maxY = _simWorld.CurrentMap.WorldHeight * 0.5f; }
                    float fitZoom = Math.Clamp(MathF.Min(720f / MathF.Max(2000f, maxX - minX + 1600f), 420f / MathF.Max(1400f, maxY - minY + 1200f)), 0.042f, 0.24f);
                    float midX = (minX + maxX) * 0.5f;
                    float midY = (minY + maxY) * 0.5f;
                    _camera.FocusWorldPoint(new Vector2(midX, midY), zoom: fitZoom);
                }
                _inGameHud.SetOverlayLens(MapOverlayLens.MilitarySupply);
                _qaStage = 2;
                _qaFrames = 0;
                break;

            case 2:
                if (_qaFrames < 12) return;
                Snap("ai01_strategic_lens_f1.png");
                _inGameHud.SetOverlayLens(MapOverlayLens.DiplomacyAndRaces);
                _qaStage = 3;
                _qaFrames = 0;
                break;

            case 3:
                if (_qaFrames < 12) return;
                Snap("ai02_strategic_lens_f3_diplo.png");
                _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.RoyalCourt, 2);
                _qaStage = 4;
                _qaFrames = 0;
                break;

            case 4:
                if (_qaFrames < 10) return;
                Snap("ai03_royal_court_diplomacy_intel.png");
                _inGameHud.CloseActiveDrawer();
                _inGameHud.SetOverlayLens(MapOverlayLens.MilitarySupply);
                // Focus on Iron Dwarf / Orc battle & border walls in Tier A
                var dwarfSnap = _aiBrain.Intel.Teams[3];
                float fx = dwarfSnap.Alive ? dwarfSnap.CenterX : _simWorld.CurrentMap!.WorldWidth * 0.5f;
                float fy = dwarfSnap.Alive ? dwarfSnap.CenterY : _simWorld.CurrentMap!.WorldHeight * 0.5f;
                _aiBrain.CameraFocusX = fx;
                _aiBrain.CameraFocusY = fy;
                if (_unitRegistry.GetUnit("hum_knight") is { } kDef && _unitRegistry.GetUnit("hum_arbalest") is { } aDef)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        _simWorld.Economy.SpawnFromDef(_simWorld, kDef, fx + 115f + (i % 3) * 28f, fy + 40f + (i / 3) * 28f, 4, builtInstant: true);
                        _simWorld.Economy.SpawnFromDef(_simWorld, aDef, fx - 55f + (i % 3) * 26f, fy + 55f + (i / 3) * 26f, 3, builtInstant: true);
                    }
                }
                for (int k = 0; k < 90; k++)
                {
                    _simWorld.Step(1f / 30f);
                    _aiBrain.Tick(_simWorld, _unitRegistry, 1f / 30f, 60f);
                }
                _camera.FocusWorldPoint(new Vector2(fx, fy), zoom: 1.0f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.TacticalRts, immediate: true);
                _qaStage = 5;
                _qaFrames = 0;
                break;

            case 5:
                if (_qaFrames < 16) return;
                Snap("ai04_ai_kingdom_clash_and_walls.png");
                GetTree().Quit(0);
                break;
        }
    }
}
