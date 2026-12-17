# 18 — Luật Quốc Gia, Tòa Án, Hội Đồng (`PHASE_16`), Thảm Họa & Địa Hình Biến Đổi (`PHASE_17`)

> **Trạng thái**: `[Đã hoàn thiện Session #13 — Phase 29 Tests PASS 100%, gpt-image-2 + AetherMasterPalette 32 màu, Keyframe Curve + Skeleton2D, Dispatch Feed không popup chặn, DirtySector HPA* <= 2/tick & RLE Delta-Mask]`
> **Mục tiêu**: Đưa chiều sâu chính trị & chiến thuật địa hình vào Aether Crown: **20 Sắc Lệnh Vương Quốc (4 Nhánh)**, **10 Vụ Án Tòa Án (`TRB_01..10`)**, **Hội Đồng Các Chủng Tộc (`CNC_01..08`)** & trạng thái `Rogue Hegemon` nối qua `Dispatch Feed` + `Drawer 1 Tab 2` (cấm popup chặn màn hình `Watchlist #7`); cùng **4 Mùa Sinh Tồn**, **6 Thảm Họa Cổ Long/Địa Chất (`CAT_01..06`)**, **12 Công Trình Địa Hình (`TER_01..12`)**, **Đập Xả Lũ & Vỡ Băng**, **`SeasonHazardFlags` cho AI**, **`DirtySector` HPA\*** và **RLE Delta-Mask Save/Load**.

---

## 1. Phạm vi File trên Đĩa

| File / Thư mục | Vai trò |
|---|---|
| `src/SimCore/Governance/GovernanceEnumsAndStructs.cs` + `GovernanceCatalogs.cs` | Struct `TeamLawState`, `CouncilState`, `ActiveTribunalState`, `CachedLawMultipliers`, `PendingGovernanceDispatch`; Catalog 20 Sắc Lệnh (`LAW_01..20`), 10 Vụ Án (`TRB_01..10`), 8 Nghị Quyết (`CNC_01..08`) & 4 Thể Chế (`Archetypes`). |
| `src/SimCore/Governance/GovernanceSystem.cs` + `.MultipliersAndDispatch.cs` | Core `30Hz 0-alloc`: `RoyalInfluence (0..200)`, Era Law Cap (`1..4`), `BranchCd (300s)`, `RampUp (60s)`, `TransitionShock (180s, x2 LAW_08->06)`, `CachedLawMultipliers`, `PreviewLawImpact`, phản ứng `Commander.Loyalty` theo Trait, đóng băng khi Dungeon `Tactical Stasis 0.0x`. |
| `src/SimCore/Governance/GovernanceSystem.TribunalsAndCouncil.cs` + `.Council.cs` + `.SaveLoad.cs` | `TryOpenTribunal` / `ResolveTribunal` (auto-apply `[C]` khi hết `240s` Grace Timer, `TRB_02` cooldown `600s`/phe địch `Watchlist #1`), `StepCouncil` (họp ở Era II+ & `>= 3` phe, giải tán nếu `< 3`), `ComputeSeatVotes`, `TryLobbyAiMember`, `TriggerRogueHegemon` (`600s`) & `TryRepentRogueHegemon`, Export/Import nhị phân. |
| `src/SimCore/Terraforming/TerraformingEnumsAndStructs.cs` + `TerraformingCatalogs.cs` | `CataclysmKind` (`CAT_01..06`), `TerraformKind` (`TER_01..12`), `SeasonHazardMask`, `FloodWavefrontCell`, `TerrainDeltaMaskCodec` (nén **RLE Delta-Mask** cho `TerrainGrid` + `TerrainDynamicGrid`), Catalog 6 Thảm Họa & 12 Công Trình Địa Hình. |
| `src/SimCore/Terraforming/TerraformingSystem.cs` + `.Cataclysms.cs` + `.DamAndTunnels.cs` + `.SaveLoad.cs` | Core `30Hz 0-alloc`: `SeasonHazardFlags` (`64 KB` lưới `16x16` @ `1Hz`), `TryScheduleCataclysm` (khóa `< 25p` & Vành 1 `< 40p`, tối đa `2`, không trùng `Blood Eclipse`, `0%` Lõi Gacha), `TER_09` Đập Xả Lũ (`4s` còi -> `WaterHazardWavefront` `48t`), `TER_10` Hầm Dwarf (`24 Supply/p`, cấm Titan), `TER_12` Geo-Engine Spire (`1`/phe, `4` chế độ), `MarkDirtyTiles` đẩy vào HPA* `DirtySectorQueue`. |
| `src/SimCore/Ecology/EcologySystem.Seasons.cs` + `src/SimCore/World/SimWorld.Movement.cs` | Chuyển mùa cuốn chiếu `<= 2` hàng Sector/tick (Hạ ngập `Flooded` trừ `TER_04`, Thu cạn sông nông, Đông đóng băng trừ `TER_07`), `Brittle Ice` (`DSP_30` cảnh báo `<= 40` -> vỡ `0` nhấn chìm & cập nhật `MarkDirtyTiles`), hệ số di chuyển 4 mùa x `8` lớp. |
| `src/SimCore/Colony/ColonySimulationSystem.cs` + `.Commands.cs` | Đọc `FoodTaxMult`, `FaithRateMult`, `+15 Influence` khi Lễ Hội, giữ `55%` ruộng Đông với `TER_08` Nhà Kính & giảm `50%` hao sưởi với `TER_02` Lò Sưởi. |
| `src/AI/WWBrain.Seasonal.cs` + `AetherKingdomBrain.cs` | AI đọc `SeasonHazardFlags` `O(1)` để né `BrittleIce` cho quân `Heavy/Titan`, sơ tán khỏi `FloodRisk`/`CataclysmTelegraph`, và tuân thủ `Council` (`CNC_01`) trừ khi `Honor < 30`. |
| `src/Net/AcReplay.cs` + `AcReplay.Execution.cs` + `AcSaveGame.cs` | Opcode Replay `44..48` (`ToggleRoyalEdict`, `ResolveTribunal`, `CouncilVoteOrLobby`, `TriggerTerraformingAct`, `ActivateGeoEngineSpire`); `AcSaveGame.FormatVersion = 10` (giữ tương thích ngược `v1..v9`). |
| `src/Rendering/Batch/RwUnitBatchRenderer.TerraformingOverlay.cs` | Vẽ 12 công trình (`ter_buildings_atlas.png`), 6 Thảm Họa & Wavefront/CrackedIce/Fissure (`cataclysm_tiles_vfx_atlas.png`), diễn hoạt **Keyframe Curve (`DragonBonesCurveBank`) + `Godot Skeleton2D + Bone2D + Polygon2D`** cho guồng nước Đập `TER_09` & vòng cổ ngữ `TER_12`. |
| `src/UI/DispatchCatalog.cs` + `AetherInGameHud.GovernanceDrawer.cs` + `.PauseAndAtlas.cs` + `.SandboxPalette.cs` | Thêm `DSP_26..31` (`123..128`), nối `DSP_12/13/26/27` vào `Drawer 1 Tab 2` (`Edicts & Tribunal`, nút `>= 48dp`), lớp phủ `Lens F5` (`BrittleIce`, `FloodRisk`, `Dam` arrow, `Cataclysm` red ring), và nút Creative Sandbox. |
| `tools/asset_pipeline/generate_session13_assets.ps1` + `slice_session13_assets.ps1` + `tools/AcAudioGen/Program.cs` | Sinh asset qua **`gpt-image-2`** + **`palette_quantizer.py`** (`31–32` màu, no dither, hard alpha) + `9` SFX CC0 mới (`61` SFX tổng). |

