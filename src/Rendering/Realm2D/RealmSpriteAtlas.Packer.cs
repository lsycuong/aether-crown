using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// Packed sprite sheet location inside <see cref="RealmSpriteAtlas"/>.
/// Stored in a flat array indexed by <c>int TextureHandle</c> (<c>0..N-1</c>) for 0-alloc lookups.
/// </summary>
public readonly struct RealmAtlasRect
{
    public readonly ushort Page;
    public readonly ushort X;
    public readonly ushort Y;
    public readonly ushort W;
    public readonly ushort H;
    public readonly float U0;
    public readonly float V0;
    public readonly float Du;
    public readonly float Dv;

    public RealmAtlasRect(ushort page, ushort x, ushort y, ushort w, ushort h, int pageSize)
    {
        Page = page;
        X = x;
        Y = y;
        W = w;
        H = h;
        float inv = 1f / pageSize;
        U0 = x * inv;
        V0 = y * inv;
        Du = w * inv;
        Dv = h * inv;
    }

    public bool IsValid => W > 0 && H > 0;
}

/// <summary>
/// Pure-C# multi-page shelf bin-packer (default <c>2048x2048</c> RGBA8, 1px extruded border padding)
/// backing <see cref="RealmSpriteAtlas"/> and testable in headless .NET tests without Godot.
/// </summary>
public sealed class RealmSpriteAtlasPacker
{
    public const int DefaultPageSize = 2048;
    public const int DefaultPadding = 1;
    public const int MaxPages = 256;

    private struct Shelf
    {
        public int Y;
        public int Height;
        public int CursorX;
    }

    public sealed class AtlasPage
    {
        private readonly List<Shelf> _shelves = new(32);

        public int PageIndex { get; }
        public int PageSize { get; }
        public int UsedAreaPx { get; private set; }
        public int RectCount { get; private set; }
        public int NextShelfY { get; private set; }
        public byte[] Pixels { get; private set; }

        internal AtlasPage(int pageIndex, int pageSize, bool allocatePixels)
        {
            PageIndex = pageIndex;
            PageSize = pageSize;
            Pixels = allocatePixels ? new byte[pageSize * pageSize * 4] : Array.Empty<byte>();
        }

        internal bool TryAllocateBox(int paddedW, int paddedH, out int boxX, out int boxY)
        {
            int bestShelf = -1;
            int bestWaste = int.MaxValue;

            for (int i = 0; i < _shelves.Count; i++)
            {
                Shelf sh = _shelves[i];
                if (sh.Height < paddedH) continue;
                if (PageSize - sh.CursorX < paddedW) continue;

                int waste = sh.Height - paddedH;
                if (waste < bestWaste && (waste <= 32 || sh.Height <= paddedH * 2))
                {
                    bestWaste = waste;
                    bestShelf = i;
                    if (waste == 0) break;
                }
            }

            if (bestShelf >= 0)
            {
                Shelf sh = _shelves[bestShelf];
                boxX = sh.CursorX;
                boxY = sh.Y;
                sh.CursorX += paddedW;
                _shelves[bestShelf] = sh;
                UsedAreaPx += paddedW * paddedH;
                RectCount++;
                return true;
            }

            if (NextShelfY + paddedH <= PageSize)
            {
                boxX = 0;
                boxY = NextShelfY;
                _shelves.Add(new Shelf
                {
                    Y = NextShelfY,
                    Height = paddedH,
                    CursorX = paddedW
                });
                NextShelfY += paddedH;
                UsedAreaPx += paddedW * paddedH;
                RectCount++;
                return true;
            }

            // Fallback: try any existing shelf that fits even with larger height waste
            for (int i = 0; i < _shelves.Count; i++)
            {
                Shelf sh = _shelves[i];
                if (sh.Height >= paddedH && PageSize - sh.CursorX >= paddedW)
                {
                    boxX = sh.CursorX;
                    boxY = sh.Y;
                    sh.CursorX += paddedW;
                    _shelves[i] = sh;
                    UsedAreaPx += paddedW * paddedH;
                    RectCount++;
                    return true;
                }
            }

            boxX = 0;
            boxY = 0;
            return false;
        }

        internal void ReleaseCpuPixels() => Pixels = Array.Empty<byte>();
    }

    private readonly List<AtlasPage> _pages = new(8);
    private RealmAtlasRect[] _rects = new RealmAtlasRect[256];
    private int _rectCount;
    private readonly bool _allocatePixels;

    public int PageSize { get; }
    public int Padding { get; }
    public float InvPageSize { get; }
    public IReadOnlyList<AtlasPage> Pages => _pages;
    public int PackedPages => _pages.Count;
    public int PackedCount => _rectCount;
    public int DroppedCount { get; private set; }
    public long EstimatedVramBytes => (long)_pages.Count * PageSize * PageSize * 4L;

