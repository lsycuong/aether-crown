# PHASE 10 — Save/Load, Replay Determinism, Audit Tên Sạch, Dọn Tài Nguyên Cũ, PerfQA, Build `.exe` & Handbook

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #10 (mới sạch — Phase chốt cuối)** sau khi Phase 09 đã PASS.

---

## Prompt Gửi Cho Agent (Session #10)

Bạn là kỹ sư kiểm định phát hành (Release & QA Engineer) thực hiện **Phase 10/10 — Phase Chốt Cuối**: hoàn thiện Save/Load `.acsave` & Replay Determinism cho toàn bộ hệ thống mới, audit sạch 100% không còn tên `kpah`/`hso` trong code/tài sản, dọn code/asset thừa của đồ họa cũ đã bị thay thế, chạy bộ kiểm thử toàn diện (Parity, Determinism, 0-Alloc Soak, PerfQA Desktop), đóng gói bản Release `.exe` + `game_data.acpack`, và hoàn thiện toàn bộ `docs/handbook/`.

> **Quy tắc đặt tên sạch**: Audit toàn bộ `src/`, `tests/`, `shaders/`, `game_data/assets/` đảm bảo **0 ký hiệu `kpah`/`hso`** còn sót.

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\00_INDEX_AND_INVARIANTS.md` và `09_SAVE_REPLAY_NET_AND_RELEASE.md`.
3. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\Net\AcSaveGame*.cs` & `src\Net\AcReplayLog.cs`
   - `src\Game\GameBootstrap.PerfQa.cs`, `GameBootstrap.Match.cs`
   - `tools\build_exe.ps1`
   - `tools\AcPackTool\Program.cs`
   - Toàn bộ danh sách file mới tạo từ Phase 01..09 trong `src\RealmData\`, `src\SimCore\Actors\`, `src\SimCore\Ecology\`, `src\Rendering\Realm2D\`, `src\Map\ContinentWorldGenerator*.cs`.

### 2. Nhiệm vụ chi tiết

#### A. Save/Load `.acsave` & Deterministic Replay `.acreplay` (`src/Net/AcSaveGame.RealmWorld.cs`)
1. Nâng `FormatVersion` của `AcSaveGame` để lưu/khôi phục nhị phân **100% không mất mát** toàn bộ trạng thái mới:
   - Thông tin `ContinentWorld` (seed, size, `ZoneTilesetIdGrid` nén/re-generate từ seed + delta thay đổi, `WeatherTypeId`).
   - Toàn bộ `ActorProfileStore` (`UnitProfiles` + `CitizenProfiles`: phái, giới tính, cấp, XP, trang bị, skin, vũ khí, cường hóa, thú cưỡi, pet, 11 skill levels, clan skill, stats).
   - Toàn bộ `ActorMotionStore` (trạng thái animation, hướng, frame, `JumpZ`/`JumpVz`, tọa độ Pet).
   - Toàn bộ `ActorBuffCooldownStore` (cooldowns + 29 buff/debuff đang hoạt động) & `RealmProjectilePool`.
   - Toàn bộ `WorldMonsterStore` (tọa độ, HP, trạng thái, timer hồi sinh của quái & 36 World Boss) & `WorldNpcStore`.
2. Cập nhật `AcReplayLog.ComputeStateChecksum` để băm cả state nhân vật (`Level`, `Gender`, `Exp`, `SkillLevels`, `MountIndex`) và `WorldMonsterStore` (`Hp`, `PosX/Y`, `State`), bảo đảm Replay & LAN Lockstep **0 desync**.

#### B. Kiểm Toán Tên Sạch & Dọn Dẹp Triệt Để Hệ Thống Cũ Bị Thay Thế
1. **Audit tên sạch**: Quét toàn bộ `src/`, `tests/`, `shaders/`, `game_data/assets/` — nếu còn bất kỳ file, thư mục, class, struct, enum hoặc string đường dẫn cũ chứa `kpah` / `hso` thì đổi sạch ngay sang tên chuẩn trong `00_MASTER_MIGRATION_PLAN.md §2`.
2. Rà soát toàn bộ `src/` và `game_data/assets/`:
   - Đảm bảo **không còn đường dẫn nào** trong gameplay chính (`Title`, `New Conquest`, `Sandbox`, `SmokeTest`, `PerfQA`) vô tình quay về vẽ `biome_terrain_atlas.png`, `living_resources_atlas.png`, `citizen_chibi_atlas.png`, `commander_chibi_atlas.png`, `monster_parts_atlas.png`, `hive_parts_atlas.png`, hoặc `ProceduralBoneRigEvaluator` cũ.
   - Gỡ bỏ hoặc dọn các asset cũ không còn được tham chiếu khỏi `game_data/assets/` (trừ UI 9-slice, font Tiếng Việt, âm thanh CC0 và những gì HUD/Menu vẫn dùng!) sau khi grep xác nhận `0` tham chiếu còn sống — giúp `game_data.acpack` gọn nhẹ, load boot nhanh!
   - Kiểm tra quy tắc **mỗi file `.cs` <= 500 dòng** cho toàn bộ file mới tạo ở Phases 01..09; nếu file nào vượt quá thì tách sạch thành `partial class`.

#### C. Bộ Kiểm Thử Chốt Hạ Toàn Diện (`tests/AetherCrown.Tests/RealmPhase10FinalAuditTests.cs`)
Viết và chạy bài test tổng hợp xác minh **100% tiêu chí bàn giao**:
1. **Asset 100% Audit**: đủ `2,281` PNG & `831` JSON trong `game_data/assets/realm_pack/`, mọi JSON parse sạch.
2. **Save -> Load Roundtrip Exact Match**: tạo trận đầy đủ (dân nhiều giới tính & cấp độ `Lv 1..80`, lính 5 phái cưỡi thú/rồng/thần thú + pet, quái & boss đang đánh nhau, đạn & buff đang bay) -> `Save` -> `Load` vào `SimWorld` mới -> xác nhận checksum & mọi field khớp **100% bit-for-bit**, chạy thêm 300 ticks cho kết quả giống hệt nhau!
3. **1,800-Tick Determinism Audit**: chạy 2 `SimWorld` độc lập cùng `MatchSeed = 4242` trong `1,800` ticks (60 giây game: dân sinh con giới tính ngẫu nhiên, farm lên cấp, tự cộng skill, đánh quái, AI 4 phe đánh nhau bằng skill) -> checksum cuối trùng khớp **100%**.
4. **3,600-Tick Soak & 0-Alloc Performance Audit**: chạy soak test trên Đại Lục `2048x2048` với hàng trăm dân/lính + hàng nghìn quái -> kiểm tra `SimStep` trung bình `< 16.6ms` (mục tiêu `< 6ms`) và hot-path `0 bytes` heap allocation/tick.
5. **Dual-Mode VFS Test**: test đóng gói `game_data.acpack` bằng `AcPackTool` và mở đọc toàn bộ `assets/realm_pack/*` trực tiếp từ `.acpack` thành công 100%!

#### D. Build & Smoke-Test Thực Tế Bản Desktop / Release `.exe`
Chạy đầy đủ chuỗi lệnh kiểm chứng thật trên máy:
```powershell
# 1. Build C# Release (0 errors)
dotnet build .\AetherCrown.csproj -c Release

# 2. Chạy toàn bộ AetherCrown.Tests (ALL TESTS PASSED)
dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release

# 3. Smoke-test Godot Headless trên Đại Lục mới
& "E:\Download\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe" --headless --path "E:\Download\Rusted.Warfare.RTS\RustedWarfareClone" -- --smoke-test

# 4. Build đóng gói game_data.acpack & xuất bản Desktop Release (kiểm tra 0 file .cs/.pdb rò rỉ)
powershell -ExecutionPolicy Bypass -File .\tools\build_exe.ps1 -Mode Release
```
*(Nếu gặp bất kỳ lỗi nào khi smoke-test hoặc pack `.acpack` — ví dụ đường dẫn thiếu, lỗi `AcPackTool`, lỗi memory/VRAM — phải sửa dứt điểm ngay trong session này rồi chạy lại tới khi PASS 100%.)*

#### E. Hoàn Thiện Living Documentation (`docs/handbook/`)
- Rà soát và cập nhật lại `docs/handbook/00_INDEX_AND_INVARIANTS.md` cùng các file `01`, `02`, `03`, `06`, `08`, `09`, `10`, `13`, `14` để phản ánh chính xác **100% kiến trúc thực tế đang nằm trên đĩa** (đúng tên file, tên class, hàm, thông số, giữ mỗi file `<= 500` dòng, không chứa tên game gốc).

### 3. Báo cáo bàn giao cuối cùng (Session #10)
Báo cáo đầy đủ bảng kiểm định cuối:
- Trạng thái 10/10 Phase, kết quả audit sạch 0 ký hiệu `kpah`/`hso`, & kết quả `AetherCrown.Tests` (`ALL TESTS PASSED`).
- Số liệu thực tế từ Soak / Determinism / Smoke-Test (`SimStep ms`, `GC`, `VRAM`, `game_data.acpack` size).
- Đường dẫn bản build Release `build/dist/AetherCrown.exe` (hoặc ghi rõ nếu thiếu export templates).
- Danh sách các file `docs/handbook/` đã cập nhật đồng bộ.
