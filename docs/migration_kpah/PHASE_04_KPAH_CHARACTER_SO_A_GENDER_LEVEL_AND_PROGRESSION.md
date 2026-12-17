# PHASE 04 — SoA Nhân Vật KPAH: Giới Tính Ngẫu Nhiên, 5 Phái, Cấp Độ Lv1→100+, Tự Động Cộng Skill, Trang Phục, Thú Cưỡi & Pet

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #4 (mới sạch)** sau khi Phase 03 đã PASS.

---

## Prompt Gửi Cho Agent (Session #4)

Bạn là kỹ sư gameplay & SimCore thực hiện **Phase 04/10**: tích hợp toàn bộ cấu trúc nhân vật KPAH vào `SimCore` (cả **Dân cư `VisualCitizenSlot`**, **Quân lính `UnitStore`**, lẫn **Tướng `CommanderStore`**) theo chuẩn Data-Oriented SoA `0-alloc`:
- **Giới tính ngẫu nhiên khi sinh ra** (`Male=1` / `Female=2`, tất định theo `MatchSeed`), khóa đồ chuẩn KPAH (`parts_index.json` + `skins.json`).
- **5 phái Ngũ Hành** (`KiemKhach`, `ChienBinh`, `PhapSu`, `DauSi`, `CungThu`).
- **Dân bắt đầu từ Cấp 1 (`Lv 1`)** rồi tăng cấp dần theo XP (từ farm tài nguyên, lao động, săn quái, chiến đấu).
- **Tự động mở khóa & tự động cộng điểm kỹ năng (`SkillLevels`)** theo đúng bảng `requiredLevelsByLevel` của `skills.json` khi tăng cấp.
- **Tự động nâng cấp Trang phục (Head/Body/Leg/Hat/Skin-Coat), Vũ khí (`WeaponStyleId` + `EnhanceLevel 0..15`), Thú cưỡi (`MountIndex`, Rồng, Thần Thú) & Pet (`PetIndex`)** tương ứng cấp độ, vai trò RTS và giới tính!

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\03_SIMCORE_MOVEMENT_AND_PHYSICS.md`, `10_CITIZEN_COLONY_LIFE.md`, `11_COMMANDERS_AND_CORPS.md`.
3. Đọc nguồn KPAH (CHỈ ĐỌC) tại `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `Core\Character\CharacterSchemas.cs`
   - `Core\Character\EquipmentManager.cs` (đọc toàn bộ, đặc biệt logic giới tính `CharacterGender`, `SetGender`, `counterparts`, `IsPartAllowedForGender`, `IsSkinAllowedForGender`, `ApplyClassDefaults`)
   - `Core\Companion\CompanionSchemas.cs`
   - `assets\kpah_character\char\classes.json`, `char\parts_index.json`, `char\skins\skins.json`, `weapons\weapons.json`, `mounts\mounts.json`, `pets\pets.json`, `skills\skills.json`
4. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\SimCore\UnitStore.cs`
   - `src\SimCore\Colony\ColonyEnumsAndStructs.cs`
   - `src\SimCore\Colony\ColonySimulationSystem.Citizens.cs` & `.Careers.cs` & `.Lifecycle.cs`
   - `src\SimCore\Command\CommanderStore.cs` & `CommanderSimulationSystem.cs`
   - `src\KpahHso\Catalogs\KpahHsoMasterCatalog*.cs` (từ Phase 01)

### 2. Nhiệm vụ chi tiết (0-Alloc SoA, 100% Luật KPAH)

#### A. Struct & SoA `KpahCharacterProfile` (`src/SimCore/Kpah/KpahCharacterStore.cs`)
Thiết kế 1 struct phẳng không chứa reference heap (dùng được cho cả `UnitStore[65536]` lẫn `VisualCitizenSlot` — đồng thời nâng `MaxVisualCitizens` từ `100` lên `512` hoặc `1024` để làng RTS đông dân KPAH thật hơn mà vẫn `0-alloc`!):
```csharp
public struct KpahActorData // value type thuần, 0-alloc
{
    public byte Enabled;           // 1 = thực thể dùng hệ nhân vật KPAH
    public byte ClassId;           // 0=KiemKhach, 1=ChienBinh, 2=PhapSu, 3=DauSi, 4=CungThu
    public byte Gender;            // 1=Male, 2=Female (ngẫu nhiên tất định khi sinh)
    public byte Level;             // 1..150 (dân mới sinh = 1)
    public uint Exp;               // XP hiện tại
    public uint ExpToNext;         // XP cần để lên cấp kế
    public short HeadId;           // char/head/{id}
    public short BodyId;           // char/body/{id}
    public short LegId;            // char/leg/{id}
    public short HatId;            // -1 = không đội mũ, >=0 = char/hat/{id}
    public short SkinIndex;        // -1 = không mặc skin/áo choàng, >=0 = index trong AllSkins
    public byte WeaponStyleId;     // styleId trong weapons.json của ClassId
    public byte WeaponColorIdx;    // index màu vũ khí
    public byte EnhanceLevel;      // 0..15 (>=9 bật hào quang chân + ánh sáng vũ khí)
    public sbyte MountIndex;       // -1 = đi bộ, 0..N = index Mount/Dragon/ThanThu
    public byte MountKind;         // 0=None, 1=NormalMount, 2=Dragon, 3=ThanThu
    public byte MountVariant;      // index màu thú cưỡi
    public sbyte PetIndex;         // -1 = không có pet, 0..41 = index 42 pets
    // Trạng thái kỹ năng (tối đa 10 skill / class — lưu level 0..10 dạng fixed bytes):
    public byte SkillLv0, SkillLv1, SkillLv2, SkillLv3, SkillLv4;
    public byte SkillLv5, SkillLv6, SkillLv7, SkillLv8, SkillLv9;
    public byte ClanSkillId;       // skill bang hội mở ở cấp cao
    public byte ClanSkillLv;
    public byte UnspentSkillPts;   // tự động cộng ngay vào skill ưu tiên khi lên cấp
    // Chỉ số chiến đấu KPAH dẫn xuất theo Level + Gear + Class:
    public int MaxMp;
    public int CurrentMp;
    public int Attack;
    public int Defense;
    public int MagicDefense;
    public float CritChancePct;
    public float BaoKichChancePct;
    public float ArmorPiercePct;
    public float DodgeChancePct;
}
```
- Lưu `KpahActorData[] UnitKpah = new KpahActorData[UnitStore.Capacity]` trong `KpahCharacterStore` (gắn trực tiếp vào `SimWorld.KpahChars`), và nhúng/đồng bộ `KpahActorData` cho từng `VisualCitizenSlot` (và `CommanderSlot` liên kết thẳng với `UnitStore` slot của Tướng!).

#### B. Hệ Thống Giới Tính Ngẫu Nhiên & Khóa Trang Phục Chuẩn KPAH (`KpahGenderAndGearResolver.cs`)
Port 100% logic giới tính của `EquipmentManager.cs` sang dạng O(1) không cấp phát:
1. **Sinh Giới Tính Ngẫu Nhiên Tất Định**:
   - Khi sinh Dân mới (khởi tạo làng, sinh con từ `TentHeart` ở `Age = 0`, hay spawn quân từ nhà lính):
     - Dùng PRNG tất định từ `MatchSeed` + `TickNumber` + `EntitySerial` để gieo `Gender = Male (1)` hoặc `Female (2)` (tỷ lệ 50/50, riêng sinh con trong `ColonySimulationSystem` đảm bảo cập nhật luôn `VisualCitizenSlot.Gender` khớp 100% `Male=0 <-> KPAH Male=1`, `Female=1 <-> KPAH Female=2`).
2. **Ràng Buộc Giới Tính 100% Chuẩn `parts_index.json` & `skins.json`**:
   - Mọi thao tác gán `HeadId`, `BodyId`, `LegId`, `HatId`, `SkinIndex` **bắt buộc** đi qua bộ lọc `Catalog.IsPartAllowedForGender(slot, id, gender)` và `Catalog.IsSkinAllowedForGender(skinIdx, gender)`.
   - Nếu đổi giới tính hoặc tìm bộ đồ tương ứng: sử dụng bảng `counterparts` từ `parts_index.json` (y hệt `EquipmentManager.SetGender`), fallback sang `DefaultMale`/`DefaultFemale` của `classes.json`.
   - Không bao giờ để nhân vật Nam mặc váy Nữ hoặc nhân vật Nữ mặc đầu/áo khóa Nam!

#### C. Hệ Thống Thăng Cấp Từ Lv 1, Tự Động Cộng Skill & Lên Đồ / Thú Cưỡi / Pet (`KpahProgressionSystem.cs`)
1. **Ánh Xạ Vai Trò RTS -> 5 Phái Ngũ Hành KPAH**:
   - **Dân mới sinh (`Lv 1`)**: mặc định gán phái theo tiềm năng cao nhất (`Potential[6]`) hoặc random tất định trong 5 phái (`FarmerGatherer/BuilderForester` -> `ChienBinh`/`DauSi`, `MilitiaSoldier` -> `KiemKhach`/`ChienBinh`, `HealerMage` -> `PhapSu`, `MerchantCaravan` -> `CungThu`, `BlacksmithCrafter` -> `DauSi`).
   - **Quân lính RTS (`UnitStore`)**: tự động ánh xạ mọi loại unit bộ binh/cung/pháp sư/kỵ binh/cận chiến sang 5 phái KPAH tương ứng (cận chiến kiếm/nhanh -> `KiemKhach`, trọng giáp/đại đao -> `ChienBinh`, tầm xa cung/súng -> `CungThu`, phép/hỗ trợ/hồi máu -> `PhapSu`, búa/phá công trình/tank -> `DauSi`), kể cả 3 Tướng chính (`Vaelen -> KiemKhach`, `Lyra -> PhapSu`, `Mira -> CungThu`) & Sĩ quan phong từ dân/lính!
2. **Đường Cong Cấp Độ `Lv 1 -> Lv 100+` (`GrantExp`)**:
   - Dân mới sinh / lính mới tuyển bắt đầu ở **`Level = 1`**, `Exp = 0`, `ExpToNext = ComputeExpToNext(1)` (công thức mượt, ví dụ `80 + lv * lv * 28` để lên `Lv 2..10` nhanh thấy rõ ngay trong vài phút đầu trận, `Lv 10..50` tăng đều khi farm quái & đánh trận, `Lv 50..100+` cho cựu binh & Tướng).
   - Nguồn nhận XP:
     - Dân làm ruộng / khai thác / xây dựng / rèn -> nhận XP định kỳ mỗi chu kỳ làm việc (tăng dần từ `Lv 1` kể cả ở hậu phương).
     - Dân/Lính/Tướng đánh và hạ quái HSO hoặc quân địch -> nhận XP chiến đấu lớn (gấp bội khi hạ Boss HSO).
   - Mỗi lần `Exp >= ExpToNext`: tăng `Level++`, hồi 100% HP/MP, phát event `LevelUp` (để Phase 07 bật hiệu ứng Vfx lên cấp + text `"LÊN CẤP!"`), tính lại toàn bộ `CombatantStats` và đồng bộ `UnitStore.MaxHp`/`Hp`/`MaxSpeed` (hoặc `VisualCitizenSlot.MaxHp`/`Hp`).
3. **Tự Động Mở & Tự Động Cộng Điểm Skill (`AutoAllocateSkills`)**:
   - Mỗi lần lên cấp (và ngay lúc khởi tạo `Lv 1`):
     - Duyệt danh sách skill của `ClassId` trong `KpahHsoMasterCatalog.GetClassSkills(classId)` (48 class skills chia cho 5 phái, ~9–10 skill/phái).
     - Kiểm tra `skill.RequiredLevelsByLevel[nextLv] <= actor.Level`:
       - Skill cơ bản (`skillId == 0`) luôn mở sẵn ở `Lv 1` (`SkillLv0 >= 1`).
       - Khi `actor.Level` đạt mốc yêu cầu mở skill mới (theo đúng `RequiredLevelsByLevel` của `skills.json`) -> tự động mở skill đó lên `Lv 1` ngay!
       - Điểm skill tích lũy mỗi cấp được **tự động cộng ưu tiên**: (1) mở skill mới vừa đủ cấp -> (2) nâng skill chủ lực & skill passive/buff của phái -> (3) nâng đều lên tối đa `Lv 10` (mỗi lần nâng kiểm tra `RequiredLevelsByLevel[curLv] <= actor.Level`).
     - Ở cấp cao (`Level >= 40` hoặc Sĩ quan/Tướng), tự mở thêm `ClanSkillId` từ 8 skill bang hội.
4. **Tự Động Lên Đời Trang Phục, Vũ Khí, Cường Hóa, Thú Cưỡi & Pet Theo Cấp (`ApplyEquipmentProgressionForLevel`)**:
   - Thiết kế bảng bậc trang bị **dữ liệu hóa từ chính `parts_index.json`, `weapons.json`, `skins.json`, `mounts.json`, `pets.json`** (không hardcode ID rác — chỉ chọn từ danh sách ID thực sự tồn tại & hợp giới tính!):
     - **`Lv 1–9` (Tân Thủ / Dân Sơ Khai)**: `DefaultMale`/`DefaultFemale` (đồ vải mộc), không mũ (`HatId = -1`), vũ khí `styleId = 0`, `EnhanceLevel = 0`, đi bộ (`MountIndex = -1`), không pet.
     - **`Lv 10–19` (Nhập Môn)**: Mở set áo/quần/mũ bậc 1 (đúng giới tính), vũ khí bậc 2, `EnhanceLevel = 3`.
     - **`Lv 20–29` (Chiến Sĩ)**: Set giáp bậc 2 + mũ chiến, vũ khí bậc 3, `EnhanceLevel = 6`, bắt đầu nhận **Ngựa chiến (`horse`)** cho kỵ binh / dân cấp 20+ đi tuần/chạy hàng nhanh hơn!
     - **`Lv 30–44` (Tinh Anh)**: Set giáp bậc 3, vũ khí bậc 4, **`EnhanceLevel = 9`** (kích hoạt hào quang chân + sáng vũ khí KPAH!), mở **Thú cưỡi chiến đấu (`soi`, `trau`, `cop`, `hactho`, `tuanloc`)**, mở **Pet bậc 1** (`pets.json`).
     - **`Lv 45–64` (Cao Thủ)**: Set giáp bậc 4 + **Áo choàng / Skin (`skins.json` đúng giới tính)**, vũ khí bậc 5–6, `EnhanceLevel = 12`, thú cưỡi cao cấp + Pet bậc 2.
     - **`Lv 65+` / Tướng / Sĩ Quan Cấp Cao (Huyền Thoại)**: Set trang bị đỉnh cao + Skin hiếm đúng giới tính, vũ khí tối thượng, `EnhanceLevel = 15`, **Thú cưỡi bay / Phượng Hoàng / Hạc / Rồng (`rong`) / Thần Thú (`thanthu`)** + Linh Thú hiếm!
   - Ghi chú: Nếu người chơi chỉnh tay trang phục/thú cưỡi trong Sandbox/Inspector thì gắn cờ `ManualGearLock` để không bị auto-progression ghi đè.

#### D. Tích Hợp `ColonySimulationSystem` & `UnitStore`
- Khi `ColonySimulationSystem` sinh dân khởi đầu hay sinh trẻ em ở `TentHeart`:
  - Gọi `KpahProgressionSystem.InitNewbornOrNovice(...)` gán giới tính ngẫu nhiên, phái, `Level = 1`, đồ `Lv 1`, skill `Lv 1`.
  - Khi dân được phong làm Sĩ quan (`CommissionOfficerFromCitizen`) hay chuyển thành lính -> **giữ nguyên 100% `KpahActorData`** (giới tính, phái, cấp độ, XP, skill đã cộng, trang phục, thú cưỡi, pet)!
- Khi `UnitStore.Spawn` sinh lính quân sự: gọi `KpahProgressionSystem.InitUnit(...)` theo loại lính & Era/Tier nhà (lính cơ bản `Lv 1..5`, lính tinh nhuệ `Lv 15..30`, Tướng khởi đầu `Lv 10` tăng lên `Lv 100+`).

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Tạo `tests/AetherCrown.Tests/PhaseKpah04ProgressionTests.cs`:
   - Test **Random Gender Determinism**: sinh 200 dân cùng `MatchSeed` -> phân bố cả Nam & Nữ cân bằng (~40–60%), chạy lại cùng seed cho chuỗi giới tính y hệt 100%.
   - Test **100% Gender-Locked Gear**: chạy tiến hóa `Lv 1 -> Lv 100` cho cả 5 phái × 2 giới tính -> kiểm tra ở **mọi cấp** `IsPartAllowedForGender` và `IsSkinAllowedForGender` đều `true`, không có part ID nào lỗi/thiếu!
   - Test **Auto-Level & Auto-Skill**: nuôi 1 dân từ `Lv 1` bằng `GrantExp` lên `Lv 10, 25, 50, 80` -> xác minh skill tự mở đúng mốc `RequiredLevelsByLevel`, tổng cấp skill tăng đều, không vượt quá giới hạn cấp yêu cầu, `EnhanceLevel` đạt `>= 9` ở `Lv 30+`, thú cưỡi & pet tự trang bị đúng bậc.
   - Test **0-Alloc Hot Path**: `GrantExp` + `AutoAllocateSkills` + `ApplyEquipmentProgressionForLevel` cho 500 nhân vật tiêu tốn **0 bytes** heap allocation.
2. Chạy build & test:
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/10_CITIZEN_COLONY_LIFE.md` và `00_INDEX_AND_INVARIANTS.md`.

### 4. Báo cáo bàn giao cuối Session #4
Báo cáo: layout `KpahActorData` (số byte/slot), bảng mốc tiến hóa `Lv 1 -> Lv 100+`, kết quả test gender-lock/auto-skill/0-alloc, và `ALL TESTS PASSED`.
