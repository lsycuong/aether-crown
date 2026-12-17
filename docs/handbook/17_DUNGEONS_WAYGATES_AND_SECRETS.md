# 17 — Tactical Dungeons (`PHASE_14`) & Ancient Waygates, Codex & Secrets (`PHASE_21`)

> **Trạng thái**: `[Đã hoàn thiện Session #12 — Phase 28 Tests PASS, gpt-image-2 + AetherMasterPalette 32 màu, Tactical Stasis 0.0x Overworld, 12 Bẫy, Waygates + WG_SEAL + 6 Bộ Codex + 8 Diorama + 10 Bí Mật Lục Địa]`
> **Mục tiêu**: Mở rộng gameplay khám phá & chiến thuật phi-gacha cho Aether Crown: **4 Hầm Ngục Cổ Đại** (có cơ chế `Extraction`, `Alert 1..5`, 12 Bẫy cơ khí/ma pháp & `Tactical Stasis 0.0x` chơi đơn) và **Mạng Cổng Waygates (`WG_T1..T3`, `WG_BEACON_T4`, `WG_SEAL`)** cùng **24 mảnh Codex (`16 Monolith + 8 Diorama`)**, **10 Bí Mật Lục Địa** & **52+ SFX + nhạc `bgm_dungeon_tense.ogg` CC0**.

---

## 1. Phạm vi File trên Đĩa

| File / Thư mục | Vai trò |
|---|---|
| `src/SimCore/UnitStore.cs` | Thêm `byte[] ArenaId` (`0` = Overworld, `1..4` = Dungeon Arena slot) & `ushort[] ArenaSubGridOffset`. |
| `src/SimCore/Dungeons/DungeonEnumsAndStructs.cs` + `DungeonCatalogs.cs` | Fixed-capacity structs (`VaultInstanceState`, `VaultTrapProp`, `VaultLootEntry`, `VaultPoiNode`), bảng 4 Archetypes (`Rune`, `Dragon`, `Warren`, `Spire`), 12 Bẫy (`TR_01..TR_12`) & Drop Matrix. |
| `src/SimCore/Dungeons/DungeonSystem*.cs` | Core hầm ngục `0-alloc 30Hz`: Entry Supply Lock (`12..24`, `<=7`/unit, cấm Titan/Convoy/Water), `BuildFloorLayoutAndEntities`, `StepArenaTraps`, Alert `1..5` + Warden + Collapse (`45s`), `Recall Extract (3s + 350 Aegis)`, `Delve Deeper`, Emergency Pouch (`1..2` món) & `Wounded` Tướng (`Watchlist #13`), Export/Import binary cho SaveGame v9. |
| `src/SimCore/Exploration/WaygateEnumsAndStructs.cs` + `WaygateAndSecretsCatalogs.cs` | Struct `WaygateNode`, `SealPillarNode`, `CodexNode`, `SanctumNode`, `CodexAndSecretState`, thông số 4 tier Waygate, 6 Bộ Codex, 8 Diorama (`DIO_01..08`), 10 Bí Mật (`SEC_01..10`) & 8 Cổ Vật. |
| `src/SimCore/Exploration/WaygateAndCodexSystem*.cs` | Khởi tạo mạng cổng/Codex/Diorama/Thánh tích theo seed, Fuel upkeep (`AetherFuel`), `TryBeginWaygateJump` (ban Convoy/Titan/Water, `<=2` Rồng `2x Supply`, channel `4.0s`, báo động `DSP_18` tại `2.0s`, `PrevPos = Pos`), `WG_SEAL` (`r=28t`, chặn đích & ngắt kênh `-12% HP`), quét Codex (`6.0s`) & giải mã Bí Mật theo mùa/thủy triều/trung thành/nhật thực. |
| `src/SimCore/World/SimWorld.cs` + `.Movement.cs` | **Single-Player Tactical Stasis (`0.0x`)**: Khi `!IsCoopMode && HasAnyActiveVault`, đóng băng `TickNumber`, `Clock`, `Economy`, `Ecology`, `Colony`, `Empire`, `Naval`, `Diplomacy`, `Campaign`, toàn bộ unit `ArenaId == 0`; chỉ step `Dungeons` + unit/combat trong `ArenaId > 0`. Né tường Arena local grid (`IsArenaPassable`). |
| `src/SimCore/Combat/CombatSystem.Targeting.cs`, `.Turrets.cs`, `.Damage.cs` | Cách ly `Targeting`/`Turrets` theo cùng `ArenaId` (cấm bắn xuyên thế giới), áp `90%` DR cho Boss/Quái khi `TR_01 WardPylon` còn sống. |
| `src/AI/WWBrain.Waygates.cs` + `src/AI/AetherKingdomBrain.cs` | AI phòng thủ nhanh qua Waygate đúng chuẩn `30..48 Supply`, cắm `WG_SEAL` ở thành trì biên giới từ Era III+, kích hoạt xung `WG_SEAL` phá cổng địch. |
| `src/Net/AcReplay.cs` + `AcReplay.Execution.cs` + `AcSaveGame.cs` | Opcode Replay (`37 = TriggerWaygateJump`, `57 = EnterVault`, `58 = RecallOrAbortVault`, `59 = DelveVaultDeeper`), `AcSaveGame.FormatVersion = 9` lưu toàn bộ trạng thái Dungeon/Waygate/Codex. |
| `src/Rendering/Batch/RwUnitBatchRenderer.DungeonsWaygatesOverlay.cs` + `.Sync.cs` | `DungeonPoiUnderlayNode` (`ZIndex = -4` vẽ dưới lính/hero): nền đá Vault (`tiles_vault_*.png`), 12 Bẫy (`vault_traps_props_atlas.png`), cổng Waygate (`WG_T1..T4`), cột `WG_SEAL` (`r=28t`), Codex Monolith, 8 Diorama & Sanctum. |
| `src/UI/Hud/AetherInGameHud.DungeonsAndWaygates.cs` + `.Drawers.cs` + `DispatchCatalog.cs` | Thanh Vault Expedition HUD (`Floor`, `STASIS 0.0x OVERWORLD`, `Alert`, `Bag/Pouch`, `Pin Best Loot`, `EXTRACT`, `DELVE DEEPER`) & Sub-Tab `Archaeology Codex` trong `Society (F7)` dùng 9-slice `ui_codex_journal_9s.png`. Thêm `DSP_18..22`. |
| `tools/asset_pipeline/generate_session12_assets.ps1` + `slice_session12_assets.ps1` | Sinh ảnh `gpt-image-2` + quantize `AetherMasterPalette` (32 màu, no dither, hard alpha) cho toàn bộ atlas Vault, Traps, Bosses, Waygates, Dioramas & Codex UI. |
| `tools/AcAudioGen/Program.cs` | Bổ sung 10 SFX CC0 (`sfx_vault_gate_open`, `waygate_channel_hum`, `codex_tablet_chime`, v.v. -> 52 SFX) + `bgm_dungeon_tense.ogg` (`11` music tracks). |

