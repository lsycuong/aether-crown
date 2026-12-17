using System;
using System.Collections.Generic;

namespace AetherCrown.Rendering;

/// <summary>
/// Pure-C# multi-page 4096x4096 RGBA8 atlas packer backing <see cref="RwMegaAtlas"/>
/// and Godot <c>Texture2DArray</c>.
/// - Standard pages: 32x32 grid of 128x128 cells (1,024 cells/page).
/// - Hi-Res pages: 16x16 grid of 256x256 cells (256 cells/page) for bosses/buildings &gt; 128px without quality loss.
/// - Zero-drop dynamic page allocation (supports up to 256 pages = 262,144 standard cells).
/// - Encodes (pageIndex, localCell, isHiRes) in a single int slot so contiguous multi-frame
///   offsets (<c>slot + frameIdx</c>) remain valid without crossing page boundaries.
/// </summary>
public sealed class RwMegaAtlasPacker
{
    public const int AtlasSize = 4096;
    public const int StandardGridCols = 32;
    public const int StandardCellSize = 128;
    public const int StandardCellsPerPage = StandardGridCols * StandardGridCols; // 1,024

    public const int HiResGridCols = 16;
    public const int HiResCellSize = 256;
    public const int HiResCellsPerPage = HiResGridCols * HiResGridCols; // 256

    public const int MaxPages = 256;
    public const int PageWarningThreshold = 16;

    private const int LocalCellMask = 0xFFF; // 0..4095
    private const int PageShift = 12;
    private const int PageMask = 0xFF;       // 0..255
    private const int HiResBit = 1 << 20;

    public sealed class AtlasPage
    {
        public int PageIndex { get; }
        public int GridCols { get; }
        public int CellSize { get; }
        public int Capacity { get; }
        public bool IsHiRes { get; }
        public int UsedCells { get; internal set; }
        public byte[] Pixels { get; private set; }

        internal AtlasPage(int pageIndex, bool isHiRes, bool allocatePixels)
        {
            PageIndex = pageIndex;
            IsHiRes = isHiRes;
            GridCols = isHiRes ? HiResGridCols : StandardGridCols;
            CellSize = isHiRes ? HiResCellSize : StandardCellSize;
            Capacity = GridCols * GridCols;
            Pixels = allocatePixels ? new byte[AtlasSize * AtlasSize * 4] : Array.Empty<byte>();
        }

        internal void ReleaseCpuPixels() => Pixels = Array.Empty<byte>();
    }

    private readonly List<AtlasPage> _pages = new(4);
    private readonly bool _allocatePixels;
    private bool _warnedHighPageCount;

    public Action<string>? WarningCallback { get; set; }

    public IReadOnlyList<AtlasPage> Pages => _pages;
    public int PackedPages => _pages.Count;
    public int TotalAllocatedCells { get; private set; }
    public int StandardPageCount { get; private set; }
    public int HiResPageCount { get; private set; }
    public int DroppedCount { get; private set; }

    public RwMegaAtlasPacker(bool allocatePixels = true)
    {
        _allocatePixels = allocatePixels;
        Reset();
    }

    public static int EncodeSlot(int pageIndex, int localCell, bool isHiRes)
        => (isHiRes ? HiResBit : 0) | ((pageIndex & PageMask) << PageShift) | (localCell & LocalCellMask);

    public static int DecodeLocalCell(int encodedSlot) => encodedSlot & LocalCellMask;
    public static int DecodePageIndex(int encodedSlot) => (encodedSlot >> PageShift) & PageMask;
    public static bool DecodeIsHiRes(int encodedSlot) => (encodedSlot & HiResBit) != 0;
    public static int DecodeGridCols(int encodedSlot) => DecodeIsHiRes(encodedSlot) ? HiResGridCols : StandardGridCols;
    public static int DecodeCellSize(int encodedSlot) => DecodeIsHiRes(encodedSlot) ? HiResCellSize : StandardCellSize;

    /// <summary>
    /// Packs page index and grid-tier flag into a single exact float for <c>INSTANCE_CUSTOM.z</c>:
    /// <c>page = mod(z, 1024.0)</c>, <c>grid = z &gt;= 1023.5 ? 16.0 : 32.0</c>.
    /// </summary>
    public static float EncodeShaderPageParam(int encodedSlot)
        => DecodePageIndex(encodedSlot) + (DecodeIsHiRes(encodedSlot) ? 1024f : 0f);

