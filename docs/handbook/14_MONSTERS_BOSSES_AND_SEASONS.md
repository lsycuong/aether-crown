# 14 — Abyssal Wyrmbrood: Hang Quái, Nguyệt Thực Đỏ, 7 World Boss (Rig 60 FPS) & 4 Mùa

> **Trạng thái**: `[Hoàn chỉnh — đã kiểm chứng Phase 24 + 0-alloc + QA Sandbox]`
> **Mục tiêu**: Vận hành phe phản diện `Abyssal Wyrmbrood` (`AbyssalTeamId = 19`), 5 kiến trúc Hang Quái tự tiến hóa `T1 -> T5`, chu kỳ **Đêm Nguyệt Thực Đỏ (`Blood Eclipse`)**, **7 World Boss Multi-Phase** (gồm *Vael-Nyx* & *Sol-Aurex*), hệ thống **Rig 60 FPS Quái/Boss/Hang Quái + Skill Telegraph Decals**, **EggPity** chống cay cú RNG, và **4 Mùa Sinh Tồn** (`Spring/Summer/Autumn/Winter` + `Brittle Ice`).

---

## 1. Phạm vi File trên Đĩa

| File / Asset | Vai trò |
|---|---|
| `src/SimCore/Ecology/EcologyEnumsAndStructs.cs` | `HiveArchetypeKind` (5), `MonsterMutationMask` (6 bits), `WorldBossKind` (7), `EggKind` (15), `TelegraphShape`, `HiveState`, `BossEncounterState`, `TelegraphZone`, `BloodEclipseState`, `SeasonDirectorState`, `BattlefieldCarrion`, `TeamEcologyLootState` |
| `src/SimCore/Ecology/EcologyCatalogs.cs` | Bảng chỉ số tĩnh `HiveArchetypes[5]`, `WorldBosses[7]`, `BiomassTierThresholds`, ánh xạ `EggKind` theo Biome |
| `src/SimCore/Ecology/EcologySystem.cs` | Bộ điều phối `30Hz 0-alloc`, bảng tra `O(1)` theo `UnitStore` slot, `OnUnitKilled`, `GetIncomingDamageMultiplier`, `OnUnitDamaged`, `TryRollAndGrantEgg`, `TryGetRenderHints` |
| `src/SimCore/Ecology/EcologySystem.HivesAndEclipse.cs` | Spawn Hang theo Biome (`RegionHiveCap`), tiến hóa `Biomass`, ăn xác `Carrion -> MutationMask`, `AdaptiveResistPct[5]` (`<=20%`), tập kích đêm & **Đêm Nguyệt Thực Đỏ** 3 đợt sóng + `Eclipse Harvest` |
| `src/SimCore/Ecology/EcologySystem.Bosses.cs` | 7 World Boss (`70%/35%` Arena Objectives, `SkyPiercer Wing-Break -> Grounded`, `Interrupt 3.0s -> Staggered 6s +35% dmg`, `Leash 55 tiles`, *Vael-Nyx* `<10%` Desperation, *Sol-Aurex* Phoenix Egg rebirth) & `TelegraphZone` |
| `src/SimCore/Ecology/EcologySystem.Seasons.cs` | 4 Mùa (`SeasonDirectorState`), chuyển mùa cuốn chiếu `TransitionRowCursor` (`<= 2` hàng Sector/tick), `Brittle Ice` (`CrackedIce <= 40` -> `Shatter 0`), `TryCastWinterMiracle` |
| `src/SimCore/Ecology/EcologySystem.SaveLoad.cs` | Export/Import nhị phân tích hợp `AcSaveGame v4` |
| `src/Rendering/Rig/ProceduralBoneRigEvaluator.MonstersAndHives.cs` | Nội suy khớp `60–144 FPS` cho Quái, 7 World Boss (`Shadow/TailSeg0..2/WingL..R/Legs/Torso/NeckHead/LowerJaw/BossCrown`) & 5 Hang Quái sống (`HiveSpikes/Base/HiveMaw/HivePulseOrb/Cracks/Smoke/Debris`) |
| `src/Rendering/Vfx/RwVfxRenderer.Telegraphs.cs` + `shaders/rw_telegraph_decal.gdshader` | Batch `0-alloc` GPU MultiMesh vẽ vòng tròn/hình nón/đường thẳng `Skill Telegraph` & vòng vàng `Interrupt` trên mặt đất |
| `shaders/rw_terrain_water_lava.gdshader` + `src/SimCore/WorldClock.cs` | Tuyết phủ & băng sông Mùa Đông (`u_season_snow`), ánh trăng đỏ Nguyệt Thực (`u_blood_eclipse`) |
| `game_data/assets/rig_parts/` | `monster_parts_atlas.png` (`256x256`), `hive_parts_atlas.png` (`256x256`) |
| `game_data/assets/aether_crown/abyssal/` | `26` đơn vị/hang/boss/trụ `.ini` + icon PNG (`8 aby_*`, `5 hive_*`, `6 boss_*`, `7 obj_*`) |

