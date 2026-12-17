using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private float _siegeCenterX;
    private float _siegeCenterY;
    private UnitHandle _siegeGate;

    private void StepSiegeQa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_SIEGE] {fileName} kills={_simWorld.Combat.KillCount} scars={_simWorld.Combat.TerrainScarsCount} gateAlive={_simWorld.Store.IsAlive(_siegeGate)}");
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
                    MatchSeed = 7777,
                    IsSandboxMode = true,
                    FogEnabled = false,
                    FogMode = FogMode.NoFog,
                    StartingCredits = 100000
                });
                _qaStage = 1;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 1:
                if (_qaFrames < 4) return;
                SetupSiegeBattleground();
                _camera.FocusWorldPoint(new Vector2(_siegeCenterX + 30f, _siegeCenterY), zoom: 1.05f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.TacticalRts, immediate: true);
                _qaStage = 2;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 2:
                if (_qaElapsed < 1.2) return;
                Snap("s01_siege_approach_and_clash.png");
                _camera.FocusWorldPoint(new Vector2(_siegeCenterX + 80f, _siegeCenterY), zoom: 1.45f);
                _qaStage = 3;
                _qaElapsed = 0.0;
                break;

            case 3:
                if (_qaElapsed < 1.6) return;
                Snap("s02_melee_ring_and_spells.png");
                _camera.FocusWorldPoint(new Vector2(_siegeCenterX + 160f, _siegeCenterY), zoom: 1.30f);
                _qaStage = 4;
                _qaElapsed = 0.0;
                break;

            case 4:
                if (_qaElapsed < 2.4) return;
                Snap("s03_gate_breach_and_scars.png");
                _camera.FocusWorldPoint(new Vector2(_siegeCenterX + 90f, _siegeCenterY), zoom: 0.90f);
                _qaStage = 5;
                _qaElapsed = 0.0;
                break;

            case 5:
                if (_qaElapsed < 1.8) return;
                Snap("s04_siege_aftermath_sandbox.png");
                GetTree().Quit(0);
                break;
        }
    }

    private void SetupSiegeBattleground()
    {
        RwTmxMap? map = _simWorld.CurrentMap;
        if (map == null) return;

        _aiBrain.GlobalPaused = true;
        _simWorld.Economy.GetTeam(0).Alliance = 0;
        _simWorld.Economy.GetTeam(1).Alliance = 1;
        _simWorld.Economy.GetTeam(0).Credits = 100000;
        _simWorld.Economy.GetTeam(1).Credits = 100000;

        // Clear all existing units from both teams so the siege arena is clean
        _simWorld.ClearTeamUnits(0, keepCommandCenter: false);
        _simWorld.ClearTeamUnits(1, keepCommandCenter: false);

        // Locate an open flat Land clearing near map center
        var landLayer = _simWorld.Pathing.GetLayer(MovementType.Land);
        int bestTx = map.Width / 2;
        int bestTy = map.Height / 2;
        bool foundClear = false;
        for (int ty = 32; ty < map.Height - 32 && !foundClear; ty += 4)
        {
            for (int tx = 32; tx < map.Width - 32; tx += 4)
            {
                bool ok = true;
                for (int dy = -12; dy <= 12 && ok; dy += 2)
                    for (int dx = -16; dx <= 24 && ok; dx += 2)
                        if (!landLayer.IsPassable(tx + dx, ty + dy)) ok = false;
                if (ok) { bestTx = tx; bestTy = ty; foundClear = true; break; }
            }
        }

        float cx = _simWorld.Pathing.TileToWorldCenterX(bestTx);
        float cy = _simWorld.Pathing.TileToWorldCenterY(bestTy);
        _siegeCenterX = cx;
        _siegeCenterY = cy;

        UnitHandle SpawnUnit(string id, float x, float y, int team)
        {
            RwUnitDef? def = _unitRegistry.GetUnit(id);
            return def != null ? _simWorld.Economy.SpawnFromDef(_simWorld, def, x, y, team, builtInstant: true) : UnitHandle.Invalid;
        }

        // Defender Fortress (Team 1)
        SpawnUnit("bld_command_citadel", cx + 410f, cy, 1);
        SpawnUnit("bld_bastion_wall", cx + 170f, cy - 110f, 1);
        SpawnUnit("bld_bastion_wall", cx + 170f, cy - 60f, 1);
        _siegeGate = SpawnUnit("bld_smart_gate", cx + 170f, cy, 1);
        SpawnUnit("bld_aegis_wall", cx + 170f, cy + 56f, 1);
        SpawnUnit("bld_aegis_wall", cx + 170f, cy + 106f, 1);
        SpawnUnit("bld_watchtower", cx + 235f, cy - 88f, 1);
        SpawnUnit("bld_watchtower", cx + 235f, cy + 88f, 1);
        SpawnUnit("bld_inferno_tower", cx + 245f, cy, 1);
        SpawnUnit("bld_sky_spear", cx + 295f, cy - 45f, 1);
        SpawnUnit("bld_oil_trench", cx + 125f, cy, 1);

        var defSlots = new List<int>(24);
        for (int i = 0; i < 8; i++)
        {
            var h = SpawnUnit("t1_spear", cx + 80f + (i % 2) * 26f, cy - 84f + i * 24f, 1);
            if (h.IsValid) defSlots.Add(h.Index);
        }
        for (int i = 0; i < 6; i++)
        {
            var h = SpawnUnit("hum_knight", cx + 52f + (i % 2) * 28f, cy - 60f + i * 24f, 1);
            if (h.IsValid) defSlots.Add(h.Index);
        }
        for (int i = 0; i < 3; i++)
        {
            var h = SpawnUnit("hum_arbalest", cx + 210f, cy - 50f + i * 50f, 1);
            if (h.IsValid) defSlots.Add(h.Index);
        }
        var dPal = SpawnUnit("hum_paladin_mech", cx + 115f, cy + 32f, 1);
        if (dPal.IsValid) defSlots.Add(dPal.Index);
        var dClip = SpawnUnit("hum_skyclipper", cx + 230f, cy - 60f, 1);
        if (dClip.IsValid) defSlots.Add(dClip.Index);

        // Attacker Siege Force (Team 0)
        var atkSlots = new List<int>(48);
        for (int i = 0; i < 10; i++)
        {
            var h = SpawnUnit("hum_knight", cx - 55f - (i % 2) * 28f, cy - 100f + i * 22f, 0);
            if (h.IsValid) atkSlots.Add(h.Index);
        }
        for (int i = 0; i < 8; i++)
        {
            var h = SpawnUnit("hum_lancer", cx - 105f - (i % 2) * 26f, cy - 84f + i * 24f, 0);
            if (h.IsValid) atkSlots.Add(h.Index);
        }
        for (int i = 0; i < 8; i++)
        {
            var h = SpawnUnit("t1_spear", cx - 28f - (i % 2) * 22f, cy - 72f + i * 20f, 0);
            if (h.IsValid) atkSlots.Add(h.Index);
        }
        for (int i = 0; i < 4; i++)
        {
            var h = SpawnUnit("t1_shaman", cx - 145f, cy - 60f + i * 40f, 0);
            if (h.IsValid) atkSlots.Add(h.Index);
        }
        for (int i = 0; i < 3; i++)
        {
            var h = SpawnUnit("hum_cleric", cx - 135f, cy - 40f + i * 40f, 0);
            if (h.IsValid) atkSlots.Add(h.Index);
        }
        for (int i = 0; i < 4; i++)
        {
            var h = SpawnUnit("hum_arbalest", cx - 170f, cy - 60f + i * 40f, 0);
            if (h.IsValid) atkSlots.Add(h.Index);
        }
        var atkPal1 = SpawnUnit("hum_paladin_mech", cx - 75f, cy - 22f, 0);
        var atkPal2 = SpawnUnit("hum_paladin_mech", cx - 75f, cy + 28f, 0);
        if (atkPal1.IsValid) atkSlots.Add(atkPal1.Index);
        if (atkPal2.IsValid) atkSlots.Add(atkPal2.Index);

        var siegeList = new List<int>(8);
        for (int i = 0; i < 3; i++)
        {
            var c = SpawnUnit("hum_catapult", cx - 225f, cy - 55f + i * 55f, 0);
            if (c.IsValid) siegeList.Add(c.Index);
            var m = SpawnUnit("hum_mortar", cx - 265f, cy - 55f + i * 55f, 0);
            if (m.IsValid) siegeList.Add(m.Index);
        }
        for (int i = 0; i < 2; i++)
        {
            var sw = SpawnUnit("hum_steamwagon", cx - 195f, cy - 30f + i * 60f, 0);
            if (sw.IsValid) atkSlots.Add(sw.Index);
        }
        var sol = SpawnUnit("hum_solaris", cx - 140f, cy - 20f, 0);
        if (sol.IsValid) atkSlots.Add(sol.Index);
        var clip1 = SpawnUnit("hum_skyclipper", cx - 120f, cy - 75f, 0);
        var clip2 = SpawnUnit("hum_skyclipper", cx - 120f, cy + 75f, 0);
        if (clip1.IsValid) atkSlots.Add(clip1.Index);
        if (clip2.IsValid) atkSlots.Add(clip2.Index);

        // Issue synchronized charge & siege orders
        _simWorld.IssueAttackMoveOrder(atkSlots.ToArray(), cx + 175f, cy, waitForFlowField: false);
        _simWorld.IssueAttackMoveOrder(defSlots.ToArray(), cx - 20f, cy, waitForFlowField: false);
        if (siegeList.Count > 0 && _siegeGate.IsValid)
            _simWorld.IssueAttackTargetOrder(siegeList.ToArray(), _siegeGate);
        else if (siegeList.Count > 0)
            _simWorld.IssueAttackMoveOrder(siegeList.ToArray(), cx + 170f, cy, waitForFlowField: false);
    }
}
