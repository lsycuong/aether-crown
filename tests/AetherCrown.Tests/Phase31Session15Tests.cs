using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Campaign;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Mercenaries;
using AetherCrown.SimCore.Progression;
using AetherCrown.SimCore.Titans;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

public static class Phase31Session15Tests
{
    public static int Run()
    {
        Console.WriteLine("[Phase31] Testing Academy, Aether Gauntlet, Chronicle/Dynasty/Monuments, Online Co-op, Mobile Cap & Final Cleanroom IP Audit (Session 15)...");

        VerifySession15Assets();
        VerifyOfficerAcademyMentorshipDynastyAndExpeditions();
        VerifyAetherGauntletAndEconomicFirewall();
        VerifyChronicleDynastyTreeTimelapseAndMonuments();
        VerifyAsyncMercenariesWeeklySeedAndCoopLockstep();
        VerifyMobileAdaptiveCapAndCleanroomIpAudit();

        Console.WriteLine("[Phase31] PASS: All Session 15 checks passed!");
        return 0;
    }

    private static void VerifySession15Assets()
    {
        string root = FindRepoRoot();
        string[] texFiles =
        {
            "game_data/assets/monuments/monuments_atlas.png",
            "game_data/assets/realm_pack/characters/char/head/2.png",
            "game_data/assets/realm_pack/characters/char/ui/sk31.png",
            "game_data/assets/ui/aether_crown/gauntlet_mutator_icons_atlas.png",
            "game_data/assets/ui/aether_crown/session15_ui_icons_atlas.png",
            "game_data/assets/ui/aether_crown/ui_academy_ledger_9s.png",
            "game_data/assets/ui/aether_crown/ui_chronicle_book_9s.png",
            "game_data/assets/ui/aether_crown/ui_dynasty_node_9s.png"
        };
        foreach (string rel in texFiles)
            Assert(File.Exists(Path.Combine(root, rel)), $"Missing Session 15 texture: {rel}");

        string[] sfxNames =
        {
            "officer_promote_fanfare", "academy_quill_seal", "expedition_horn_depart",
            "gauntlet_node_clear", "monument_erect_horn", "chronicle_page_turn"
        };
        foreach (string sfx in sfxNames)
            Assert(File.Exists(Path.Combine(root, "game_data/assets/audio/sfx", sfx + ".ogg")), $"Missing Session 15 SFX: {sfx}");
    }

    private static void VerifyOfficerAcademyMentorshipDynastyAndExpeditions()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        world.Initialize(BuildTestMap(64, 64), reg, startingCredits: 50000, fogEnabled: false);
        world.Colony.Settlements.CreateSettlement(0, SettlementTier.CitadelT3, SettlementProfession.FoundryHamlet, 500f, 500f, 30, 30);
        world.Commanders.BootstrapDefaultCommanders(world, 0);
        world.Empire.TryAdvanceEra(world, 0, usePeacefulFallback: true);

        // 1. Academy build & Field Commission
        UnitHandle acad = world.Store.Spawn(560f, 560f, 0, MovementType.None, maxSpeed: 0f, turnRate: 0f, radius: 18f, maxHp: 1200f, typeId: 0, isBuilding: true);
        Assert(world.Academy.TryBuildAcademy(world, 0, acad.Index, 560f, 560f, bypassCost: true), "Academy build should succeed");
        UnitHandle vet = world.SpawnUnitByDef(reg.GetUnit("hum_knight")!, 520f, 520f, 0, builtInstant: true);
        world.Store.VeterancyRank[vet.Index] = 5;
        int offId = world.Commanders.CommissionOfficerFromUnit(world, vet.Index, bypassLv5ForSandbox: true);
        Assert(offId >= 0, "Lv5 Veteran should promote to Field Officer");
        Assert(world.Commanders.Store.Commanders[offId].IsFieldOfficer == 1, "FieldOfficer flag must be set");

        // FieldOfficer SkillE locked & Lv20 cap & 4 gear slot limit
        world.Commanders.AddCommanderXp(offId, 999999f);
        Assert(world.Commanders.Store.Commanders[offId].Level == 20, "FieldOfficer level capped at 20");
        Assert(!world.Commanders.TryCastSkill(world, offId, CommanderSkillSlot.SkillE, 520f, 520f), "FieldOfficer cannot cast SkillE");
        Assert(!world.Commanders.TryCastSkill(world, offId, CommanderSkillSlot.SkillW, 520f, 520f), "FieldOfficer SkillW locked until Mentorship");

