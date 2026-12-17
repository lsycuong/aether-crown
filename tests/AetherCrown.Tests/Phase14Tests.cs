using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase14Tests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 14 Tests (HUD, Sandbox Tools, Queue Refund, Tooltips, Stats, Hotkeys) ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");
        using RwAssetVfs vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);

        RwGameSettings settings = RwGameSettings.Load(vfs);
        if (!settings.ShowActionInfoHoverNearMouse)
        {
            Console.WriteLine("FAIL: aether_settings.ini should default showActionInfoHoverNearMouse=true");
            return 1401;
        }
        if (InGameHudLogic.GetEffectiveMouseOrders(0) != 1 || InGameHudLogic.GetEffectiveMouseOrders(2) != 2)
        {
            Console.WriteLine("FAIL: mouseOrders mapping incorrect");
            return 1402;
        }
        if (InGameHudLogic.ResolveBatchQueueCount(false, false) != 1 ||
            InGameHudLogic.ResolveBatchQueueCount(true, false) != 5 ||
            InGameHudLogic.ResolveBatchQueueCount(false, true) != 10)
        {
            Console.WriteLine("FAIL: Shift/Ctrl batch queue counts incorrect");
            return 1403;
        }

        // Hotkey parser checks matching aether_settings.ini [keys]
        if (!InGameHudLogic.MatchesAnyBinding(settings.KeyBindings.GetValueOrDefault("cycleBuilders"), "CTRL+B", "B", true, false, false) ||
            !InGameHudLogic.MatchesAnyBinding(settings.KeyBindings.GetValueOrDefault("gotoNotification"), "CTRL+SPACE", "SPACE", true, false, false) ||
            !InGameHudLogic.MatchesAnyBinding(settings.KeyBindings.GetValueOrDefault("slowerGameSpeed"), "MINUS,NUMPADSUBTRACT", "MINUS", false, false, false) ||
            !InGameHudLogic.MatchesAnyBinding(null, "PAUSE,BREAK", "PAUSE", false, false, false) ||
            !InGameHudLogic.MatchesAnyBinding(settings.KeyBindings.GetValueOrDefault("unitAction1"), "Z", "Z", false, false, false))
        {
            Console.WriteLine("FAIL: Hotkey matching failed");
            return 1404;
        }

        // World + Queue x5 enqueue / RMB cancel x2 100% refund + Sandbox tools + Stats + Tooltip + Grouping
        RwTmxMap map = TestCompatMap.Create20TeamMap();
        var world = new SimWorld();
        world.Initialize(map, reg, startingCredits: 5000.0, fogEnabled: true);

        RwUnitDef lfDef = reg.GetUnit("bld_barracks")!;
        RwUnitDef tankDef = reg.GetUnit("t1_spear")!;
        RwUnitDef hTankDef = reg.GetUnit("hum_paladin_mech")!;
        RwUnitDef extDef = reg.GetUnit("bld_extractor")!;

        UnitHandle lf = world.SpawnUnitByDef(lfDef, 400f, 400f, 0, builtInstant: true);
        UnitHandle ext = world.SpawnUnitByDef(extDef, 480f, 400f, 0, builtInstant: true);
        if (!lf.IsValid || !ext.IsValid)
        {
            Console.WriteLine("FAIL: failed to spawn factory/extractor");
            return 1405;
        }

        // Queue x5 tanks then cancel 2 via RMB-style last-by-type cancel -> 100% refund
        double startCred = world.Economy.GetTeam(0).Credits;
        for (int i = 0; i < 5; i++)
            world.Economy.TryEnqueueProduction(world, lf, tankDef);
        int qAfter5 = world.Economy.GetQueuedCountForType(lf.Index, tankDef.RuntimeTypeId);
        if (qAfter5 != 5)
        {
            Console.WriteLine($"FAIL: expected 5 queued tanks, got {qAfter5}");
            return 1406;
        }
        world.Economy.TryCancelLastQueueItemByType(world, reg, lf, tankDef.RuntimeTypeId);
        world.Economy.TryCancelLastQueueItemByType(world, reg, lf, tankDef.RuntimeTypeId);
        int qAfterCancel = world.Economy.GetQueuedCountForType(lf.Index, tankDef.RuntimeTypeId);
        double expectedCred = startCred - 3.0 * tankDef.Core.Price;
        if (qAfterCancel != 3 || Math.Abs(world.Economy.GetTeam(0).Credits - expectedCred) > 0.01)
        {
            Console.WriteLine($"FAIL: queue cancel refund mismatch (q={qAfterCancel}, cred={world.Economy.GetTeam(0).Credits}, exp={expectedCred})");
            return 1407;
        }

        // Rich tooltip checks
        UnitTooltipInfo tipOk = InGameHudLogic.BuildUnitTooltip(tankDef, lfDef, 5000.0, 1, false, 3, 1, false);
        UnitTooltipInfo tipLocked = InGameHudLogic.BuildUnitTooltip(hTankDef, lfDef, 5000.0, 1, false, 0, 1, false);
        UnitTooltipInfo tipUnlocked = InGameHudLogic.BuildUnitTooltip(hTankDef, lfDef, 5000.0, 1, unlockAllTech: true, 0, 1, false);
        if (!tipOk.StatsLine.Contains("HP") || !tipOk.StatsLine.Contains("Speed") || !tipOk.CostLine.Contains("Queued: x3") ||
            !tipLocked.IsLocked || !tipLocked.LockReason.Contains("Tech Level") || tipUnlocked.IsLocked)
        {
            Console.WriteLine("FAIL: BuildUnitTooltip formatting/lock state invalid");
            return 1408;
        }

        // Selection grouping > 24 cards
        for (int i = 0; i < 28; i++)
        {
            UnitHandle u = world.SpawnUnitByDef(tankDef, 520f + (i % 7) * 28f, 450f + (i / 7) * 28f, 0, builtInstant: true);
            world.Store.Flags[u.Index] |= UnitFlags.Selected;
        }
        List<SelectedUnitGroupSummary> grouped = InGameHudLogic.BuildSelectedSelectionSummary(world, reg, maxIndividualCards: 24);
        if (grouped.Count != 1 || grouped[0].Count != 28)
        {
            Console.WriteLine($"FAIL: expected 1 grouped card of 28 tanks, got {grouped.Count}");
            return 1409;
        }

        // Sandbox tools: Teleport, ReassignTeam, HealAll, RevealMap, SpawnEnemyWave, Stats
        int teleported = world.TeleportSelectedUnits(900f, 900f);
        int reassigned = world.ReassignSelectedTeam(4);
        world.Store.Hp[lf.Index] = 10f;
        int healed = world.Economy.HealAllUnits(world);
        world.RevealAllMap();
        int waveCount = world.SpawnEnemyWave(1, 1400f, 300f, 2, 900f, 900f);

        if (teleported != 28 || reassigned != 28 || world.Store.TeamId[world.Store.ActiveIndices[2]] != 4 ||
            healed < 1 || Math.Abs(world.Store.Hp[lf.Index] - world.Store.MaxHp[lf.Index]) > 0.1f ||
            world.Fog.FogEnabled || waveCount <= 0)
        {
            Console.WriteLine($"FAIL: sandbox tools failed (tp={teleported}, re={reassigned}, healed={healed}, fog={world.Fog.FogEnabled}, wave={waveCount})");
            return 1410;
        }

        List<TeamStatsRow> stats = InGameHudLogic.ComputeTeamStats(world, reg, 1.0, combineByTeams: false);
        if (stats.Count < 3 || stats[0].TotalValue <= 0)
        {
            Console.WriteLine($"FAIL: ComputeTeamStats expected >= 3 active teams, got {stats.Count}");
            return 1411;
        }

        Console.WriteLine($"Phase 14 PASS: Queue refund, tooltips, grouped x{grouped[0].Count} selection, sandbox tools, stats ({stats.Count} teams), hotkeys OK.");
        return 0;
    }
}
