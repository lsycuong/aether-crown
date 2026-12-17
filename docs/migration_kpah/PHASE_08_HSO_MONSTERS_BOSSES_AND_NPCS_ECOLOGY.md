# PHASE 08 — Thay Thế 100% Quái Vật, World Boss & NPC Bằng 220 Quái + 36 Boss + 86 NPC Thế Giới Mở

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #8 (mới sạch)** sau khi Phase 07 đã PASS.

---

## Prompt Gửi Cho Agent (Session #8)

Bạn là kỹ sư gameplay & ecology thực hiện **Phase 08/10**: thay thế hoàn toàn phe quái/boss cũ (`Abyssal Wyrmbrood`, `monster_parts_atlas`, `7` boss cũ) bằng **toàn bộ `220` Quái Vật + `36` World Boss + `86` NPC từ `realm_pack/world/`** (`monsters.json`, `monster_effects.json`, `npcs.json`), chạy Data-Oriented SoA `0-alloc`, render vào đúng tầng **Unified Y-Sort (`UnifiedYSortRenderer`)** cùng nhân vật và World Props, và cấp trực tiếp bãi farm XP/tài nguyên cho dân `Lv 1 -> Lv 100+` và quân đội RTS!

> **Quy tắc đặt tên sạch**: Không dùng từ `kpah` hay `hso` trong bất kỳ file, folder, namespace, class, struct, hàm, hay shader mới nào (`WorldMonsterStore.cs`, `WorldNpcStore.cs`, `WorldEcologySpawner.cs`, `WorldEcologySystem.cs`, `UnifiedYSortRenderer.MonstersNpcs.cs`, `RealmPhase08MonstersNpcsTests.cs`).

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\14_MONSTERS_BOSSES_AND_SEASONS.md`.
3. Đọc nguồn tham chiếu (CHỈ ĐỌC) tại `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `Core\World\MonsterController.cs` (đọc ĐỦ 666 dòng — FSM `Idle/Roam/Chase/Attack/Dead`, `EntityRenderHelper` cho cả `"grid"` và `"parts"` + `MonsterAttachedEffect`, `TriggerKnockUp`, `SetAirborneKnockZ`, `IsHitFlashing` 20Hz `0.30s`, `aggroRange`, `attackRange`, `leashRange`, `patrolRadius`, `respawnSec`, `CombatStats`)
   - `Core\World\NpcController.cs` (đọc ĐỦ 223 dòng — `grid`/`parts`, `TickDivisor`, `Greeting`, `AutoChats`, `MenuOptions`, `QuestStatus`, `IsZoneChanger`)
   - `Godot\HsoWorldEntities2D.cs`
4. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\SimCore\Ecology\EcologySystem*.cs`, `EcologyEnumsAndStructs.cs`, `EcologyCatalogs.cs`
   - `src\Rendering\Realm2D\UnifiedYSortRenderer.cs` (Phase 06)
   - `src\SimCore\Combat\ActorSkillCombatSystem*.cs` (Phase 07)
   - `src\Map\ContinentWorldGenerator*.cs`

### 2. Nhiệm vụ chi tiết (100% Monsters, Bosses & NPCs)

#### A. SoA `WorldMonsterStore` & `WorldNpcStore` (`src/SimCore/Ecology/WorldMonsterStore.cs` & `WorldNpcStore.cs`)
1. **`WorldMonsterStore` (`MaxWorldMonsters = 8,192` slots `0-alloc` + Spatial Sector CSR Index)**:
   - Mỗi slot quái lưu:
     - `Alive`, `TemplateId` (`0..219`), `IsBoss` (`0/1`), `ZoneId`, `Level`, `MaxHp`, `Hp`, `Attack`, `Defense`, `MagicDefense`.
     - `SpawnX, SpawnY, PosX, PosY, PrevPosX, PrevPosY`, `KnockZ`, `KnockVz`, `IsSuspendedAirborne`.
     - `State` (`Idle=0, Roam=1, Chase=2, Attack=3, Dead=4`), `Facing` (`-1/+1`), `FrameIndex`, `AnimTime`, `EffectTime`.
     - `StateTimer`, `RespawnTimer`, `AttackCooldown`, `HurtTimer`, `HitFlashTimer`.
     - `RoamTargetX, RoamTargetY`, `AggroTargetKind` (`None/Unit/Citizen`), `AggroTargetSlot`, `AggroTargetGen`, `LastAttackerTeamId`, `LastAttackerKind`, `LastAttackerSlot`.
   - Hỗ trợ tra cứu nhanh trong bán kính qua `WorldMonsterSpatialGrid` (`0-alloc`, cell `64px`) để **Dân đi farm (`AutoHuntMonster`)**, **Lính/Tướng RTS**, và **AoE/Chain Skill** đánh trúng quái mượt mà với độ phức tạp O(1)/cell!
2. **`WorldNpcStore` (`MaxWorldNpcs = 512` slots `0-alloc`)**:
   - Lưu toàn bộ NPC đặt tại các làng, ngã tư, cổng dịch chuyển, doanh trại (`TemplateId` từ `86` NPCs trong `npcs.json`, `X, Y`, `Facing`, `FrameIndex`, `AnimTime`, `ZoneId`, `SettlementId`, `QuestStatus`, `NpcRole`: `Merchant/Blacksmith/QuestGiver/Guard/ZoneTeleporter/VillageElder`).

#### B. Phân Bố Quái, World Boss & NPC Trên Đại Lục Siêu Rộng (`WorldEcologySpawner.cs`)
Khi khởi tạo trận trên Đại Lục (`SimWorld.Initialize`):
1. **Phân Bãi Quái Theo 4 Vành Cấp Độ (`Lv 1 -> Lv 100+`)**:
   - Phân loại toàn bộ `220` mẫu từ `monsters.json` (tách quái thường theo `Level` và `36` Boss có `IsBoss == true`).
   - Đọc `map.WorldZones`:
     - **Bãi Quái Sơ Khai quanh mọi làng khởi đầu (`Vành 1`, `Lv 1–12`)**: spawn dày đặc quái cấp thấp (*Smiley thường*, *Ốc Sên*, *Sâu*, *Sói Non*...) ngay ngoài rìa an toàn làng để dân `Lv 1` vừa sinh ra có thể chạy ra farm lên `Lv 2 -> Lv 15` an toàn!
     - **Bãi Trung Cấp (`Vành 2`, `Lv 15–45`)**: quái rừng sâu, khu mỏ, đầm lầy, sa mạc tương ứng đúng cấp độ Zone.
     - **Bãi Cao Cấp (`Vành 3`, `Lv 45–80`)**: quái hang lửa, băng nguyên, ma thú cao cấp.
     - **Cấm Địa & 36 World Boss (`Vành 3–4` + điểm Boss rải rác đại lục)**:
       - Giữ công tắc `UseOriginalBossStats` (mặc định cân bằng RTS `BossHp = Clamp(baseBossHp, 8_000..450_000)`, `Respawn = 180–300s`; bật `Raw Stats` trong Settings/Sandbox nếu muốn giữ nguyên `HpOverride` & `RespawnSec` gốc `2,000,000,000 HP`).
       - Đảm bảo **toàn bộ 36 Boss & đa dạng 220 loại quái** đều có mặt trên Đại Lục Grand Map `2048x2048+`.
2. **Đặt 86 NPC Vào Làng & Cổng Dịch Chuyển**:
   - Làng trung tâm và các Settlement `T0..T3` tự động có NPC đứng đón khách/bán đồ/canh cổng (`Lính canh`, `Thợ rèn`, `Thương nhân`, `Trưởng làng`, `Người mẹ`, `NPC Chuyển khu` tại các Waygate/Portal) đúng `blockWidthTiles`/`blockHeightTiles` collision!

#### C. Port 100% AI FSM Quái & Cơ Chế Thưởng Farm/Boss (`WorldEcologySystem.cs`)
1. **AI Quái 1:1 `MonsterController.cs` (`StepMonsters` — `30Hz`, `Parallel.For` khi đông, `0-alloc`)**:
   - Giữ nguyên **100% hằng số & thông số `Template.Ai` từ `monsters.json`**: `MoveSpeed`, `AggroRange`, `AttackRange`, `LeashRange` (check target trong `LeashRange * 1.25f`), `PatrolRadius`, `AttackCooldownSec`, `IsFlying`, `CanMove`, `AnimFps = 10f`, `DefaultHurtSec = 0.25f`, `DefaultIdleMinSec..MaxSec = 1.2f..2.8f`, `DefaultRoamMinSec..MaxSec = 1.0f..2.2f`, `DefaultPatrolSpeedFactor = 0.65f`, `HitFlashTimer = 0.30s` (nhấp nháy 20Hz `0.05s`).
   - Port chính xác `MonsterController.Update`:
     - `Idle` <-> `Roam` (tuần tra quanh `SpawnX/Y` trong `PatrolRadius`, tốc độ `MoveSpeed * 0.65f`, `TrySlideMove` với `HalfWidth=8f, HalfHeight=6f` qua `CollisionGrid`, quái `IsFlying` bỏ qua vật cản mặt đất).
     - **Aggro**: khi có dân/lính/tướng của bất kỳ phe nào bước vào `AggroRange` (hoặc bị đánh trúng) -> `Chase` ở tốc độ `MoveSpeed`, vượt `LeashRange` rời bãi tự rút về `SpawnX/Y` và hồi máu.
     - **Attack**: vào tầm `AttackRange`, hết `AttackCooldownSec` -> đánh mục tiêu (dùng đúng `CombatStats` của `MonsterController.cs:139-150`: `Attack = Max(8, Level * (IsBoss ? 9 : 4) + 12)`, `Defense = MagicDefense = Max(2, Level * (IsBoss ? 4 : 2))`, `Crit = IsBoss ? 12% : 5%`, `Dodge = IsBoss ? 5% : 2%`, tính qua `SkillCatalog.CalculateDamage`, bật `HitFlash` & `TriggerKnockUp`!).
     - **Dead & Respawn**: chết -> chạy frame `dead`, đếm `RespawnSec`.
     - **Airborne / KnockZ**: chạy đúng công thức 20Hz `tickFrac = dt / 0.05f; KnockZ += dz * tickFrac; dz += 2f * tickFrac` và `SetAirborneKnockZ` khi trúng đòn treo không trung.
     - **Đêm Nguyệt Thực Đỏ (`Blood Eclipse`)**: tích hợp sự kiện `BloodEclipse` của RTS — khi trăng đỏ, quái gần làng kéo đợt tấn công làng (`Eclipse Wave`), hạ chúng được x2 XP & thưởng lớn!
2. **Vòng Khép Kín Farm Quái -> XP -> Lên Cấp -> Kinh Tế RTS**:
   - Hạ quái thưởng trực tiếp **XP** cho nhân vật hạ gục (+ `35%` XP chia cho đồng đội gần trong bán kính `180px`) và **Tài nguyên RTS** (`Crowns`/`Rations`/`Relic Shards`).
   - Nối trọn vẹn `ColonySimulationSystem.FarmHuntAi` (Phase 05) và `ActorSkillCombatSystem` (Phase 07) vào `WorldMonsterStore` để dân `AutoHuntMonster` & quân RTS có thể nhắm mục tiêu, bắn mọi skill, hất tung, gây buff/debuff lên quái!

#### D. Render 220 Quái + 36 Boss + 86 NPC Vào `UnifiedYSortRenderer` (`UnifiedYSortRenderer.MonstersNpcs.cs`)
Port 100% `EntityRenderHelper` + `HsoWorldEntities2D.cs` vào GPU MultiMesh `0-alloc`:
- Hỗ trợ **cả 2 định dạng sprite layout**: `"grid"` (`BottomCenter`, `flipX = Facing < 0`) và `"parts"` (`PartSpriteFrameData` với từng `PartFrameElement`).
- Vẽ kèm **`MonsterAttachedEffect`** (`monster_effects.json`).
- Áp **`KnockZ`** (dịch thân lên trên, giữ bóng dưới đất) và **`IsHitFlashing`** (chớp trắng 20Hz khi trúng đòn).
- Vẽ **Thanh HP Quái/Boss + Nhãn tên & `[Lv.X]`** và **Biểu tượng nhiệm vụ / tên NPC**.

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Tạo `tests/AetherCrown.Tests/RealmPhase08MonstersNpcsTests.cs`:
   - Kiểm tra **tất cả 220 `MonsterTemplate` và 86 `NpcTemplate`** đều emit quad hợp lệ (cả `"grid"` lẫn `"parts"` + `AttachedEffect`), không crash/null/out-of-bounds.
   - Test **Monster FSM**: `Idle -> Roam -> Chase -> Attack -> Dead -> Respawn`, kiểm tra `LeashRange` quay về bãi, `KnockZ` hất tung và `HitFlash`.
   - Test **End-to-End Citizen Farm Loop**: thả 10 dân `Lv 1` cạnh bãi quái `Lv 1–5` chạy 1,800 ticks -> dân tự chạy ra đánh quái bằng skill, hạ quái, nhận XP, lên `Lv >= 5`, tự cộng skill mới và tự nâng cấp trang phục!
   - Test **0-Alloc**: chạy 300 ticks mô phỏng 2,000 quái + 100 NPC tiêu tốn **0 bytes** heap allocation.
2. Chạy build & test:
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/14_MONSTERS_BOSSES_AND_SEASONS.md` và `00_INDEX_AND_INVARIANTS.md`.

### 4. Báo cáo bàn giao cuối Session #8
Báo cáo: số quái/boss/NPC thực tế sinh trên Đại Lục `2048x2048`, xác nhận cả `grid` và `parts` render 0 lỗi, kết quả end-to-end citizen farm test, 0-alloc & `ALL TESTS PASSED`.
