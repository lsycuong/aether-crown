using System;
using System.IO;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Naval;
using AetherCrown.SimCore.Titans;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private float _s11LandX;
    private float _s11LandY;
    private float _s11WaterX;
    private float _s11WaterY;

    private void StepSession11Qa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_S11] {fileName} titans={_simWorld.Titans.TitanCount} rails={_simWorld.Titans.TotalRailsLaid} mines={_simWorld.Naval.SeaMineCount} tick={_simWorld.TickNumber}");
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
                    MatchSeed = 112026,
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
                SetupSession11TitanSiegeAndNaval();
                _camera.FocusWorldPoint(new Vector2(_s11LandX + 40f, _s11LandY), zoom: 1.05f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.TacticalRts, immediate: true);
                _qaStage = 2;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 2:
                if (_qaElapsed < 1.50) return;
                Snap("s11_01_titan_strider_sky_siege.png");
                _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.WarForge, 2);
                _qaStage = 3;
                _qaFrames = 0;
                break;

            case 3:
                if (_qaFrames < 6) return;
                Snap("s11_02_titan_drydock_drawer.png");
                _inGameHud.CloseActiveDrawer();
                _camera.FocusWorldPoint(new Vector2(_s11WaterX, _s11WaterY), zoom: 1.05f);
                _qaStage = 4;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 4:
                if (_qaElapsed < 1.60) return;
                Snap("s11_03_naval_battle_sea_mines.png");
                _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.RoyalCourt, 2);
                _qaStage = 5;
                _qaFrames = 0;
                break;

            case 5:
                if (_qaFrames < 6) return;
                Snap("s11_04_corsairs_marque_drawer.png");
                _inGameHud.CloseActiveDrawer();
                GetTree().Quit(0);
                break;
        }
    }

    private void SetupSession11TitanSiegeAndNaval()
    {
        _aiBrain.GlobalPaused = true;
        RwTmxMap map = _simWorld.CurrentMap!;
        var landLayer = _simWorld.Pathing.GetLayer(MovementType.Land);
        var waterLayer = _simWorld.Pathing.GetLayer(MovementType.Water);

        int ltx = map.Width / 2, lty = map.Height / 2;
        int wtx = map.Width / 2 + 20, wty = map.Height / 2;
        for (int ty = 40; ty < map.Height - 40; ty += 3)
        {
            for (int tx = 40; tx < map.Width - 45; tx += 3)
            {
                if (!landLayer.IsPassable(tx, ty) || !landLayer.IsPassable(tx + 6, ty) ||
                    (map.GetTerrainFlags(tx, ty) & TileTerrainFlags.Water) != 0)
                    continue;
                if (waterLayer.IsPassable(tx + 22, ty) && waterLayer.IsPassable(tx + 28, ty + 4) &&
                    (map.GetTerrainFlags(tx + 24, ty + 2) & TileTerrainFlags.DeepWater) != 0 &&
                    (map.GetTerrainFlags(tx + 28, ty + 4) & TileTerrainFlags.DeepWater) != 0 &&
                    (BiomeId)map.BiomeGrid[(ty + 2) * map.Width + (tx + 26)] == BiomeId.TempestArchipelago)
                {
                    ltx = tx; lty = ty;
                    wtx = tx + 26; wty = ty + 2;
                    goto FoundArena;
                }
            }
        }
        FoundArena:

        _s11LandX = (ltx + 0.5f) * map.TileWidth;
        _s11LandY = (lty + 0.5f) * map.TileHeight;
        _s11WaterX = (wtx + 0.5f) * map.TileWidth;
        _s11WaterY = (wty + 0.5f) * map.TileHeight;

        UnitHandle Spawn(string name, float x, float y, int team)
        {
            RwUnitDef? d = _unitRegistry.GetUnit(name);
            return d != null ? _simWorld.Economy.SpawnFromDef(_simWorld, d, x, y, team, builtInstant: true) : UnitHandle.Invalid;
        }

        // 1. Lay Crystal Rune-Rail spline across siege arena
        _simWorld.Titans.PlaceRuneRailSpline(_simWorld, 0, ltx - 10, lty + 5, ltx + 12, lty + 5, free: true);

        // 2. Spawn Strider, Crystal Rail & Sky-Citadel + Deploy Strider & Sky-Citadel for siege!
        UnitHandle strider = Spawn("titan_strider", _s11LandX - 70f, _s11LandY - 20f, 0);
        UnitHandle rail = Spawn("titan_rail", _s11LandX - 30f, _s11LandY + 100f, 0);
        UnitHandle sky = Spawn("titan_sky", _s11LandX - 10f, _s11LandY - 95f, 0);

        if (strider.IsValid)
        {
            int ti = _simWorld.Titans.FindTitanIndexByUnit(strider.Index);
            if (ti >= 0)
            {
                _simWorld.Titans.TryApplyPreset(_simWorld, ti, 0);
                _simWorld.Titans.Titans[ti].DeployState = TitanDeployState.Deployed;
                _simWorld.Store.Flags[strider.Index] |= UnitFlags.Selected;
            }
        }
        if (rail.IsValid)
        {
            int ti = _simWorld.Titans.FindTitanIndexByUnit(rail.Index);
            if (ti >= 0) _simWorld.Titans.TryApplyPreset(_simWorld, ti, 1);
            _simWorld.IssueMoveOrder(new[] { rail.Index }, _s11LandX + 160f, _s11LandY + 100f);
        }
        if (sky.IsValid)
        {
            int ti = _simWorld.Titans.FindTitanIndexByUnit(sky.Index);
            if (ti >= 0)
            {
                _simWorld.Titans.TryApplyPreset(_simWorld, ti, 2);
                _simWorld.Titans.Titans[ti].DeployState = TitanDeployState.Deployed;
            }
            _simWorld.Store.Flags[sky.Index] |= UnitFlags.Selected;
        }

        // Enemy bastion & defenders in immediate siege range
        _simWorld.Economy.GetTeam(0).Alliance = 0;
        _simWorld.Economy.GetTeam(1).Alliance = 1;
        Spawn("bld_bastion_wall", _s11LandX + 85f, _s11LandY - 40f, 1);
        Spawn("bld_watchtower", _s11LandX + 110f, _s11LandY, 1);
        Spawn("bld_bastion_wall", _s11LandX + 85f, _s11LandY + 40f, 1);
        for (int k = 0; k < 5; k++)
            Spawn("hum_knight", _s11LandX + 65f, _s11LandY - 50f + k * 25f, 1);

        // 3. Naval battle, Submarine, Sea-Mines, Sonar Cutter, Sky-Galleon & Corsair Brig on Deep Ocean
        Spawn("nav_dread_monitor", _s11WaterX - 65f, _s11WaterY - 15f, 0);
        Spawn("nav_sonar_cutter", _s11WaterX - 35f, _s11WaterY + 45f, 0);
        Spawn("nav_mine_skiff", _s11WaterX - 15f, _s11WaterY - 55f, 0);
        Spawn("elf_wind_frigate", _s11WaterX - 55f, _s11WaterY + 75f, 0);
        Spawn("hum_sky_galleon", _s11WaterX - 20f, _s11WaterY - 85f, 0);
        _simWorld.Naval.TryDeploySeaMineCluster(_simWorld, 0, _s11WaterX + 10f, _s11WaterY + 12f, free: true);
        _simWorld.Naval.TryDeploySonarBuoy(_simWorld, 0, _s11WaterX - 15f, _s11WaterY, free: true);

        UnitHandle sub = Spawn("dwf_nautilus", _s11WaterX + 45f, _s11WaterY + 10f, 1);
        Spawn("cor_moon_brig", _s11WaterX + 70f, _s11WaterY - 40f, 1);
        Spawn("orc_sky_krak", _s11WaterX + 60f, _s11WaterY + 55f, 1);
        if (sub.IsValid) _simWorld.Naval.ToggleSubmarineDive(_simWorld, sub.Index);

        if (_simWorld.Colony.Settlements.SettlementCount >= 2)
        {
            _simWorld.Colony.CreateMultiModalSupplyRoute(
                _simWorld, 0, 0, 1, ColonyResourceKind.Alloy,
                _s11WaterX - 110f, _s11WaterY, _s11WaterX + 20f, _s11WaterY, SupplyRouteMode.MultiModalSea);
        }
    }
}
