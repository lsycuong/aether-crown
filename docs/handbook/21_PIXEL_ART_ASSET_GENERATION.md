# 21 — Hướng Dẫn Tạo Asset 2D Pixel Art (Low-Res 16-bit SNES / GBA Retro RPG Style)

> **Phong cách chuẩn của game**: **Low-Res 16-bit Top-Down RPG Pixel Art (Classic SNES / GBA Sprite Style)** — khớp 100% ảnh mẫu in-game (`tools/asset_pipeline/style_ref/game_style_ref.jpg` & `realm_pack/world/objects/1.png`).
> **Đặc trưng cốt lõi**: Hạt pixel to rõ, ít chi tiết thừa, viền đen mảnh sắc `1px`, tỷ lệ lùn mập (`chibi/squat`), góc nhìn dốc từ trên xuống thẳng mặt tiền (`steep top-down 3/4`), bảng màu giới hạn tươi sáng (`vibrant`), **không vẽ vũng bóng đen bầu dục to dưới đáy nhà**.
> **Liên kết chéo**: [SYS_10_ASSET_PIPELINE_PIXEL_ART_AND_AUDIO.md](file:///E:/Download/Rusted.Warfare.RTS/OpenWorldRtsDesign/02_world_and_systems/SYS_10_ASSET_PIPELINE_PIXEL_ART_AND_AUDIO.md) · Scripts tại `tools/asset_pipeline/`.

---

## 1. Khung Prompt Chuẩn (`Master Prompt`)

Chỉ cần thay phần `[MÔ TẢ ĐỐI TƯỢNG]` để toàn bộ map, nhà cửa, quái, cây cối và nhân vật đồng bộ phong cách:

```text
Low-resolution 16-bit retro RPG pixel art sprite of [MÔ TẢ ĐỐI TƯỢNG], classic SNES and GBA game style, steep top-down 3/4 perspective, chunky visible square pixels, crisp 1-pixel dark black outlines, compact squat chibi proportions, simple limited vibrant color palette, clean pixel shading, no anti-aliasing, game asset, isolated on a solid white background.
```

> **Mẹo dùng với API `gemini-3-pro-image-preview` (`/v1/images/edits`)**:
> - Luôn truyền kèm ảnh mẫu thật của game (`tools/asset_pipeline/style_ref/ref_cottage_lv1.png` tách từ `realm_pack/world/objects/1.png` trong screenshot mẫu) qua `-F "image=@..."` để khóa chặt cỡ hạt pixel và tỷ lệ lùn mập.
> - Giữ nguyên `isolated on a solid white background` (không đổi thành `transparent background` khi gọi Gemini vì Gemini dễ tự vẽ nền caro checkerboard).
> - Với nhà cửa, thêm nhẹ ở cuối: `strictly straight front-facing orthographic view (NOT isometric), clean flat bottom edge with no dark oval shadow puddle underneath, no overly detailed micro-bricks, no text, no UI.`
> - Nếu tạo nhiều vật thể nhỏ (icon/props) cùng lúc, thêm `sprite sheet arranged in a neat grid,` ở đầu câu; với **Nhà Chính / Boss / Tướng**, luôn gen **1 đối tượng / 1 ảnh** để hạt pixel to đều.

---

## 2. Từ Khóa Ghép Vào `[MÔ TẢ ĐỐI TƯỢNG]` Theo Từng Loại

| Loại tài nguyên | Cụm từ khóa BẮT BUỘC thêm | Ví dụ `[MÔ TẢ ĐỐI TƯỢNG]` chuẩn |
|---|---|---|
| **Nhà cửa / Công trình** | **`short front wall, large dominant roof`** *(tường trước thấp, mái chiếm diện tích lớn, cửa quay thẳng xuống Nam)* | `a medieval blacksmith forge with a chunky stone chimney, wooden roof, anvil outside, short front wall, large dominant roof` |
| **Nhà Chính 10 Cấp (Lv 1–10)** | **`short front wall, large dominant roof, simple chunky entrance facing south`** *(tăng quy mô khối lớn dần, KHÔNG nhồi hàng chục cửa sổ tí hon)* | `a cozy Lv 1 village thatched cottage with fluffy golden straw roof, white plaster wall, wooden door, stone chimney, short front wall, large dominant roof` |
| **Cờ / Tháp Trận Pháp** | **`compact squat stone pedestal base, chunky glowing jade rune banner/crystal`** | `a compact medieval protective formation war-banner on a chunky square stone pedestal with glowing jade-green rune cloth flag` |
| **Quái vật (`Monsters`)** | Nhấn mạnh dáng **lùn, dễ thương hoặc đơn giản**, `front-facing idle pose` | `a stubby walking mushroom monster with a purple spotted cap, front-facing idle pose` hoặc `a cute round slime monster` |
| **Nhân vật (`Characters`)** | **`big head small body, front-facing standing pose`** | `a medieval fantasy knight holding a small sword and shield, big head small body, front-facing standing pose` |
| **Cây cối / Đạo cụ (`Props`)** | Khối lá tròn gọn, mảng bóng đậm rõ | `a round lush green pine tree with dark shaded leaves` hoặc `a wooden barrel and a treasure chest` |

---

## 3. Negative Prompt (Cho Midjourney / Stable Diffusion / Flux / ComfyUI)

Dán nguyên khối sau vào ô **Negative Prompt** (với Gemini API không có trường riêng thì các ý chính đã được khóa trong Master Prompt):

```text
high-res pixel art, overly detailed, isometric, 3D render, blurry, anti-aliasing, smooth gradients, realistic proportions, thin lines, UI, text
```

---

## 4. Cấu Hình API & Ảnh Tham Chiếu (`vietcod.com`)

> Ngừng hoàn toàn `gpt-image-2` / `gpt-image-2.x-flare`.

| Hạng | Model ID | Vai trò |
|---|---|---|
| **#1 (Mặc định)** | **`gemini-3-pro-image-preview`** | Bám sát ảnh mẫu `ref_cottage_lv1.png` (`1.png`), hạt pixel vuông to chắc chuẩn SNES/GBA |
| **#2 (Tốc độ)** | **`gemini-3.1-flash-image-preview`** | Gen nhanh icon, props nhỏ, thử nghiệm bố cục |

### Ảnh tham chiếu chuẩn tại `tools/asset_pipeline/style_ref/`
- `game_style_ref.jpg`: ảnh chụp in-game gốc (nhà mái rơm, cây thông, nấm đi bộ, nhân vật chibi trên thảm cỏ xanh).
- `ref_cottage_lv1.png`: ảnh gốc `realm_pack/world/objects/1.png` (`97x84` phóng 6x Nearest-Neighbor trên nền trắng `#FFFFFF`) — **ảnh tham chiếu chính cho toàn bộ công trình để đồng nhất 100% cỡ hạt pixel & dáng nhà**.

---

## 5. Hậu Xử Lý Bắt Buộc Trước Khi Đưa Vào Godot (`tools/asset_pipeline/`)

1. **Tách nền trắng `#FFFFFF`** bằng BFS flood-fill từ 4 mép (không ăn lẹm tường vôi trắng bên trong công trình) + khử viền halo JPEG 1–2px ngoài biên.
2. **Crop khít Alpha Bounding-Box & Căn Đáy-Giữa (`Bottom-Center`)** vào ô chuẩn (`128x128` cho Nhà Chính/Tháp Trận Pháp; `48x48`–`64x64` cho Dân/Quái/Props).
3. **Downscale Nearest-Neighbor (`Point`)** giữ đúng cỡ pixel gốc `1:1` của game (Lv 1 chiếm ~`86–96px` ngang khớp đúng `1.png`, tăng dần kích thước khối lên `~122px` ở Lv 10 — **không bóp nhỏ hạt pixel**).
4. **Lượng tử hóa bảng màu tươi sáng chuẩn SNES/GBA (`<= 32` màu, Median-Cut, tắt Dithering, cắt cứng alpha `< 128 -> 0`, xóa pixel mồ côi)** — **KHÔNG** ép màu mái xanh/vàng rơm về bảng màu tím tối xỉn.
5. **Kiểm chứng dán thực địa (`in_game_preview.png`)**: luôn ghép thử sprite mới trực tiếp lên `game_style_ref.jpg` cạnh nhà mẫu & cây thông để kiểm mắt trước khi chốt vào `game_data/assets/settlements/`.
