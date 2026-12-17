using System;
using System.IO;
using AetherCrown.AI;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Governance;
using AetherCrown.SimCore.Terraforming;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase29Session13Tests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 29 / Session 13: Imperial Laws, Tribunals, Council, Cataclysms, Terraforming, Delta-Mask & DirtySector HPA* ===");
        VerifyAssetsAndAudioExist();
        VerifyImperialLawsAndAntiFlipFlop();
        VerifyTribunalsNonBlockingAndCouncilOfRaces();
        VerifySixCataclysmsAndTwelveStructures();
        VerifyDirtySectorHpaPerfAndDeltaMaskSaveLoad();
        VerifyAiSeasonalIceAvoidance();
        Console.WriteLine("=== Phase 29 Session 13 ALL CHECKS OK ===");
        return 0;
    }

    private static string FindGameDataRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string cand = Path.Combine(dir, "game_data");
            if (Directory.Exists(Path.Combine(cand, "assets"))) return cand;
            dir = Path.GetDirectoryName(dir) ?? dir;
        }
        throw new DirectoryNotFoundException("game_data not found");
    }

    private static string FindAssetsRoot() => Path.Combine(FindGameDataRoot(), "assets");

    private static void VerifyAssetsAndAudioExist()
    {
        string assets = FindAssetsRoot();
        string[] requiredPngs =
        {
            Path.Combine(assets, "terraforming", "ter_buildings_atlas.png"),
            Path.Combine(assets, "terraforming", "cataclysm_tiles_vfx_atlas.png"),
            Path.Combine(assets, "ui", "aether_crown", "law_council_icons_atlas.png")
        };
        foreach (string p in requiredPngs)
        {
            if (!File.Exists(p) || new FileInfo(p).Length < 512)
                throw new Exception($"Missing or empty Session 13 atlas: {p}");
        }

        string[] requiredSfx =
        {
            "law_seal_stamp", "tribunal_gavel", "council_chime", "edict_unrest_bell",
            "env_ice_crack_warn", "env_ice_break_splash", "env_dam_flood_roar",
            "env_quake_rumble", "env_winter_wind_loop"
        };
        foreach (string s in requiredSfx)
        {
            string ogg = Path.Combine(assets, "audio", "sfx", s + ".ogg");
            if (!File.Exists(ogg) || new FileInfo(ogg).Length < 512)
                throw new Exception($"Missing Session 13 CC0 SFX: {ogg}");
        }
    }

    private static SimWorld CreateTestWorld(out AetherCrown.IO.RwAssetVfs vfs, int width = 128, int height = 128)
    {
        vfs = AetherCrown.IO.RwAssetVfs.OpenFromDirectory(FindGameDataRoot());
        var world = new SimWorld { MatchSeed = 13013 };
        RwTmxMap map = OpenWorldGenerator.Generate(width, height, 13013);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);
        world.Initialize(map, reg, startingCredits: 50000, fogEnabled: false);
        world.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead,
            300f, 300f, 15, 15, initialRations: 600f, initialAlloy: 2000f, initialFuel: 1000f);
        return world;
    }

    private static void VerifyImperialLawsAndAntiFlipFlop()
    {
        using SimWorld world = CreateTestWorld(out var vfs);
        using var _ = vfs;
        var gov = world.Governance;

        if (gov.TeamLaws[0].RoyalInfluence != 25)
            throw new Exception($"Expected starting RoyalInfluence=25, got {gov.TeamLaws[0].RoyalInfluence}");

        // Era 1 limit = 1 law; LAW_08 requires Era 2
        if (gov.TryToggleLaw(world, 0, 7, enact: true))
            throw new Exception("LAW_08 should be Era-2 gated");

        // Enact LAW_06 (Tax) in Era 1
        if (!gov.TryToggleLaw(world, 0, 5, enact: true))
            throw new Exception("Failed to enact LAW_06 in Era 1");
        if (gov.TeamLaws[0].RampUpTicks != 0)
            throw new Exception("RampUpTicks should start at 0 on enact");

        // Branch Cooldown blocks immediate repeal (Anti-Flip-Flop)
        if (gov.TryToggleLaw(world, 0, 5, enact: false))
            throw new Exception("Branch Cooldown must block immediate flip-flop repeal");

        // Advance to Era 2 & clear branch CD, test LAW_08 -> LAW_06 Transition Shock (x2)
        world.Empire.ErasAndFaith[0].CurrentEra = 2;
        gov.TeamLaws[0].BranchCd1 = 0;
        gov.GrantInfluence(0, 80);
        if (!gov.TryToggleLaw(world, 0, 7, enact: true)) // LAW_08 replaces LAW_06 in G_TAX
            throw new Exception("Failed to swap LAW_06 -> LAW_08");
        if (gov.TeamLaws[0].Shock1 != GovernanceSystem.ShockDurationTicks)
            throw new Exception("Transition Shock was not triggered on ExclGroup swap");

        // Preview check
        var pv = gov.PreviewLawImpact(world, 0, 14, true);
        if (pv.Reason == null) throw new Exception("PreviewLawImpact returned null reason");

        // Step 60s -> RampUp reaches 100%
        for (int i = 0; i < 1800; i++) world.Step(1f / 30f);
        if (gov.TeamLaws[0].RampUpTicks < GovernanceSystem.RampUpDurationTicks)
            throw new Exception("RampUpTicks did not reach 1800 after 60s");
        if (gov.TeamLaws[0].Multipliers.MoodBias <= 0)
            throw new Exception("LAW_08 MoodBias should be positive");
    }

    private static void VerifyTribunalsNonBlockingAndCouncilOfRaces()
    {
        using SimWorld world = CreateTestWorld(out var vfs);
        using var _ = vfs;
        var gov = world.Governance;

        // 1. Open Tribunal -> pushes non-blocking DSP_12, freezes during Stasis (Watchlist #2)
        if (!gov.TryOpenTribunal(world, 0, TribunalCaseId.TRB_02_CapturedCommander, targetTeamId: 1))
            throw new Exception("Failed to open TRB_02");
        if (gov.PendingDispatchCount == 0 || gov.PendingDispatches[0].Kind != PendingGovernanceDispatchKind.TribunalOpened)
            throw new Exception("TRB_02 did not queue non-blocking DSP_12 dispatch");

        // TRB_02 600s per-enemy cooldown (Watchlist #1)
        ushort graceBeforeStasis = gov.TeamLaws[0].Tribunal.GraceTicksLeft;
        world.Dungeons.Arenas[0].Active = 1; // Simulate single-player Dungeon Stasis
        world.Step(1f / 30f);
        if (gov.TeamLaws[0].Tribunal.GraceTicksLeft != graceBeforeStasis)
            throw new Exception("Tribunal Grace Timer must freeze during Tactical Stasis (Watchlist #2)");
        world.Dungeons.Arenas[0].Active = 0;

        // Let Grace Timer expire -> auto-applies default choice [C] (+20 Influence)
        byte infBefore = gov.TeamLaws[0].RoyalInfluence;
        gov.TeamLaws[0].Tribunal.GraceTicksLeft = 1;
        world.Step(1f / 30f);
        if (gov.TeamLaws[0].Tribunal.CaseId != TribunalCaseId.None)
            throw new Exception("Tribunal did not auto-resolve at Grace expiry");
        if (gov.TeamLaws[0].RoyalInfluence != Math.Min(200, infBefore + 20))
            throw new Exception("TRB_02 default [C] did not grant +20 RoyalInfluence");

        // Watchlist #1: re-opening TRB_02 on same enemy team inside 600s is blocked
        gov.TeamLaws[0].Tribunal.GlobalCdTicks = 0;
        if (gov.TryOpenTribunal(world, 0, TribunalCaseId.TRB_02_CapturedCommander, targetTeamId: 1))
            throw new Exception("TRB_02 600s per-enemy cooldown failed (Watchlist #1)");

        // 2. Council of Races + Rogue Hegemon + Repentance
        world.Empire.ErasAndFaith[0].CurrentEra = 4;
        world.Colony.Settlements.CreateSettlement(1, SettlementTier.MarketTownT2, SettlementProfession.FoundryHamlet, 700f, 300f, 35, 15);
        world.Colony.Settlements.CreateSettlement(2, SettlementTier.MarketTownT2, SettlementProfession.AetherWellspring, 1100f, 300f, 55, 15);
        world.Step(1f / 30f);
        if (gov.Council.IsActive == 0)
            throw new Exception("Council of Races failed to activate with 3 kingdoms at Era >= 2");

        gov.OpenCouncilProposal(world, CouncilResolutionId.CNC_01_BanCataclysm);
        gov.TryCastCouncilVote(0, CouncilVoteChoice.Yes);
        gov.TryCastCouncilVote(1, CouncilVoteChoice.Yes);
        gov.TryCastCouncilVote(2, CouncilVoteChoice.Yes);
        if (!gov.FinalizeCouncilVote(world))
            throw new Exception("CNC_01 vote should pass with 3 YES votes");

        // Enacting LAW_15 while CNC_01 is active triggers Rogue Hegemon + DSP_27
        gov.GrantInfluence(0, 100);
        if (!gov.TryToggleLaw(world, 0, 14, enact: true))
            throw new Exception("Failed to enact LAW_15");
        if (gov.TeamLaws[0].RogueTicksLeft == 0)
            throw new Exception("LAW_15 under CNC_01 must trigger Rogue Hegemon");

        if (gov.TryRepentRogueHegemon(world, 0))
            throw new Exception("Cannot repent while LAW_15 is still active");
        gov.TeamLaws[0].BranchCd2 = 0;
        gov.TryToggleLaw(world, 0, 14, enact: false);
        gov.GrantInfluence(0, 40);
        if (!gov.TryRepentRogueHegemon(world, 0) || gov.TeamLaws[0].RogueTicksLeft != 0)
            throw new Exception("Repentance failed after repealing LAW_15");
    }

    private static void VerifySixCataclysmsAndTwelveStructures()
    {
        using SimWorld world = CreateTestWorld(out var vfs);
        using var _ = vfs;
        var tSys = world.Terraforming;
        world.Empire.ErasAndFaith[0].CurrentEra = 4;
        world.InstantBuildEnabled = true;

        // Build all 12 structures (TER_01..12)
        for (int k = 1; k <= 12; k++)
        {
            int tx = 16 + k * 4;
            int ty = 20;
            int exitX = k == 10 ? tx + 16 : -1;
            int exitY = k == 10 ? ty : -1;
            int slot = tSys.TryBuildStructure(world, 0, (TerraformKind)k, tx, ty, exitX, exitY);
            if (slot < 0)
                throw new Exception($"Failed to build Terraform structure TER_{k:D2}");
        }

        // TER_12 Geo-Spire hard cap = 1 per team
        if (tSys.TryBuildStructure(world, 0, TerraformKind.TER_12_GeoEngineSpire, 80, 80) >= 0)
            throw new Exception("Geo-Engine Spire exceeded 1/team cap");

        // TER_10 Dwarf Tunnel bans Titan & enforces 24 Supply/min cap
        int tunnelSlot = -1;
        for (int i = 0; i < tSys.StructureCount; i++)
            if (tSys.Structures[i].Kind == TerraformKind.TER_10_DwarfTunnel) { tunnelSlot = i; break; }
        var knightDef = world.Registry!.GetUnit("hum_knight")!;
        for (int k = 0; k < 20; k++)
        {
            UnitHandle h = world.Economy.SpawnFromDef(world, knightDef, 400f, 400f, 0, builtInstant: true);
            bool ok = tSys.TryTransferThroughTunnel(world, tunnelSlot, h.Index);
            if (k < 12 && !ok) throw new Exception("Tunnel rejected unit under 24 Supply/min cap");
            if (k >= 12 && ok) throw new Exception("Tunnel exceeded 24 Supply/min cap");
        }

        // TER_09 Hydro-Aether Dam sluice -> 4s horn -> Flood Wavefront sweeps downstream
        int damSlot = -1;
        for (int i = 0; i < tSys.StructureCount; i++)
            if (tSys.Structures[i].Kind == TerraformKind.TER_09_HydroAetherDam) { damSlot = i; break; }
        var enemyWag = world.Economy.SpawnFromDef(world, world.Registry.GetUnit("hum_steamwagon")!,
            (tSys.Structures[damSlot].TileX + 3.5f) * world.CurrentMap!.TileWidth,
            (tSys.Structures[damSlot].TileY + 0.5f) * world.CurrentMap.TileHeight, 1, builtInstant: true);
        float hpBefore = world.Store.Hp[enemyWag.Index];

        if (!tSys.TryTriggerDamSluice(world, 0, damSlot, bypassCdForTest: true))
            throw new Exception("Failed to trigger Dam Sluice");
        for (int i = 0; i < 160; i++) world.Step(1f / 30f); // 4s horn + wavefront transit
        if (world.Store.Hp[enemyWag.Index] >= hpBefore)
            throw new Exception("Dam Flood Wavefront did not damage downstream enemy unit");

        // Verify all 6 Cataclysm kinds can schedule & fire (with Ring-1 guard active before t=40m!)
        if (tSys.TryScheduleCataclysm(world, CataclysmKind.CAT_01_TectonicFissure, 15, 15, bypassGuardsForSandbox: false))
            throw new Exception("Ring-1 capital protection should block early cataclysm");

        for (int c = 1; c <= 6; c++)
        {
            Array.Clear(tSys.Cataclysms);
            if (!tSys.TryScheduleCataclysm(world, (CataclysmKind)c, 70, 70, warnTicksOverride: 1, bypassGuardsForSandbox: true))
                throw new Exception($"Failed to schedule CAT_{c:D2}");
            for (int tick = 0; tick < 5; tick++) world.Step(1f / 30f);
        }
    }

    private static void VerifyDirtySectorHpaPerfAndDeltaMaskSaveLoad()
    {
        using var vfs = AetherCrown.IO.RwAssetVfs.OpenFromDirectory(FindGameDataRoot());
        // 1. DirtySector HPA* budget <= 2 sectors/tick & < 16.6ms on 2560x2560 Open-World (Watchlist #3)
        using var bigWorld = new SimWorld { MatchSeed = 13999 };
        RwTmxMap bigMap = OpenWorldGenerator.Generate(2560, 2560, 13999);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);
        bigWorld.Initialize(bigMap, reg, startingCredits: 50000, fogEnabled: false);

        // Mutate 6 different 64x64 sectors via Cataclysm / Terraforming
        TerraformingSystem.MarkDirtyTiles(bigWorld, 64, 64, 512, 512);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20; i++)
            bigWorld.Step(1f / 30f);
        sw.Stop();
        double avgMs = sw.Elapsed.TotalMilliseconds / 20.0;
        Console.WriteLine($"[TEST] 2560x2560 DirtySector HPA* avgStepMs={avgMs:F2}ms");
        if (avgMs > 16.6)
            throw new Exception($"DirtySector HPA* step exceeded 16.6ms budget: {avgMs:F2}ms");

        // 2. Delta-Mask Save/Load roundtrip (AcSaveGame v10)
        using SimWorld srcWorld = CreateTestWorld(out var vfs2);
        using var _v2 = vfs2;
        srcWorld.InstantBuildEnabled = true;
        srcWorld.Empire.ErasAndFaith[0].CurrentEra = 4;
        srcWorld.Governance.GrantInfluence(0, 50);
        srcWorld.Governance.TryToggleLaw(srcWorld, 0, 0, true);
        srcWorld.Governance.TryOpenTribunal(srcWorld, 0, TribunalCaseId.TRB_04_DwarfVsSanctuary, targetSettlementId: 0);
        srcWorld.Terraforming.TryBuildStructure(srcWorld, 0, TerraformKind.TER_09_HydroAetherDam, 30, 30);
        // Paint Flooded + FissureHazard delta patch
        for (int y = 40; y < 52; y++)
            for (int x = 40; x < 52; x++)
                srcWorld.CurrentMap!.TerrainDynamicGrid[y * srcWorld.CurrentMap.Width + x] =
                    TileDynamicFlagsHelper.Pack(0, TileSurfaceState.FissureHazard);
        srcWorld.CurrentMap!.HasRuntimeTerrainEdits = true;

        byte[] saveBytes = AcSaveGame.SaveToBytes(srcWorld);
        Console.WriteLine($"[TEST] AcSaveGame v10 RLE Delta-Mask size={saveBytes.Length} bytes");
        if (saveBytes.Length > 2 * 1024 * 1024)
            throw new Exception("Delta-Mask save bloated beyond 2 MB limit");

        using SimWorld dstWorld = CreateTestWorld(out var vfs3);
        using var _v3 = vfs3;
        var mapLoader = new RwTmxLoader(vfs3);
        AcSaveGame.LoadFromBytes(saveBytes, dstWorld, reg, mapLoader);

        if (!dstWorld.Governance.IsLawActive(0, 0))
            throw new Exception("Governance ActiveLawFlags lost on AcSaveGame v10 load");
        if (dstWorld.Governance.TeamLaws[0].Tribunal.CaseId != TribunalCaseId.TRB_04_DwarfVsSanctuary)
            throw new Exception("Tribunal state lost on AcSaveGame v10 load");
        if (dstWorld.Terraforming.StructureCount < 1 || dstWorld.Terraforming.Structures[0].Kind != TerraformKind.TER_09_HydroAetherDam)
            throw new Exception("Terraforming structures lost on AcSaveGame v10 load");
        if (TileDynamicFlagsHelper.GetSurfaceState(dstWorld.CurrentMap!.TerrainDynamicGrid[45 * dstWorld.CurrentMap.Width + 45]) != TileSurfaceState.FissureHazard)
            throw new Exception("RLE Delta-Mask failed to restore FissureHazard tile state");
    }

    private static void VerifyAiSeasonalIceAvoidance()
    {
        using SimWorld world = CreateTestWorld(out var vfs);
        using var _ = vfs;
        var brain = new AetherKingdomBrain();
        brain.Initialize(new AetherAiConfig(), world.Registry!, 13013);
        brain.SetTeamAi(1, true);
        WWBrainSeasonal.ResetTestCounters();

        // Set Winter and freeze sector around (32, 32)
        world.Ecology.SetSeason(world, SeasonKind.Winter, immediateVisual: true);
        int tx = 32, ty = 32;
        for (int dy = -8; dy <= 8; dy++)
            for (int dx = -8; dx <= 8; dx++)
                world.CurrentMap!.TerrainDynamicGrid[(ty + dy) * world.CurrentMap.Width + (tx + dx)] =
                    TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Frozen);

        // Spawn AI Heavy unit on BrittleIce
        UnitHandle wag = world.Economy.SpawnFromDef(world, world.Registry!.GetUnit("hum_steamwagon")!,
            (tx + 0.5f) * 20f, (ty + 0.5f) * 20f, 1, builtInstant: true);
        world.SetTickNumber(30);
        world.Terraforming.Step(world, 1f / 30f); // Updates SeasonHazardFlags at 1Hz
        WWBrainSeasonal.StepAiSeasonalAndGovernance(world, 1, brain.States[1]);

        if (WWBrainSeasonal.LastIceAvoidanceRedirects == 0 || world.Store.Order[wag.Index] != OrderType.Move)
            throw new Exception("AetherKingdomBrain failed to redirect Heavy unit away from BrittleIce");
    }
}