---

## 2. Hợp đồng Kỹ thuật & Watchlist

1. **Zero Blocking Popups (`Watchlist #7`)**: Mọi Vụ Án Tòa Án (`DSP_12`), Kỳ Họp Hội Đồng (`DSP_13`), Sốc Luật (`DSP_26`), `Rogue Hegemon` (`DSP_27`), Cảnh Báo Thảm Họa (`DSP_28`), Thiếu Lương Đông (`DSP_29`), Nứt Băng (`DSP_30`) và Xả Lũ (`DSP_31`) đi qua `Dispatch Feed` với `Grace Timer` và lựa chọn mặc định an toàn; chi tiết xử lý nằm tại `Royal Court (F6) -> Tab 2: Edicts & Tribunal`.
2. **HPA\* Dirty Sector Budget & RLE Delta-Mask (`Watchlist #3`)**: Mọi biến đổi địa hình (`Cataclysm`, `Dam Wavefront`, `Bridge`, `Brittle Ice`, chuyển mùa cuốn chiếu) chỉ đánh dấu Sector `64x64` qua `MarkTileDirty`, giới hạn `Pathing.StepDirtySectors(2)` (`4.13ms` trung bình trên map `2560x2560` khi chạy full suite); lưu trữ qua `TerrainDeltaMaskCodec` nén RLE (`1,460 bytes` cho map test).
3. **Stasis & Anti-Farm (`Watchlist #1, #2`)**: `Governance` và `Terraforming` tự đóng băng khi `Dungeons.IsOverworldStasisActive == true`; `TRB_02` khóa `600s`/phe địch; Thảm họa `0%` rơi Lõi Gacha trực tiếp.

---

## 3. Nghiệm thu & Kiểm thử

- **Automated Suite**: `dotnet run --project tests/AetherCrown.Tests/AetherCrown.Tests.csproj -c Release` (`Phase 00..29` PASS 100%, `=== ALL TESTS PASSED ===`) kiểm chứng: 20 Luật + Anti-Flip-Flop + Transition Shock, Tòa Án không chặn input + Stasis, Hội Đồng + `Rogue Hegemon`, 6 Thảm Họa + 12 Công trình + Đập xả lũ + Hầm Dwarf, `2560x2560` DirtySector HPA* (`4.13ms < 16.6ms`), RLE Delta-Mask Save/Load v10 (`1,460 bytes`), AI né băng mỏng, và 61 SFX + 3 Atlas quantized `<= 32` màu.
- **Godot Visual QA**: `--qa-session13=qa_s13` (`318 FPS`) chụp xác nhận Đập Xả Lũ + Vỡ Băng + Geo-Spire + `DSP_12/30/31` trên `Dispatch Feed`, `Drawer 1 Tab 2`, và `Lens F5`.
