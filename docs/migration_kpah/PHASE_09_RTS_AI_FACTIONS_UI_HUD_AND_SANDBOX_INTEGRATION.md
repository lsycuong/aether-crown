# PHASE 09 — Tích Hợp 20 Phe AI RTS, UI/HUD Nhân Vật, Bản Đồ Nhỏ, Thời Tiết, Sandbox & Việt Hóa

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #9 (mới sạch)** sau khi Phase 08 đã PASS.

---

## Prompt Gửi Cho Agent (Session #9)

Bạn là kỹ sư AI & UI Godot 4 C# thực hiện **Phase 09/10**: kết nối trọn vẹn tầng chiến lược RTS (**20 phe AI `AetherKingdomBrain`**, **HUD/SelectionBar/Drawers**, **Minimap Đại Lục**, **Sandbox Palette `F11`**, **Click tương tác NPC/Quái/Dân/Quân**, và **Localization `ac_vi.json` / `ac_en.json`**) với hệ thống nhân vật, chiến đấu, quái & bản đồ thế giới mở đã hoàn thiện ở Phases 01–08.

> **Quy tắc đặt tên sạch**: Không dùng từ `kpah` hay `hso` trong bất kỳ file, folder, namespace, class, struct, hàm, hay key mới nào (`WWBrain.ActorProgression.cs`, `AetherInGameHud.SelectionBar.Actor.cs`, `RealmPhase09AiUiTests.cs`).

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\07_AI_20_FACTIONS.md`, `08_UI_MENUS_HUD_AND_INPUT.md`, `11_COMMANDERS_AND_CORPS.md`, `12_LIVING_AI_DIPLOMACY.md`.
3. Đọc tham khảo UI & control của nguồn tham chiếu (CHỈ ĐỌC) tại `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `Godot\HybridGameRoot2D.cs`
   - `Godot\HybridModPanel.cs` (cách tổ chức chọn Phái, Giới tính, Trang phục, Skin, Vũ khí, Cường hóa, Thú cưỡi, Pet, Thời tiết, Spawn Quái/Boss)
   - `Godot\KpahUiSkin.cs`
4. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\AI\AetherKingdomBrain*.cs`, `src\AI\Tactics\WWTactics*.cs`
   - `src\UI\UiViewStateSnapshot.cs`
   - `src\UI\Hud\AetherInGameHud.cs`, `AetherInGameHud.SelectionBar*.cs`, `AetherInGameHud.SandboxPalette.cs`, `AetherInGameHud.RoyalCourtDrawer.cs`, `AetherInGameHud.SnapshotSync.cs`, `AetherInGameHud.Minimap.cs`
   - `src\UI\Menus\AetherMenuScreens*.cs`
   - `src\Game\GameBootstrap.Input*.cs`, `GameBootstrap.Hotkeys.cs`, `GameBootstrap.Match.cs`
   - `game_data\assets\localization\ac_vi.json` và `ac_en.json`

### 2. Nhiệm vụ chi tiết

#### A. Đồng Bộ 20 Phe AI RTS Với Hệ Thống Mới (`src/AI/WWBrain.ActorProgression.cs`)
- Mọi quốc gia AI (`Team 1..18`) vận hành cùng hệ luật nhân vật & sinh thái như người chơi:
  - Làng AI đẻ dân `Lv 1` giới tính ngẫu nhiên -> cho dân đi farm tài nguyên + đi săn bãi quái phù hợp cấp quanh lãnh thổ để **cày cấp (`Lv 1 -> Lv 60+`)**, tự cộng skill và lên giáp/thú cưỡi!
  - AI tuyển cân bằng đội hình **5 phái Ngũ Hành** (`KiemKhach` / `ChienBinh` tuyến đầu, `DauSi` phá công trình & tank, `CungThu` bắn tỉa & khống chế trên không, `PhapSu` AoE & buff đồng đội).
  - Khi đội quân AI đạt cấp cao (`Lv 40+`), AI tổ chức đột kích săn **World Boss** gần vùng ảnh hưởng để ăn tài nguyên lớn & XP tăng cấp Tướng!
  - Giữ nguyên `3-Tier Sim LOD` và `0-alloc` của `AetherKingdomBrain`.

#### B. Selection Bar & Inspector Chuẩn Nhân Vật 5 Phái (`AetherInGameHud.SelectionBar.Actor.cs`)
Cập nhật `UiViewStateSnapshot` (0-alloc struct fields) và `SelectionBar` khi người chơi click chọn:
1. **Khi chọn Dân / Lính / Tướng**:
   - Hiển thị ảnh đại diện (`avatar` từ `RealmSpriteAtlas` / `icons.json`) + **Tên**, **Phái Ngũ Hành** (*Kiếm Khách - Kim*, *Chiến Binh - Hỏa*, *Pháp Sư - Thủy*, *Đấu Sĩ - Thổ*, *Cung Thủ - Mộc*), **Giới Tính** (*Nam / Nữ*), **Cấp Độ (`Lv.XX`)**, thanh **HP / MP / EXP**.
   - **Bảng Kỹ Năng Tự Động (`Skill Bar`)**: hiển thị icon thực từ `skills/icons/class_{id}_skills.png` của tất cả skill đã mở kèm **cấp độ skill (`Lv 1..10`)** và vòng hồi chiêu (Cooldown overlay). Click hoặc bấm phím nóng (`Q/W/E/R/1..6`) để tung ngay chiêu tương ứng cho đơn vị/nhóm đang chọn!
   - **Hiển thị Trang Bị, Cường Hóa, Thú Cưỡi & Pet**: tên Vũ khí (`+EnhanceLevel`), tên Áo choàng/Skin, tên Thú cưỡi đang cưỡi (nút bật/tắt lên xuống ngựa), tên Linh Thú/Pet đi theo, danh sách Buff/Debuff đang tác động.
   - **Nút lệnh cho Dân**: `Farm Tài Nguyên`, `Tự Đi Săn Quái Lên Cấp`, `Về Làng Nghỉ Ngơi`, `Phong Sĩ Quan` (giữ nguyên cấp độ & trang bị!).
2. **Khi chọn Quái / World Boss**:
   - Hiển thị tên Quái/Boss, `Lv.X`, loại (`Thường / World Boss`), HP, chỉ số Công/Thủ, trạng thái Buff/Debuff dính trên quái, và XP/phần thưởng khi hạ.
3. **Khi click NPC trong làng**:
   - Mở hộp thoại nhanh hiển thị lời chào `Greeting`, `AutoChats`, và chức năng thực tế trong RTS (NPC Chuyển Khu -> dịch chuyển đội quân qua Waygate/Zone khác; NPC Thợ Rèn -> cường hóa vũ khí cho đơn vị chọn; NPC Thương Nhân -> đổi tài nguyên; NPC Trưởng Làng -> mở lễ hội/nhiệm vụ săn Boss vùng!).

#### C. Điều Khiển Trực Quan, Menu Khởi Tạo & Minimap Đại Lục
1. **Input Chuột & Bàn Phím (`GameBootstrap.Input*.cs`, `GameBootstrap.Hotkeys.cs`)**:
   - Hỗ trợ click trái chọn Dân / Lính / Tướng / Quái / NPC / Công trình; kéo hộp chọn (Box-Select) nhóm nhân vật.
   - Chuột phải lên đất -> chạy tới (kèm tốc độ cưỡi thú); chuột phải lên Quái/Địch -> tự áp sát & xả chuỗi skill; chuột phải lên Tài nguyên -> farm lên cấp; chuột phải lên NPC -> tương tác.
   - Phím nhảy (`J` kích nhảy trực tiếp cho đơn vị đang chọn mà không xung đột `Space` JumpToLastAlert!).
2. **Minimap Đại Lục**:
   - Vẽ nền từ `ContinentalOverview` của `ContinentWorldGenerator`, hiện rõ các vùng Zone, vị trí Làng, vị trí 36 World Boss (chấm đầu lâu vàng/đỏ), chấm Dân/Quân theo màu phe, và Fog of War.
3. **Màn Hình Khởi Tạo (`AetherMenuScreens.Pages.cs`)**:
   - Cho phép chọn kích thước Đại Lục (`1024x1024 Nhanh`, `2048x2048 Đại Lục Tiêu Chuẩn`, `4096x4096 Đại Lục Siêu Rộng`), Seed, số Phe AI, Thời tiết mặc định (`Tự động theo vùng/mùa`, `Nắng`, `Lá rơi`, `Hoa bay`, `Tuyết`, `Mưa`, `Bão`), và Phái Tướng khởi đầu.
   - Cập nhật **Menu Showcase nền Title**: trình diễn ngay trận đánh sôi động của nhân vật cưỡi ngựa/phượng hoàng/rồng tung skill đánh quái & boss trên bản đồ mới!

#### D. Nâng Cấp Sandbox Palette (`F11` — `AetherInGameHud.SandboxPalette.cs`)
Biến bảng `F11` thành công cụ test toàn năng ngay trong RTS:
- Spawn nhân vật tùy chọn: **Phái (0..4)**, **Giới tính (Ngẫu nhiên / Nam / Nữ)**, **Cấp độ (`Lv 1 / 15 / 30 / 60 / 100`)**, **Cường hóa (`+0..+15`)**, **Thú cưỡi (9 Mounts + Rồng + 5 Thần Thú)**, **Pet (42 loài)**, **Skin (26 áo choàng đúng giới tính)**.
- Nút **"+10 Cấp / Max Skill"** cho đơn vị đang chọn để kiểm chứng nhanh tự động cộng skill & đổi trang phục/thú cưỡi tức thì.
- Spawn bất kỳ trong **220 Quái & 36 Boss** tại con trỏ chuột.
- Đổi tức thì **5 Thời tiết**, bật/tắt `UseOriginalBossStats` (Raw vs RTS Balanced), & dịch chuyển camera nhanh tới từng **Zone** trên Đại Lục!

#### E. Cập Nhật Bản Địa Hóa (`ac_vi.json` & `ac_en.json`)
- Bổ sung đầy đủ chuỗi tiếng Việt (có dấu chuẩn) và tiếng Anh cho 5 phái Ngũ Hành, giới tính, cấp độ, kỹ năng, thú cưỡi, pet, tên các Zone, nút điều khiển farm/săn quái, và Sandbox `F11`. Không để key thiếu `[MISSING]`.

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Tạo `tests/AetherCrown.Tests/RealmPhase09AiUiTests.cs`:
   - Test `AetherKingdomBrain` chạy 1,800 ticks với 4 phe AI trên Đại Lục -> AI sinh dân, farm quái, tăng cấp, tuyển quân đủ 5 phái, 0 exception.
   - Test `UiViewStateSnapshot` sync đúng thông tin nhân vật (phái, giới tính, cấp, XP, skill levels, mount, pet, buff) và Quái/Boss với **0 bytes** heap allocation mỗi frame sync.
   - Test kiểm tra `ac_vi.json` & `ac_en.json` parse sạch JSON và đầy đủ toàn bộ key mới.
2. Chạy build & test:
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/07_AI_20_FACTIONS.md`, `08_UI_MENUS_HUD_AND_INPUT.md`, và `00_INDEX_AND_INVARIANTS.md`.

### 4. Báo cáo bàn giao cuối Session #9
Báo cáo: danh sách tính năng UI/HUD/Sandbox/AI đã nối, xác nhận localization sạch 0 missing keys, kết quả test & `ALL TESTS PASSED`.
