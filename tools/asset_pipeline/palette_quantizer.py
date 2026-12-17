#!/usr/bin/env python3
"""
AETHER CROWN Master Palette Quantizer & Pixel Cleanup (SYS_10 §4.3)
- Enforces fixed 32-color AetherMasterPalette (zero dithering, crisp pixel clusters)
- Hard alpha cut: alpha < 128 -> 0, alpha >= 128 -> 255
- Orphan pixel cleanup: removes isolated 1px speckles in transparent space
- Supports single PNG files or batch directories, and preserves green-mask team channels.
"""
import argparse
import os
import sys
import numpy as np
from PIL import Image

# 32-Color Fixed AetherMasterPalette (Hand-Crafted 16-bit Fantasy RTS)
AETHER_MASTER_PALETTE_HEX = [
    "#18141A",  # 00 Dark Ink Outline
    "#2B242B",  # 01 Deep Charcoal Shadow
    "#4A434C",  # 02 Weathered Slate Stone
    "#78737D",  # 03 Mid Steel / Grey Stone
    "#B2AEB8",  # 04 Light Silver Steel
    "#E6E0D4",  # 05 Solarian Ivory / Parchment
    "#FAF6EC",  # 06 Specular White / Snow
    "#4A2E1D",  # 07 Dark Oak Wood / Bark
    "#784D2C",  # 08 Warm Timber / Leather
    "#A67546",  # 09 Tan Linen / Sandstone
    "#D2A670",  # 10 Warm Wheat / Sand
    "#964B34",  # 11 Terracotta / Rust
    "#C47B56",  # 12 Tanned Skin / Copper
    "#E6B38E",  # 13 Chibi Peach Skin
    "#B87C28",  # 14 Antique Brass / Amber
    "#E8B842",  # 15 Burnished Gold / Torch
    "#D85624",  # 16 Fire Ember / Orange
    "#A62624",  # 17 Royal Crimson / Red
    "#DF4E4A",  # 18 Bright Ruby / Blossom
    "#285432",  # 19 Deep Pine / Forest Shadow
    "#42783C",  # 20 Natural Meadow Grass Mid
    "#5E9848",  # 21 Sunlit Meadow / Leaf
    "#86C456",  # 22 Bright Foliage / Team Light
    "#34A846",  # 23 Team Mask Anchor Green
    "#1A3E62",  # 24 Deep Ocean / Navy
    "#2A6C96",  # 25 River Water / Cobalt
    "#48B8D4",  # 26 Aether Crystal Cyan
    "#A4E8F4",  # 27 Glacial Ice / Frost
    "#D4E4F0",  # 28 Tundra Snowfield
    "#3C2248",  # 29 Abyssal Obsidian Violet
    "#6D3C82",  # 30 Mycelial / Arcane Purple
    "#B25EB4",  # 31 Void Magenta / Pink
]

GREEN_RAMP_INDICES = np.array([19, 20, 21, 22, 23], dtype=np.int32)


def hex_to_rgb_array(hex_list):
    return np.array(
        [[int(h[1:3], 16), int(h[3:5], 16), int(h[5:7], 16)] for h in hex_list],
        dtype=np.float32,
    )


PALETTE_RGB = hex_to_rgb_array(AETHER_MASTER_PALETTE_HEX)
PALETTE_U8 = PALETTE_RGB.astype(np.uint8)


def weighted_rgb_dist_sq(pixels_rgb: np.ndarray, palette_rgb: np.ndarray) -> np.ndarray:
    """Redmean perceptual color distance squared (zero-dither crisp pixel art matching)."""
    # pixels_rgb: (N, 3), palette_rgb: (K, 3)
    diff = pixels_rgb[:, None, :] - palette_rgb[None, :, :]  # (N, K, 3)
    rmean = 0.5 * (pixels_rgb[:, None, 0] + palette_rgb[None, :, 0])
    dr2 = diff[:, :, 0] ** 2
    dg2 = diff[:, :, 1] ** 2
    db2 = diff[:, :, 2] ** 2
    return (2.0 + rmean / 256.0) * dr2 + 4.0 * dg2 + (2.0 + (255.0 - rmean) / 256.0) * db2


