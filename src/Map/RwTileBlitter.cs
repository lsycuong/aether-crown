using System;

namespace AetherCrown.Map;

/// <summary>
/// Pure-C# RGBA8888 tile pixel blitter matching Tiled TMX flip/transpose flags
/// (FlipH=0x80000000, FlipV=0x40000000, FlipD=0x20000000), margin/spacing tiles,
/// and layer opacity. Shared by RwMapRenderer and Phase1Tests.
/// </summary>
public static class RwTileBlitter
{
    public static void BlitTileRgba(
        byte[] srcRgba,
        int srcWidth,
        int srcHeight,
        int srcX,
        int srcY,
        int tileW,
        int tileH,
        byte[] dstRgba,
        int dstStridePx,
        int dstX,
        int dstY,
        bool flipH,
        bool flipV,
        bool flipD,
        float opacity = 1.0f,
        bool overwrite = false)
    {
        if (tileW <= 0 || tileH <= 0 || srcWidth <= 0 || srcHeight <= 0 || dstStridePx <= 0)
            return;

        if (srcX < 0)
        {
            tileW += srcX;
            srcX = 0;
        }
        if (srcY < 0)
        {
            tileH += srcY;
            srcY = 0;
        }
        if (srcX + tileW > srcWidth) tileW = srcWidth - srcX;
        if (srcY + tileH > srcHeight) tileH = srcHeight - srcY;
        if (tileW <= 0 || tileH <= 0) return;

        int dstHeightPx = dstRgba.Length / (dstStridePx * 4);
        if (dstHeightPx <= 0) return;

        int dstTileW = flipD ? tileH : tileW;
        int dstTileH = flipD ? tileW : tileH;

        int alphaScale = opacity >= 0.999f ? 256 : Math.Clamp((int)(opacity * 256f), 0, 256);
        if (alphaScale == 0 && !overwrite) return;

        int pyStart = Math.Max(0, -dstY);
        int pyEnd = Math.Min(dstTileH, dstHeightPx - dstY);
        int pxStart = Math.Max(0, -dstX);
        int pxEnd = Math.Min(dstTileW, dstStridePx - dstX);
        if (pxStart >= pxEnd || pyStart >= pyEnd) return;

        for (int py = pyStart; py < pyEnd; py++)
        {
            int uy = flipV ? (dstTileH - 1 - py) : py;
            int dstRowOffset = (dstY + py) * dstStridePx + dstX;

            for (int px = pxStart; px < pxEnd; px++)
            {
                // Tiled forward transform applies flipD (transpose), then flipH, then flipV.
                // Inverse mapping must undo flipH/flipV in destination space BEFORE undoing flipD.
                int ux = flipH ? (dstTileW - 1 - px) : px;

                int sxLocal = flipD ? uy : ux;
                int syLocal = flipD ? ux : uy;

                int sp = ((srcY + syLocal) * srcWidth + (srcX + sxLocal)) * 4;
                int sa = (srcRgba[sp + 3] * alphaScale) >> 8;
                int dp = (dstRowOffset + px) * 4;

                if (overwrite)
                {
                    dstRgba[dp] = srcRgba[sp];
                    dstRgba[dp + 1] = srcRgba[sp + 1];
                    dstRgba[dp + 2] = srcRgba[sp + 2];
                    dstRgba[dp + 3] = (byte)sa;
                    continue;
                }

                if (sa == 0) continue;

                if (sa == 255)
                {
                    dstRgba[dp] = srcRgba[sp];
                    dstRgba[dp + 1] = srcRgba[sp + 1];
                    dstRgba[dp + 2] = srcRgba[sp + 2];
                    dstRgba[dp + 3] = 255;
                }
                else
                {
                    int invA = 255 - sa;
                    dstRgba[dp] = (byte)((srcRgba[sp] * sa + dstRgba[dp] * invA) / 255);
                    dstRgba[dp + 1] = (byte)((srcRgba[sp + 1] * sa + dstRgba[dp + 1] * invA) / 255);
                    dstRgba[dp + 2] = (byte)((srcRgba[sp + 2] * sa + dstRgba[dp + 2] * invA) / 255);
                    int outA = sa + ((dstRgba[dp + 3] * invA) / 255);
                    dstRgba[dp + 3] = (byte)Math.Min(255, outA);
                }
            }
        }
    }

    public static void ClearRect(byte[] dstRgba, int dstStridePx, int dstX, int dstY, int width, int height)
    {
        if (dstStridePx <= 0 || width <= 0 || height <= 0) return;
        int dstHeightPx = dstRgba.Length / (dstStridePx * 4);
        int x0 = Math.Max(0, dstX);
        int y0 = Math.Max(0, dstY);
        int x1 = Math.Min(dstStridePx, dstX + width);
        int y1 = Math.Min(dstHeightPx, dstY + height);
        int rowBytes = (x1 - x0) * 4;
        if (rowBytes <= 0 || y0 >= y1) return;

        for (int y = y0; y < y1; y++)
        {
            Array.Clear(dstRgba, (y * dstStridePx + x0) * 4, rowBytes);
        }
    }
}
