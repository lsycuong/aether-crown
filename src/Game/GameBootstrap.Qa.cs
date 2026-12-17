using System;
using System.IO;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private string? _qaCaptureDir;
    private string _qaTag = "map";
    private int _qaFrames;
    private int _qaStage;
    private double _qaElapsed;
    private Vector2 _qaZoomAnchor;
    private Vector2 _qaZoomWorldBefore;
    private float _qaZoomBefore;
    private Vector2 _qaEdgeStartPos;
    private bool _qaNukeTriggered;
    private UnitHandle _qaSpider;
    private UnitHandle _qaJet;
    private UnitHandle _qaSilo;

    private void InitDesktopQaArgs()
    {
        _qaCaptureDir = GetCmdValue("--qa-phase1=");
        _qaTag = GetCmdValue("--qa-tag=") ?? "map";
        if (!string.IsNullOrEmpty(_qaCaptureDir))
            Directory.CreateDirectory(_qaCaptureDir);
    }

    private void SetupPhase3QaSandbox()
    {
        RwTmxMap? map = _simWorld.CurrentMap;
        if (map == null) return;
        _aiBrain.GlobalPaused = true;
        _simWorld.Economy.GetTeam(0).Credits = 100000;

        int landTx = map.Width / 2, landTy = map.Height / 2;
        int waterTx = -1, waterTy = -1;
        var landLayer = _simWorld.Pathing.GetLayer(MovementType.Land);
        var waterLayer = _simWorld.Pathing.GetLayer(MovementType.Water);
        bool LandBlock(int cx0, int cy0, int r)
        {
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                    if (!landLayer.IsPassable(cx0 + dx, cy0 + dy)) return false;
            return true;
        }
        for (int ty = 14; ty < map.Height - 14 && waterTx < 0; ty++)
        {
            for (int tx = 14; tx < map.Width - 14; tx++)
            {
                if (LandBlock(tx, ty, 3) && LandBlock(tx - 5, ty, 2) &&
                    waterLayer.IsPassable(tx + 8, ty + 2) && waterLayer.IsPassable(tx + 10, ty + 4))
                {
                    landTx = tx; landTy = ty; waterTx = tx + 9; waterTy = ty + 3;
                    break;
                }
            }
        }
        float cx = _simWorld.Pathing.TileToWorldCenterX(landTx);
        float cy = _simWorld.Pathing.TileToWorldCenterY(landTy);
        float wx = waterTx >= 0 ? _simWorld.Pathing.TileToWorldCenterX(waterTx) : cx + 160f;
        float wy = waterTy >= 0 ? _simWorld.Pathing.TileToWorldCenterY(waterTy) : cy + 40f;

        UnitHandle Spawn(string name, float x, float y)
        {
            RwUnitDef? d = _unitRegistry.GetUnit(name);
            return d != null ? _simWorld.Economy.SpawnFromDef(_simWorld, d, x, y, 0, builtInstant: true) : UnitHandle.Invalid;
        }

        _qaSpider = Spawn("modularSpider", cx - 10f, cy - 10f);
        _qaSilo = Spawn("nukeLauncherC", cx - 95f, cy - 25f);
        Spawn("hum_paladin_mech", cx - 95f, cy + 40f);
        _qaJet = Spawn("c_amphibiousJet", wx + 25f, wy);
        Spawn("astralLeviathan", wx - 15f, wy + 55f);

        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
            _simWorld.Store.Flags[_simWorld.Store.ActiveIndices[i]] &= ~UnitFlags.Selected;
        if (_qaSpider.IsValid)
            _simWorld.Store.Flags[_qaSpider.Index] |= UnitFlags.Selected;

        _camera.FocusWorldPoint(new Vector2(cx + 35f, cy + 10f), zoom: 1.45f);
    }

    private void SetupPhase4QaShowcase()
    {
        RwTmxMap? map = _simWorld.CurrentMap;
        if (map == null) return;
        _simWorld.Economy.GetTeam(0).Credits = 50000;

        // Find a clear land area near a tree tile (for orange reclaim beam) and water (for Battleship/Hovercraft)
        int centerTx = map.Width / 2, centerTy = map.Height / 2;
        int treeTx = -1, treeTy = -1;
        for (int ty = 12; ty < map.Height - 12 && treeTx < 0; ty++)
            for (int tx = 12; tx < map.Width - 12; tx++)
                if (EconomyAndBuildSystem.IsReclaimableTile(map, tx, ty) &&
                    _simWorld.Pathing.GetLayer(MovementType.Land).IsPassable(tx + 2, ty))
                {
                    treeTx = tx; treeTy = ty; centerTx = tx + 5; centerTy = ty;
                    break;
                }
        float cx = _simWorld.Pathing.TileToWorldCenterX(centerTx);
        float cy = _simWorld.Pathing.TileToWorldCenterY(centerTy);

        UnitHandle Spawn(string name, float x, float y, bool instant = true)
        {
            RwUnitDef? d = _unitRegistry.GetUnit(name);
            return d != null ? _simWorld.Economy.SpawnFromDef(_simWorld, d, x, y, 0, builtInstant: instant) : UnitHandle.Invalid;
        }

        // Row 1: Production buildings actively producing units
        UnitHandle lf = Spawn("bld_barracks", cx - 120f, cy - 85f);
        UnitHandle mf = Spawn("bld_foundry", cx, cy - 85f);
        UnitHandle ef = Spawn("bld_aether_sanctum", cx + 135f, cy - 85f);
        if (lf.IsValid && _unitRegistry.GetUnit("hum_knight") is { } htDef)
        {
            _simWorld.Economy.TryEnqueueProduction(_simWorld, lf, htDef);
            var q = _simWorld.Economy.GetAllQueues()[lf.Index];
            var e = q.Items[0]; e.ProgressSeconds = e.TotalSeconds * 0.85f; q.Items[0] = e;
            q.DoorOpenProgress = 0.85f;
        }
        if (mf.IsValid && _unitRegistry.GetUnit("hum_steamwagon") is { } mgDef)
        {
            _simWorld.Economy.TryEnqueueProduction(_simWorld, mf, mgDef);
            var q = _simWorld.Economy.GetAllQueues()[mf.Index];
            var e = q.Items[0]; e.ProgressSeconds = e.TotalSeconds * 0.88f; q.Items[0] = e;
            q.DoorOpenProgress = 0.9f;
        }
        if (ef.IsValid && _unitRegistry.GetUnit("hum_solaris") is { } etDef)
        {
            _simWorld.Economy.TryEnqueueProduction(_simWorld, ef, etDef);
            var q = _simWorld.Economy.GetAllQueues()[ef.Index];
            var e = q.Items[0]; e.ProgressSeconds = e.TotalSeconds * 0.82f; q.Items[0] = e;
            q.DoorOpenProgress = 0.8f;
        }

        // Row 2: Multi-Builder Assist on incomplete Sanctum + Tree Reclaim + Cleric heal
        UnitHandle site = Spawn("bld_aether_sanctum", cx - 90f, cy + 25f, instant: false);
        UnitHandle b1 = Spawn("t1_gatherer", cx - 135f, cy + 50f);
        UnitHandle b2 = Spawn("t1_gatherer", cx - 45f, cy + 50f);
        if (site.IsValid && b1.IsValid && b2.IsValid)
            _simWorld.IssueAssistBuildOrRepairOrder(new[] { b1.Index, b2.Index }, site, waitForFlowField: true);

        if (treeTx >= 0)
        {
            UnitHandle tb = Spawn("t1_gatherer", _simWorld.Pathing.TileToWorldCenterX(treeTx + 2), _simWorld.Pathing.TileToWorldCenterY(treeTy));
            if (tb.IsValid)
                _simWorld.IssueReclaimTileOrder(new[] { tb.Index }, treeTx, treeTy, waitForFlowField: true);
        }

        UnitHandle bay = Spawn("hum_cleric", cx + 45f, cy + 35f);
        UnitHandle dmgTank = Spawn("hum_paladin_mech", cx + 115f, cy + 35f);
        if (dmgTank.IsValid) _simWorld.Store.Hp[dmgTank.Index] = _simWorld.Store.MaxHp[dmgTank.Index] * 0.45f;

        // Row 3: Loaded Solaris Dreadnought + Turrets + Fortifications
        UnitHandle drop = Spawn("hum_solaris", cx - 25f, cy + 115f);
        UnitHandle tA = Spawn("t1_spear", cx - 25f, cy + 115f);
        UnitHandle tB = Spawn("t1_slinger", cx - 25f, cy + 115f);
        if (drop.IsValid && tA.IsValid && tB.IsValid)
        {
            _simWorld.Economy.TryLoadIntoTransport(_simWorld, _unitRegistry, tA, drop);
            _simWorld.Economy.TryLoadIntoTransport(_simWorld, _unitRegistry, tB, drop);
            _simWorld.Store.Flags[drop.Index] |= UnitFlags.Selected;
        }
        Spawn("hum_steamwagon", cx + 65f, cy + 75f);

        Spawn("bld_watchtower", cx + 125f, cy + 85f);
        Spawn("bld_sky_spear", cx + 165f, cy + 85f);
        Spawn("bld_inferno_tower", cx + 165f, cy + 125f);
        Spawn("bld_extractor", cx - 155f, cy + 115f);
        Spawn("bld_bastion_wall", cx - 105f, cy + 115f);
        Spawn("hum_frigate", cx + 225f, cy + 60f);

        _camera.FocusWorldPoint(new Vector2(cx + 10f, cy + 20f), zoom: 1.55f);
    }

    private void StepDesktopQa(double delta)
    {
        _qaFrames++;
        _qaElapsed += delta;

        if (_qaTag == "session17")
        {
            StepSession17Qa();
            return;
        }
        if (_qaTag == "session16")
        {
            StepSession16Qa();
            return;
        }
        if (_qaTag == "session15")
        {
            StepSession15Qa();
            return;
        }
        if (_qaTag == "session14")
        {
            StepSession14Qa();
            return;
        }
        if (_qaTag == "session13")
        {
            StepSession13Qa();
            return;
        }
        if (_qaTag == "session12")
        {
            StepSession12Qa();
            return;
        }
        if (_qaTag == "session11")
        {
            StepSession11Qa();
            return;
        }
        if (_qaTag == "session10")
        {
            StepSession10Qa();
            return;
        }
        if (_qaTag == "session9")
        {
            StepSession9Qa();
            return;
        }
        if (_qaTag == "monsters")
        {
            StepMonstersQa();
            return;
        }
        if (_qaTag == "rig")
        {
            StepRigQa();
            return;
        }
        if (_qaTag == "ai")
        {
            StepLivingAiQa();
            return;
        }
        if (_qaTag == "siege")
        {
            StepSiegeQa();
            return;
        }
        if (_qaTag == "world")
        {
            StepOpenWorldQa();
            return;
        }
        if (_qaTag == "aether")
        {
            StepAetherQa();
            return;
        }
        if (_qaTag == "phase10")
        {
            StepPhase10Qa();
            return;
        }

        if (_qaStage == 0 && _qaFrames >= 6)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_t0.png"));
            GD.Print($"[QA_FRAME] tag={_qaTag} t0 pos={_camera.Position} zoom={_camera.Zoom.X:F3}");
            if (_qaTag == "phase3")
            {
                if (_simWorld.Store.IsAlive(_qaSpider))
                {
                    RwUnitDef? spDef = _unitRegistry.GetUnitById(_simWorld.Store.TypeId[_qaSpider.Index]);
                    ActionDef? sel1 = spDef?.Actions.Find(a => a.Name == "selectSlot1");
                    if (sel1 != null) _simWorld.Economy.TryExecuteAction(_simWorld, _unitRegistry, _qaSpider, sel1);
                }
                _qaStage = 20;
                _qaElapsed = 0.0;
                return;
            }
            _qaStage = 1;
            _qaElapsed = 0.0;
        }
        else if (_qaStage == 20 && _qaElapsed >= 0.35)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_t1.png"));
            int spiderHudCards = _simWorld.Store.IsAlive(_qaSpider) ? _simWorld.Economy.GetVisibleUiActions(_simWorld, _unitRegistry, _qaSpider.Index).Count : 0;
            GD.Print($"[QA_PHASE3] t1 spiderSlot1Cards={spiderHudCards}");
            if (_simWorld.Store.IsAlive(_qaSpider))
            {
                var atts = _simWorld.Economy.GetAttachments(_qaSpider.Index);
                if (atts.Count > 0 && _simWorld.Store.IsAlive(atts[0].Child))
                {
                    RwUnitDef? s1Def = _unitRegistry.GetUnitById(_simWorld.Store.TypeId[atts[0].Child.Index]);
                    ActionDef? gunAct = s1Def?.Actions.Find(a => a.ConvertTo.Equals("modularSpider_gunturret", StringComparison.OrdinalIgnoreCase));
                    if (gunAct != null) _simWorld.Economy.TryExecuteAction(_simWorld, _unitRegistry, atts[0].Child, gunAct);
                }
            }
            if (_simWorld.Store.IsAlive(_qaJet))
            {
                for (int i = 0; i < _simWorld.Store.ActiveCount; i++) _simWorld.Store.Flags[_simWorld.Store.ActiveIndices[i]] &= ~UnitFlags.Selected;
                _simWorld.Store.Flags[_qaJet.Index] |= UnitFlags.Selected;
                RwUnitDef? jDef = _unitRegistry.GetUnitById(_simWorld.Store.TypeId[_qaJet.Index]);
                ActionDef? dive = jDef?.Actions.Find(a => a.Name == "dive");
                if (dive != null) _simWorld.Economy.TryExecuteAction(_simWorld, _unitRegistry, _qaJet, dive);
            }
            _qaStage = 21;
            _qaElapsed = 0.0;
        }
        else if (_qaStage == 21 && _qaElapsed >= 0.55)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_t2.png"));
            string jetName = _simWorld.Store.IsAlive(_qaJet) ? (_unitRegistry.GetUnitById(_simWorld.Store.TypeId[_qaJet.Index])?.Core.Name ?? "?") : "dead";
            GD.Print($"[QA_PHASE3] t2 jetType={jetName} jetH={(_simWorld.Store.IsAlive(_qaJet) ? _simWorld.Store.Height[_qaJet.Index] : 0f):F1}");
            if (_simWorld.Store.IsAlive(_qaSilo))
            {
                for (int i = 0; i < _simWorld.Store.ActiveCount; i++) _simWorld.Store.Flags[_simWorld.Store.ActiveIndices[i]] &= ~UnitFlags.Selected;
                _simWorld.Store.Flags[_qaSilo.Index] |= UnitFlags.Selected;
                RwUnitDef? nDef = _unitRegistry.GetUnitById(_simWorld.Store.TypeId[_qaSilo.Index]);
                ActionDef? bn = nDef?.Actions.Find(a => a.Name == "buildNuke");
                if (bn != null) _simWorld.Economy.TryExecuteAction(_simWorld, _unitRegistry, _qaSilo, bn);
            }
            _qaStage = 22;
            _qaElapsed = 0.0;
        }
        else if (_qaStage == 22 && _qaElapsed >= 0.55)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_t3.png"));
            int siloQ = _simWorld.Store.IsAlive(_qaSilo) ? _simWorld.Economy.GetActionQueueCount(_qaSilo.Index) : 0;
            int siloCards = _simWorld.Store.IsAlive(_qaSilo) ? _simWorld.Economy.GetVisibleUiActions(_simWorld, _unitRegistry, _qaSilo.Index).Count : 0;
            GD.Print($"[QA_PHASE3] t3 siloQueue={siloQ} siloCards={siloCards} customFx={_simWorld.Combat.RecentCustomEffects.Count}");
            GetTree().Quit(0);
        }
        else if (_qaStage == 1 && _qaElapsed >= 1.25)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_t1.png"));
            GD.Print($"[QA_FRAME] tag={_qaTag} t1 pos={_camera.Position} zoom={_camera.Zoom.X:F3}");
            if (_qaTag == "phase5")
            {
                _qaStage = 10;
                _qaElapsed = 0.0;
                _qaNukeTriggered = false;
            }
            else if (_qaTag == "crucible")
            {
                Vector2 vp = GetViewport().GetVisibleRect().Size;
                _qaZoomAnchor = vp * new Vector2(0.28f, 0.30f);
                _qaZoomBefore = _camera.Zoom.X;
                _qaZoomWorldBefore = _camera.Position + (_qaZoomAnchor - vp * 0.5f) / MathF.Max(0.01f, _qaZoomBefore);
                _camera.StepZoom(zoomIn: true, screenAnchor: _qaZoomAnchor);
                _camera.StepZoom(zoomIn: true, screenAnchor: _qaZoomAnchor);
                _qaStage = 2;
                _qaElapsed = 0.0;
            }
            else
            {
                GetTree().Quit(0);
            }
        }
        else if (_qaStage == 10)
        {
            if (!_qaNukeTriggered && _qaElapsed >= 1.25)
            {
                _qaNukeTriggered = true;
                _simWorld.TriggerSandboxNuke(_camera.Position.X + 75f, _camera.Position.Y, sourceTeamId: 1);
            }
            if (_qaElapsed >= 1.58)
            {
                GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_t2.png"));
                string turInfo = "";
                for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
                {
                    int s = _simWorld.Store.ActiveIndices[i];
                    RwUnitDef? ud = _unitRegistry.GetUnitById(_simWorld.Store.TypeId[s]);
                    if (ud != null && ud.Core.Name == "astralLeviathan")
                    {
                        int b = s * CombatSystem.MaxTurretsPerUnit;
                        turInfo = $" levH={_simWorld.Store.Heading[s]:F2} ring={_simWorld.Combat.TurretHeadings[b]:F2} core={_simWorld.Combat.TurretHeadings[b + 1]:F2} coreTarget={_simWorld.Combat.TurretTargetSlots[b + 1]}";
                        break;
                    }
                }
                var mPhase = _audioManager.MusicMachine.CurrentPhase;
                GD.Print($"[QA_FRAME] tag={_qaTag} t2 vfx={_simWorld.Combat.RecentVfx.Count} dispActive={_vfxRenderer.ActiveDisplacementCount} proj={_simWorld.Combat.Projectiles.ActiveCount} kills={_simWorld.Combat.KillCount} sfxCount={_consumedSoundCount} music={mPhase}{turInfo}");
                GetTree().Quit(0);
            }
        }
        else if (_qaStage == 2 && _qaElapsed >= 0.45)
        {
            Vector2 vp = GetViewport().GetVisibleRect().Size;
            float zoomAfter = _camera.Zoom.X;
            Vector2 worldAfter = _camera.Position + (_qaZoomAnchor - vp * 0.5f) / MathF.Max(0.01f, zoomAfter);
            float anchorErr = _qaZoomWorldBefore.DistanceTo(worldAfter);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_zoomcursor.png"));
            GD.Print($"[QA_ZOOM] before={_qaZoomBefore:F3} after={zoomAfter:F3} anchorErr={anchorErr:F2}");
            _camera.Position += new Vector2(700f, 350f);
            _qaStage = 3;
            _qaFrames = 0;
        }
        else if (_qaStage == 3 && _qaFrames >= 3)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_pan.png"));
            _camera.JumpToCommandCenter();
            GD.Print($"[QA_HOME] pos={_camera.Position}");
            _qaStage = 4;
            _qaFrames = 0;
        }
        else if (_qaStage == 4 && _qaFrames >= 3)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_home.png"));
            RwTmxMap? map = _simWorld.CurrentMap;
            Vector2 alertPos = map != null ? new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f) : new Vector2(2000f, 2000f);
            _camera.RecordAlert(alertPos);
            _camera.JumpToLastAlert();
            GetWindow().GrabFocus();
            GD.Print($"[QA_SPACE] pos={_camera.Position} target={alertPos}");
            _qaStage = 5;
            _qaFrames = 0;
        }
        else if (_qaStage == 5 && _qaFrames >= 4)
        {
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_space.png"));
            Vector2 vp = GetViewport().GetVisibleRect().Size;
            _qaEdgeStartPos = _camera.Position;
            var rightEdgePt = new Vector2(vp.X - 2f, vp.Y * 0.5f);
            GetWindow().WarpMouse(rightEdgePt);
            Input.ParseInputEvent(new InputEventMouseMotion
            {
                Position = rightEdgePt,
                GlobalPosition = rightEdgePt
            });
            _qaStage = 6;
            _qaElapsed = 0.0;
        }
        else if (_qaStage == 6 && _qaElapsed >= 0.45)
        {
            Vector2 deltaPos = _camera.Position - _qaEdgeStartPos;
            Vector2 mPos = GetViewport().GetMousePosition();
            Vector2 winMouse = GetWindow().GetMousePosition();
            Vector2I dsMouse = DisplayServer.MouseGetPosition();
            Vector2I winPos = DisplayServer.WindowGetPosition();
            Vector2I winSize = DisplayServer.WindowGetSize();
            Vector2 vp = GetViewport().GetVisibleRect().Size;
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_qaCaptureDir!, $"{_qaTag}_edgescroll.png"));
            GD.Print($"[QA_EDGESCROLL] focus={GetWindow().HasFocus()} mPos={mPos} winMouse={winMouse} dsRel={dsMouse - winPos} winSize={winSize} vp={vp} start={_qaEdgeStartPos} end={_camera.Position} dx={deltaPos.X:F1}");
            GetTree().Quit(0);
        }
    }
}
