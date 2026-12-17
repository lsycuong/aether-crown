#!/usr/bin/env python3
"""
Post-process Low-Res 16-bit SNES/GBA Retro RPG sprites for 10-Level Main Halls & 3-Tier Ward Towers:
1. Border BFS flood-fill white background removal (preserves interior white plaster/marble walls!)
2. Clean outer JPEG halo cleanup & tight alpha bounding box crop
3. Nearest-Neighbor downscale aligned Bottom-Center into 128x128 cells (4x4 = 512x512)
4. Vibrant 32-color adaptive zero-dither quantization (Median-Cut, NO dark-purple mud) + orphan cleanup
5. Overwrites SettlementT1/T2/T3 cells in settlement_atlas.png (96x96)
6. Exports in_game_preview.png composited onto game_style_ref.jpg for visual verification
"""
import json
import os
from collections import deque
import numpy as np
from PIL import Image

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
PROJECT_ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
GEN_DIR = os.path.join(SCRIPT_DIR, "generated_halls_v2")
REF_SCREENSHOT = os.path.join(SCRIPT_DIR, "style_ref", "game_style_ref.jpg")
SET_DIR = os.path.join(PROJECT_ROOT, "game_data", "assets", "settlements")


def find_source_image(base_name: str) -> str:
    for ext in (".png", ".jpg", ".jpeg"):
        p = os.path.join(GEN_DIR, base_name + ext)
        if os.path.isfile(p):
            return p
    raise FileNotFoundError(f"Missing generated asset for {base_name} in {GEN_DIR}")


def remove_white_bg_floodfill(img: Image.Image) -> Image.Image:
    rgba = np.array(img.convert("RGBA"), dtype=np.uint8)
    h, w, _ = rgba.shape
    r = rgba[:, :, 0].astype(np.int16)
    g = rgba[:, :, 1].astype(np.int16)
    b = rgba[:, :, 2].astype(np.int16)

    max_c = np.maximum(np.maximum(r, g), b)
    min_c = np.minimum(np.minimum(r, g), b)
    sat = max_c - min_c
    is_bg_cand = (min_c >= 224) & (sat <= 26)

    bg = np.zeros((h, w), dtype=bool)
    q = deque()

    for x in range(w):
        if is_bg_cand[0, x] and not bg[0, x]:
            bg[0, x] = True
            q.append((0, x))
        if is_bg_cand[h - 1, x] and not bg[h - 1, x]:
            bg[h - 1, x] = True
            q.append((h - 1, x))
    for y in range(h):
        if is_bg_cand[y, 0] and not bg[y, 0]:
            bg[y, 0] = True
            q.append((y, 0))
        if is_bg_cand[y, w - 1] and not bg[y, w - 1]:
            bg[y, w - 1] = True
            q.append((y, w - 1))

    while q:
        cy, cx = q.popleft()
        if cy > 0 and not bg[cy - 1, cx] and is_bg_cand[cy - 1, cx]:
            bg[cy - 1, cx] = True
            q.append((cy - 1, cx))
        if cy + 1 < h and not bg[cy + 1, cx] and is_bg_cand[cy + 1, cx]:
            bg[cy + 1, cx] = True
            q.append((cy + 1, cx))
        if cx > 0 and not bg[cy, cx - 1] and is_bg_cand[cy, cx - 1]:
            bg[cy, cx - 1] = True
            q.append((cy, cx - 1))
        if cx + 1 < w and not bg[cy, cx + 1] and is_bg_cand[cy, cx + 1]:
            bg[cy, cx + 1] = True
            q.append((cy, cx + 1))

    # 2-pass JPEG white fringe cleanup around exterior border only
    for thresh, sat_lim in ((190, 28), (215, 22)):
        padded = np.pad(bg, 1, mode="constant", constant_values=True)
        touches = (
            padded[0:h, 1:w + 1]
            | padded[2:h + 2, 1:w + 1]
            | padded[1:h + 1, 0:w]
            | padded[1:h + 1, 2:w + 2]
        )
        bg = bg | ((~bg) & touches & (min_c >= thresh) & (sat <= sat_lim))

    rgba[bg, 3] = 0
    rgba[~bg, 3] = 255
    rgba[bg, :3] = 0
    return Image.fromarray(rgba, mode="RGBA")


