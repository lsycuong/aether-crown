# 20. HỌC VIỆN SĨ QUAN, ROGUELITE AETHER GAUNTLET, ONLINE CO-OP & ADAPTIVE MOBILE (SESSION #15)

> **Trạng thái**: `[Complete Edition — Cleanroom IP Verified (0 hits), Phase 0..31 PASS]`

Tài liệu kỹ thuật cho Phase 23, Phase 20, Phase 11 (Online Async/Co-op) và Phase 09 (Adaptive Mobile) trên **AETHER CROWN**.

---

## 1. Học Viện Sĩ Quan, Sư–Đồ & Ủy Thác Viễn Chinh (`PHASE_23` · `src/SimCore/Command/`)

- **Catalogs (`AcademyCatalogs.cs`, `AcademyEnumsAndStructs.cs`)**:
  - `12` Xuất thân (`ORG_M01..06` quân sự + `ORG_C01..06` dân sinh), `12` Danh hiệu (`OFC_T01..12`), `10` Trait Sư–Đồ (`MNT_01..10`), `6` Kỹ năng `W` truyền thụ (`SKW_01..06`), `4` Kỷ vật Hưu trí (`OKP_01..04`) và `16` Mẫu Ủy Thác (`EXP_01..16`).
- **Học Viện & Sư–Đồ (`AcademyAndExpeditionSystem.cs`)**:
  - Giới hạn `1` Học Viện/Vương quốc (`Era II+`, `450C + 650 Alloy + 120 Fuel`).
  - `TryStartMentorship`: tối đa `2` cặp song song, Sư Phụ `>= 4★` / `>= Lv 20` / `Elder`, Đệ Tử `FieldOfficer` hoặc `Heir Gen II+`, `18,000` ticks (`10` phút @ 30Hz, đóng băng trong Stasis `Watchlist #2`, tạm dừng không mất phí nếu Học Viện sập `Watchlist #8`). Hoàn tất mở `MNT_01..10` + `SKW_01..06` (`DSP_49`).
  - `FieldOfficer`: khóa trần `Lv 20`, `4` ô đồ (`[0..3]`), tuyệt đối không có `E`. Sa thải có `DismissLockoutTicks` `300s` (`9,000` ticks) + trừ `-3` Loyalty nếu vô cớ.
  - **Truyền Thừa Gia Tộc (`ExecuteDynastySuccessionFull`)**: đồng bộ `Colony.AgeTicksPerYear`; `SylvanElf`, `IronDwarf`, `Dragonblood` trường thọ (`Ageless`); `Human` (`75..90`) & `Orc` (`65..80`) hoãn nếu đang `InCombat`/`InDungeon` (`Watchlist #2/#13`), chuyển trọn **`100%` StarRank, Level, SkillTreeBits và 6 Ô Đồ** + khắc `Heirloom` + lưu `Elder` (tối đa `+10%`). Sĩ quan nghỉ hưu (`85..95`) hoàn `50%` XP vào `AcademyXpBank` + tặng `OKP_01..04` (`DSP_52`).
- **16 Ủy Thác (`AcademyAndExpeditionSystem.Expeditions.cs`)**:
  - Trần `3` Ủy thác song song (`ExpeditionSlot[16]`), `6` lựa chọn xoay vòng mỗi `5` ngày game.
  - `20s` (`600` ticks) timeout rời rìa nếu kẹt cổng (`Watchlist #3`); `0.00ms` khi `OffMap`; tỷ lệ tất định `0.55..0.95`.
  - **Tường lửa (`Watchlist #1`)**: `EXP_12` Relic Shards tối đa `1` lần / `10` ngày (`25..40`), `EXP_02` EggPity tối đa `1` lần / `10` ngày. Thất bại `Tier 3–4` có `45%` mở giải cứu phục kích `DSP_51` (`240s`); đồng minh sập giữa chừng hoàn `50%` (`Watchlist #8`).
- **AI & Lockstep**: `WWBrainAcademyHelper` (`0.2Hz`, tối đa `6` Sĩ quan/AI); Lockstep `63..66`; UI `Drawer 2 -> Tab 2 & Tab 3`.

---

## 2. Roguelite `Aether Gauntlet`, Biên Niên Sử, Gia Phả & 24 Đài Tưởng Niệm (`PHASE_20` · `src/SimCore/Progression/`)

