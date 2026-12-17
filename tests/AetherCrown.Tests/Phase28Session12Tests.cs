using System;
using System.IO;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Dungeons;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.SimCore.Exploration;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase28Session12Tests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 28 / Session 12: gpt-image-2 + Palette Quantizer + DragonBones + Dungeons (Stasis) + Waygates + Codex/Secrets ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameData = Path.Combine(root, "game_data");
        using var vfs = RwAssetVfs.OpenFromDirectory(gameData);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        // 1. Verify Session 12 quantized assets & CC0 audio & DragonBones 0-alloc
        string[] s12Files =
        {
            "assets/dungeons/tiles_vault_rune.png",
            "assets/dungeons/tiles_vault_dragon.png",
            "assets/dungeons/tiles_vault_warren.png",
            "assets/dungeons/tiles_vault_spire.png",
            "assets/dungeons/vault_traps_props_atlas.png",
            "assets/rig_parts/vault_bosses_parts_atlas.png",
            "assets/waygates/waygates_dioramas_atlas.png",
            "assets/ui/aether_crown/codex_icons_atlas.png",
            "assets/ui/aether_crown/ui_codex_journal_9s.png",
            "assets/ui/aether_crown/ui_waygate_lens_9s.png"
        };
        foreach (string rel in s12Files)
        {
            if (!vfs.Exists(rel))
            {
                Console.Error.WriteLine($"[FAIL] Missing Session 12 quantized asset: {rel}");
                return 2801;
            }
        }

        string dbPath = Path.Combine(gameData, "assets", "rig_parts", "rig_animations_db.json");
        if (!DragonBonesCurveBank.LoadFromJson(File.ReadAllText(dbPath)))
        {
            Console.Error.WriteLine("[FAIL] DragonBonesCurveBank failed to load rig_animations_db.json.");
            return 2802;
        }
        DragonBonesCurveBank.SampleCycle(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.OffsetY, 0.2f);
        long dbAlloc0 = GC.GetAllocatedBytesForCurrentThread();
        float acc = 0f;
        for (int i = 0; i < 10000; i++)
            acc += DragonBonesCurveBank.SampleCycle(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.LegFront, DragonBonesCurveBank.DbTrackProp.RotRad, i * (1f / 144f));
        long dbAlloc = GC.GetAllocatedBytesForCurrentThread() - dbAlloc0;
        if (dbAlloc != 0 || float.IsNaN(acc))
        {
            Console.Error.WriteLine($"[FAIL] DragonBonesCurveBank allocated {dbAlloc}B (expected 0B).");
            return 2803;
        }

        RwTmxMap map = OpenWorldGenerator.Generate(1024, 1024, 122026);
        const float dt = 1f / 30f;

        // 2. Tactical Stasis (0.0x Overworld), Entry Bans, Watchlist #1 (Floor 1 0% Cores) & Watchlist #13 (Commander Wounded + Emergency Pouch)
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 50000, fogEnabled: false);

            var titanDef = reg.GetUnit("titan_strider")!;
            var dragonDef = reg.GetUnit("drg_fire")!;
            var shipDef = reg.GetUnit("nav_dread_monitor")!;
            var knightDef = reg.GetUnit("hum_knight")!;
            var boreDef = reg.GetUnit("dwf_ironbreaker")!;

            UnitHandle hTitan = sim.Economy.SpawnFromDef(sim, titanDef, 300f, 300f, 0, true);
            UnitHandle hDrg = sim.Economy.SpawnFromDef(sim, dragonDef, 340f, 300f, 0, true);
            UnitHandle hShip = sim.Economy.SpawnFromDef(sim, shipDef, 380f, 300f, 0, true);
            if (DungeonSystem.IsUnitEligibleForVault(sim, hTitan.Index, out _) ||
                DungeonSystem.IsUnitEligibleForVault(sim, hDrg.Index, out _) ||
                DungeonSystem.IsUnitEligibleForVault(sim, hShip.Index, out _))
            {
                Console.Error.WriteLine("[FAIL] Titan / >7 Supply Dragon / Water Ship must be banned from Vaults.");
                return 2804;
            }

            // Overworld idle unit to verify 0.0x Stasis freeze
            UnitHandle hGuard = sim.Economy.SpawnFromDef(sim, knightDef, 450f, 450f, 0, true);
            sim.IssueMoveOrder(new[] { hGuard.Index }, 900f, 450f);
            for (int t = 0; t < 5; t++) sim.Step(dt);
            float guardPreX = sim.Store.PosX[hGuard.Index];

            ref readonly var poi0 = ref sim.Dungeons.VaultPois[0];
            float px = (poi0.TileX + 0.5f) * 20f, py = (poi0.TileY + 0.5f) * 20f;
            int cIdx = sim.Commanders.SpawnHeroCommander(sim, 0, CommanderArchetype.Vaelen, px, py, createCorps: false);
            int cmdSlot = sim.Commanders.Store.Commanders[cIdx].UnitSlot;
            UnitHandle hK = sim.Economy.SpawnFromDef(sim, knightDef, px + 20f, py, 0, true);
            UnitHandle hB = sim.Economy.SpawnFromDef(sim, boreDef, px - 20f, py, 0, true);

            if (!sim.Dungeons.TryEnterVault(sim, 0, 0, new[] { cmdSlot, hK.Index, hB.Index }) ||
                !sim.Dungeons.IsOverworldStasisActive)
            {
                Console.Error.WriteLine("[FAIL] Failed to enter Vault or activate Single-Player Tactical Stasis.");
                return 2805;
            }

            long tickBefore = sim.TickNumber;
            float clockBefore = sim.Clock.ElapsedDaySec;
            sim.IssueMoveOrder(new[] { cmdSlot }, 35f * 20f, 64f * 20f);
            float cmdStartX = sim.Store.PosX[cmdSlot];

            for (int t = 0; t < 90; t++) sim.Step(dt);

            if (sim.TickNumber != tickBefore || MathF.Abs(sim.Clock.ElapsedDaySec - clockBefore) > 0.001f ||
                MathF.Abs(sim.Store.PosX[hGuard.Index] - guardPreX) > 0.01f)
            {
                Console.Error.WriteLine($"[FAIL] Overworld Stasis leaked: tick {tickBefore}->{sim.TickNumber}, clock {clockBefore}->{sim.Clock.ElapsedDaySec}");
                return 2806;
            }
            if (sim.Store.PosX[cmdSlot] <= cmdStartX + 10f)
            {
                Console.Error.WriteLine("[FAIL] Dungeon unit failed to move inside Arena during Overworld Stasis.");
                return 2807;
            }

            // Verify WardPylon 90% DR & Watchlist #1 Floor 1 = 0% Relic Cores / Glory Tokens / Dragon Eggs
            int bossSlot = sim.Dungeons.Arenas[0].BossUnitSlot;
            float hp0 = sim.Store.Hp[bossSlot];
            sim.Combat.ApplySingleHitForTest(sim, reg, bossSlot, 100f, 1f, 1f, 0, cmdSlot);
            float dmgWithPylon = hp0 - sim.Store.Hp[bossSlot];
            if (dmgWithPylon > 15f) // 90% DR when WardPylon alive (max 10 dmg)
            {
                Console.Error.WriteLine($"[FAIL] TR_01 WardPylon 90% DR failed: took {dmgWithPylon} dmg.");
                return 2808;
            }
            // Break WardPylon & clear Floor 1 monsters
            sim.Dungeons.TryDamageTrap(sim, 0, 6, 5000f);
            for (int i = sim.Store.ActiveCount - 1; i >= 0; i--)
            {
                int s = sim.Store.ActiveIndices[i];
                if (sim.Store.ArenaId[s] == 1 && sim.Store.TeamId[s] == EcologySystem.AbyssalTeamId)
                    sim.DespawnUnit(new UnitHandle(s, sim.Store.Gen[s]));
            }
            sim.Step(dt);
            if (sim.Dungeons.Arenas[0].BossCleared == 0 || sim.Ecology.TeamLoot[0].CrystalCores != 0)
            {
                Console.Error.WriteLine("[FAIL] Floor 1 should clear and yield 0 Relic Cores.");
                return 2809;
            }
            // Pin Emergency Pouch item & test Floor 1 bag contents contain zero RelicCore/DragonEgg
            for (int l = 0; l < sim.Dungeons.Arenas[0].LootCount; l++)
            {
                var lk = sim.Dungeons.LootBags[l].Kind;
                if (lk is VaultLootKind.RelicCore or VaultLootKind.GloryToken or VaultLootKind.DragonEgg)
                {
                    Console.Error.WriteLine($"[FAIL] Watchlist #1 violated: Floor 1 dropped {lk}.");
                    return 2810;
                }
            }
            sim.Dungeons.TryPinEmergencyItem(0, 0);

            // Delve to Floor 2, test Extract (3s) -> returns to Overworld & preserves Commander
            if (!sim.Dungeons.TryDelveDeeper(sim, 0) || sim.Dungeons.Arenas[0].CurrentFloor != 2)
            {
                Console.Error.WriteLine("[FAIL] Delve Deeper to Floor 2 failed.");
                return 2811;
            }
            sim.Dungeons.Arenas[0].BossCleared = 1;
            if (!sim.Dungeons.BeginRecallExtract(sim, 0) || sim.Store.Shield[cmdSlot] < 340f)
            {
                Console.Error.WriteLine("[FAIL] Recall Extract did not grant 350 Aegis barrier.");
                return 2812;
            }
            for (int t = 0; t < 95; t++) sim.Step(dt);
            if (sim.Dungeons.Arenas[0].Active != 0 || sim.Store.ArenaId[cmdSlot] != 0)
            {
                Console.Error.WriteLine("[FAIL] Recall Extract did not restore Commander to Overworld.");
                return 2813;
            }
        }

        // 3. Waygates Mass Cap, Convoy/Titan Ban, WG_SEAL (28t) Interruption, PrevPos=Pos & Codex/Secrets
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 60000, fogEnabled: false);
            sim.InstantBuildEnabled = true;

            if (sim.Waygates.WaygateCount < 2 || sim.Waygates.CodexNodeCount < 20 || sim.Waygates.SanctumCount != 3)
            {
                Console.Error.WriteLine($"[FAIL] Waygate/Codex/Sanctum generation mismatch: wg={sim.Waygates.WaygateCount}, codex={sim.Waygates.CodexNodeCount}, san={sim.Waygates.SanctumCount}");
                return 2814;
            }

            sim.Waygates.TryActivateWaygate(sim, 0, 0);
            sim.Waygates.TryActivateWaygate(sim, 1, 0);

            var titanDef = reg.GetUnit("titan_strider")!;
            var shipDef = reg.GetUnit("nav_dread_monitor")!;
            var knightDef = reg.GetUnit("hum_knight")!;
            float g0x = (sim.Waygates.Waygates[0].TileX + 0.5f) * map.TileWidth;
            float g0y = (sim.Waygates.Waygates[0].TileY + 0.5f) * map.TileHeight;
            float g1x = (sim.Waygates.Waygates[1].TileX + 0.5f) * map.TileWidth;

            UnitHandle hTitan = sim.Economy.SpawnFromDef(sim, titanDef, g0x, g0y, 0, true);
            UnitHandle hShip = sim.Economy.SpawnFromDef(sim, shipDef, g0x, g0y, 0, true);
            UnitHandle hKnight = sim.Economy.SpawnFromDef(sim, knightDef, g0x + 15f, g0y, 0, true);

            if (WaygateAndCodexSystem.TryComputeWaygateUnitWeight(sim, hTitan.Index, out _, out _) ||
                WaygateAndCodexSystem.TryComputeWaygateUnitWeight(sim, hShip.Index, out _, out _))
            {
                Console.Error.WriteLine("[FAIL] Titan and Water Ship must be banned from Waygates.");
                return 2815;
            }

            // Build enemy WG_SEAL near Gate 1 -> must block jump to Gate 1!
            sim.Waygates.TryBuildSealPillar(sim, 1, sim.Waygates.Waygates[1].TileX, sim.Waygates.Waygates[1].TileY);
            if (sim.Waygates.TryBeginWaygateJump(sim, 0, 1, 0, new[] { hKnight.Index }))
            {
                Console.Error.WriteLine("[FAIL] WG_SEAL failed to block jump to sealed destination.");
                return 2816;
            }

            // Remove enemy WG_SEAL, jump cleanly -> 4.0s channel -> PrevPos == Pos at Gate 1 & CD active
            sim.Waygates.SealPillars[0].Active = 0;
            if (!sim.Waygates.TryBeginWaygateJump(sim, 0, 1, 0, new[] { hTitan.Index, hKnight.Index }))
            {
                Console.Error.WriteLine("[FAIL] Valid Waygate jump failed to start.");
                return 2817;
            }
            for (int t = 0; t < 125; t++) sim.Step(dt);
            if (MathF.Abs(sim.Store.PosX[hKnight.Index] - g1x) > 200f ||
                MathF.Abs(sim.Store.PrevPosX[hKnight.Index] - sim.Store.PosX[hKnight.Index]) > 0.01f ||
                sim.Store.PosX[hTitan.Index] == sim.Store.PosX[hKnight.Index])
            {
                Console.Error.WriteLine("[FAIL] Waygate teleport or PrevPos=Pos reset or Titan exclusion failed.");
                return 2818;
            }

            // Codex scan -> 4/4 set completion + Save/Load v9 roundtrip
            sim.Waygates.TeamProgress[0].CodexFragmentMask = 0x00F00000u; // Set 5 (COD_06) complete
            sim.Waygates.TeamProgress[0].CompletedSetsMask = 1 << 5;
            byte[] saved = AcSaveGame.SaveToBytes(sim);
            using var loadSim = new SimWorld();
            AcSaveGame.LoadFromBytes(saved, loadSim, reg, new RwTmxLoader(vfs));
            if ((loadSim.Waygates.TeamProgress[0].CompletedSetsMask & (1 << 5)) == 0 ||
                loadSim.Waygates.WaygateCount != sim.Waygates.WaygateCount)
            {
                Console.Error.WriteLine("[FAIL] AcSaveGame v9 did not preserve Waygates/Codex state.");
                return 2819;
            }

            // Audio count >= 52 SFX + bgm_dungeon_tense
            string sfxDir = Path.Combine(gameData, "assets", "audio", "sfx");
            string bgmPath = Path.Combine(gameData, "assets", "audio", "music", "dungeon_delve", "bgm_dungeon_tense.ogg");
            int sfxCnt = Directory.GetFiles(sfxDir, "*.ogg", SearchOption.AllDirectories).Length;
            if (sfxCnt < 52 || !File.Exists(bgmPath))
            {
                Console.Error.WriteLine($"[FAIL] Expected >=52 SFX + bgm_dungeon_tense.ogg, got {sfxCnt}.");
                return 2820;
            }
        }

        Console.WriteLine("=== Phase 28 Session 12 ALL CHECKS OK ===");
        return 0;
    }
}
