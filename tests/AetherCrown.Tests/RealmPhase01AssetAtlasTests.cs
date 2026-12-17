using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;

namespace AetherCrown.Tests;

internal static class RealmPhase01AssetAtlasTests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase Realm-01 Tests (Assets VFS, RealmMasterCatalog & RealmSpriteAtlasPacker) ---");
        var sw = Stopwatch.StartNew();

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        var bridge = new RealmVfsBridge(vfs);

        // 1. Verify exact VFS asset counts in game_data/assets/realm_pack/
        List<string> allPngs = bridge.EnumerateAllFiles(".png").ToList();
        List<string> allJsons = bridge.EnumerateAllFiles(".json").ToList();
        List<string> worldPngs = bridge.EnumerateWorldFiles("", ".png").ToList();
        List<string> worldJsons = bridge.EnumerateWorldFiles("", ".json").ToList();
        List<string> charPngs = bridge.EnumerateCharacterFiles("", ".png").ToList();
        List<string> charJsons = bridge.EnumerateCharacterFiles("", ".json").ToList();

        if (worldPngs.Count != 753 || worldJsons.Count != 184)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: world expected 753 PNG + 184 JSON, got {worldPngs.Count} PNG + {worldJsons.Count} JSON");
            return 1;
        }
        if (charPngs.Count < 1530 || charJsons.Count != 646)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: characters expected >=1530 PNG + 646 JSON, got {charPngs.Count} PNG + {charJsons.Count} JSON");
            return 1;
        }
        if (allPngs.Count < 2281 || allJsons.Count != 831)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: total expected >=2281 PNG + 831 JSON, got {allPngs.Count} PNG + {allJsons.Count} JSON");
            return 1;
        }
        if (!bridge.ExistsRoot("manifest.json"))
        {
            Console.Error.WriteLine("[FAIL] Realm-01: missing assets/realm_pack/manifest.json in VFS");
            return 1;
        }

        // Verify no stray .import or .uid files were copied into game_data/assets/realm_pack/
        int strayImportUid = bridge.EnumerateAllFiles(".import").Count() + bridge.EnumerateAllFiles(".uid").Count();
        if (strayImportUid != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: found {strayImportUid} stray .import/.uid files in realm_pack/");
            return 1;
        }

        // 2. Load RealmMasterCatalog (0 errors, 100% preloaded)
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);
        if (!catalog.IsLoaded)
        {
            Console.Error.WriteLine("[FAIL] Realm-01: catalog.IsLoaded is false");
            return 1;
        }

        if (catalog.AllClasses.Length != 5)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 5 classes, got {catalog.AllClasses.Length}");
            return 1;
        }
        if (catalog.PartCountsBySlot[(int)CharacterPartSlot.Leg] != 81 ||
            catalog.PartCountsBySlot[(int)CharacterPartSlot.Body] != 81 ||
            catalog.PartCountsBySlot[(int)CharacterPartSlot.Head] != 84 ||
            catalog.PartCountsBySlot[(int)CharacterPartSlot.Hat] != 67)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: unexpected part counts: leg={catalog.PartCountsBySlot[0]} body={catalog.PartCountsBySlot[1]} head={catalog.PartCountsBySlot[2]} hat={catalog.PartCountsBySlot[3]}");
            return 1;
        }
        if (catalog.AllSkins.Length != 26 || catalog.LoadedSkinPartMetaCount == 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 26 skins with preloaded part metas, got skins={catalog.AllSkins.Length} metas={catalog.LoadedSkinPartMetaCount}");
            return 1;
        }
        if (catalog.AllWeapons.Length != 43 || catalog.AllSplashes.Length != 5)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 43 weapons + 5 splashes, got {catalog.AllWeapons.Length} + {catalog.AllSplashes.Length}");
            return 1;
        }
        if (catalog.AllClassSkills.Length != 48 || catalog.AllClanSkills.Length != 8)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 48 class skills + 8 clan skills, got {catalog.AllClassSkills.Length} + {catalog.AllClanSkills.Length}");
            return 1;
        }
        if (catalog.AllBuffs.Length != 29)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 29 buffs, got {catalog.AllBuffs.Length}");
            return 1;
        }
        if (catalog.AllDEffects.Length != catalog.EffectsCatalog.DEffectIds.Count || catalog.AllDEffects.Length < 290 ||
            catalog.AllHieuungs.Length != catalog.EffectsCatalog.HieuungIds.Count || catalog.AllHieuungs.Length != 4)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: d_effect/hieuung mismatch: d={catalog.AllDEffects.Length} h={catalog.AllHieuungs.Length}");
            return 1;
        }
        if (catalog.AllMounts.Length != 9 || catalog.AllDragons.Length != 1 || catalog.AllThanThus.Length != 5)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 9 mounts + 1 dragon + 5 thanThu, got {catalog.AllMounts.Length}/{catalog.AllDragons.Length}/{catalog.AllThanThus.Length}");
            return 1;
        }
        if (catalog.AllPets.Length != 42 || catalog.AllIconSheets.Length != 4)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 42 pets + 4 icon sheets, got {catalog.AllPets.Length}/{catalog.AllIconSheets.Length}");
            return 1;
        }
        if (catalog.AllMapIndexEntries.Length != 121 || catalog.AllTilesets.Length != 17 || catalog.AllBackgrounds.Length != 24)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 121 maps + 17 tilesets + 24 bgs, got {catalog.AllMapIndexEntries.Length}/{catalog.AllTilesets.Length}/{catalog.AllBackgrounds.Length}");
            return 1;
        }
        if (catalog.AllProps.Length != 363 || catalog.AllWeatherPresets.Length != 5)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 363 props + 5 weather presets, got {catalog.AllProps.Length}/{catalog.AllWeatherPresets.Length}");
            return 1;
        }
        if (catalog.AllMonsters.Length != 220 || catalog.BossMonsterIds.Length != 36 || catalog.AllNpcs.Length != 86)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: expected 220 monsters (36 bosses) + 86 npcs, got {catalog.AllMonsters.Length} ({catalog.BossMonsterIds.Length} bosses) + {catalog.AllNpcs.Length} npcs");
            return 1;
        }

        // Verify O(1) flat lookups & gender tables
        for (int c = 0; c < 5; c++)
        {
            CharacterClassDef cd = catalog.GetClassDef(c);
            if (cd.Id != c || catalog.GetWeapon(c, cd.DefaultWeaponStyle) == null || catalog.GetSplash(c) == null)
            {
                Console.Error.WriteLine($"[FAIL] Realm-01: class {c} flat lookup failed");
                return 1;
            }
            if (catalog.GetPart(CharacterPartSlot.Head, cd.DefaultMale.HeadId) == null ||
                catalog.GetPart(CharacterPartSlot.Body, cd.DefaultFemale.BodyId) == null ||
                catalog.GetPart(CharacterPartSlot.Leg, cd.DefaultMale.LegId) == null)
            {
                Console.Error.WriteLine($"[FAIL] Realm-01: class {c} default parts missing");
                return 1;
            }
        }
        if (catalog.GetNpc(-104) == null || catalog.GetMonster(0) == null || catalog.GetProp(0) == null ||
            catalog.GetClassSkill((int)ClassId.KiemKhach, 0) == null || catalog.GetClanSkill(0) == null)
        {
            Console.Error.WriteLine("[FAIL] Realm-01: O(1) entity/skill lookup returned null");
            return 1;
        }
        if (catalog.PartIdsBySlotAndGender[(int)CharacterPartSlot.Body][(int)CharacterGender.Male].Length == 0 ||
            catalog.PartIdsBySlotAndGender[(int)CharacterPartSlot.Body][(int)CharacterGender.Female].Length == 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-01: empty gender filter tables for body slot");
            return 1;
        }

        // Verify async VFS bridge works
        string asyncManifest = bridge.ReadRootTextAsync("manifest.json").GetAwaiter().GetResult();
        if (!asyncManifest.Contains("realm_pack", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("[FAIL] Realm-01: async VFS read of manifest.json failed");
            return 1;
        }

        // 3. Verify RealmSpriteAtlasPacker against ALL real MultiMesh PNG dimensions on disk
        var multiMeshPngs = new List<string>(allPngs.Count);
        var dims = new List<(byte[]? Rgba, int Width, int Height)>(allPngs.Count);
        int tilePngCount = 0;
        int bgPngCount = 0;

        foreach (string pngPath in allPngs)
        {
            if (pngPath.StartsWith("assets/realm_pack/world/maps/tiles/", StringComparison.OrdinalIgnoreCase))
            {
                tilePngCount++;
                continue;
            }
            if (pngPath.StartsWith("assets/realm_pack/world/maps/bg/", StringComparison.OrdinalIgnoreCase))
            {
                bgPngCount++;
                continue;
            }

            byte[] bytes = vfs.ReadAllBytes(pngPath);
            if (!RealmSpriteAtlasPacker.TryReadPngDimensions(bytes, out int w, out int h))
            {
                Console.Error.WriteLine($"[FAIL] Realm-01: invalid PNG header at {pngPath}");
                return 1;
            }
            multiMeshPngs.Add(pngPath);
            dims.Add((null, w, h));
        }

        var packer = new RealmSpriteAtlasPacker(RealmSpriteAtlasPacker.DefaultPageSize, RealmSpriteAtlasPacker.DefaultPadding, allocatePixels: false);
        int[] handles = packer.PackBatchSorted(dims);

        if (packer.DroppedCount != 0 || packer.PackedCount != multiMeshPngs.Count)
        {
            Console.Error.WriteLine($"[FAIL] Realm-01: packer dropped={packer.DroppedCount} packed={packer.PackedCount}/{multiMeshPngs.Count}");
            return 1;
        }

        // Check every handle valid + zero overlapping rects on every page (including 1px padding box)
        var pageRects = new List<RealmAtlasRect>[packer.PackedPages];
        for (int p = 0; p < packer.PackedPages; p++) pageRects[p] = new List<RealmAtlasRect>(512);

        for (int i = 0; i < handles.Length; i++)
        {
            int h = handles[i];
            if (h < 0 || h >= packer.PackedCount)
            {
                Console.Error.WriteLine($"[FAIL] Realm-01: invalid TextureHandle {h} for {multiMeshPngs[i]}");
                return 1;
            }
            ref readonly RealmAtlasRect r = ref packer.GetRectRef(h);
            if (!r.IsValid || r.W != dims[i].Width || r.H != dims[i].Height)
            {
                Console.Error.WriteLine($"[FAIL] Realm-01: rect mismatch for {multiMeshPngs[i]}");
                return 1;
            }
            if (r.X < packer.Padding || r.Y < packer.Padding ||
                r.X + r.W + packer.Padding > packer.PageSize ||
                r.Y + r.H + packer.Padding > packer.PageSize)
            {
                Console.Error.WriteLine($"[FAIL] Realm-01: rect out of bounds for {multiMeshPngs[i]}: ({r.X},{r.Y},{r.W},{r.H})");
                return 1;
            }
            if (!packer.ResolveSubRegion(h, 0, 0, r.W, r.H, out float page, out float u0, out float v0, out float du, out float dv) ||
                (int)page != r.Page || MathF.Abs(u0 - r.U0) > 1e-6f || MathF.Abs(v0 - r.V0) > 1e-6f ||
                MathF.Abs(du - r.Du) > 1e-6f || MathF.Abs(dv - r.Dv) > 1e-6f)
            {
                Console.Error.WriteLine($"[FAIL] Realm-01: ResolveSubRegion mismatch for handle {h}");
                return 1;
            }
            pageRects[r.Page].Add(r);
        }

        int pad = packer.Padding;
        for (int p = 0; p < pageRects.Length; p++)
        {
            List<RealmAtlasRect> list = pageRects[p];
            for (int a = 0; a < list.Count; a++)
            {
                RealmAtlasRect ra = list[a];
                int ax0 = ra.X - pad, ay0 = ra.Y - pad, ax1 = ra.X + ra.W + pad, ay1 = ra.Y + ra.H + pad;
                for (int b = a + 1; b < list.Count; b++)
                {
                    RealmAtlasRect rb = list[b];
                    int bx0 = rb.X - pad, by0 = rb.Y - pad, bx1 = rb.X + rb.W + pad, by1 = rb.Y + rb.H + pad;
                    if (ax0 < bx1 && ax1 > bx0 && ay0 < by1 && ay1 > by0)
                    {
                        Console.Error.WriteLine($"[FAIL] Realm-01: overlapping padded rects on page {p}: ({ax0},{ay0},{ax1},{ay1}) vs ({bx0},{by0},{bx1},{by1})");
                        return 1;
                    }
                }
            }
        }

        // 4. Verify pixel extrusion & ReleaseAllCpuPixels on a real pixel-allocated packer
        var pixelPacker = new RealmSpriteAtlasPacker(256, 1, allocatePixels: true);
        byte[] sampleRgba = new byte[4 * 4 * 4];
        for (int i = 0; i < sampleRgba.Length; i += 4)
        {
            sampleRgba[i] = 200; sampleRgba[i + 1] = 100; sampleRgba[i + 2] = 50; sampleRgba[i + 3] = 255;
        }
        if (!pixelPacker.TryPack(sampleRgba, 4, 4, out int sampleHandle, out RealmAtlasRect sampleRect))
        {
            Console.Error.WriteLine("[FAIL] Realm-01: pixelPacker failed on 4x4 sprite");
            return 1;
        }
        // Check extruded top-left corner at (sampleRect.X - 1, sampleRect.Y - 1)
        int cornerOff = ((sampleRect.Y - 1) * 256 + (sampleRect.X - 1)) * 4;
        byte[] page0Px = pixelPacker.Pages[0].Pixels;
        if (page0Px[cornerOff] != 200 || page0Px[cornerOff + 1] != 100 || page0Px[cornerOff + 2] != 50 || page0Px[cornerOff + 3] != 255)
        {
            Console.Error.WriteLine("[FAIL] Realm-01: 1px extruded corner padding mismatch");
            return 1;
        }
        pixelPacker.ReleaseAllCpuPixels();
        if (pixelPacker.Pages[0].Pixels.Length != 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-01: ReleaseAllCpuPixels did not release byte[] buffer");
            return 1;
        }

        double vramMb = packer.EstimatedVramBytes / (1024.0 * 1024.0);
        Console.WriteLine($"[PASS] Phase Realm-01: VFS={allPngs.Count} PNG ({worldPngs.Count} world + {charPngs.Count} char) + {allJsons.Count} JSON | Atlas={packer.PackedCount} sprites (+{tilePngCount} tiles, +{bgPngCount} bgs) -> {packer.PackedPages} pages ({packer.PageSize}x{packer.PageSize}, {vramMb:F1} MB VRAM), 0 drops, 0 overlaps in {sw.ElapsedMilliseconds}ms");
        return 0;
    }
}
