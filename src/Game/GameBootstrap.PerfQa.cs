using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private string? _perfQaDir;
    private bool _perfQaHeavy;
    private bool _perfQaSaveOnly;
    private bool _perfQaFinished;
    private int _perfQaStage;
    private double _perfQaTimer;
    private int _perfQaFramesInWindow;
    private Vector2 _perfBattleCenter;
    private Vector2 _perfWaterCenter;
    private UnitHandle _perfFactory;
    private readonly List<string> _perfLogLines = new(16);

    private bool TryInitPerfQa()
    {
        if (TryInitPerfStress())
            return true;

        string? dir = GetCmdValue("--perf-qa=");
        bool flagOnly = HasCmdFlag("--perf-qa");
        if (string.IsNullOrEmpty(dir) && !flagOnly)
            return false;

        RwFrameProfiler.Enabled = true;
        RwFrameProfiler.ResetSessionBaseline();
        if (string.IsNullOrEmpty(dir))
            return false;

        _perfQaDir = dir;
        _perfQaHeavy = HasCmdFlag("--perf-heavy");
        Directory.CreateDirectory(dir);

        string? savePath = GetCmdValue("--perf-save=");
        if (!string.IsNullOrEmpty(savePath) && File.Exists(savePath))
        {
            _perfQaSaveOnly = true;
            LaunchConfiguredMatch(new MatchLaunchConfig { LoadSavePath = savePath });
            _perfLogLines.Clear();
            _perfLogLines.Add($"[PERF_SAVE_INIT] save={savePath} active={_simWorld.Store.ActiveCount} map={_simWorld.CurrentMap?.MapName} vsync={_settings.RenderVsync}");
            _perfQaStage = 0;
            _perfQaTimer = 0.0;
            _perfQaFramesInWindow = 0;
            return true;
        }

        string? mapPath = GetCmdValue("--map=");
        bool useCliTmx = !string.IsNullOrEmpty(mapPath) && _vfs.Exists(mapPath);

        LaunchConfiguredMatch(new MatchLaunchConfig
        {
            UseProceduralWorld = !useCliTmx,
            WorldWidth = 2560,
            WorldHeight = 2560,
            MatchSeed = 4242,
            MapVfsPath = mapPath ?? "",
            FogEnabled = true,
            FogMode = FogMode.LosFog,
            IsSandboxMode = true,
            StartingCredits = 250000,
            EnableVoidLeviathans = true,
            TeamUnitCap = _perfQaHeavy ? 25000 : 5000
        });
        SetupPerfQaArena();
        return true;
    }

    private void SetupPerfQaArena()
    {
        RwTmxMap? map = _simWorld.CurrentMap;
        if (map == null) return;

        _aiBrain.GlobalPaused = false;
        _simWorld.Economy.GetTeam(0).Credits = 250000;
        _simWorld.Economy.GetTeam(1).Credits = 250000;
        _simWorld.Economy.GetTeam(0).Alliance = 0;
        _simWorld.Economy.GetTeam(1).Alliance = 1;

        float landX = map.WorldWidth * 0.45f;
        float landY = map.WorldHeight * 0.48f;
        float waterX = map.WorldWidth * 0.55f;
        float waterY = map.WorldHeight * 0.52f;
        var landLayer = _simWorld.Pathing.GetLayer(MovementType.Land);
        var waterLayer = _simWorld.Pathing.GetLayer(MovementType.Water);

        for (int ty = 18; ty < map.Height - 18; ty += 2)
        {
            for (int tx = 18; tx < map.Width - 18; tx += 2)
            {
                if (!landLayer.IsPassable(tx, ty) || !landLayer.IsPassable(tx - 4, ty) || !landLayer.IsPassable(tx + 3, ty))
                    continue;
                if (waterLayer.IsPassable(tx + 12, ty) && waterLayer.IsPassable(tx + 16, ty + 4))
                {
                    landX = (tx + 0.5f) * map.TileWidth;
                    landY = (ty + 0.5f) * map.TileHeight;
                    waterX = (tx + 14.5f) * map.TileWidth;
                    waterY = (ty + 2.5f) * map.TileHeight;
                    goto FoundPerfArena;
                }
            }
        }
        FoundPerfArena:

        _perfBattleCenter = new Vector2(landX, landY);
        _perfWaterCenter = new Vector2(waterX, waterY);

        UnitHandle Spawn(string name, float x, float y, int team, bool instant = true)
        {
            RwUnitDef? d = _unitRegistry.GetUnit(name);
            return d != null ? _simWorld.Economy.SpawnFromDef(_simWorld, d, x, y, team, builtInstant: instant) : UnitHandle.Invalid;
        }

        // Active factory + production queue + builders to keep HUD selection bar & progress bars active
        _perfFactory = Spawn("bld_barracks", landX - 180f, landY - 90f, 0);
        if (_perfFactory.IsValid && _unitRegistry.GetUnit("hum_knight") is { } htDef)
        {
            for (int q = 0; q < 6; q++)
                _simWorld.Economy.TryEnqueueProduction(_simWorld, _perfFactory, htDef);
            _simWorld.Store.Flags[_perfFactory.Index] |= UnitFlags.Selected;
        }

        UnitHandle airSite = Spawn("bld_aether_sanctum", landX - 180f, landY + 20f, 0, instant: false);
        UnitHandle b1 = Spawn("t1_gatherer", landX - 230f, landY + 45f, 0);
        UnitHandle b2 = Spawn("t1_gatherer", landX - 130f, landY + 45f, 0);
        if (airSite.IsValid && b1.IsValid && b2.IsValid)
            _simWorld.IssueAssistBuildOrRepairOrder(new[] { b1.Index, b2.Index }, airSite, waitForFlowField: true);

        SpawnPerfArmyDelta(150);
        _camera.FocusWorldPoint(new Vector2((landX + waterX) * 0.5f - 60f, landY), zoom: 0.95f);

        _perfLogLines.Clear();
        _perfLogLines.Add($"[PERF_QA_INIT] map={map.MapName} ({map.Width}x{map.Height}) fog={_simWorld.Fog.FogEnabled} vsync={_settings.RenderVsync} maxFps={_settings.FpsLimit}");
        _perfQaStage = 0;
        _perfQaTimer = 0.0;
        _perfQaFramesInWindow = 0;
    }

    private void SpawnPerfArmyDelta(int targetTotalUnits)
    {
        int toSpawn = targetTotalUnits - _simWorld.Store.ActiveCount;
        if (toSpawn <= 0) return;

        string[] landPool = { "t1_spear", "t1_slinger", "hum_knight", "hum_arbalest", "hum_lancer", "hum_steamwagon" };
        string[] airPool = { "hum_skyclipper", "hum_solaris" };
        string[] seaPool = { "t1_raft", "hum_frigate" };

        var t0Slots = new List<int>(toSpawn / 2 + 8);
        var t1Slots = new List<int>(toSpawn / 2 + 8);
        int perTeam = toSpawn / 2;

        for (int team = 0; team < 2; team++)
        {
            float baseX = team == 0 ? _perfBattleCenter.X - (toSpawn > 3000 ? 500f : 60f) : _perfBattleCenter.X + (toSpawn > 3000 ? 640f : 220f);
            float baseY = _perfBattleCenter.Y;
            int cols = toSpawn > 3000 ? 48 : 16;
            for (int i = 0; i < perTeam; i++)
            {
                bool isSea = (i % 8) == 7;
                bool isAir = !isSea && (i % 5) == 4;
                string name = isSea
                    ? seaPool[i % seaPool.Length]
                    : (isAir ? airPool[i % airPool.Length] : landPool[i % landPool.Length]);
                RwUnitDef? def = _unitRegistry.GetUnit(name) ?? _unitRegistry.GetUnit("t1_spear");
                if (def == null) continue;

                float col = (i % cols) - (cols * 0.5f);
                float row = (i / cols) - 4;
                float sx = (isSea ? _perfWaterCenter.X + (team == 0 ? -40f : 60f) : baseX) + col * 24f;
                float sy = (isSea ? _perfWaterCenter.Y : baseY) + row * 24f;

                UnitHandle uh = _simWorld.Economy.SpawnFromDef(_simWorld, def, sx, sy, team, builtInstant: true);
                if (uh.IsValid)
                {
                    if (team == 0) t0Slots.Add(uh.Index);
                    else t1Slots.Add(uh.Index);
                }
            }
        }

        if (t0Slots.Count > 0)
            _simWorld.IssueAttackMoveOrder(t0Slots.ToArray(), _perfBattleCenter.X + 180f, _perfBattleCenter.Y, waitForFlowField: false);
        if (t1Slots.Count > 0)
            _simWorld.IssueAttackMoveOrder(t1Slots.ToArray(), _perfBattleCenter.X - 40f, _perfBattleCenter.Y, waitForFlowField: false);

        // Keep factory selected and queued so HUD SelectionBar runs continuously
        if (_simWorld.Store.IsAlive(_perfFactory))
        {
            _simWorld.Store.Flags[_perfFactory.Index] |= UnitFlags.Selected;
            if (_simWorld.Economy.GetQueueCount(_perfFactory.Index) < 3 && _unitRegistry.GetUnit("hum_knight") is { } ht)
                _simWorld.Economy.TryEnqueueProduction(_simWorld, _perfFactory, ht);
        }
    }

    private void StepPerfQa(double delta)
    {
        if (_perfStressMode)
        {
            StepPerfStress(delta);
            return;
        }
        if (_perfQaFinished || string.IsNullOrEmpty(_perfQaDir)) return;
        _perfQaTimer += delta;

        // Stages:
        // 0: 150 warmup (1.0s) -> 1: 150 measure (3.5s, >=120f)
        // 2: 500 warmup (1.0s) -> 3: 500 measure (3.5s, >=120f)
        // 4: 2000 warmup (1.0s) -> 5: 2000 measure (3.5s, >=120f)
        bool isMeasure = (_perfQaStage % 2) == 1;
        if (!isMeasure)
        {
            if (_perfQaTimer >= 1.0)
            {
                _perfQaStage++;
                _perfQaTimer = 0.0;
                _perfQaFramesInWindow = 0;
                RwFrameProfiler.BeginStageWindow();
            }
            return;
        }

        _perfQaFramesInWindow++;
        if (_perfQaTimer < 3.5 || _perfQaFramesInWindow < 90)
        {
            if (_perfQaTimer < 6.0) return;
        }

        int tier = _perfQaStage switch { 1 => 150, 3 => 500, 5 => 2000, 7 => 10000, _ => 20000 };
        PerfSnapshot s = RwFrameProfiler.CaptureSnapshot();
        string line = string.Format(
            CultureInfo.InvariantCulture,
            "[PERF_QA tier={0} active={1} proj={2}] FPS={3:F1} avg={4:F2}ms p50={5:F2}ms p95={6:F2}ms p99={7:F2}ms max={8:F2}ms | Sim={9:F2} Ai={10:F2} Sync={11:F2} Ovl={12:F2} Map={13:F2} Fog={14:F2} Mini={15:F2} Vfx={16:F2} Hud={17:F2} | GC(stage)=({18},{19},{20}) GC(total)=({21},{22},{23})",
            tier, _simWorld.Store.ActiveCount, _simWorld.Combat.Projectiles.ActiveCount,
            s.Fps, s.AvgMs, s.P50Ms, s.P95Ms, s.P99Ms, s.MaxMs,
            s.SimMs, s.AiMs, s.MeshSyncMs, s.OverlayMs, s.MapAnimMs, s.FogMs, s.MinimapMs, s.VfxMs, s.HudMs,
            s.GcGen0Delta, s.GcGen1Delta, s.GcGen2Delta,
            s.TotalGcGen0, s.TotalGcGen1, s.TotalGcGen2);
        _perfLogLines.Add(line);
        GD.Print(line);

        using Godot.Image? shot = GetViewport().GetTexture().GetImage();
        shot?.SavePng(Path.Combine(_perfQaDir, $"perf_{tier}.png"));

        if (_perfQaSaveOnly)
        {
            _perfQaFinished = true;
            File.WriteAllLines(Path.Combine(_perfQaDir, "perf_qa.log"), _perfLogLines, Encoding.UTF8);
            GetTree().Quit(0);
            return;
        }
        if (_perfQaStage == 1)
        {
            SpawnPerfArmyDelta(500);
            _perfQaStage = 2;
            _perfQaTimer = 0.0;
        }
        else if (_perfQaStage == 3)
        {
            SpawnPerfArmyDelta(2000);
            _perfQaStage = 4;
            _perfQaTimer = 0.0;
        }
        else if (_perfQaHeavy && _perfQaStage == 5)
        {
            SpawnPerfArmyDelta(10000);
            _camera.FocusWorldPoint(new Vector2((_perfBattleCenter.X + _perfWaterCenter.X) * 0.5f, _perfBattleCenter.Y), zoom: 0.42f);
            _perfQaStage = 6;
            _perfQaTimer = 0.0;
        }
        else if (_perfQaHeavy && _perfQaStage == 7)
        {
            SpawnPerfArmyDelta(20000);
            _camera.FocusWorldPoint(new Vector2((_perfBattleCenter.X + _perfWaterCenter.X) * 0.5f, _perfBattleCenter.Y), zoom: 0.25f);
            _perfQaStage = 8;
            _perfQaTimer = 0.0;
        }
        else
        {
            _perfQaFinished = true;
            File.WriteAllLines(Path.Combine(_perfQaDir, "perf_qa.log"), _perfLogLines, Encoding.UTF8);
            GetTree().Quit(0);
        }
    }
}