    public RealmSpriteAtlasPacker(int pageSize = DefaultPageSize, int padding = DefaultPadding, bool allocatePixels = true)
    {
        if (pageSize < 64 || pageSize > 8192)
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        if (padding < 0 || padding > 8)
            throw new ArgumentOutOfRangeException(nameof(padding));

        PageSize = pageSize;
        Padding = padding;
        InvPageSize = 1f / pageSize;
        _allocatePixels = allocatePixels;
    }

    public void Reset()
    {
        ReleaseAllCpuPixels();
        _pages.Clear();
        Array.Clear(_rects, 0, _rectCount);
        _rectCount = 0;
        DroppedCount = 0;
    }

    public void ReleaseAllCpuPixels()
    {
        for (int i = 0; i < _pages.Count; i++)
            _pages[i].ReleaseCpuPixels();
    }

    public ReadOnlySpan<RealmAtlasRect> GetPackedRectsSpan() => _rects.AsSpan(0, _rectCount);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref readonly RealmAtlasRect GetRectRef(int texHandle)
    {
        if ((uint)texHandle < (uint)_rectCount)
            return ref _rects[texHandle];
        return ref _invalidRect;
    }

    private static readonly RealmAtlasRect _invalidRect;

    /// <summary>
    /// Zero-allocation UV sub-region resolver for MultiMesh instance packing.
    /// Converts pixel rect <c>(srcX, srcY, srcW, srcH)</c> inside packed sprite <paramref name="texHandle"/>
    /// into normalized <c>(u0, v0, du, dv)</c> on <paramref name="page"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ResolveSubRegion(
        int texHandle,
        int srcX,
        int srcY,
        int srcW,
        int srcH,
        out float page,
        out float u0,
        out float v0,
        out float du,
        out float dv)
    {
        if ((uint)texHandle >= (uint)_rectCount)
        {
            page = 0f;
            u0 = 0f;
            v0 = 0f;
            du = 0f;
            dv = 0f;
            return false;
        }

        ref readonly RealmAtlasRect r = ref _rects[texHandle];
        if (r.W == 0 || r.H == 0)
        {
            page = 0f;
            u0 = 0f;
            v0 = 0f;
            du = 0f;
            dv = 0f;
            return false;
        }

        int cx = srcX < 0 ? 0 : (srcX > r.W ? r.W : srcX);
        int cy = srcY < 0 ? 0 : (srcY > r.H ? r.H : srcY);
        int cw = srcW <= 0 ? (r.W - cx) : Math.Min(srcW, r.W - cx);
        int ch = srcH <= 0 ? (r.H - cy) : Math.Min(srcH, r.H - cy);

        page = r.Page;
        u0 = (r.X + cx) * InvPageSize;
        v0 = (r.Y + cy) * InvPageSize;
        du = cw * InvPageSize;
        dv = ch * InvPageSize;
        return true;
    }

    public bool TryPack(
        ReadOnlySpan<byte> rgba,
        int width,
        int height,
        out int texHandle,
        out RealmAtlasRect rect)
    {
        int maxContent = PageSize - Padding * 2;
        if (width <= 0 || height <= 0 || width > maxContent || height > maxContent)
        {
            DroppedCount++;
            texHandle = -1;
            rect = default;
            return false;
        }

        int paddedW = width + Padding * 2;
        int paddedH = height + Padding * 2;

        AtlasPage? chosenPage = null;
        int boxX = 0;
        int boxY = 0;

        for (int i = 0; i < _pages.Count; i++)
        {
            if (_pages[i].TryAllocateBox(paddedW, paddedH, out boxX, out boxY))
            {
                chosenPage = _pages[i];
                break;
            }
        }

        if (chosenPage == null)
        {
            if (_pages.Count >= MaxPages)
            {
                DroppedCount++;
                texHandle = -1;
                rect = default;
                return false;
            }

            chosenPage = new AtlasPage(_pages.Count, PageSize, _allocatePixels);
            _pages.Add(chosenPage);
            if (!chosenPage.TryAllocateBox(paddedW, paddedH, out boxX, out boxY))
            {
                DroppedCount++;
                texHandle = -1;
                rect = default;
                return false;
            }
        }

        int contentX = boxX + Padding;
        int contentY = boxY + Padding;

        if (_allocatePixels && rgba.Length >= width * height * 4)
            BlitWithExtrudedPadding(rgba, width, height, chosenPage.Pixels, PageSize, contentX, contentY, Padding);

        texHandle = _rectCount;
        if (_rectCount >= _rects.Length)
            Array.Resize(ref _rects, _rects.Length * 2);

        rect = new RealmAtlasRect(
            (ushort)chosenPage.PageIndex,
            (ushort)contentX,
            (ushort)contentY,
            (ushort)width,
            (ushort)height,
            PageSize);
        _rects[_rectCount++] = rect;
        return true;
    }

    /// <summary>
    /// Packs a batch of sprites sorted descending by height (then width) for tight shelf packing.
    /// Returns an array mapping each input index to its assigned <c>TextureHandle</c> (<c>-1</c> if skipped).
    /// </summary>
    public int[] PackBatchSorted(IReadOnlyList<(byte[]? Rgba, int Width, int Height)> items)
    {
        int n = items.Count;
        var handles = new int[n];
        Array.Fill(handles, -1);
        if (n == 0) return handles;

        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            int cmp = items[b].Height.CompareTo(items[a].Height);
            if (cmp != 0) return cmp;
            cmp = items[b].Width.CompareTo(items[a].Width);
            return cmp != 0 ? cmp : a.CompareTo(b);
        });

        for (int i = 0; i < n; i++)
        {
            int idx = order[i];
            var item = items[idx];
            ReadOnlySpan<byte> span = item.Rgba != null ? item.Rgba.AsSpan() : ReadOnlySpan<byte>.Empty;
            if (TryPack(span, item.Width, item.Height, out int handle, out _))
                handles[idx] = handle;
        }

        return handles;
    }

    /// <summary>
    /// Fast header-only PNG IHDR dimension reader (no image decode, 0-alloc).
    /// </summary>
    public static bool TryReadPngDimensions(ReadOnlySpan<byte> pngBytes, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (pngBytes.Length < 24) return false;
        // PNG magic: 89 50 4E 47 0D 0A 1A 0A
        if (pngBytes[0] != 0x89 || pngBytes[1] != 0x50 || pngBytes[2] != 0x4E || pngBytes[3] != 0x47 ||
            pngBytes[4] != 0x0D || pngBytes[5] != 0x0A || pngBytes[6] != 0x1A || pngBytes[7] != 0x0A)
            return false;

        width = (pngBytes[16] << 24) | (pngBytes[17] << 16) | (pngBytes[18] << 8) | pngBytes[19];
        height = (pngBytes[20] << 24) | (pngBytes[21] << 16) | (pngBytes[22] << 8) | pngBytes[23];
        return width > 0 && height > 0;
    }

    private static void BlitWithExtrudedPadding(
        ReadOnlySpan<byte> src,
        int sw,
        int sh,
        byte[] dst,
        int pageSize,
        int dstX,
        int dstY,
        int padding)
    {
        int rowBytes = sw * 4;
        for (int y = 0; y < sh; y++)
        {
            int srcOff = y * rowBytes;
            int dstOff = ((dstY + y) * pageSize + dstX) * 4;
            src.Slice(srcOff, rowBytes).CopyTo(dst.AsSpan(dstOff, rowBytes));
        }

        if (padding <= 0) return;

        // Extrude top & bottom borders
        int firstRowSrc = 0;
        int lastRowSrc = (sh - 1) * rowBytes;
        for (int p = 1; p <= padding; p++)
        {
            int topDst = ((dstY - p) * pageSize + dstX) * 4;
            src.Slice(firstRowSrc, rowBytes).CopyTo(dst.AsSpan(topDst, rowBytes));

            int botDst = ((dstY + sh - 1 + p) * pageSize + dstX) * 4;
            src.Slice(lastRowSrc, rowBytes).CopyTo(dst.AsSpan(botDst, rowBytes));
        }

        // Extrude left & right columns (including corners)
        int minY = dstY - padding;
        int maxY = dstY + sh - 1 + padding;
        for (int y = minY; y <= maxY; y++)
        {
            int rowStart = y * pageSize;
            int leftSrcPix = (rowStart + dstX) * 4;
            int rightSrcPix = (rowStart + dstX + sw - 1) * 4;
            for (int p = 1; p <= padding; p++)
            {
                int lDst = (rowStart + dstX - p) * 4;
                dst[lDst] = dst[leftSrcPix];
                dst[lDst + 1] = dst[leftSrcPix + 1];
                dst[lDst + 2] = dst[leftSrcPix + 2];
                dst[lDst + 3] = dst[leftSrcPix + 3];

                int rDst = (rowStart + dstX + sw - 1 + p) * 4;
                dst[rDst] = dst[rightSrcPix];
                dst[rDst + 1] = dst[rightSrcPix + 1];
                dst[rDst + 2] = dst[rightSrcPix + 2];
                dst[rDst + 3] = dst[rightSrcPix + 3];
            }
        }
    }
}