---

## 2. Phe Phản Diện `Abyssal Wyrmbrood`, Hang Quái & Nguyệt Thực Đỏ

1. **5 Kiến Trúc Hang Quái (`HiveArchetypes`) & Tiến Hóa `T1 -> T5`**:
   - `hive_pack` (*Scavenger Den*, T1–T4, Đồng bằng/Hẻm núi), `hive_warren` (*Sub-Hive Warren*, T1–T4, Hẻm núi/Đầm lầy/Quần đảo), `hive_mycelium` (*Spore Brood-Nest*, T1–T5, `Biomass +35%`, Rừng Nấm/Đầm lầy), `hive_lair` (*Elemental Dragon Lair*, T2–T5), `hive_rift` (*Abyssal Tear*, T3–T5, Aegis, Vết Nứt Hư Không — T5 đánh thức **Vael-Nyx**).
   - Ngưỡng `HiveBiomass`: `0 (T1) -> 200 (T2) -> 500 (T3) -> 900 (T4) -> 1400 (T5)`.
   - **Ăn xác đột biến (`BattlefieldCarrion -> MutationMask`)**: Tối đa `1` đột biến ở T2, `2` ở T3+ (`Stonehide`, `Corrosive`, `UmbralCloak`, `AegisShell`, `BlightBurst`, `BloodFrenzy`).
   - **Kháng thích nghi mềm (`AdaptiveResistPct[5]`)**: Từ T3+, hệ sát thương chiếm `>45%` tổng sát thương vào Hang cộng tối đa `+20%` kháng mềm cho lứa quái sinh từ Hang đó (`CombatSystem.Synergies.Eval.cs`).
2. **Đêm Nguyệt Thực Đỏ (`Blood Eclipse`)**:
   - Chu kỳ 3 nhịp: `EarlyWarning` (`T-12p`), `BloodDusk` (`T-90s`), `EclipseActive` (`300s` = `9,000` ticks).
   - Tung **3 đợt sóng** (`0:00`, `1:45`, `3:20`) chia `60%` mũi ép cổng + `40%` đánh úp (`aby_drake` / `aby_stalker`).
   - **Disaster Budget Spacing**: Tắt bão tuyết chồng lấn trong 2 kỳ Nguyệt Thực đầu.
   - **Eclipse Harvest**: Thủ thắng toàn bộ định cư đến bình minh tặng `4` Lệnh Bài Vinh Quang, `1` Lõi Tinh Thể, `350` Relic Shards & x2 tỷ lệ rơi Trứng.

---

## 3. 7 World Boss Multi-Phase & `EggPity`

| ID | Tên World Boss | Biome | Cơ Chế Pha & Đặc Sản | Trứng Độc Quyền |
|---|---|---|---|---|
| `boss_ignis_vex` | **Ignis-Vex** | Sa Mạc Lò Rèn | Cone Telegraph `+Burn`, 3 `obj_lava_chimney` | `DragonFire` |
| `boss_glacirath` | **Glacirath** | Băng Nguyên | Circle Telegraph `+Chill` & `-60 IceIntegrity`, 4 `obj_frost_prism` | `DragonFrost` |
| `boss_mycelia_kor` | **Mycelia-Kor** | Rừng Nấm | Bộ binh mặt đất, 4 `obj_spore_cocoon` | `DragonVerdant` |
| `boss_thalassor` | **Thalassor** | Quần Đảo Mây Bão | Bay/Biển, 3 `obj_storm_pylon` | `DragonStorm` |
| `boss_krag_thul` | **Krag-Thul** | Hẻm Núi Thiết Vực | `Fortified`, Line Telegraph `+Stagger`, 3 `obj_stone_crystal` | `DragonStone` |
| `aby_sovereign` | **Vael-Nyx** | Vết Nứt Hư Không | **4 cánh + Vương miện**, Line Telegraph `-15 Morale`, 4 `obj_void_pylon` (`-70%` DR), **P4 `<10%` Desperation** | `DragonVoid` |
| `boss_sol_aurex` | **Sol-Aurex** | Thánh Tích Phong Ấn | Hóa **`obj_phoenix_egg` (`8,000 HP`, `12s`)** ở lần `0% HP` đầu tiên! | `PhoenixStar` |