---

## 2. Cơ chế Cốt lõi & Watchlist Bảo vệ

### 2.1 Hầm Ngục Cổ Đại (`PHASE_14`)
1. **Cách ly & Quy mô**: Hỗ trợ tới `4` Arena đồng thời (`128x128` tile cho T1–T2, `192x192` tile cho T3–T4). Hành lang rộng `>= 4` tile (thực tế carved `8` tiles) để không kẹt đội hình.
2. **Đội hình & Cấm Tướng/Titan (`Watchlist`)**:
   - Đem `1` Tướng chính (bắt buộc) + tối đa `12–24 Supply` quân (`<= 7 Supply`/đơn vị). **Cấm 100%** Titan, Convoy, Thủy quân (`MovementType.Water`) và unit Capstone > 7 Supply.
   - T2–T4 yêu cầu `Ấn Khai Môn` (`VaultKeys`, kiếm từ Boss/Thương nhân Chợ Đen). Lockout hồi hầm `3–5` ngày sau khi clear.
3. **Tactical Stasis (`0.0x` Overworld — `Watchlist #2`)**:
   - **Chơi đơn**: Khi vào hầm (`!IsCoopMode`), toàn bộ đồng hồ Overworld (`Clock`, `Economy`, `Waves`, `Hives`, unit ngoài map) đóng băng `0.0x`. Thanh HUD hiện rõ `STASIS 0.0x OVERWORLD`.
   - **Co-op Lockstep**: Đồng hồ map ngoài vẫn chạy bình thường, Quân đoàn ở nhà tự động chuyển sang thế thủ `Iron Bastion`, phát `DSP_21`, có nút `Abort (5s)`.
4. **12 Bẫy (`TR_01..TR_12`) & Alert (`1..5`)**:
   - `TR_01 WardPylon` (cung cấp `90%` Damage Reduction cho Boss/Quái cùng Arena khi còn sống), `TR_02 PulseFloor`, `TR_03 StaticPylon`, `TR_04 SoulBell` (`+12` Alert), `TR_05 MiasmaValve`, `TR_06 CrystalBulkhead`, `TR_07 SpawningSac`, `TR_08 ArcaneBeamGate`, `TR_09 SupplyBrazier` (hồi HP/Shield tại Tầng 2/4), `TR_10 HiddenSpikeSnare`, `TR_11 DormantTurret`, `TR_12 RecallCircle`.
   - `AlertScore` tăng `+0.35/s` (+ penalty từ bẫy): `>= 75%` (Alert 4) gọi `Vault Warden`; `>= 95%` (Alert 5) đếm ngược sập hầm `45s`. Clear Boss nhanh `< 45s` giảm `-15` Alert.
