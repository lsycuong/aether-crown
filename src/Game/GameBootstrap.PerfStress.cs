using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Godot;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.SimCore.Terraforming;
using AetherCrown.SimCore.Titans;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private bool _perfStressMode;
    private int _perfStressWindow;
    private long _perfStressStartTick;
    private long _perfStressStartBytes;
    private double _perfStressStartVramMb;
    private int _perfStressStartHullCap;
    private int _perfStressStartColonyCap;

    private bool TryInitPerfStress()
    {
        string? dir = GetCmdValue("--perf-stress=");
        if (string.IsNullOrEmpty(dir)) return false;

        RwFrameProfiler.Enabled = true;
        RwFrameProfiler.ResetSessionBaseline();
        _perfStressMode = true;
        _perfQaDir = dir;
        Directory.CreateDirectory(dir);

        LaunchConfiguredMatch(new MatchLaunchConfig
        {
            UseProceduralWorld = true,
            WorldWidth = OpenWorldGenerator.GrandWidth,
            WorldHeight = OpenWorldGenerator.GrandHeight,
            MatchSeed = 181818,
            FogEnabled = true,
            FogMode = FogMode.LosFog,
            IsSandboxMode = true,
            StartingCredits = 500000,
            EnableVoidLeviathans = true,
            TeamUnitCap = 12000
        });

        SetupPerfStressArena();
        return true;
    }

    private void SetupPerfStressArena()
    {
        RwTmxMap? map = _simWorld.CurrentMap;
        if (map == null) return;

        _aiBrain.GlobalPaused = false;
        _simWorld.Economy.GetTeam(0).Credits = 500000;
        _simWorld.Economy.GetTeam(1).Credits = 500000;
        _simWorld.Economy.GetTeam(0).Alliance = 0;
        _simWorld.Economy.GetTeam(1).Alliance = 1;

        var landLayer = _simWorld.Pathing.GetLayer(MovementType.Land);
        var waterLayer = _simWorld.Pathing.GetLayer(MovementType.Water);
        int cxTile = map.Width / 2;
        int cyTile = map.Height / 2;
        PathingWorld.TryFindNearestPassableTile(landLayer, cxTile, cyTile, 96, out cxTile, out cyTile);

        float cx = (cxTile + 0.5f) * map.TileWidth;
        float cy = (cyTile + 0.5f) * map.TileHeight;
        _perfBattleCenter = new Vector2(cx, cy);

        float waterX = cx + 480f, waterY = cy + 280f;
        for (int r = 12; r < 140; r += 4)
        {
            if (waterLayer.IsPassable(cxTile + r, cyTile))
            {
                waterX = (cxTile + r + 0.5f) * map.TileWidth;
                waterY = cy;
                break;
            }
        }
        _perfWaterCenter = new Vector2(waterX, waterY);

        // 1. Multiple CitadelT3 Settlements + 4-Season Farms/Kitchens/Sanctums + Convoys + 100 Chibi Citizens
        int[] sids = new int[6];
        for (int i = 0; i < 6; i++)
        {
            byte owner = (byte)(i < 3 ? 0 : 1);
            float sx = cx + (i - 2.5f) * 290f;
            float sy = cy + (i % 2 == 0 ? -240f : 240f);
            int stx = Math.Clamp((int)(sx / map.TileWidth), 12, map.Width - 13);
            int sty = Math.Clamp((int)(sy / map.TileHeight), 12, map.Height - 13);
            PathingWorld.TryFindNearestPassableTile(landLayer, stx, sty, 32, out stx, out sty);
            sx = (stx + 0.5f) * map.TileWidth;
            sy = (sty + 0.5f) * map.TileHeight;

            int sid = _simWorld.Colony.Settlements.CreateSettlement(
                owner, SettlementTier.CitadelT3, SettlementProfession.GranaryStead,
                sx, sy, stx, sty, initialRations: 2500f, initialAlloy: 2500f, initialFuel: 1200f);
            sids[i] = sid;
            if (sid >= 0)
            {
                _simWorld.Colony.Settlements.Cohorts[sid].AdultsCount = 90;
                _simWorld.Colony.TryConstructColonyBuilding(_simWorld, sid, ColonyBuildingKind.Kitchen);
                _simWorld.Colony.TryConstructColonyBuilding(_simWorld, sid, ColonyBuildingKind.DanceFloor);
                _simWorld.Colony.TryConstructColonyBuilding(_simWorld, sid, ColonyBuildingKind.Farm4Season);
                _simWorld.Colony.TryConstructColonyBuilding(_simWorld, sid, ColonyBuildingKind.HospitalSanctum);
                _simWorld.Colony.TryConstructColonyBuilding(_simWorld, sid, ColonyBuildingKind.Hatchery);
            }
        }
        if (sids[0] >= 0 && sids[1] >= 0)
            _simWorld.Colony.CreateSupplyRoute(0, sids[0], sids[1], ColonyResourceKind.Rations, autoReplace: true);
        if (sids[1] >= 0 && sids[2] >= 0)
            _simWorld.Colony.CreateSupplyRoute(0, sids[1], sids[2], ColonyResourceKind.Alloy, autoReplace: true);

        // Full 100 Visual Chibi Rig Citizens
        for (int c = 0; c < ColonySimulationSystem.MaxVisualCitizens; c++)
        {
            int sid = sids[c % 3];
            if (sid < 0) sid = 0;
            float sx = _simWorld.Colony.Settlements.PosX[sid];
            float sy = _simWorld.Colony.Settlements.PosY[sid];
            float ang = c * 0.43f;
            float rad = 28f + (c % 5) * 18f;
            _simWorld.Colony.SpawnVisualCitizen(
                0, (ushort)sid, (c & 1) == 0 ? CitizenGender.Male : CitizenGender.Female,
                (byte)(18 + (c % 30)), sx + MathF.Cos(ang) * rad, sy + MathF.Sin(ang) * rad, c);
        }

        // 2. Era IV + 2 Tamed Dragons + 2 World Bosses (Skeleton2D) + 1 Titan Citadel
        _simWorld.Empire.ForceAdvanceToEra(_simWorld, 0, 4);
        _simWorld.Empire.ForceAdvanceToEra(_simWorld, 1, 4);
        _simWorld.Ecology.SpawnWorldBoss(_simWorld, WorldBossKind.VaelNyx, cx + 160f, cy - 40f);
        _simWorld.Ecology.SpawnWorldBoss(_simWorld, WorldBossKind.IgnisVex, cx - 120f, cy + 50f);

        UnitHandle titan = _simWorld.SpawnUnitByDef(_unitRegistry.GetUnit("titan_strider")!, cx - 200f, cy - 30f, 0, builtInstant: true);
        if (titan.IsValid)
        {
            _simWorld.Titans.RegisterTitanUnit(_simWorld, titan.Index, TitanArchetypeId.Strider);
            _simWorld.Store.Flags[titan.Index] |= UnitFlags.Selected;
        }
        UnitHandle drg0 = _simWorld.SpawnUnitByDef(_unitRegistry.GetUnit("drg_void")!, cx - 140f, cy - 70f, 0, builtInstant: true);
        UnitHandle drg1 = _simWorld.SpawnUnitByDef(_unitRegistry.GetUnit("drg_fire")!, cx - 100f, cy - 90f, 0, builtInstant: true);
        if (drg0.IsValid) _simWorld.IssueAttackMoveOrder(new[] { drg0.Index }, cx + 160f, cy - 40f, waitForFlowField: false);
        if (drg1.IsValid) _simWorld.IssueAttackMoveOrder(new[] { drg1.Index }, cx + 160f, cy - 40f, waitForFlowField: false);

        // 3. Winter + GlacialMeltSurge Flood Cataclysm
        _simWorld.Ecology.SetSeason(_simWorld, SeasonKind.Winter, immediateVisual: true);
        _simWorld.Ecology.Season.BlizzardActive = 1;
        _simWorld.Terraforming.TryScheduleCataclysm(_simWorld, CataclysmKind.CAT_04_GlacialMeltSurge, cxTile + 4, cyTile, warnTicksOverride: 15, bypassGuardsForSandbox: true);

        // 4. Spawn 3,200 fighting units across Team 0 & Team 1
        SpawnPerfStressArmies(3200);
        _camera.FocusWorldPoint(new Vector2(cx, cy), zoom: 0.72f);

        _perfLogLines.Clear();
        _perfLogLines.Add($"[PERF_STRESS_INIT] map={map.MapName} ({map.Width}x{map.Height}) units={_simWorld.Store.ActiveCount} citizens={_simWorld.Colony.VisualCitizenCount} bosses={_simWorld.Ecology.ActiveBossCount} titans={_simWorld.Titans.CountTeamTitans(0)} vsync={_settings.RenderVsync}");
        _perfQaStage = 0;
        _perfStressWindow = 0;
        _perfQaTimer = 0.0;
        _perfQaFramesInWindow = 0;
    }

    private void SpawnPerfStressArmies(int totalUnits)
    {
        string[] pool = { "hum_knight", "hum_arbalest", "hum_paladin_mech", "hum_steamwagon", "elf_longbow", "dwf_ironbreaker", "orc_wolfrider", "hum_skyclipper" };
        string[] foePool = { "aby_knight", "aby_spitter", "aby_drake", "aby_stalker", "hum_knight", "orc_wolfrider" };
        int perTeam = totalUnits / 2;
        var t0 = new List<int>(perTeam + 16);
        var t1 = new List<int>(perTeam + 16);

        for (int team = 0; team < 2; team++)
        {
            float baseX = team == 0 ? _perfBattleCenter.X - 380f : _perfBattleCenter.X + 380f;
            float baseY = _perfBattleCenter.Y;
            int cols = 40;
            for (int i = 0; i < perTeam; i++)
            {
                string name = team == 0 ? pool[i % pool.Length] : foePool[i % foePool.Length];
                RwUnitDef? def = _unitRegistry.GetUnit(name) ?? _unitRegistry.GetUnit("t1_spear");
                if (def == null) continue;
                float sx = baseX + ((i % cols) - cols * 0.5f) * 20f;
                float sy = baseY + ((i / cols) - (perTeam / cols) * 0.5f) * 20f;
                UnitHandle uh = _simWorld.Economy.SpawnFromDef(_simWorld, def, sx, sy, team, builtInstant: true);
                if (!uh.IsValid) continue;
                if (team == 0) t0.Add(uh.Index);
                else t1.Add(uh.Index);
            }
        }
        if (t0.Count > 0) _simWorld.IssueAttackMoveOrder(t0.ToArray(), _perfBattleCenter.X + 80f, _perfBattleCenter.Y, waitForFlowField: false);
        if (t1.Count > 0) _simWorld.IssueAttackMoveOrder(t1.ToArray(), _perfBattleCenter.X - 80f, _perfBattleCenter.Y, waitForFlowField: false);
    }

    private void StepPerfStress(double delta)
    {
        if (_perfQaFinished || string.IsNullOrEmpty(_perfQaDir)) return;
        _perfQaTimer += delta;

        if (_perfQaStage == 0)
        {
            if (_perfQaTimer < 1.5) return; // warmup
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            _perfStressStartTick = _simWorld.TickNumber;
            _perfStressStartBytes = GC.GetTotalMemory(false);
            _perfStressStartVramMb = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / (1024.0 * 1024.0);
            _perfStressStartHullCap = _unitRenderer.HullMeshCapacity;
            _perfStressStartColonyCap = _colonyRenderer.YSortMeshCapacity;
            _perfQaStage = 1;
            _perfQaTimer = 0.0;
            _perfQaFramesInWindow = 0;
            RwFrameProfiler.BeginStageWindow();
            return;
        }

        _perfQaFramesInWindow++;
        if (_perfQaTimer < 3.0 || _perfQaFramesInWindow < 150)
        {
            if (_perfQaTimer < 5.0) return;
        }

        _perfStressWindow++;
        PerfSnapshot s = RwFrameProfiler.CaptureSnapshot();
        double heapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
        double wsMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        double vramMb = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / (1024.0 * 1024.0);
        long ticksDone = _simWorld.TickNumber - _perfStressStartTick;

        string line = string.Format(
            CultureInfo.InvariantCulture,
            "[SOAK_W{0} ticks={1} active={2} proj={3}] FPS={4:F1} avg={5:F2}ms p50={6:F2}ms p95={7:F2}ms p99={8:F2}ms | Sim={9:F2} Ai={10:F2} Sync={11:F2} Ovl={12:F2} Map={13:F2} Fog={14:F2} Vfx={15:F2} Hud={16:F2} | GC=({17},{18},{19}) | Heap={20:F1}MB WS={21:F1}MB VRAM={22:F1}MB HullCap={23} ColCap={24}",
            _perfStressWindow, ticksDone, _simWorld.Store.ActiveCount, _simWorld.Combat.Projectiles.ActiveCount,
            s.Fps, s.AvgMs, s.P50Ms, s.P95Ms, s.P99Ms,
            s.SimMs, s.AiMs, s.MeshSyncMs, s.OverlayMs, s.MapAnimMs, s.FogMs, s.VfxMs, s.HudMs,
            s.GcGen0Delta, s.GcGen1Delta, s.GcGen2Delta,
            heapMb, wsMb, vramMb, _unitRenderer.HullMeshCapacity, _colonyRenderer.YSortMeshCapacity);
        _perfLogLines.Add(line);
        GD.Print(line);

        if (_perfStressWindow < 4)
        {
            float nextZoom = _perfStressWindow switch { 1 => 1.35f, 2 => 0.45f, _ => 0.85f };
            _camera.FocusWorldPoint(_perfBattleCenter, zoom: nextZoom);
            _perfQaTimer = 0.0;
            _perfQaFramesInWindow = 0;
            RwFrameProfiler.BeginStageWindow();
            return;
        }

        double heapDeltaMb = (GC.GetTotalMemory(false) - _perfStressStartBytes) / (1024.0 * 1024.0);
        double vramDeltaMb = vramMb - _perfStressStartVramMb;
        string summary = string.Format(
            CultureInfo.InvariantCulture,
            "[SOAK_SUMMARY] totalTicks={0} heapDelta={1:+0.0;-0.0;0.0}MB vramDelta={2:+0.0;-0.0;0.0}MB hullCap={3}->{4} colCap={5}->{6}",
            ticksDone, heapDeltaMb, vramDeltaMb,
            _perfStressStartHullCap, _unitRenderer.HullMeshCapacity,
            _perfStressStartColonyCap, _colonyRenderer.YSortMeshCapacity);
        _perfLogLines.Add(summary);
        GD.Print(summary);

        using Godot.Image? shot = GetViewport().GetTexture().GetImage();
        shot?.SavePng(Path.Combine(_perfQaDir, "stress_4096.png"));

        _perfQaFinished = true;
        File.WriteAllLines(Path.Combine(_perfQaDir, "perf_stress.log"), _perfLogLines, Encoding.UTF8);
        GetTree().Quit(0);
    }
}
