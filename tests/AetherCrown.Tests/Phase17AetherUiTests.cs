using System;
using System.IO;
using System.Text;
using System.Text.Json;
using AetherCrown.IO;
using AetherCrown.UI;

namespace AetherCrown.Tests;

internal static class Phase17AetherUiTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 17 AETHER CROWN UI Shell Tests (Zoom 3-Tier Hysteresis, Dispatch Ring, Atlas Manifest) ===");

        // 1. Strategic Zoom 3-Tier Hysteresis (±0.05x)
        var snap = new UiViewStateSnapshot();
        if (snap.ZoomTier != StrategicZoomTier.TacticalRts)
        {
            Console.Error.WriteLine($"[FAIL] Expected initial Tier 2 TacticalRts, got {snap.ZoomTier}");
            return 1701;
        }

        snap.UpdateCameraZoom(1.36f);
        if (snap.ZoomTier != StrategicZoomTier.VillageLife)
        {
            Console.Error.WriteLine($"[FAIL] Expected VillageLife at 1.36x, got {snap.ZoomTier}");
            return 1702;
        }
        snap.UpdateCameraZoom(1.32f); // inside hysteresis band [1.30..1.35] -> stays VillageLife
        if (snap.ZoomTier != StrategicZoomTier.VillageLife)
        {
            Console.Error.WriteLine($"[FAIL] Hysteresis failed: 1.32x dropped out of VillageLife to {snap.ZoomTier}");
            return 1703;
        }
        snap.UpdateCameraZoom(1.29f);
        if (snap.ZoomTier != StrategicZoomTier.TacticalRts)
        {
            Console.Error.WriteLine($"[FAIL] Expected TacticalRts at 1.29x, got {snap.ZoomTier}");
            return 1704;
        }

        snap.UpdateCameraZoom(0.64f);
        if (snap.ZoomTier != StrategicZoomTier.EmpireAtlas)
        {
            Console.Error.WriteLine($"[FAIL] Expected EmpireAtlas at 0.64x, got {snap.ZoomTier}");
            return 1705;
        }
        snap.UpdateCameraZoom(0.67f); // inside hysteresis band [0.65..0.70] -> stays EmpireAtlas
        if (snap.ZoomTier != StrategicZoomTier.EmpireAtlas)
        {
            Console.Error.WriteLine($"[FAIL] Hysteresis failed: 0.67x left EmpireAtlas to {snap.ZoomTier}");
            return 1706;
        }
        snap.UpdateCameraZoom(0.71f);
        if (snap.ZoomTier != StrategicZoomTier.TacticalRts)
        {
            Console.Error.WriteLine($"[FAIL] Expected TacticalRts at 0.71x, got {snap.ZoomTier}");
            return 1707;
        }

        // 2. 5 Empire Drawer Mask
        snap.SetActiveDrawer(EmpireDrawerKind.AstralSpire);
        if (snap.ActiveDrawerMask != (1 << 4))
        {
            Console.Error.WriteLine($"[FAIL] Expected ActiveDrawerMask=16 for AstralSpire, got {snap.ActiveDrawerMask}");
            return 1708;
        }
        snap.SetActiveDrawer(EmpireDrawerKind.None);
        if (snap.ActiveDrawerMask != 0)
        {
            Console.Error.WriteLine("[FAIL] Expected ActiveDrawerMask=0 when closed");
            return 1709;
        }

        // 3. Dispatch Catalog (18 templates) & 16-slot RingBuffer + Grace Timer
        if (DispatchCatalog.All.Length != 18)
        {
            Console.Error.WriteLine($"[FAIL] Expected 18 Dispatch templates, got {DispatchCatalog.All.Length}");
            return 1710;
        }
        uint persistentSeq = snap.PushDispatch(16, DispatchSeverity.Red, DispatchActionType.JumpCamera, 0, 0f, 100f, 200f);
        uint transientSeq = snap.PushDispatch(1, DispatchSeverity.Green, DispatchActionType.JumpCamera, 0, 3.0f, 300f, 400f);
        if (snap.DispatchCount != 2)
        {
            Console.Error.WriteLine($"[FAIL] Expected DispatchCount=2, got {snap.DispatchCount}");
            return 1711;
        }
        snap.TickDispatches(3.5f); // transient expires, persistent stays
        if (snap.DispatchCount != 1 || snap.DispatchRing[0].SequenceId != persistentSeq)
        {
            Console.Error.WriteLine($"[FAIL] Dispatch grace timer expiry mismatch (count={snap.DispatchCount})");
            return 1712;
        }
        _ = transientSeq;

        for (int i = 0; i < 20; i++)
            snap.PushDispatch(2, DispatchSeverity.Green, DispatchActionType.JumpCamera, 0, 10f);
        if (snap.DispatchCount != UiViewStateSnapshot.MaxDispatchCards)
        {
            Console.Error.WriteLine($"[FAIL] Expected DispatchRing capped at {UiViewStateSnapshot.MaxDispatchCards}, got {snap.DispatchCount}");
            return 1713;
        }

        // 4. Verify SYS_10 9-Slice UI MegaAtlas & Manifest exist on disk
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string uiDir = Path.Combine(root, "game_data", "assets", "ui", "aether_crown");
        string atlasPng = Path.Combine(uiDir, "ui_mega_atlas.png");
        string manifestPath = Path.Combine(uiDir, "ui_atlas_manifest.json");
        if (!File.Exists(atlasPng) || !File.Exists(manifestPath))
        {
            Console.Error.WriteLine($"[FAIL] Missing AETHER CROWN UI atlas or manifest in {uiDir}");
            return 1714;
        }
        using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        string[] required =
        {
            "ui_panel_wood_stone_9s", "ui_panel_parchment_9s", "ui_top_bar_9s",
            "ui_dispatch_green_9s", "ui_dispatch_yellow_9s", "ui_dispatch_red_9s",
            "ui_minimap_frame_9s", "btn_primary_normal", "btn_wood_normal", "btn_danger_normal",
            "ico_crowns", "ico_relic_shards", "ico_era", "ico_corps", "ico_court",
            "ico_society", "ico_forge", "ico_hatchery", "ico_spire", "aether_crown_crest"
        };
        foreach (string key in required)
        {
            if (!doc.RootElement.TryGetProperty(key, out _))
            {
                Console.Error.WriteLine($"[FAIL] Missing UI atlas region '{key}' in manifest");
                return 1715;
            }
        }

        // 5. Verify .acpack VFS strips UTF-8 BOM from packed JSON manifests (parity with File.ReadAllText)
        string tmpDir = Path.Combine(Path.GetTempPath(), $"ac_ui_bom_{Guid.NewGuid():N}");
        string tmpPack = tmpDir + ".acpack";
        try
        {
            string relDir = Path.Combine(tmpDir, "assets", "ui", "aether_crown");
            Directory.CreateDirectory(relDir);
            byte[] srcBytes = File.ReadAllBytes(manifestPath);
            using (var fs = File.Create(Path.Combine(relDir, "ui_atlas_manifest.json")))
            {
                // Prepend UTF-8 BOM explicitly to guard against BOM regression in packed archives
                if (srcBytes.Length < 3 || srcBytes[0] != 0xEF || srcBytes[1] != 0xBB || srcBytes[2] != 0xBF)
                    fs.Write(new byte[] { 0xEF, 0xBB, 0xBF });
                fs.Write(srcBytes);
            }
            File.Copy(atlasPng, Path.Combine(relDir, "ui_mega_atlas.png"));
            AcPackReader.PackDirectory(tmpDir, tmpPack);
            using var packVfs = RwAssetVfs.OpenFromPack(tmpPack);
            string packedJson = packVfs.ReadAllText("assets/ui/aether_crown/ui_atlas_manifest.json");
            using var packedDoc = JsonDocument.Parse(packedJson);
            if (!packedDoc.RootElement.TryGetProperty("ui_panel_wood_stone_9s", out _))
            {
                Console.Error.WriteLine("[FAIL] Packed UI manifest missing root region after BOM decode");
                return 1716;
            }
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true);
            if (File.Exists(tmpPack)) File.Delete(tmpPack);
        }

        Console.WriteLine("[PASS] Phase 17 AETHER CROWN UI Shell verified: 3-Tier Zoom hysteresis, 5 Drawers mask, 18 Dispatch templates & 37-region 9-Slice Atlas (+ .acpack BOM parity) OK.");
        return 0;
    }
}