def quantize_vibrant_zero_dither(img_rgba: Image.Image, max_colors: int = 32) -> Image.Image:
    """Clean 32-color adaptive zero-dither quantization keeping vibrant SNES/GBA hues."""
    arr = np.array(img_rgba.convert("RGBA"), dtype=np.uint8)
    alpha = arr[:, :, 3] >= 128

    # Remove isolated 1px orphan speckles
    h, w = alpha.shape
    padded = np.pad(alpha.astype(np.uint8), 1, mode="constant", constant_values=0)
    nbrs = (
        padded[0:h, 1:w + 1]
        + padded[2:h + 2, 1:w + 1]
        + padded[1:h + 1, 0:w]
        + padded[1:h + 1, 2:w + 2]
    )
    alpha = alpha & (nbrs >= 1)

    ys, xs = np.where(alpha)
    if len(ys) == 0:
        return Image.new("RGBA", (w, h), (0, 0, 0, 0))

    # Quantize ONLY opaque pixels via Pillow Median-Cut with ZERO dithering
    opaque_rgb = arr[ys, xs, :3]
    strip = Image.fromarray(opaque_rgb.reshape(1, -1, 3), mode="RGB")
    q_strip = strip.quantize(colors=max_colors, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE).convert("RGB")
    q_rgb = np.array(q_strip, dtype=np.uint8).reshape(-1, 3)

    out = np.zeros_like(arr)
    out[ys, xs, :3] = q_rgb
    out[ys, xs, 3] = 255
    return Image.fromarray(out, mode="RGBA")


def crop_and_fit_bottom_center(img_rgba: Image.Image, cell_size: int, pad_x: int = 3, pad_bottom: int = 3, pad_top: int = 3, fill_scale: float = 1.0) -> Image.Image:
    arr = np.array(img_rgba)
    ys, xs = np.where(arr[:, :, 3] > 128)
    if len(ys) == 0:
        return Image.new("RGBA", (cell_size, cell_size), (0, 0, 0, 0))

    y0, y1 = int(ys.min()), int(ys.max()) + 1
    x0, x1 = int(xs.min()), int(xs.max()) + 1
    cropped = img_rgba.crop((x0, y0, x1, y1))

    avail_w = int((cell_size - pad_x * 2) * fill_scale)
    avail_h = int((cell_size - pad_top - pad_bottom) * fill_scale)
    scale = min(avail_w / max(1, cropped.width), avail_h / max(1, cropped.height))
    dst_w = max(4, int(round(cropped.width * scale)))
    dst_h = max(4, int(round(cropped.height * scale)))

    resized = cropped.resize((dst_w, dst_h), Image.Resampling.NEAREST)
    resized = quantize_vibrant_zero_dither(resized, max_colors=32)

    canvas = Image.new("RGBA", (cell_size, cell_size), (0, 0, 0, 0))
    dx = (cell_size - dst_w) // 2
    dy = cell_size - pad_bottom - dst_h
    canvas.paste(resized, (dx, dy), resized)
    return canvas


def build_in_game_preview(fitted_cells: dict) -> None:
    if not os.path.isfile(REF_SCREENSHOT):
        return
    bg = Image.open(REF_SCREENSHOT).convert("RGBA")
    # Build a clean comparison strip: top half shows original screenshot grass & cottages,
    # overlaid with our Lv 1..10 & Ward T1..T3 at matching 1:1 game scale!
    pw, ph = 1120, 740
    # Tile clean meadow grass sample from the left/top-left of the reference screenshot
    grass_patch = bg.crop((70, 210, 230, 370))
    preview = Image.new("RGBA", (pw, ph), (48, 118, 52, 255))
    for y in range(0, ph, grass_patch.height):
        for x in range(0, pw, grass_patch.width):
            preview.paste(grass_patch, (x, y))

    # Paste original reference cottage + tree + mushroom from game_style_ref.jpg in top-left corner for 1:1 side-by-side comparison!
    orig_patch = bg.crop((470, 270, 680, 420))
    preview.paste(orig_patch, (20, 16))

    # Row 1: Lv 1..5 next to original cottage
    keys_r1 = ["MainHallLv1", "MainHallLv2", "MainHallLv3", "MainHallLv4", "MainHallLv5"]
    for idx, k in enumerate(keys_r1):
        sp = fitted_cells[k]
        preview.paste(sp, (255 + idx * 165, 34), sp)

    # Row 2: Lv 6..10
    keys_r2 = ["MainHallLv6", "MainHallLv7", "MainHallLv8", "MainHallLv9", "MainHallLv10"]
    for idx, k in enumerate(keys_r2):
        sp = fitted_cells[k]
        preview.paste(sp, (45 + idx * 205, 250), sp)

    # Row 3: Ward T1..T3
    keys_r3 = ["WardTowerT1", "WardTowerT2", "WardTowerT3"]
    for idx, k in enumerate(keys_r3):
        sp = fitted_cells[k]
        preview.paste(sp, (180 + idx * 230, 490), sp)

    out_prev = os.path.join(GEN_DIR, "in_game_preview.png")
    preview.save(out_prev, format="PNG")
    print(f"[PREVIEW] Saved in-game comparison sheet: {out_prev}")