- **Luật Chiến Thuật Chung**:
  - `Leash = 55 tiles` (`1,100 px`): rời đấu trường tự hồi `10% HP/s` bay về tâm.
  - Mốc `70%` & `35% HP`: dựng trụ Arena (`-60%` / `-70%` sát thương vào Boss). Phá sạch trụ ép Boss `Staggered` (`6–8s`, `+35%` dmg).
  - `SkyPiercer` tích lũy `WingBreakAccum` (`0..100`) ép Rồng đang bay đáp đất `Grounded 15s` (bỏ giảm `-50%` melee).
  - Cửa sổ gồng vàng `3.0s` (`InterruptRemainingTicks`): dính `Shock/Stagger`/Kỹ năng Tướng ngắt chiêu ngay -> `Staggered 6s`.
- **Bảo Hiểm Trứng (`EggPity[8]`) & Chống Farm (`Watchlist #1`)**:
  - Phá Hang T2+ không rơi Trứng cộng `+20% EggPity[biomeId]`; lần thứ 5 chạm `100%` chắc chắn rơi Trứng rồi reset về `0`.
  - Quái đẻ lẻ từ Hang ngừng rơi Relic Shards sau `15` con (`TotalUnitsSpawned <= 15`); bắt buộc đánh sập Hang hoặc hạ Boss.

---

## 4. Rig 60 FPS Quái/Boss/Hang Quái & 4 Mùa Sinh Tồn

1. **Khung Xương Quái & Boss (`ProceduralBoneRigEvaluator.MonstersAndHives.cs`)**:
   - Lắp ghép từ `monster_parts_atlas.png` (`Shadow`, `TailSeg0/1/2` uốn sin lệch pha `0.78 rad`, `WingLeft/Right` đập mượt hoặc khép khi `Grounded`, `LegBack/Front`, `Torso`, `NeckHead`, `LowerJaw` há rộng khi `Attack`/`SkillTelegraph`, `BossCrown` cho *Vael-Nyx* & *Sol-Aurex*).
   - Đủ toàn bộ trạng thái `IdleBreathe`, `Walk`, `Run`, `AttackWorkFire`, `SkillTelegraph`, `Staggered`, `Hurt`, `Wounded (<30% HP)`, `DeathCollapse` với `0 bytes` heap allocation.
2. **Hang Quái Sống**:
   - `HiveSpikes` (T2+), `BuildingBase` (phóng theo Tier), `HiveMaw` thở/nhịp tím (tăng tốc khi `EclipseActive`), rung lắc + `HivePulseOrb` nổi lên khi `SpawnCharge01 > 0.25`, `HiveCrackOverlay` + lửa tím + khói khi `< 50% HP`, và đống đổ nát khi sụp đổ.
3. **4 Mùa (`Spring / Summer / Autumn / Winter`)**:
   - Chuyển mùa cuốn chiếu `2` hàng Sector/tick (`DirtySectorQueue <= 2`).
   - **Mùa Đông**: Ruộng lộ thiên `Farm4Season` đóng băng (`0%` sản lượng), phủ tuyết trên `rw_terrain_water_lava.gdshader`, tăng tiêu thụ sưởi ấm, đóng băng sông thành `Frozen` (`IceIntegrity = 100` -> `CrackedIce <= 40` -> vỡ nhấn chìm quân nặng). Người chơi sống sót qua Đông bằng tích lương Thu, **săn quái/phá hang** (`GrantHuntRationsToTeam`), hoặc dùng **Phép Màu Thánh Địa (`TryCastWinterMiracle`)** giữ ruộng `65%` sản lượng & xóa `WinterCold`.

---

## 5. Hệ Sinh Thái Quái, Boss Thế Giới & NPC Thực Địa (Phase Realm-08)

- **Kho dữ liệu `0-alloc` Data-Oriented SoA**:
  - `WorldMonsterStore` (`Capacity = 8,192` + `WorldMonsterSpatialGrid` 64 px hash-bucket): quản lý toàn bộ **220 mẫu quái** (`36 World Bosses`) từ `realm_pack/world/monsters/monsters.json` (`Lv 1 -> Lv 135+`). Chuẩn hóa level thực (`ResolveEffectiveLevel`) và cân bằng `HP/Attack/Defense` khớp đường cong Cư dân & Quân đội AetherCrown khi `UseOriginalBossStats = false` (vẫn giữ tùy chọn `true` cho thông số Boss gốc `<= 2.1e9`).
  - `WorldNpcStore` (`Capacity = 512`): quản lý toàn bộ **86 mẫu NPC** từ `realm_pack/world/npcs/npcs.json` (bám offset tâm `+12 px` trục X, bán kính tương tác `64 px`, đồng bộ `TickDivisor` ở nhịp `20 Hz`, hỗ trợ 4 NPC chuyển khu `IsZoneChanger` & chặn ô đường đi `blockWidthTiles x blockHeightTiles`).
  - `WorldCarcassStore` (`Capacity = 2,048`): quản lý xác quái rơi tại chỗ (`CarcassStage.Meat` -> `CarcassStage.Bones` -> xóa sạch khi cạn).