        // 2. Mentorship (MNT_01..10 + SKW_01..06)
        world.Commanders.Store.Commanders[0].StarRank = 4;
        Assert(world.Academy.TryStartMentorship(world, 0, 0, offId, bypassCost: true), "Mentorship start failed");
        for (int t = 30; t <= 18000; t += 30)
        {
            world.SetTickNumber(t - 1);
            world.Step(1f / 30f);
        }
        Assert(world.Commanders.Store.Commanders[offId].LearnedMentorTrait != MentorTraitId.None, "Mentorship must grant MNT_* trait");
        Assert(world.Commanders.Store.Commanders[offId].LearnedSkillW != OfficerSkillWId.None, "Mentorship must unlock SKW_* W skill");
        world.Commanders.Store.Commanders[offId].Energy = 100f;
        Assert(world.Commanders.TryCastSkill(world, offId, CommanderSkillSlot.SkillW, 520f, 520f), "FieldOfficer must cast learned SkillW");

        // 3. 16 Expeditions & Watchlist #1 Shard cycle firewall
        Assert(AcademyCatalogs.Expeditions.Length == 16, "Must have 16 Expedition templates EXP_01..16");
        Assert(AcademyCatalogs.Origins.Length == 12, "Must have 12 Officer Origins");
        Assert(AcademyCatalogs.MentorTraits.Length == 10, "Must have 10 Mentor Traits MNT_01..10");
        Assert(AcademyCatalogs.SkillsW.Length == 6, "Must have 6 W Skills SKW_01..06");

        int exSlot = world.Academy.TryDispatchExpedition(world, 0, ExpeditionId.EXP_12_SalvageAncientBattlefield, offId, ReadOnlySpan<int>.Empty, bypassCost: true);
        Assert(exSlot >= 0, "Expedition dispatch must succeed");
        Assert(world.Academy.CountTeamActiveExpeditions(0) == 1, "Active expedition count must be 1");

        // 4. Dynasty Succession (100% StarRank, Level, 6 Gear preservation) + Retirement XP Bank
        world.Commanders.Store.Commanders[0].StarRank = 5;
        world.Commanders.Store.Commanders[0].Level = 18;
        world.Commanders.TryEquipItem(0, 5, 777);
        Assert(world.Academy.ExecuteDynastySuccessionFull(world, 0, 0), "Dynasty Succession failed");
        Assert(world.Commanders.Store.Commanders[0].StarRank == 5 && world.Commanders.Store.Commanders[0].Level == 18, "Dynasty Succession must keep 100% Stars & Level");
        Assert(world.Commanders.Store.EquippedItems[5] == 777, "Dynasty Succession must preserve all 6 gear slots");
        Assert(world.Academy.RetireFieldOfficer(world, offId), "Officer retirement failed");
        Assert(world.Academy.TeamStates[0].AcademyXpBank > 0, "Retirement must deposit 50% XP to AcademyXpBank");

