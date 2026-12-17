using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.Tests;

internal static partial class RealmPhase08MonstersNpcsTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase Realm-08 Tests (220 Monsters, 36 Bosses, 86 NPCs, 34 Effects, FSM, End-to-End Colony Hunt, 0-Alloc) ===");
        var sw = Stopwatch.StartNew();

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);

        if (catalog.AllMonsters.Length != 220 || catalog.BossMonsterIds.Length != 36 || catalog.AllNpcs.Length != 86)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: Unexpected world catalog counts: monsters={catalog.AllMonsters.Length}, bosses={catalog.BossMonsterIds.Length}, npcs={catalog.AllNpcs.Length}");
            return 8001;
        }

        int r1 = VerifyAllTemplatesQuadEmitAndFacing(vfs, catalog);
        if (r1 != 0) return r1;

        int r2 = VerifySpawnerFourRingsBossesAndNpcs(vfs, catalog);
        if (r2 != 0) return r2;

        int r2b = VerifyRadialProgressionScatterAndBalance(vfs, catalog);
        if (r2b != 0) return r2b;

        int r2c = VerifyCarcassMeatThenBonesLifecycle(vfs, catalog);
        if (r2c != 0) return r2c;

        int r3 = VerifyFsmLeashKnockZHitFlashRespawnAndCung5(catalog);
        if (r3 != 0) return r3;

        int r4 = VerifyEndToEndColonyHuntProgressionAndEclipse(catalog);
        if (r4 != 0) return r4;

        int r5 = VerifyZeroAlloc2000Monsters100Npcs300Ticks(catalog, out double stepMs, out double renderMs, out ulong checksum);
        if (r5 != 0) return r5;

        Console.WriteLine($"[PASS] Phase Realm-08 verified in {sw.ElapsedMilliseconds}ms: 220 monsters + 36 bosses + 86 NPCs + 34 effects quads OK, 4-ring spawn + FSM/Leash/KnockZ/HitFlash/Cung5 OK, 10 Lv1 Citizens -> Lv5+ hunt OK, 2000x300t 0B alloc ({stepMs:F2}ms step, {renderMs:F2}ms emit, hash=0x{checksum:X16}).");
        return 0;
    }

    private static int VerifyAllTemplatesQuadEmitAndFacing(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        var packer = new RealmSpriteAtlasPacker(RealmSpriteAtlasPacker.DefaultPageSize, RealmSpriteAtlasPacker.DefaultPadding, allocatePixels: false);
        var handles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Pack foot shadow + all world monster/effect/npc PNGs using exact file dimensions
        int shadowHandle = -1;
        string shadowPath = RealmVfsBridge.ResolveCharacterPath(catalog.ClassesConfig.ShadowFile);
        if (vfs.Exists(shadowPath))
        {
            byte[] shBytes = vfs.ReadAllBytes(shadowPath);
            if (RealmSpriteAtlasPacker.TryReadPngDimensions(shBytes, out int shW, out int shH) &&
                packer.TryPack(ReadOnlySpan<byte>.Empty, shW, shH, out int sHandle, out _))
            {
                shadowHandle = sHandle;
                handles[shadowPath] = sHandle;
            }
        }

        int worldPngCount = 0;
        for (int i = 0; i < catalog.AllMonsters.Length; i++)
        {
            MonsterTemplate m = catalog.AllMonsters[i];
            if (!string.IsNullOrEmpty(m.SpriteFile))
                TryPackWorldSprite(vfs, packer, handles, "monsters/" + m.SpriteFile, ref worldPngCount);
            if (m.AttachedEffect != null && !string.IsNullOrEmpty(m.AttachedEffect.SpriteFile))
                TryPackWorldSprite(vfs, packer, handles, "monsters/" + m.AttachedEffect.SpriteFile, ref worldPngCount);
        }
        for (int i = 0; i < catalog.AllMonsterEffects.Length; i++)
        {
            MonsterAttachedEffect eff = catalog.AllMonsterEffects[i];
            if (!string.IsNullOrEmpty(eff.SpriteFile))
                TryPackWorldSprite(vfs, packer, handles, "monsters/" + eff.SpriteFile, ref worldPngCount);
        }
        for (int i = 0; i < catalog.AllNpcs.Length; i++)
        {
            NpcTemplate npc = catalog.AllNpcs[i];
            if (!string.IsNullOrEmpty(npc.SpriteFile))
                TryPackWorldSprite(vfs, packer, handles, "npcs/" + npc.SpriteFile, ref worldPngCount);
        }

        if (shadowHandle < 0 || worldPngCount < 240)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: Insufficient packed world sprites: shadow={shadowHandle}, worldPngs={worldPngCount}");
            return 8002;
        }

        var painter = new RealmWorldEntityPainter();
        painter.BindFromAtlas(catalog, packer, rel =>
        {
            string full = RealmVfsBridge.ResolveWorldPath(rel);
            return handles.TryGetValue(full, out int h) ? h : -1;
        }, shadowHandle);

        Span<RealmQuadEmit> quads = stackalloc RealmQuadEmit[64];
        bool checkedParts110 = false;
        bool checkedEff151 = false;
        bool checkedEff152 = false;
        int attachedEffectEmits = 0;

        // 1. All 220 MonsterTemplates must emit valid non-out-of-bounds quads without exceptions
        MonsterState[] states = { MonsterState.Idle, MonsterState.Roam, MonsterState.Chase, MonsterState.Attack };
        for (int i = 0; i < catalog.AllMonsters.Length; i++)
        {
            MonsterTemplate m = catalog.AllMonsters[i];
            for (int st = 0; st < states.Length; st++)
            {
                int qn = 0;
                int n = painter.EmitMonster(m, states[st], animTimeSec: 0.35f, posX: 500f, posY: 600f,
                    knockZ: -6f, facing: 1f, isHitFlashing: true, quads, ref qn);
                if (n <= 0 || qn != n)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-08: Monster id={m.Id} ({m.Name}) emitted {n} quads in state {states[st]}.");
                    return 8003;
                }
                for (int q = 0; q < qn; q++)
                {
                    if (!ValidateQuadBounds(in quads[q], $"Monster {m.Id}")) return 8004;
                    if (quads[q].SlotTag == (byte)RealmQuadSlotTag.WorldMonsterSprite)
                    {
                        if (quads[q].FlipX != 1)
                        {
                            Console.Error.WriteLine($"[FAIL] Realm-08: Monster id={m.Id} facing>0 must set FlipX=1 (native left-facing sheet).");
                            return 8005;
                        }
                        if (quads[q].HitFlash != 1)
                        {
                            Console.Error.WriteLine($"[FAIL] Realm-08: Monster id={m.Id} HitFlash=1 expected.");
                            return 8006;
                        }
                    }
                    else if (quads[q].SlotTag == (byte)RealmQuadSlotTag.WorldMonsterAttachedEffect)
                    {
                        if (quads[q].FlipX != 0)
                        {
                            Console.Error.WriteLine($"[FAIL] Realm-08: AttachedEffect on Monster id={m.Id} must keep FlipX=0.");
                            return 8007;
                        }
                    }
                }
            }

            if (m.Id == 110)
            {
                int qn = 0;
                painter.EmitMonster(m, MonsterState.Idle, 0.25f, 300f, 300f, 0f, -1f, false, quads, ref qn);
                checkedParts110 = qn >= 2;
            }
            if (m.AttachedEffect != null)
            {
                attachedEffectEmits++;
                if (m.Id == 151) checkedEff151 = true;
                if (m.Id == 152) checkedEff152 = true;
            }
        }

        if (!checkedParts110 || !checkedEff151 || !checkedEff152 || attachedEffectEmits == 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: Missing parts/attachedEffect coverage: p110={checkedParts110}, e151={checkedEff151}, e152={checkedEff152}, eff={attachedEffectEmits}");
            return 8008;
        }

        // 2. All 86 NpcTemplates must emit valid non-flipped quads with TickDivisor timing
        for (int i = 0; i < catalog.AllNpcs.Length; i++)
        {
            NpcTemplate npc = catalog.AllNpcs[i];
            int qn = 0;
            int n = painter.EmitNpc(npc, animTimeSec: 0.45f, posX: 400f, posY: 450f, quads, ref qn);
            if (n <= 0)
            {
                Console.Error.WriteLine($"[FAIL] Realm-08: Npc id={npc.Id} ({npc.Name}) emitted {n} quads.");
                return 8009;
            }
            for (int q = 0; q < qn; q++)
            {
                if (!ValidateQuadBounds(in quads[q], $"Npc {npc.Id}")) return 8010;
                if (quads[q].FlipX != 0)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-08: Npc id={npc.Id} must not flipX.");
                    return 8011;
                }
            }
        }

        Console.WriteLine($"  [OK] Quad Emit: 220 monsters + 86 NPCs + {worldPngCount} world PNGs validated (grid + parts ID 110 + attachedEffect IDs 151/152)");
        return 0;
    }

    private static void TryPackWorldSprite(
        RwAssetVfs vfs,
        RealmSpriteAtlasPacker packer,
        Dictionary<string, int> handles,
        string relPath,
        ref int count)
    {
        string full = RealmVfsBridge.ResolveWorldPath(relPath);
        if (handles.ContainsKey(full)) return;
        if (!vfs.Exists(full)) return;
        byte[] bytes = vfs.ReadAllBytes(full);
        if (!RealmSpriteAtlasPacker.TryReadPngDimensions(bytes, out int w, out int h)) return;
        if (packer.TryPack(ReadOnlySpan<byte>.Empty, w, h, out int handle, out _))
        {
            handles[full] = handle;
            count++;
        }
    }

    private static bool ValidateQuadBounds(in RealmQuadEmit q, string tag)
    {
        if (float.IsNaN(q.DestX) || float.IsNaN(q.DestY) || q.Width <= 0f || q.Height <= 0f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: {tag} invalid quad rect w={q.Width}, h={q.Height}");
            return false;
        }
        if (q.U0 < -0.001f || q.V0 < -0.001f || q.Du <= 0f || q.Dv <= 0f || q.U0 + q.Du > 1.001f || q.V0 + q.Dv > 1.001f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: {tag} out-of-bounds UV u0={q.U0}, v0={q.V0}, du={q.Du}, dv={q.Dv}");
            return false;
        }
        return true;
    }

    private static int VerifySpawnerFourRingsBossesAndNpcs(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(160, 160, matchSeed: 2026, vfs: vfs, catalog: catalog);
        using var world = new SimWorld { MatchSeed = 2026 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: 2026, spawnRivalSettlement: false);
        world.WorldEcology.PopulateFromCatalog(world, catalog, useOriginalBossStats: false);

        WorldMonsterStore wms = world.WorldEcology.Monsters;
        WorldNpcStore wns = world.WorldEcology.Npcs;

        var seenMobs = new HashSet<int>();
        var seenBosses = new HashSet<int>();
        float homeX = world.Colony.Settlements.PosX[0];
        float homeY = world.Colony.Settlements.PosY[0];

        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int s = wms.ActiveSlots[i];
            seenMobs.Add(wms.TemplateId[s]);
            if (wms.IsBoss[s] != 0) seenBosses.Add(wms.TemplateId[s]);

            float dx = wms.PosX[s] - homeX;
            float dy = wms.PosY[s] - homeY;
            float dist = MathF.Sqrt(dx * dx + dy * dy);
            if (dist < WorldEcologySpawner.VillageSafeRadiusPx - 1f)
            {
                Console.Error.WriteLine($"[FAIL] Realm-08: Monster tpl={wms.TemplateId[s]} spawned inside village safe radius ({dist:F1}px).");
                return 8012;
            }
        }

        var seenNpcs = new HashSet<int>();
        for (int i = 0; i < wns.ActiveCount; i++)
        {
            int s = wns.ActiveSlots[i];
            seenNpcs.Add(wns.TemplateId[s]);
        }

        if (seenMobs.Count != 220 || seenBosses.Count != 36 || seenNpcs.Count != 86)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: Incomplete spawn coverage mobs={seenMobs.Count}/220, bosses={seenBosses.Count}/36, npcs={seenNpcs.Count}/86");
            return 8013;
        }

        // Verify UseOriginalBossStats toggle on high-HP world boss
        MonsterTemplate? maxBoss = null;
        for (int i = 0; i < catalog.BossMonsterIds.Length; i++)
        {
            MonsterTemplate? b = catalog.GetMonster(catalog.BossMonsterIds[i]);
            if (b != null && (maxBoss == null || (b.BossSpawn?.HpOverride ?? b.MaxHp) > (maxBoss.BossSpawn?.HpOverride ?? maxBoss.MaxHp)))
                maxBoss = b;
        }
        if (maxBoss == null) return 8014;

        WorldMonsterStore.ComputeStats(maxBoss, useOriginalBossStats: false, out _, out double balHp, out _, out _, out _, out _, out _, out _);
        WorldMonsterStore.ComputeStats(maxBoss, useOriginalBossStats: true, out _, out double origHp, out _, out _, out _, out _, out _, out _);
        if (balHp > 1_500_000.0 || origHp <= balHp)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: Boss stats toggle mismatch balHp={balHp}, origHp={origHp}");
            return 8015;
        }

        Console.WriteLine($"  [OK] Spawner 4-Ring: {wms.ActiveCount} monsters ({seenMobs.Count}/220 tpls, {seenBosses.Count}/36 bosses) + {wns.ActiveCount} NPCs ({seenNpcs.Count}/86 tpls), Village safe radius respected, Boss toggle bal={balHp:N0} vs orig={origHp:N0}");
        return 0;
    }

    internal static RwTmxMap CreateFlatMap(int w, int h, int tilePx)
    {
        var map = new RwTmxMap
        {
            CustomDisplayName = "realm08_world_test",
            Width = w,
            Height = h,
            TileWidth = tilePx,
            TileHeight = tilePx,
            TerrainGrid = new TileTerrainFlags[w * h],
            PassabilityGrid = new byte[w * h],
            TerrainDynamicGrid = new byte[w * h],
            BiomeGrid = new byte[w * h],
            TileVariantGrid = new byte[w * h]
        };
        byte mask = (byte)((1 << (int)MovementType.Land) | (1 << (int)MovementType.Hover) | (1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.Air) | (1 << (int)MovementType.Building));
        Array.Fill(map.PassabilityGrid, mask);
        return map;
    }
}
