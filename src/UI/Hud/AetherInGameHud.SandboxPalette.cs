using System;
using System.IO;
using Godot;
using AetherCrown.IO;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.Units;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private PanelContainer? _sandboxPalettePanel;
    private Label? _sandboxPaletteTitleLbl;
    private int _sandboxSpawnTeam;

    private void BuildSandboxPalette()
    {
        _sandboxPalettePanel = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _sandboxPalettePanel.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        _sandboxPalettePanel.AnchorLeft = 1f;
        _sandboxPalettePanel.AnchorRight = 1f;
        _sandboxPalettePanel.AnchorTop = 1f;
        _sandboxPalettePanel.AnchorBottom = 1f;
        _sandboxPalettePanel.OffsetLeft = -428f;
        _sandboxPalettePanel.OffsetRight = -10f;
        _sandboxPalettePanel.OffsetTop = -496f;
        _sandboxPalettePanel.OffsetBottom = -12f;
        _sandboxPalettePanel.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(12, 10, 0.96f));
        AddChild(_sandboxPalettePanel);

        var vb = new VBoxContainer();
        vb.AddThemeConstantOverride("separation", 5);
        _sandboxPalettePanel.AddChild(vb);

        var hdr = new HBoxContainer();
        _sandboxPaletteTitleLbl = _theme.CreateLabel(T("sandbox.header", "CREATIVE SANDBOX (F11)"), 12, AetherTheme.TextGold, bold: true);
        _sandboxPaletteTitleLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        hdr.AddChild(_sandboxPaletteTitleLbl);
        Button cls = _theme.CreateButton("X", "danger", 11, null, () => { if (_sandboxPalettePanel != null) _sandboxPalettePanel.Visible = false; });
        cls.CustomMinimumSize = new Vector2(26, 24);
        hdr.AddChild(cls);
        vb.AddChild(hdr);

        void AddRow(params (string Label, Action Act)[] btns)
        {
            var r = new HBoxContainer();
            r.AddThemeConstantOverride("separation", 4);
            foreach (var (lbl, act) in btns)
            {
                Button b = _theme.CreateButton(lbl, "wood", 10, null, act, padX: 4);
                b.CustomMinimumSize = new Vector2(0, 26);
                b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                r.AddChild(b);
            }
            vb.AddChild(r);
        }

        AddRow(
            ("Team 0/1", () => { _sandboxSpawnTeam = _sandboxSpawnTeam == 0 ? 1 : 0; ShowToast($"Sandbox Spawn Team -> {_sandboxSpawnTeam}"); }),
            ("T3 Army", () => SpawnSandboxUnit("hum_steamwagon", 4)),
            ("5★ Hero", () => { if (_world != null && _camera != null) _world.Commanders.SpawnHeroCommander(_world, (byte)_sandboxSpawnTeam, CommanderArchetype.Vaelen, _camera.Position.X, _camera.Position.Y, true, 10, 5); ShowToast("Spawned 5★ Commander"); }),
            ("Dragon", () => SpawnSandboxUnit("drg_fire", 1))
        );
        AddRow(
            ("Hive T3", () => SpawnSandboxUnit("hive_mycelium", 1)),
            ("Vael-Nyx", () => { if (_world != null && _camera != null) _world.Ecology.SpawnWorldBoss(_world, WorldBossKind.VaelNyx, _camera.Position.X + 80f, _camera.Position.Y); ShowToast("Spawned Boss Vael-Nyx"); }),
            ("+10 Citizens", () => SpawnSandboxCitizens(10)),
            ("GodMode", () => { if (_world != null) { _world.Director.IsSandboxGodMode = !_world.Director.IsSandboxGodMode; ShowToast($"GodMode: {_world.Director.IsSandboxGodMode}"); } })
        );
        AddRow(
            ("Spring", () => SetSandboxSeason(SeasonKind.Spring)),
            ("Winter", () => SetSandboxSeason(SeasonKind.Winter)),
            ("Eclipse", () => { if (_world != null) { _world.Ecology.TriggerBloodEclipseNow(_world); ShowToast("Blood Eclipse triggered!"); } }),
            ("Fog Off", () => { if (_world != null) { _world.RevealAllMap(); ShowToast("Fog revealed"); } })
        );
        AddRow(
            ("Flower", () => SetSandboxCitizenMood(1, "Gift Flower")),
            ("Dance", () => SetSandboxCitizenMood(2, "Festival")),
            ("Strike", () => SetSandboxCitizenMood(4, "Strike")),
            ("Age->95", () => AgeSandboxCitizens())
        );
        AddRow(
            ("0.25x", () => { _paused = false; _gameSpeed = 0.25f; RefreshTopBarVisuals(); }),
            ("8x", () => { _paused = false; _gameSpeed = 8.0f; RefreshTopBarVisuals(); }),
            ("Reassign", () => { if (_world != null) ShowToast($"Reassigned {_world.ReassignSelectedTeam(_sandboxSpawnTeam)} units"); }),
            ("Export", ExportSandboxScenario)
        );
        AddRow(
            ("Dam+Flood", TriggerSandboxDamFlood),
            ("GeoSpire", TriggerSandboxGeoSpire),
            ("Quake", () => { if (_world != null && _camera != null) { float tw = _world.CurrentMap?.TileWidth ?? AetherCrown.Map.OpenWorldGenerator.TilePx; _world.Terraforming.TryScheduleCataclysm(_world, SimCore.Terraforming.CataclysmKind.CAT_01_TectonicFissure, (int)(_camera.Position.X / tw), (int)(_camera.Position.Y / tw), 15, true); ShowToast("Cataclysm: Tectonic Fissure!"); } }),
            ("Tribunal", () => { if (_world != null) { _world.Governance.TryOpenTribunal(_world, _playerTeamId, SimCore.Governance.TribunalCaseId.TRB_02_CapturedCommander, 1, bypassCooldownForTest: true); ShowToast("Tribunal case pushed to Dispatch Feed!"); } })
        );
        BuildRealmSandboxControls(vb);
    }

    private void TriggerSandboxDamFlood()
    {
        if (_world == null || _camera == null) return;
        float tw = _world.CurrentMap?.TileWidth ?? AetherCrown.Map.OpenWorldGenerator.TilePx;
        int tx = (int)(_camera.Position.X / tw), ty = (int)(_camera.Position.Y / tw);
        int slot = _world.Terraforming.TryBuildStructure(_world, _playerTeamId, SimCore.Terraforming.TerraformKind.TER_09_HydroAetherDam, tx, ty);
        if (slot >= 0) _world.Terraforming.TryTriggerDamSluice(_world, _playerTeamId, slot, bypassCdForTest: true);
        ShowToast(slot >= 0 ? "Hydro-Aether Dam built & Flood Wavefront triggered!" : "Failed to place Dam");
    }

    private void TriggerSandboxGeoSpire()
    {
        if (_world == null || _camera == null) return;
        float tw = _world.CurrentMap?.TileWidth ?? AetherCrown.Map.OpenWorldGenerator.TilePx;
        int tx = (int)(_camera.Position.X / tw) + 5, ty = (int)(_camera.Position.Y / tw);
        int slot = _world.Terraforming.TryBuildStructure(_world, _playerTeamId, SimCore.Terraforming.TerraformKind.TER_12_GeoEngineSpire, tx, ty);
        if (slot >= 0) _world.Terraforming.TryActivateGeoEngineSpire(_world, _playerTeamId, slot, SimCore.Terraforming.GeoEngineMode.InstantThaw, tx, ty);
        ShowToast(slot >= 0 ? "Arcane Geo-Engine Spire built & Thaw activated!" : "Failed to build Geo-Spire (1/team cap)");
    }

    private void RefreshSandboxPaletteLocalization()
    {
        if (_sandboxPaletteTitleLbl != null)
            _sandboxPaletteTitleLbl.Text = T("sandbox.header", "CREATIVE SANDBOX (F11)");
        if (_sandboxToggleBtn != null)
            _sandboxToggleBtn.Text = T("hud.sandbox_tools", "Sandbox");
    }

    public void ToggleSandboxPalette()
    {
        if (_sandboxPalettePanel == null) return;
        _sandboxPalettePanel.Visible = !_sandboxPalettePanel.Visible;
        ShowToast(_sandboxPalettePanel.Visible ? "Creative Sandbox Palette (F11)" : "Sandbox Palette hidden");
    }

    private void SpawnSandboxUnit(string unitName, int count)
    {
        if (_world == null || _registry == null || _camera == null) return;
        RwUnitDef? def = _registry.GetUnit(unitName);
        if (def == null) { ShowToast($"Unit not found: {unitName}"); return; }
        int team = unitName.StartsWith("hive_") ? EcologySystem.AbyssalTeamId : _sandboxSpawnTeam;
        for (int i = 0; i < count; i++)
        {
            float ox = (i % 4 - 1.5f) * 32f;
            float oy = (i / 4) * 32f;
            _world.Economy.SpawnFromDef(_world, def, _camera.Position.X + ox, _camera.Position.Y + oy, team, builtInstant: true);
        }
        ShowToast($"Spawned {count}x {def.Core.DisplayText}");
    }

    private void SpawnSandboxCitizens(int count)
    {
        if (_world == null || _camera == null) return;
        for (int i = 0; i < count; i++)
            _world.Colony.SpawnVisualCitizen((byte)_sandboxSpawnTeam, 0, (i & 1) == 0 ? CitizenGender.Male : CitizenGender.Female, 22, _camera.Position.X + (i - 5) * 14f, _camera.Position.Y, 0);
        ShowToast($"Spawned {count} Citizens");
    }

    private void SetSandboxSeason(SeasonKind season)
    {
        if (_world == null) return;
        _world.Colony.SeasonOverride = season;
        _world.Ecology.Season.CurrentSeason = season;
        ShowToast($"Season -> {season}");
    }

    private void SetSandboxCitizenMood(byte mode, string label)
    {
        if (_world == null) return;
        _world.Director.SandboxForceCitizenState = _world.Director.SandboxForceCitizenState == mode ? (byte)0 : mode;
        ShowToast($"Citizen State: {(_world.Director.SandboxForceCitizenState == 0 ? "Normal" : label)}");
    }

    private void AgeSandboxCitizens()
    {
        if (_world == null) return;
        for (int i = 0; i < _world.Colony.VisualCitizenCount; i++)
        {
            if (_world.Colony.Citizens[i].Alive != 0)
            {
                _world.Colony.Citizens[i].AgeYears = 95;
                _world.Colony.Citizens[i].AgeGroup = CitizenAgeGroup.Elder;
            }
        }
        ShowToast("Aged visual citizens to 95 (Elder Rite ready)");
    }

    private void ExportSandboxScenario()
    {
        if (_world == null) return;
        string path = AcUserPaths.GetSaveFilePath($"sandbox_scenario_{DateTime.Now:yyyyMMdd_HHmmss}.acsave");
        AcSaveGame.SaveToFile(path, _world, _brain);
        ShowToast($"Exported Custom Scenario: {Path.GetFileName(path)}");
    }
}