    public void Reset()
    {
        _pages.Clear();
        TotalAllocatedCells = 0;
        StandardPageCount = 0;
        HiResPageCount = 0;
        DroppedCount = 0;
        _warnedHighPageCount = false;

        // Page 0 cell 0 reserved for green fallback chassis
        AtlasPage page0 = AllocatePage(isHiRes: false);
        page0.UsedCells = 1;
        TotalAllocatedCells = 1;
        if (_allocatePixels)
            WriteFallbackCell(page0.Pixels, 0, page0.GridCols, page0.CellSize);
    }

    public void ReleaseAllCpuPixels()
    {
        for (int i = 0; i < _pages.Count; i++)
            _pages[i].ReleaseCpuPixels();
    }

    public bool TryAllocateContiguous(int count, bool isHiRes, out int encodedFirstSlot, out AtlasPage? targetPage)
    {
        if (count <= 0)
        {
            encodedFirstSlot = 0;
            targetPage = null;
            return false;
        }

        int cap = isHiRes ? HiResCellsPerPage : StandardCellsPerPage;
        if (count > cap)
        {
            DroppedCount += count;
            encodedFirstSlot = 0;
            targetPage = null;
            return false;
        }

        for (int i = 0; i < _pages.Count; i++)
        {
            AtlasPage p = _pages[i];
            if (p.IsHiRes == isHiRes && (p.Capacity - p.UsedCells) >= count)
            {
                int firstLocal = p.UsedCells;
                p.UsedCells += count;
                TotalAllocatedCells += count;
                encodedFirstSlot = EncodeSlot(p.PageIndex, firstLocal, isHiRes);
                targetPage = p;
                return true;
            }
        }

        if (_pages.Count >= MaxPages)
        {
            DroppedCount += count;
            WarningCallback?.Invoke($"[RwMegaAtlas] Page limit ({MaxPages}) reached; dropped {count} cell(s).");
            encodedFirstSlot = 0;
            targetPage = null;
            return false;
        }

        AtlasPage created = AllocatePage(isHiRes);
        created.UsedCells = count;
        TotalAllocatedCells += count;
        encodedFirstSlot = EncodeSlot(created.PageIndex, 0, isHiRes);
        targetPage = created;
        return true;
    }

    public bool TryPackSingleRgba(
        ReadOnlySpan<byte> rgba,
        int width,
        int height,
        out int encodedSlot,
        out float downScale,
        out int packedWidth,
        out int packedHeight)
    {
        bool hiRes = width > StandardCellSize || height > StandardCellSize;
        if (!TryAllocateContiguous(1, hiRes, out encodedSlot, out AtlasPage? page) || page == null)
        {
            downScale = 1f;
            packedWidth = 0;
            packedHeight = 0;
            return false;
        }

        int localCell = DecodeLocalCell(encodedSlot);
        BlitSpriteIntoCell(rgba, width, height, page, localCell, out downScale, out packedWidth, out packedHeight);
        return true;
    }

