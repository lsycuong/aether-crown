using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.IO;
using AetherCrown.Rendering;
using AetherCrown.UI;

namespace AetherCrown.Tests;

internal static class Phase0Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 00 Tests (Multi-Page RwMegaAtlas + AcUserPaths) ---");

        // 1. RwMegaAtlasPacker: pack > 1,200 cells (standard + multi-frame + hi-res boss > 128px) with zero drops
        var packer = new RwMegaAtlasPacker(allocatePixels: true);
        byte[] smallSprite = new byte[32 * 32 * 4];
        for (int i = 0; i < smallSprite.Length; i += 4)
        {
            smallSprite[i] = 40;
            smallSprite[i + 1] = 220;
            smallSprite[i + 2] = 60;
            smallSprite[i + 3] = 255;
        }

        int lastStdSlot = 0;
        for (int i = 0; i < 1220; i++)
        {
            if (!packer.TryPackSingleRgba(smallSprite, 32, 32, out int slot, out float downScale, out int pw, out int ph))
            {
                Console.Error.WriteLine($"[FAIL] Phase0: RwMegaAtlasPacker dropped sprite at index {i}");
                return 1;
            }
            if (MathF.Abs(downScale - 1f) > 1e-4f || pw != 32 || ph != 32)
            {
                Console.Error.WriteLine($"[FAIL] Phase0: unexpected downscale on 32x32 sprite: ds={downScale} {pw}x{ph}");
                return 1;
            }
            lastStdSlot = slot;
        }

        if (packer.PackedPages < 2 || packer.DroppedCount != 0)
        {
            Console.Error.WriteLine($"[FAIL] Phase0: expected PackedPages>=2 & DroppedCount==0, got pages={packer.PackedPages} dropped={packer.DroppedCount}");
            return 1;
        }
        if (RwMegaAtlasPacker.DecodePageIndex(lastStdSlot) < 1 || RwMegaAtlasPacker.DecodeIsHiRes(lastStdSlot))
        {
            Console.Error.WriteLine($"[FAIL] Phase0: expected last std slot on page>=1 non-hires, got slot=0x{lastStdSlot:X}");
            return 1;
        }

        // 2. Multi-frame contiguous allocation (e.g. 8-frame animation never crosses a page boundary)
        var frames = new List<(byte[] Rgba, int Width, int Height)>(8);
        for (int f = 0; f < 8; f++) frames.Add((smallSprite, 32, 32));
        if (!packer.TryPackFramesRgba(frames, out int animSlot, out int packedFrames, out _, out _, out _) || packedFrames != 8)
        {
            Console.Error.WriteLine("[FAIL] Phase0: multi-frame animation pack failed");
            return 1;
        }
        int basePage = RwMegaAtlasPacker.DecodePageIndex(animSlot);
        for (int f = 0; f < 8; f++)
        {
            int frameSlot = animSlot + f;
            if (RwMegaAtlasPacker.DecodePageIndex(frameSlot) != basePage)
            {
                Console.Error.WriteLine("[FAIL] Phase0: multi-frame slot + frameIdx crossed page boundary");
                return 1;
            }
        }

        // 3. Hi-Res 256x256 page for large bosses/buildings (>128px, e.g. 196x196 astral_leviathan) without downscale loss
        byte[] bossSprite = new byte[196 * 196 * 4];
        bossSprite[0] = 255; bossSprite[1] = 80; bossSprite[2] = 20; bossSprite[3] = 255;
        if (!packer.TryPackSingleRgba(bossSprite, 196, 196, out int bossSlot, out float bossDs, out int bpw, out int bph))
        {
            Console.Error.WriteLine("[FAIL] Phase0: failed to pack 196x196 hi-res boss sprite");
            return 1;
        }
        if (!RwMegaAtlasPacker.DecodeIsHiRes(bossSlot) || MathF.Abs(bossDs - 1f) > 1e-4f || bpw != 196 || bph != 196)
        {
            Console.Error.WriteLine($"[FAIL] Phase0: expected native hi-res 196x196 without downscale, got hires={RwMegaAtlasPacker.DecodeIsHiRes(bossSlot)} ds={bossDs} {bpw}x{bph}");
            return 1;
        }
        float shaderZ = RwMegaAtlasPacker.EncodeShaderPageParam(bossSlot);
        if (shaderZ < 1024f)
        {
            Console.Error.WriteLine($"[FAIL] Phase0: hi-res shader page param should encode >= 1024, got {shaderZ}");
            return 1;
        }

        // Verify actual pixel blitted into page buffer at centered coordinates
        var bossPage = packer.Pages[RwMegaAtlasPacker.DecodePageIndex(bossSlot)];
        int ox = (RwMegaAtlasPacker.DecodeLocalCell(bossSlot) % bossPage.GridCols) * bossPage.CellSize + (bossPage.CellSize - 196) / 2;
        int oy = (RwMegaAtlasPacker.DecodeLocalCell(bossSlot) / bossPage.GridCols) * bossPage.CellSize + (bossPage.CellSize - 196) / 2;
        int dp = (oy * RwMegaAtlasPacker.AtlasSize + ox) * 4;
        if (bossPage.Pixels[dp] != 255 || bossPage.Pixels[dp + 1] != 80 || bossPage.Pixels[dp + 2] != 20 || bossPage.Pixels[dp + 3] != 255)
        {
            Console.Error.WriteLine("[FAIL] Phase0: hi-res blitted pixel mismatch");
            return 1;
        }

        Console.WriteLine($"[OK] RwMegaAtlasPacker: pages={packer.PackedPages} (std={packer.StandardPageCount}, hiRes={packer.HiResPageCount}) cells={packer.TotalAllocatedCells} dropped={packer.DroppedCount}");

        // Release 3x64MB LOH atlas test pages before downstream 50K step latency benchmarks
        packer.Reset();
        packer = null!;
        bossPage = null!;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();

        // 4. AcUserPaths: explicit root, portable marker precedence, EnsureDirectories, and preferences round-trip
        string tempBase = Path.Combine(Path.GetTempPath(), $"rw_phase0_{Guid.NewGuid():N}");
        string explicitDir = Path.Combine(tempBase, "appdata");
        string portableExeDir = Path.Combine(tempBase, "portable_dist");
        try
        {
            Directory.CreateDirectory(explicitDir);
            Directory.CreateDirectory(portableExeDir);

            // Non-portable explicit root
            AcUserPaths.Configure(explicitUserDataRoot: explicitDir, executableDir: portableExeDir);
            if (AcUserPaths.IsPortable || !string.Equals(AcUserPaths.RootDir, Path.GetFullPath(explicitDir), StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"[FAIL] Phase0: expected explicit root '{explicitDir}', got '{AcUserPaths.RootDir}' portable={AcUserPaths.IsPortable}");
                return 1;
            }
            AcUserPaths.EnsureDirectories();
            if (!Directory.Exists(AcUserPaths.SavesDir) ||
                !Directory.Exists(AcUserPaths.ReplaysDir))
            {
                Console.Error.WriteLine("[FAIL] Phase0: EnsureDirectories did not create expected subdirs");
                return 1;
            }

            // Preferences save/load round-trip into AcUserPaths
            var settings = new RwGameSettings
            {
                Language = "ru",
                MasterVolume = 0.65f,
                MusicVolume = 0.35f,
                EdgeScrollSpeed = 2.25f,
                PlayerName = "Phase0Commander",
                NetworkPort = 6123,
                WindowModeIndex = 1
            };
            settings.SaveToUserPaths();
            if (!File.Exists(AcUserPaths.SettingsIniPath))
            {
                Console.Error.WriteLine("[FAIL] Phase0: aether_settings.ini was not written to AcUserPaths");
                return 1;
            }

            // Portable marker next to exe switches root to <exeDir>/user_data
            File.WriteAllText(Path.Combine(portableExeDir, AcUserPaths.PortableMarkerFile), "portable");
            AcUserPaths.Configure(explicitUserDataRoot: explicitDir, executableDir: portableExeDir);
            string expectedPortableRoot = Path.GetFullPath(Path.Combine(portableExeDir, "user_data"));
            if (!AcUserPaths.IsPortable || !string.Equals(AcUserPaths.RootDir, expectedPortableRoot, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"[FAIL] Phase0: expected portable root '{expectedPortableRoot}', got '{AcUserPaths.RootDir}' portable={AcUserPaths.IsPortable}");
                return 1;
            }

            // Packaged build with game_data.acpack stores saves/ directly at top level of game folder regardless of folder name
            string renamedDistDir = Path.Combine(tempBase, "MyRenamedZipGame");
            Directory.CreateDirectory(renamedDistDir);
            File.WriteAllBytes(Path.Combine(renamedDistDir, AcUserPaths.PackArchiveFile), new byte[] { 1, 2, 3, 4 });
            AcUserPaths.Configure(explicitUserDataRoot: explicitDir, executableDir: renamedDistDir);
            string expectedSavesDir = Path.GetFullPath(Path.Combine(renamedDistDir, "saves"));
            if (!AcUserPaths.IsPortable ||
                !string.Equals(AcUserPaths.RootDir, Path.GetFullPath(renamedDistDir), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(AcUserPaths.SavesDir, expectedSavesDir, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"[FAIL] Phase0: expected game-root saves '{expectedSavesDir}', got '{AcUserPaths.SavesDir}'");
                return 1;
            }
            AcUserPaths.EnsureDirectories();
            if (!Directory.Exists(expectedSavesDir))
            {
                Console.Error.WriteLine($"[FAIL] Phase0: EnsureDirectories did not create top-level saves folder '{expectedSavesDir}'");
                return 1;
            }

            Console.WriteLine("[OK] AcUserPaths: explicit root, portable marker, packaged game-root saves/, directories, and aether_settings.ini verified.");
        }
        finally
        {
            AcUserPaths.ResetToDefault();
            if (Directory.Exists(tempBase))
                Directory.Delete(tempBase, recursive: true);
        }

        return 0;
    }
}