def main():
    os.makedirs(SET_DIR, exist_ok=True)
    cell = 128
    atlas = Image.new("RGBA", (cell * 4, cell * 4), (0, 0, 0, 0))

    # Chunky 1:1 progression curve inside 128x128 cell matching realm_pack/world/objects/1.png (~96px)
    entries = [
        ("MainHallLv1",  "townhall_lv01", 0, 0, 0.76),
        ("MainHallLv2",  "townhall_lv02", 1, 0, 0.80),
        ("MainHallLv3",  "townhall_lv03", 2, 0, 0.83),
        ("MainHallLv4",  "townhall_lv04", 3, 0, 0.86),
        ("MainHallLv5",  "townhall_lv05", 0, 1, 0.89),
        ("MainHallLv6",  "townhall_lv06", 1, 1, 0.91),
        ("MainHallLv7",  "townhall_lv07", 2, 1, 0.93),
        ("MainHallLv8",  "townhall_lv08", 3, 1, 0.95),
        ("MainHallLv9",  "townhall_lv09", 0, 2, 0.97),
        ("MainHallLv10", "townhall_lv10", 1, 2, 0.99),
        ("WardTowerT1",  "ward_tower_t1", 2, 2, 0.78),
        ("WardTowerT2",  "ward_tower_t2", 3, 2, 0.86),
        ("WardTowerT3",  "ward_tower_t3", 0, 3, 0.94),
    ]

    manifest_cells = {}
    cleaned_cache = {}
    fitted_cache = {}

    for key, src_name, col, row, fill_scale in entries:
        src_path = find_source_image(src_name)
        raw_img = Image.open(src_path)
        clean_img = remove_white_bg_floodfill(raw_img)
        cleaned_cache[key] = clean_img
        fitted = crop_and_fit_bottom_center(clean_img, cell, pad_x=3, pad_bottom=3, pad_top=3, fill_scale=fill_scale)
        fitted_cache[key] = fitted
        atlas.paste(fitted, (col * cell, row * cell), fitted)
        manifest_cells[key] = {"col": col, "row": row}
        print(f"[PACK] {key} <- {os.path.basename(src_path)} -> ({col},{row})")

    atlas_path = os.path.join(SET_DIR, "main_halls_atlas.png")
    atlas.save(atlas_path, format="PNG")
    print(f"[MAIN_HALLS_ATLAS] Saved {atlas_path} (512x512, vibrant SNES/GBA zero-dither)")

    manifest = {
        "cellSize": cell,
        "cols": 4,
        "rows": 4,
        "cells": manifest_cells,
    }
    manifest_path = os.path.join(SET_DIR, "main_halls_manifest.json")
    with open(manifest_path, "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2)

    # Also update legacy SettlementT1/T2/T3 cells in settlement_atlas.png (96x96)
    legacy_path = os.path.join(SET_DIR, "settlement_atlas.png")
    if os.path.isfile(legacy_path):
        legacy_img = Image.open(legacy_path).convert("RGBA")
        if legacy_img.width == 384 and legacy_img.height == 384:
            for col_idx, hall_key in ((0, "MainHallLv1"), (1, "MainHallLv4"), (2, "MainHallLv8")):
                sub = crop_and_fit_bottom_center(cleaned_cache[hall_key], 96, pad_x=2, pad_bottom=2, pad_top=2, fill_scale=0.94)
                empty = Image.new("RGBA", (96, 96), (0, 0, 0, 0))
                legacy_img.paste(empty, (col_idx * 96, 0))
                legacy_img.paste(sub, (col_idx * 96, 0), sub)
            legacy_img.save(legacy_path, format="PNG")
            print(f"[LEGACY_UPDATED] Replaced T1/T2/T3 in {legacy_path}")

    build_in_game_preview(fitted_cache)


if __name__ == "__main__":
    main()