- **`AetherGauntletSystem.cs` (`5` Hồi, `Heat 1..10`, `32` Mutators `RM_01..32`)**:
  - `7` loại nút (`Skirmish`, `ConvoyAmbush`, `QuickVault`, `EliteDuel`, `FieldInn`, `VelvetCaravan`, `ActBoss`), `SupplyCap` `32 -> 64`, `GenerateGauntletRailLoop = true` cho `titan_rail` (`Watchlist #5`).
  - Sàn bảo hiểm HP Kỳ Hạm `>= 25%` sau thắng (`>= 20%` ở `Heat 9–10`), `FreeReinforceSupply = 8..12`, tiêu thụ `1 Rations / 4 Supply`, tối đa `8` Mutator (`MutatorIds[8]`, nâng cấp `+` tại Quán Trọ) với `ICD 0.5s..25s` & `0-alloc` `MutatorKillCounter`.
  - **Tường Lửa Kinh Tế (`Watchlist #1`)**: `RogueliteRunState` cô lập hoàn toàn, `CommitAccountMetaRewards` chỉ ghi Skin/Emblem & mở Pool `BP07`/`BP08` vào `DynastyVaultData` — `0` tài nguyên/đồ chảy vào Save Chiến dịch.
- **Biên Niên Sử, Gia Phả, Timelapse & Đài Tưởng Niệm (`ProgressionAndChronicleSystem.cs`, `ProgressionAndChronicleSystem.Timelapse.cs`)**:
  - `ChronicleEntry[512]` (`16B`/mục, `CHR_01..24`, bảo toàn sự kiện Major).
  - `DynastyNode[256]` (`32B`/nút, trần `<= 64` `CivicLegend` theo `RenownScore`, `Watchlist #12`).
  - **Timelapse XOR-RLE**: lưới `64x64` 4-bit (`2 KB` keyframe + sai phân ngày `~150–400B/ngày` + `DailyStatSample[128]`), mở xem & xuất Poster PNG qua `F12` (`ToggleChronicleBook`).
  - **24 Đài Tưởng Niệm (`MON_01..06`)**: `BattleClusterTracker` (`24x24`), khoảng cách `>= 48` tiles, tránh Đường/Ray/Nhà hoặc bật `NonBlockingDecal` (`Watchlist #3`), `DSP_40/41`, `55/56/67` Lockstep.

---

## 3. Online Async & Co-op Lockstep 2–4 Người Chơi (`PHASE_11` · `src/Net/`)

- **`SocialAndAsyncBridge.cs`**:
  - `TryExportWorldCompanySnapshot`: xuất `128B` `MercenaryCompanySnapshot` có `Hyperbolic Soft-Cap` + `CRC32`, khóa cứng `!IsCreativeSandbox && !HasModdedCombatStats`.
  - `DynastyVaultStore.TryGrantAsyncMercGloryToken`: trần `3` Glory Tokens/tuần (`Watchlist #1`).
  - `LocalAsyncSocialBridge` (`ISocialBridge`): Bảng xếp hạng **Weekly Seed** kiểm định `ModHash == "vanilla" && !IsCreativeSandbox && FinalChecksum != 0`.
- **Co-op 2–4 Lockstep (`AcLockstepNet`, `GameBootstrap.NetAndReplay.cs`)**:
  - Đấu nối `_netSession` (`UDP 5123`, `AC-1.0`, `FlowCache.DeterministicSync = true`), `CoopShareSupply (38)` (hỗ trợ chuyển Rations/Crowns) & `FlagJointCrusade (39)`, Co-op Dungeon không pause thế giới (`IsCoopMode = true`, `Watchlist #2`), và **Hot-Reconnect Snapshot** (`NetPacketKind.SnapshotChunk = 13`) truyền `.acsave` v12 chia mảnh.

---

## 4. Nhánh Adaptive Mobile & Cleanroom IP (`PHASE_09` · `Watchlist #17` · `BLUEPRINT §5`)

- **Mobile Adaptive (`AetherInGameHud.MobileAdaptive.cs`, `GameBootstrap.TouchInput.cs`)**:
  - `DisplaySafeArea` (và mô phỏng tai thỏ `20:9` với `--mobile-preview`), mọi hit-target `>= 48–52 dp`, nút gạt `[PAN] <-> [BOX]` (`56x56 dp`), `[RTR]` (`54x54 dp`), Minimap góc trên-trái (`128x128 dp`, scale `0.8x`), Corps Dock đẩy xuống `y=266` không chồng lấn, Dispatch Feed tối đa `2` thẻ, `0.25s` giữ để kéo khung chọn quân + `2` ngón Pinch Zoom.
  - Tự động co `ColonySimulationSystem.EffectiveVisualCitizenCap = 30` trên mobile (`Watchlist #17`) và cấu hình Android preset **`texture_format/etc2_astc=true` (`ASTC/ETC2`)** tại `export_presets.cfg`.
- **Tổng Tẩy Sạch Cleanroom IP (`BLUEPRINT §5`)**:
  - Xóa sạch toàn bộ tàn dư cũ (`shaders/*.frag`, `translations/`, `music/`, `original_highlands/`, `res/`), cập nhật `ASSETS_CREDITS_AND_LICENSES.md` & `THIRD_PARTY_NOTICES.txt` (78 CC0 SFX + 11 Music Tracks + toàn bộ asset `gpt-image-2` 32 màu `AetherMasterPalette`), quét toàn repo -> `0` vi phạm.