5. **Extraction & Khóa Gacha Tầng 1 (`Watchlist #1` & `#13`)**:
   - **Tầng 1 = `0%` rơi Lõi Triệu Hồi (`RelicCore`), `GloryToken` hay `DragonEgg`** — chỉ rớt `Alloy` / `AetherFuel` / `RelicShards` & item Emergency nhỏ.
   - Nút **EXTRACT (`3s`)**: Cấp ngay `350 Aegis` shield cho Tướng trong `3.0s` channel rồi hoàn trả toàn bộ đội hình về Overworld an toàn.
   - Thua trận/Sập hầm: Tướng **không chết vĩnh viễn**, tự động chuyển sang `Wounded` (`60s` hồi tại Thành trì) và giữ lại `1–2` món đã ghim trong **Túi Khẩn Cấp (`Emergency Pouch`)**.

### 2.2 Mạng Cổng Waygates, Codex & Bí Mật (`PHASE_21`)
1. **4 Cấp Cổng & Chặn Cổng (`Watchlist #11`)**:
   - `WG_T1` (Cap `30 Supply`, CD `150s`), `WG_T2` (Era III+, Cap `40`, CD `115s`), `WG_T3` (Era IV+, Cap `48`, CD `90s`), `WG_BEACON_T4` (đặt dã chiến `5 phút`, chỉ cặp `T2/T3`, cấm đặt trong `18` tile quanh Thành trì địch).
   - **Cấm 100%** Convoy, Titan, Tàu thủy; Rồng/Quái bay tính **`2x Supply` (tối đa `2` con/lượt)**; Unit `>= 5 Supply` tính `1.5x`.
   - Kênh dịch chuyển `4.0s`, tại giây thứ `2.0s` phát cảnh báo **`DSP_18` Waygate Surge** cho đối phương; khi dịch chuyển gán **`PrevPos = Pos`** để chống kéo giãn 1 frame trên GPU MultiMesh.
   - **Cột Phong Ấn `WG_SEAL`**: Tầm khóa `28` tiles, chặn cổng địch dịch chuyển vào vùng bảo hộ và chủ động phát xung ngắt cổng đang channel (`-12% HP` quân trong hàng đợi).
2. **6 Bộ Codex (`24` Mảnh) & 10 Bí Mật Lục Địa (Sức Mạnh Ngang — `0` Gacha)**:
   - Unit Trinh Sát hoặc Tướng đứng trong `5` tiles quanh Monolith / Diorama trong `6.0s` sẽ giải mã mảnh Codex; đủ `4/4` mở khóa buff kinh tế/quân sự ngang (ví dụ `COD_06` giảm `-15%` Waygate CD & `-10%` Fuel) và lộ tọa độ Bí Mật (`SanctumRevealedMask`).
   - **10 Bí Mật Lục Địa (`SEC_01..SEC_10`)**: Khớp điều kiện thế giới thực (Mùa Thu `SEC_01`, Thủy triều cạn `SEC_04`, Lòng trung thành làng `>= 70%` `SEC_07`, Nguyệt Thực Đỏ `SEC_08`, Đức tin `>= 100` `SEC_10`) để nhận Trứng Cổ Đại hoặc 8 Cổ Vật truyền đời.

---

## 3. Nghiệm Thu & Kiểm Thử

- Unit & Integration Suite: `dotnet run --project tests/AetherCrown.Tests/AetherCrown.Tests.csproj -c Release -- --phase28` kiểm chứng:
  1. `AetherMasterPalette` quantization (32 màu max, 0 semi-alpha) + `DragonBonesCurveBank` (`0B` alloc / `10,000` calls).
  2. Single-Player Tactical Stasis (`0.0x` Tick/Clock/Overworld unit đứng yên khi Dungeon Arena chạy bình thường), cấm Titan/Dragon `>7`/Water, `TR_01` WardPylon `90% DR`, Tầng 1 `0%` RelicCore, `Recall Extract (350 Aegis)`.
  3. Waygate Mass Cap, `WG_SEAL` `28t` block jump, `PrevPos == Pos`, `AcSaveGame v9` roundtrip, `52 SFX + bgm_dungeon_tense.ogg`.
- Live Godot Visual QA: `--qa-session12=qa_s12/session12` (`318–377 FPS`) chụp đủ 4 góc độ: Quantized Skeleton2D/Rig, Vault Arena Stasis & Traps, Waygate Channel & DSP_18, Society -> Archaeology Codex.