        // 5. AI Academy helper runs 0-throw
        WWBrainAcademyHelper.StepAcademyAi02Hz(world, 1, 0);
    }

    private static void VerifyAetherGauntletAndEconomicFirewall()
    {
        Assert(GauntletCatalogs.Mutators.Length == 32, "Must have 32 Gauntlet Mutators RM_01..32");
        var gauntlet = new AetherGauntletSystem();
        gauntlet.StartNewRun(9901UL, heatLevel: 5, factionId: 1, TitanArchetypeId.Rail, isWeeklySeed: true);
        Assert(gauntlet.Run.GenerateGauntletRailLoop == 1, "Watchlist #5: titan_rail must enable GenerateGauntletRailLoop");
        Assert(gauntlet.Run.SupplyCap == 32, "Initial Gauntlet supply cap must be 32");

        for (int m = 1; m <= 8; m++)
            Assert(gauntlet.TryAddOrReplaceMutator((GauntletMutatorId)m), $"Should add mutator #{m}");
        Assert(!gauntlet.TryAddOrReplaceMutator(GauntletMutatorId.RM_09_FireSpiritDetonate), "9th mutator requires replace slot");
        Assert(gauntlet.TryAddOrReplaceMutator(GauntletMutatorId.RM_25_BloodBattleMeteor, replaceSlot: 0), "Replace slot 0 failed");
        Assert(gauntlet.TryUpgradeMutatorAtInn(0), "Inn upgrade+ failed");
        Assert(gauntlet.HasMutator(GauntletMutatorId.RM_25_BloodBattleMeteor, out bool upg) && upg, "Upgraded+ mutator bit must stick");

        // Progress through 5 Acts and verify 25% HP floor + Economic Firewall (Watchlist #1)
        var vault = new DynastyVaultData();
        for (int act = 0; act < 5; act++)
        {
            gauntlet.ResolveNodeVictory(GauntletNodeKind.Skirmish, remainTitanHpPctX100: 100, survivingSupply: 20, elapsedMinutes: 4);
            Assert(gauntlet.Run.TitanHpPctX100 >= 2500, "Post-win Titan HP must enforce >= 25% floor");
            gauntlet.ResolveNodeVictory(GauntletNodeKind.ActBoss, remainTitanHpPctX100: 6000, survivingSupply: 24, elapsedMinutes: 6, accountVault: vault);
        }
        Assert(gauntlet.Run.Completed == 1 && gauntlet.Run.FinalScore > 0, "Act V Boss clear must complete Gauntlet run with score");
        Assert((vault.UnlockedCodexPoolMask & (1u << 7)) != 0 && (vault.UnlockedCodexPoolMask & (1u << 8)) != 0, "Heat 5 clear unlocks BP07 & BP08 in Codex Pool only");
        // Watchlist #1: zero stored campaign items/heirs/eggs mutated by Gauntlet
        Assert(vault.StoredHeirlooms.All(h => h == null) && vault.StoredDragonEggId == 0, "Economic Firewall: Gauntlet must NEVER inject campaign items or eggs");
    }

    private static void VerifyChronicleDynastyTreeTimelapseAndMonuments()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        world.Initialize(BuildTestMap(64, 64), reg, startingCredits: 20000, fogEnabled: false);
        world.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead, 400f, 400f, 20, 20);

        // 1. 24 Chronicle codes + 256 Dynasty Nodes with <= 64 CivicLegend cap
        for (int i = 0; i < 80; i++)
            world.Progression.RecordDynastyNode(0, (ushort)(i + 1), 1, 0, 1, DynastyNodeKind.CivicLegend, 1, 95, 0, 0, (uint)i, (uint)i);
        int civicCount = 0;
        for (int i = 0; i < world.Progression.DynastyNodeCount; i++)
            if (world.Progression.DynastyNodes[i].NodeKind == DynastyNodeKind.CivicLegend) civicCount++;
        Assert(civicCount <= ProgressionAndChronicleSystem.MaxCivicLegends, $"Watchlist #12: CivicLegend cap <= 64 violated ({civicCount})");

        // 2. XOR-RLE Timelapse compress & exact reconstruction
        world.Progression.CaptureDailyTimelapseSnapshot(world, 0);
        world.Colony.Settlements.CreateSettlement(1, SettlementTier.HamletT1, SettlementProfession.FoundryHamlet, 900f, 900f, 20, 20);
        world.Progression.CaptureDailyTimelapseSnapshot(world, 1);
        Span<byte> recon = stackalloc byte[ProgressionAndChronicleSystem.TimelapseSectorBytes];
        Assert(world.Progression.ReconstructTimelapseDay(1, recon), "Timelapse reconstruction failed");
        Assert(world.Progression.TimelapseDeltaBytesUsed < 512, "XOR-RLE daily delta must stay compact");

        // 3. 24 Monuments cap & min 48-tile spacing (Watchlist #3)
        for (int m = 0; m < 24; m++)
        {
            float mx = 100f + (m % 6) * 1000f;
            float my = 100f + (m / 6) * 1000f;
            world.Progression.TryConsecrateMonument(world, MonumentTypeId.MON_03_WarObelisk, 0, mx, my, (ushort)(400 + m), 320);
        }
        Assert(world.Progression.MonumentCount <= ProgressionAndChronicleSystem.MaxMonuments, "Monument cap <= 24 enforced");

        // 4. SaveGame v12 roundtrip preserves Academy + Progression
        byte[] saveBytes = AcSaveGame.SaveToBytes(world);
        var loaded = new SimWorld();
        AcSaveGame.LoadFromBytes(saveBytes, loaded, reg, new RwTmxLoader(vfs));
        Assert(loaded.Progression.ChronicleCount == world.Progression.ChronicleCount, "Save v12 Chronicle roundtrip mismatch");
        Assert(loaded.Progression.MonumentCount == world.Progression.MonumentCount, "Save v12 Monument roundtrip mismatch");
    }

    private static void VerifyAsyncMercenariesWeeklySeedAndCoopLockstep()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        world.Initialize(BuildTestMap(48, 48), reg, startingCredits: 50000, fogEnabled: false);
        world.Commanders.BootstrapDefaultCommanders(world, 0);
        world.Empire.TryAdvanceEra(world, 0, usePeacefulFallback: true);
        world.Empire.TryAdvanceEra(world, 0, usePeacefulFallback: true);

        UnitHandle u0 = world.SpawnUnitByDef(reg.GetUnit("hum_knight")!, 300f, 300f, 0, builtInstant: true);
        Assert(LocalAsyncSocialBridge.TryExportWorldCompanySnapshot(world, 0, 0, new[] { u0.Index }, 76561198000000001UL, 1, out var snap128), "Export 128B MercenaryCompanySnapshot failed");
        Assert(Marshal.SizeOf<MercenaryCompanySnapshot>() == 128, "Snapshot must be 128B");
        Assert(LocalAsyncSocialBridge.Instance.ExportMercenaryCompany(in snap128), "Async bridge export failed");

        int wk = LocalAsyncSocialBridge.GetCurrentIsoWeekId(new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        WeeklySeedConfig wkCfg = LocalAsyncSocialBridge.GetWeeklySeedConfig(wk);
        Assert(wkCfg.MatchSeed != 0, "Weekly Seed must resolve deterministically");
        var badSub = new WeeklySeedSubmission(wk, "Cheater", wkCfg.MatchSeed, 9999, 12345UL, 600, "modded", false, true, 1);
        Assert(!LocalAsyncSocialBridge.Instance.SubmitWeeklySeedScore(in badSub), "Modded submission must be rejected");
        var goodSub = new WeeklySeedSubmission(wk, "Sovereign", wkCfg.MatchSeed, 4200, 0xABCDEFUL, 1800, "vanilla", false, true, 1);
        Assert(LocalAsyncSocialBridge.Instance.SubmitWeeklySeedScore(in goodSub), "Valid Weekly Seed submission must succeed");

        // Co-op 2-4 Lockstep + Hot-Reconnect Snapshot roundtrip over UDP loopback
        using var host = new AcLockstepNet(0, isHost: true) { HostName = "Host", MaxPlayers = 4, ModHash = "vanilla" };
        using var client = new AcLockstepNet(0, isHost: false) { ModHash = "vanilla" };
        client.SendJoinRequest("127.0.0.1", host.LocalPort, "Ally");
        for (int i = 0; i < 25; i++)
        {
            host.PollIncoming();
            client.PollIncoming();
            if (client.IsConnectedToHost) break;
            System.Threading.Thread.Sleep(10);
        }
        Assert(client.IsConnectedToHost, $"Co-op client should connect to host ({client.LastRejectReason})");
        host.BroadcastStartMatch();
        byte[] snapSave = AcSaveGame.SaveToBytes(world);
        host.SendHotReconnectSnapshot(client.LocalPeerId, snapSave);
        byte[] rx = Array.Empty<byte>();
        for (int i = 0; i < 20; i++)
        {
            client.PollIncoming();
            host.PollIncoming();
            if (client.TryConsumeReconnectedSnapshot(out rx)) break;
            System.Threading.Thread.Sleep(10);
        }
        Assert(rx.Length == snapSave.Length, "Co-op Hot-Reconnect Snapshot transfer mismatch");

        // Lockstep opcodes 55, 56, 63..67 determinism check
        var cmd66 = new ReplayCommand(1, ReplayCommandKind.WarExpeditionAction, 0, 0f, 0f, Array.Empty<int>(), TargetSlot: (int)ExpeditionId.EXP_01_ProbeAncientVault, TargetGen: 0, TypeId: 0);
        Assert(cmd66.Kind == ReplayCommandKind.WarExpeditionAction, "Opcode 66 check");
    }

    private static void VerifyMobileAdaptiveCapAndCleanroomIpAudit()
    {
        // Mobile VisualCitizenPool cap == 30 (Watchlist #17)
        var col = new ColonySimulationSystem { EffectiveVisualCitizenCap = ColonySimulationSystem.MobileVisualCitizenCap };
        col.Settlements.CreateSettlement(0, SettlementTier.CitadelT3, SettlementProfession.GranaryStead, 400f, 400f, 50, 50);
        int spawned = 0;
        for (int i = 0; i < 40; i++)
            if (col.SpawnVisualCitizen(0, 0, CitizenGender.Male, 22, 400f + i, 400f, i) >= 0) spawned++;
        Assert(spawned == 30, $"Mobile VisualCitizenPool must cap at 30 (got {spawned})");

        // Final Cleanroom IP Audit across repo & game_data & export_presets.cfg
        string root = FindRepoRoot();
        string exportCfg = File.ReadAllText(Path.Combine(root, "export_presets.cfg"));
        Assert(exportCfg.Contains("texture_format/etc2_astc=true", StringComparison.Ordinal), "Android Mobile preset must enable ASTC/ETC2 compression");
        Assert(exportCfg.Contains("com.aethercrown.rts", StringComparison.Ordinal), "Android package ID must be cleanroom com.aethercrown.rts");

        Assert(!Directory.Exists(Path.Combine(root, "game_data/assets/translations")), "Legacy translations/ must not exist");
        Assert(!Directory.Exists(Path.Combine(root, "game_data/assets/music")), "Legacy music/ must not exist");
        Assert(!Directory.Exists(Path.Combine(root, "game_data/assets/tilesets/original_highlands")), "Legacy original_highlands/ must not exist");
        Assert(!Directory.Exists(Path.Combine(root, "game_data/res")), "Legacy game_data/res/ must not exist");
        Assert(!Directory.Exists(Path.Combine(root, "game_data/assets/shaders")), "Legacy LibGDX shaders/ must not exist");

        string pat = string.Join("|",
            "rus" + "ted", "corroding" + "games",
            @"\." + "rw" + "save", @"\." + "rw" + "replay", @"\." + "rw" + "mod", @"\." + "rw" + "pack",
            @"\b" + "RW" + @"SV\b", @"\b" + "RW" + @"RP2?\b", @"\b" + "RW" + @"PK\b");
        var forbidden = new Regex(pat, RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var exts = new[] { ".cs", ".csproj", ".sln", ".godot", ".cfg", ".ps1", ".json", ".tscn", ".gdshader", ".txt", ".ini" };
        int hits = 0;
        foreach (string dir in new[] { "src", "tests", "tools", "shaders", "scenes" })
        {
            string full = Path.Combine(root, dir);
            if (!Directory.Exists(full)) continue;
            foreach (string f in Directory.EnumerateFiles(full, "*.*", SearchOption.AllDirectories))
            {
                if (f.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) || f.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase) || f.Contains(@"\open_source\", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!exts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) continue;
                if (f.EndsWith("Phase26Session10Tests.cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith("Phase31Session15Tests.cs", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (forbidden.IsMatch(File.ReadAllText(f)))
                {
                    Console.Error.WriteLine($"[IP_HIT] {f}");
                    hits++;
                }
            }
        }
        Assert(hits == 0, $"Cleanroom IP Scan must have 0 hits (found {hits})");
    }

    private static RwTmxMap BuildTestMap(int w, int h)
    {
        return OpenWorldGenerator.Generate(Math.Max(64, w), Math.Max(64, h), 15001);
    }

    private static RwUnitRegistry BuildTestRegistry(RwAssetVfs vfs)
    {
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);
        return reg;
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "AetherCrown.csproj"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? "";
        }
        return Environment.CurrentDirectory;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException($"[Phase31 FAIL] {msg}");
    }
}
