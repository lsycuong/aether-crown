using System;
using System.IO;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private UnitHandle _qa10Spider;

    private void SetupPhase10QaShowcase()
    {
        RwTmxMap? map = _simWorld.CurrentMap;
        if (map == null) return;

        _aiBrain.GlobalPaused = true;
        _settings.RenderClouds = true;
        _settings.ShowHp = true;
        _settings.ShowHpChanges = true;
        _settings.ShowUnitIcons = true;
        _settings.ShowUnitWaypoints = true;
        _unitRenderer.BindSettings(_settings);

        _simWorld.Economy.GetTeam(0).Credits = 100000;
        int midTx = map.Width / 2, midTy = map.Height / 2;
        var landLayer = _simWorld.Pathing.GetLayer(MovementType.Land);
        for (int ty = 16; ty < map.Height - 16; ty++)
        {
            bool found = false;
            for (int tx = 16; tx < map.Width - 16; tx++)
            {
                bool ok = true;
                for (int dy = -5; dy <= 5 && ok; dy++)
                    for (int dx = -5; dx <= 5 && ok; dx++)
                        if (!landLayer.IsPassable(tx + dx, ty + dy)) ok = false;
                if (ok) { midTx = tx; midTy = ty; found = true; break; }
            }
            if (found) break;
        }

        float cx = _simWorld.Pathing.TileToWorldCenterX(midTx);
        float cy = _simWorld.Pathing.TileToWorldCenterY(midTy);

        UnitHandle Spawn(string name, float x, float y, int team = 0)
        {
            RwUnitDef? d = _unitRegistry.GetUnit(name);
            return d != null ? _simWorld.Economy.SpawnFromDef(_simWorld, d, x, y, team, builtInstant: true) : UnitHandle.Invalid;
        }

        _qa10Spider = Spawn("hum_paladin_mech", cx - 105f, cy - 10f);
        Spawn("hum_steamwagon", cx - 15f, cy - 15f);
        Spawn("hum_skyclipper", cx + 65f, cy - 25f);
        Spawn("hum_knight", cx + 115f, cy - 15f, team: 1);
        Spawn("bld_sky_spear", cx - 95f, cy + 75f);

        UnitHandle mf = Spawn("bld_foundry", cx + 5f, cy + 75f);
        if (mf.IsValid && _unitRegistry.GetUnit("hum_mortar") is { } mgDef)
        {
            _simWorld.Economy.TryEnqueueProduction(_simWorld, mf, mgDef);
            var q = _simWorld.Economy.GetAllQueues()[mf.Index];
            var e = q.Items[0]; e.ProgressSeconds = e.TotalSeconds * 0.86f; q.Items[0] = e;
            q.DoorOpenProgress = 0.86f;
        }

        UnitHandle ht = Spawn("hum_knight", cx + 100f, cy + 70f, team: 0);
        if (ht.IsValid)
        {
            _simWorld.Store.Hp[ht.Index] = _simWorld.Store.MaxHp[ht.Index] * 0.55f;
            _simWorld.Store.HpDelta[ht.Index] = _simWorld.Store.MaxHp[ht.Index] * 0.25f;
            _simWorld.Store.HpDeltaTick[ht.Index] = _simWorld.TickNumber;
            _simWorld.Store.Flags[ht.Index] |= UnitFlags.Selected;
        }

        if (_qa10Spider.IsValid)
        {
            _simWorld.Store.Flags[_qa10Spider.Index] |= UnitFlags.Selected;
            _simWorld.IssueMoveOrder(new[] { _qa10Spider.Index }, cx - 25f, cy + 35f);
        }

        _camera.FocusWorldPoint(new Vector2(cx, cy + 25f), zoom: 1.75f);
    }

    private void StepPhase10Qa()
    {
        string dir = _qaCaptureDir!;
        if (_qaStage == 0 && _qaFrames >= 6)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "phase10_closeup.png"));
            GD.Print($"[QA_PHASE10] closeup saved zoom={_camera.Zoom.X:F2} active={_simWorld.Store.ActiveCount} kinTracked={_simWorld.Kinematics.TrackedCount}");
            _qaStage = 1;
            _qaElapsed = 0.0;
        }
        else if (_qaStage == 1 && _qaElapsed >= 1.1)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "phase10_stepped.png"));
            GD.Print($"[QA_PHASE10] stepped saved t={_simWorld.TickNumber}");
            _camera.FocusWorldPoint(_camera.Position, zoom: 0.45f);
            _qaStage = 2;
            _qaFrames = 0;
        }
        else if (_qaStage == 2 && _qaFrames >= 4)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "phase10_zoomout.png"));
            GD.Print($"[QA_PHASE10] zoomout saved zoom={_camera.Zoom.X:F2}");
            GetTree().Quit(0);
        }
    }
}