def remove_orphan_pixels(alpha_mask: np.ndarray, min_neighbors: int = 1) -> np.ndarray:
    """Remove isolated opaque pixels with fewer than min_neighbors 4-connected opaque neighbors."""
    h, w = alpha_mask.shape
    padded = np.pad(alpha_mask.astype(np.uint8), 1, mode="constant", constant_values=0)
    neighbors = (
        padded[0:h, 1:w + 1]
        + padded[2:h + 2, 1:w + 1]
        + padded[1:h + 1, 0:w]
        + padded[1:h + 1, 2:w + 2]
    )
    return alpha_mask & (neighbors >= min_neighbors)


def quantize_image(path: str, mode: str = "sprite", alpha_thresh: int = 128, clean_orphans: bool = True) -> dict:
    img = Image.open(path).convert("RGBA")
    arr = np.array(img, dtype=np.uint8)
    h, w, _ = arr.shape

    if mode == "terrain":
        alpha_mask = np.ones((h, w), dtype=bool)
        arr[:, :, 3] = 255
    else:
        alpha_mask = arr[:, :, 3] >= alpha_thresh
        if clean_orphans:
            alpha_mask = remove_orphan_pixels(alpha_mask, min_neighbors=1)
        arr[:, :, 3] = np.where(alpha_mask, 255, 0)

    ys, xs = np.where(alpha_mask)
    if len(ys) == 0:
        Image.fromarray(arr, mode="RGBA").save(path, format="PNG")
        return {"path": path, "opaque": 0, "unique_colors": 0}

    rgb = arr[ys, xs, :3].astype(np.float32)
    dist_sq = weighted_rgb_dist_sq(rgb, PALETTE_RGB)
    best_idx = np.argmin(dist_sq, axis=1)

    # Preserve FactionPaletteLUT green mask (G > max(R, B) + 18) inside green ramp for sprites
    if mode == "sprite":
        r = rgb[:, 0]
        g = rgb[:, 1]
        b = rgb[:, 2]
        is_team_green = g > (np.maximum(r, b) + 18.0)
        if np.any(is_team_green):
            g_rgb = rgb[is_team_green]
            g_dist = weighted_rgb_dist_sq(g_rgb, PALETTE_RGB[GREEN_RAMP_INDICES])
            best_idx[is_team_green] = GREEN_RAMP_INDICES[np.argmin(g_dist, axis=1)]

    quant_rgb = PALETTE_U8[best_idx]
    arr[ys, xs, :3] = quant_rgb
    arr[~alpha_mask] = 0

    Image.fromarray(arr, mode="RGBA").save(path, format="PNG")
    unique_count = int(len(np.unique(best_idx)))
    return {"path": path, "opaque": int(len(ys)), "unique_colors": unique_count}


def main():
    parser = argparse.ArgumentParser(description="Quantize PNG sprites/atlases to AetherMasterPalette (32 colors, no dithering).")
    parser.add_argument("targets", nargs="+", help="PNG files or directories to quantize in-place")
    parser.add_argument("--mode", choices=["sprite", "terrain", "ui"], default="sprite")
    parser.add_argument("--alpha-thresh", type=int, default=128)
    parser.add_argument("--no-orphan-clean", action="store_true")
    args = parser.parse_args()

    files = []
    for t in args.targets:
        if os.path.isdir(t):
            for root, _, names in os.walk(t):
                for n in names:
                    if n.lower().endswith(".png"):
                        files.append(os.path.join(root, n))
        elif os.path.isfile(t):
            files.append(t)
        else:
            print(f"[WARN] Missing target: {t}", file=sys.stderr)

    if not files:
        print("[WARN] No PNG targets found.", file=sys.stderr)
        sys.exit(0)

    for f in files:
        res = quantize_image(f, mode=args.mode, alpha_thresh=args.alpha_thresh, clean_orphans=(not args.no_orphan_clean and args.mode != "terrain"))
        print(f"[QUANT] {os.path.basename(res['path'])}: colors={res['unique_colors']}/32 opaque={res['opaque']}")


if __name__ == "__main__":
    main()