- **Phân bổ Rải rác 4 Vành đai & Xen kẽ Boss (`WorldEcologySpawner.cs` + `.Monsters.cs`)**:
  - Vành đai 1 (`Lv 1..12`, giữ bán kính an toàn quanh làng `VillageSafeRadiusPx = 220 px`, giãn khoảng cách cụm `>= 74 px` với đàn nhỏ `1..2` con quanh làng) -> Vành đai 2 (`Lv 13..38`) -> Vành đai 3 (`Lv 39..78`) -> Vành đai 4 (`Lv 79..135+`), phân bố **36 World Bosses** xen kẽ theo từng tầng từ mini-boss đầu game đến trùm cuối (`MinBossSpacingPx = 220 px`).
- **AI FSM, Chiến đấu & Thu hoạch Thịt -> Xương (`WorldEcologySystem.cs`, `.SaveLoad.cs`, `ActorSkillCombatSystem.WorldMonsters.cs`, `ColonySimulationSystem.WorldHunt.cs`)**:
  - Máy trạng thái `30 Hz` (`Idle -> Roam -> Chase -> Attack -> Dead -> Respawn`) với `TrySlideMove` (`8x6 px`) hoặc bay `IsFlying` xuyên địa hình, `LeashRange`, `HitFlash` 20 Hz (`0.30s`), `KnockZ` nảy chí mạng & **Cung 5 (`Skill_AEO_CUNG_5`)** nhấc bổng mục tiêu qua `WorldMonsterOffset = 66,048` trong `ActorBuffCooldownStore`.
  - Khi quái chết rơi **Thịt (`Meat`)** tại chỗ: dân làng tự tìm đến thu hoạch qua `HuntTargetKind = 4` (`StockRations`), **sau khi hết Thịt xác chuyển sang Xương (`Bones`)** và dân làng tiếp tục thu hoạch phần Xương (`StockAlloy`, `Credits`, `RelicShards` từ Boss) tới khi dọn sạch; lưu/nạp trọn vẹn qua `AcSaveGame v15`.
- **Vẽ chung hàng đợi Y-Sort (`RealmWorldEntityPainter.cs`, `UnifiedYSortRenderer.MonstersNpcs.cs`)**:
  - Hỗ trợ `"grid"` (neo `BottomCenter`, `FlipX = Facing > 0` cho sheet gốc quay trái), `"parts"` (ID 110 *Lửa thiêng*, neo `TopLeft`), **34 hiệu ứng đính kèm** (`AttachedEffect` IDs 151/152 giữ `FlipX = false`), và sprite xác `24x24` (`world/objects/carcass_meat.png` / `carcass_bones.png` + thanh tiến độ Thịt/Xương).
  - Vẽ thanh máu quái/Boss (`30x4` / `44x5`), tên Boss, tên NPC xanh trời (`#64d2ff`), badge nhiệm vụ (`!` / `?` / `...`) trên `ActorLabelOverlayNode`, và lưu nạp trọn bộ qua `AcSaveGame v15`. Gate kiểm thử: `--realm08` (`2000 mobs + 100 NPCs x 300 ticks`, `0B` heap allocation) & `--realm10`.
- **Tăng Tần Suất Quái, Trận Pháp Bảo Hộ & Cơ Chế Boss Dẫn Quái Con (Phase 35 — `WorldEcologySystem.WardAndBossEscort.cs`)**:
  - Tăng mật độ đàn & số cụm quái trên các vành đai ngoài (`WorldEcologySpawner.Monsters.cs`), giảm `45%` thời gian hồi sinh (`RespawnSec * 0.55f`), bổ sung **Đợt Quái Hoang Định Kỳ (`WildSurgeIntervalSec = 32s`, `8` con/đợt)** và tăng đợt Nguyệt Thực lên `16` con tinh nhuệ; mọi điểm spawn/respawn/surge đều giữ khoảng đệm cách xa biên trận pháp bảo hộ tối thiểu **`WardSpawnBufferPx = 260px`** để không dồn quái sát lãnh thổ dân.
  - **Trận Pháp Bảo Hộ (`CanMonsterEnterWard`)**: Quái thường không có Boss dẫn đường bị chặn trượt dọc biên vuông, không thể vào hay nhắm công trình bên trong vùng bảo hộ Nhà Chính / Cờ Trận Pháp; **World Boss** được phép tiến vào tấn công công trình và tự động **hô hào/triệu gọi tối đa 6 quái con đi hộ tống (`EscortBossSlot`)** để cùng tràn vào đánh công trình trong trận pháp. Khi Boss bị hạ gục hoặc rời tầm chỉ huy (`> 420px`), quái con lập tức mất quyền xuyên trận pháp và bị đẩy bật ra ngoài. Kiểm chứng tại `Phase35MainHallWardsAndBossEscortTests` (`--phase35`).