    public bool TryPackFramesRgba(
        IReadOnlyList<(byte[] Rgba, int Width, int Height)> frames,
        out int encodedFirstSlot,
        out int packedCount,
        out float firstDownScale,
        out int firstPackedWidth,
        out int firstPackedHeight)
    {
        encodedFirstSlot = 0;
        packedCount = 0;
        firstDownScale = 1f;
        firstPackedWidth = 0;
        firstPackedHeight = 0;

        if (frames.Count == 0) return false;

        bool hiRes = false;
        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i].Width > StandardCellSize || frames[i].Height > StandardCellSize)
            {
                hiRes = true;
                break;
            }
        }

        int maxFramesPerRun = hiRes ? Math.Min(frames.Count, 16) : Math.Min(frames.Count, 16);
        if (!TryAllocateContiguous(maxFramesPerRun, hiRes, out encodedFirstSlot, out AtlasPage? page) || page == null)
            return false;

        int firstLocal = DecodeLocalCell(encodedFirstSlot);
        for (int i = 0; i < maxFramesPerRun; i++)
        {
            var f = frames[i];
            BlitSpriteIntoCell(f.Rgba, f.Width, f.Height, page, firstLocal + i, out float ds, out int pw, out int ph);
            if (i == 0)
            {
                firstDownScale = ds;
                firstPackedWidth = pw;
                firstPackedHeight = ph;
            }
        }

        packedCount = maxFramesPerRun;
        return true;
    }

    private AtlasPage AllocatePage(bool isHiRes)
    {
        int idx = _pages.Count;
        var page = new AtlasPage(idx, isHiRes, _allocatePixels);
        _pages.Add(page);
        if (isHiRes) HiResPageCount++;
        else StandardPageCount++;

        if (!_warnedHighPageCount && _pages.Count >= PageWarningThreshold)
        {
            _warnedHighPageCount = true;
            WarningCallback?.Invoke($"[RwMegaAtlas] High atlas page count: {_pages.Count}/{MaxPages} pages allocated ({TotalAllocatedCells} cells).");
        }
        return page;
    }

    private void BlitSpriteIntoCell(
        ReadOnlySpan<byte> srcRgba,
        int sw,
        int sh,
        AtlasPage page,
        int localCell,
        out float downScale,
        out int packedW,
        out int packedH)
    {
        int cellSize = page.CellSize;
        if (sw <= cellSize && sh <= cellSize)
        {
            downScale = 1f;
            packedW = sw;
            packedH = sh;
            if (_allocatePixels && srcRgba.Length >= sw * sh * 4)
                BlitDirectCentered(srcRgba, sw, sh, page.Pixels, localCell, page.GridCols, cellSize);
            return;
        }

        downScale = MathF.Min((float)cellSize / sw, (float)cellSize / sh);
        packedW = Math.Max(1, (int)MathF.Round(sw * downScale));
        packedH = Math.Max(1, (int)MathF.Round(sh * downScale));
        if (_allocatePixels && srcRgba.Length >= sw * sh * 4)
            BlitNearestDownscaledCentered(srcRgba, sw, sh, packedW, packedH, page.Pixels, localCell, page.GridCols, cellSize);
    }

    private static void BlitDirectCentered(ReadOnlySpan<byte> s, int sw, int sh, byte[] dst, int localCell, int gridCols, int cellSize)
    {
        int dstOriginX = (localCell % gridCols) * cellSize + (cellSize - sw) / 2;
        int dstOriginY = (localCell / gridCols) * cellSize + (cellSize - sh) / 2;
        for (int y = 0; y < sh; y++)
        {
            int dy = dstOriginY + y;
            if ((uint)dy >= AtlasSize) continue;
            for (int x = 0; x < sw; x++)
            {
                int dx = dstOriginX + x;
                if ((uint)dx >= AtlasSize) continue;
                int sp = (y * sw + x) * 4;
                if (s[sp + 3] == 0) continue;
                int dp = (dy * AtlasSize + dx) * 4;
                dst[dp] = s[sp]; dst[dp + 1] = s[sp + 1]; dst[dp + 2] = s[sp + 2]; dst[dp + 3] = s[sp + 3];
            }
        }
    }

    private static void BlitNearestDownscaledCentered(
        ReadOnlySpan<byte> s, int sw, int sh, int dw, int dh, byte[] dst, int localCell, int gridCols, int cellSize)
    {
        int dstOriginX = (localCell % gridCols) * cellSize + (cellSize - dw) / 2;
        int dstOriginY = (localCell / gridCols) * cellSize + (cellSize - dh) / 2;
        for (int y = 0; y < dh; y++)
        {
            int dy = dstOriginY + y;
            if ((uint)dy >= AtlasSize) continue;
            int sy = Math.Min(sh - 1, (y * sh) / dh);
            for (int x = 0; x < dw; x++)
            {
                int dx = dstOriginX + x;
                if ((uint)dx >= AtlasSize) continue;
                int sx = Math.Min(sw - 1, (x * sw) / dw);
                int sp = (sy * sw + sx) * 4;
                if (s[sp + 3] == 0) continue;
                int dp = (dy * AtlasSize + dx) * 4;
                dst[dp] = s[sp]; dst[dp + 1] = s[sp + 1]; dst[dp + 2] = s[sp + 2]; dst[dp + 3] = s[sp + 3];
            }
        }
    }

    private static void WriteFallbackCell(byte[] dst, int localCell, int gridCols, int cellSize)
    {
        int ox = (localCell % gridCols) * cellSize + (cellSize - 24) / 2;
        int oy = (localCell / gridCols) * cellSize + (cellSize - 24) / 2;
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
            {
                int dp = ((oy + y) * AtlasSize + (ox + x)) * 4;
                dst[dp] = 35; dst[dp + 1] = 230; dst[dp + 2] = 35; dst[dp + 3] = 255;
            }
    }
}
