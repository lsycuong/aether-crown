# 08 — Project AETHER CROWN UI, 9-Slice Pixel Theme, Menus, HUD & Strategic Zoom

> **Trạng thái**: `[Đã cập nhật theo Session #16 — Hoàn thiện 100% Tiếng Việt (`ac_vi.json` đồng bộ `ac_en.json`, live switch trong Settings), Tinh gọn Main Menu/TopBar/Minimap Strip/Dispatch Feed/5 Drawers & Click trực tiếp mọi Công trình Colony + Nhà Lính/Waygate/Terraforming]`

## Phạm vi file trên đĩa thuộc tài liệu này
- **UI Data, Settings, Localization & Snapshot Bridge (Pure-C# — test bởi `AetherCrown.Tests`)**:
  - `src/UI/UiViewStateSnapshot.cs` (`StrategicZoomTier`, `EmpireDrawerKind`, `MapOverlayLens`, `DispatchCardState[16]`, `AcceptTradePact`/`AcceptAlliance`/`AcceptPeace`/`SendReliefAid`, `CorpsDockSlotState[8]`, `SettlementSummaryState[16]`)
  - `src/UI/DispatchCatalog.cs` (`All`: `DSP_01..DSP_18`, `Extended`: `DSP_19..DSP_27` Ngoại giao/Điệp báo, `DSP_53..DSP_55`)
  - `src/UI/RwGameSettings.cs`, `StringsLoader.cs`, `KeyBindingCatalog.cs`, `RwLeaderboardStore.cs`, `src/UI/Hud/InGameHudLogic.cs`
- **9-Slice Pixel Art Atlas, Icon, Font Việt (`SIL OFL 1.1`) & Theme (`SYS_10`)**:
  - `src/UI/Theme/AetherUiAtlas.cs`, `src/UI/Theme/AetherTheme.cs`
  - Font thương mại đủ dấu Tiếng Việt: `game_data/assets/fonts/aether_crown/` (`Lora-Bold.ttf`, `BeVietnamPro-Bold.ttf`, `BeVietnamPro-Regular.ttf`, `Silkscreen-Bold.ttf`) — đã xóa sạch `game_data/font/*`, `Arial.fnt`, `assets/gui/*.rml/*.rcss`, `res/layout/*`, `res/drawable/*`.
  - Asset nguồn: `game_data/assets/ui/aether_crown/ui_mega_atlas.png` + `aether_crown_crest.png` + `cursor_pointer.png`, app icon `res://icon.png` + `res://icon.ico`, ghi sổ bản quyền tại `docs/ASSETS_CREDITS_AND_LICENSES.md`.
- **Menus (`AetherMenuScreens`)**:
  - `src/UI/Menus/AetherMenuScreens.cs`, `.Pages.cs`, `.Settings.cs`
- **In-Game HUD (`AetherInGameHud`)**:
  - `src/UI/Hud/AetherInGameHud.cs`, `.SnapshotSync.cs`, `.TopBar.cs`, `.QuickGuide.cs`, `.NpcDialogue.cs`, `.GuidedPointer.cs`, `.Minimap.cs`, `.SelectionBar.cs`, `.SelectionBar.Buildings.cs`, `.SelectionBar.Citizen.cs`, `.DispatchFeed.cs`, `.Drawers.cs`, `.RoyalCourtDrawer.cs`, `.DiplomacyDrawer.cs`, `.PauseAndAtlas.cs`, `.SandboxPalette.cs`
- **Camera Strategic Zoom & Game Input**:
  - `src/Rendering/RwCamera.cs` (`0.35x..2.20x`, hysteresis `±0.05x`, `SetStrategicZoomTier`, `PageUp`/`PageDown`)
  - `src/Game/GameBootstrap.Input.cs`, `GameBootstrap.InputUx.cs`, `GameBootstrap.Hotkeys.cs`, `GameBootstrap.QaAether.cs`, `GameBootstrap.QaSession16.cs`

---

## 1. Tổng quan Kiến trúc UI & Luồng Điều Hướng Mới

```text
Godot Scene Tree
├── MenuLayer (CanvasLayer 20) -> AetherMenuScreens (Title trên nền diorama thế giới sống 2 Làng + Convoy + Dân Chibi, zero emerald_menu.tmx)
│   ├── Title Screen (Crest 128x128 + lore The Aether Debt + Continue / New Conquest / Sandbox / Load / Settings / Exit)
│   ├── New Conquest (Realm Map preview + The Aether Debt charter + Sovereign House / Era / AI / Crowns / Fog)
│   ├── Sandbox World (Map preview + Treasury / Fog / Rival AI toggle)
│   ├── Load Chronicle (.acsave v1..v15 browser từ AcUserPaths.SavesDir)
│   └── Settings & Runtime Log (Display, Camera, Audio, 15 Locales)
├── InGameHud (AetherInGameHud, CanvasLayer 15, đo bằng PerfScope.Hud)
│   ├── EmpireAtlasOverlay (FullRect phía sau HUD, bật tự động khi ZoomTier == EmpireAtlas < 0.65x)
│   ├── Top Bar (40px giữa trên: Crowns, Rations · Alloy, Citizen/PopCap, Avg Mood %, Era/Season/DayPhase, Zoom Tier, Pause/Speed/Menu)
│   ├── 5 Empire Drawer Tabs (trên-trái F6..F10) + Corps Dock (cạnh trái C1..C4)
│   ├── Bottom-Left: Zoom Presets (Z1/Z2/Z3/M) + 5 Overlay Lenses (F1..F5) + AetherMinimapControl (216/286px)
│   ├── Bottom-Right/Center: Sandbox Quick Bar (New Village + Convoy / Festival / Dispatch test) + Selection Bar
│   ├── Top-Right: Dispatch Alert Feed (tối đa 4 thẻ Xanh/Vàng/Đỏ, Grace Timer, PumpRations/HoldFestival/SendEscort/OpenDrawer)
│   └── Modals: EmpireDrawerShell (`Society F7 Tab 0` hiển thị & điều khiển sống từng Settlement, Bếp/Lều/Ruộng/Sàn nhảy/Thánh địa, Festival, Nâng cấp T1->T3) & PauseMenuOverlay
└── GameBootstrap._UnhandledInput / _UnhandledKeyInput
    ├── F1..F5: Map Overlay Lenses | F6..F10: 5 Empire Drawers | F11: Test Dispatch | Tab: Expand Minimap
    ├── Shift+G: Trả quyền ManualLock | Ctrl+F3: PerfOverlay | Shift+F3: Passability | Esc: Đóng Drawer / Pause
    └── MouseWheel / +/- / PageUp-PageDown: Strategic Zoom 3 Tầng mượt (0.35x .. 2.20x)
```

---

## 2. Bản đồ File -> Symbol Trọng tâm

| File | Symbol / Hàm chính | Vai trò |
|---|---|---|
| `UiViewStateSnapshot.cs` | `StrategicZoomTier`, `EmpireDrawerKind`, `MapOverlayLens`, `DispatchCardState[16]`, `ResolveZoomTier`, `PushDispatch`, `TickDispatches` | Cầu nối `0-alloc` giữa SimCore và HUD; giải ngưỡng Zoom 3 tầng với hysteresis `±0.05x` |
| `DispatchCatalog.cs` | `DispatchCatalog.All` (`DSP_01..DSP_18`), `DispatchCatalog.Extended` (`DSP_19..DSP_27`), `Get(ushort cardId)` | Danh mục tĩnh 18 mẫu cơ bản + 9 mẫu Ngoại giao/Điệp báo không chặn màn hình |
| `AetherUiAtlas.cs` | `AetherUiAtlas`, `GetIcon`, `CreateNineSliceStyle`, `GetMapThumbnail`, `TryLoadFont` | Nạp `ui_mega_atlas.png` + `ui_atlas_manifest.json` (`37` vùng `9-Slice` & icon `24x24`/`128x128`) qua `RwAssetVfs` |
| `AetherTheme.cs` | `PanelWoodStone`, `PanelParchment`, `PanelTopBar`, `PanelMinimapFrame`, `PanelDispatch`, `CreateButton`, `BuildWidgetTheme` | Dựng toàn bộ StyleBox bằng `StyleBoxTexture` 9-Slice (`TextureFilter.Nearest`), **0 `StyleBoxFlat`** |
| `AetherMenuScreens*.cs` | `ScreenId`, `Initialize`, `ShowTitleScreen`, `ShowScreen`, `BuildTitleScreen`, `BuildNewConquestScreen`, `BuildSandboxScreen`, `BuildLoadScreen`, `BuildSettingsScreen` | Bộ menu sạch của `Project AETHER CROWN` (`Title -> New Conquest / Sandbox / Load / Settings`) |
| `AetherInGameHud.cs` | `Snapshot`, `InitializeTheme`, `BindMatch`, `_Process`, `SyncSnapshotFromSim`, `TogglePaused`, `AdjustGameSpeed` | Vòng lặp cập nhật HUD tiết kiệm (`10Hz` TopBar, `15Hz` Minimap, `4Hz` Dispatch timers, `structHash` Selection) |
| `AetherInGameHud.TopBar.cs`, `.QuickGuide.cs`, `.NpcDialogue.cs` & `.GuidedPointer.cs` | `BuildTopBarAndDrawerTabs`, `BuildObjectiveTrackerAndQuickGuide`, `ShowNpcDialogue`, `StepGuidedPointer`, `ResolvePointerTarget` | TopBar + `? Hướng Dẫn Nhanh` 1 trang + Hộp Mục Tiêu `00:00` + Hộp Hội Thoại NPC Cố Vấn (`head/*/avatar` KPAH: Hạo Thiên/Băng Tâm/Thiết Chùy/Cường Chiến/Trưởng Lão) + Bàn tay chỉ dẫn động (`guide_hand_pointer.png`) bám trực tiếp lên nút mục tiêu/tạo quân |
| `AetherInGameHud.Minimap.cs` | `BuildMinimapAndLenses`, `ToggleMinimapSize`, `SetOverlayLens`, `AetherMinimapControl` | Minimap terrain `128x128` + Fog mask cached + vòng quan hệ ngoại giao & tuyến Convoy trên `Lens F3` + 5 nút `F1..F5` + `Z1/Z2/Z3` |
| `AetherInGameHud.SelectionBar.cs`, `.Buildings.cs`, `.Citizen.cs` | `BuildSelectionBar`, `RefreshSelectionBar`, `BuildSelectedColonyBuildingBar`, `BuildSelectedCitizenBar`, `TryPlacePendingColonyBuilding` | SelectionBar đa hình (`#043A34`/`#DDAC0E` KPAH UI cho nhân vật): Công trình Colony (`SettlementHall`, `Kitchen`, `DanceFloor`, `Hatchery`, `Farm`, `Hospital`, `Sanctum`, `Enclave`), `Waygate`, `Terraforming`, Nhà Lính (`CanBuildUnits` + `Rally` + `Infinite` + `[action_*]`), Tướng/Lính/Dân KPAH (`sk31.png` + `Potential[6]`) |
| `AetherInGameHud.DispatchFeed.cs` | `BuildDispatchFeed`, `RefreshDispatchFeedVisuals`, `OnDispatchActionClicked` | Hiển thị tối đa `3` thẻ Dispatch mảnh bên phải (tự mờ thẻ Xanh không khẩn cấp), đếm ngược `Grace Timer`, 1-click xử lý hoặc mở Drawer |
| `AetherInGameHud.Drawers.cs`, `.RoyalCourtDrawer.cs` & `.DiplomacyDrawer.cs` | `BuildEmpireDrawerShell`, `BuildLiveRoyalCourtContent`, `BuildLiveDiplomacyIntelTab`, `BuildLiveSocietyPulseContent` | Khung 5 Empire Drawers: `RoyalCourt (F6)` (`Tab 0..1` Tướng/Tỉnh + `Tab 2 Diplomacy & Intel`) & `Society (F7)` nối sống |
| `AetherInGameHud.PauseAndAtlas.cs` | `BuildAtlasOverlay`, `BuildPauseAndPerfOverlays`, `EmpireAtlasOverlay`, `DrawDiplomacyLensOverlay` | Lớp phủ Địa Chính Trị khi Zoom Tầng 3 (`< 0.65x`) hoặc bật `Lens F3` (lãnh thổ ngoại giao, tuyến Convoy, chiến tuyến, `SpyNet%`) |
| `RwCamera.cs` | `MinZoom=0.35f`, `MaxZoom=2.20f`, `CurrentZoomTier`, `SetStrategicZoomTier`, `RefreshZoomTier` | Camera mượt cho 3 tầng Strategic Zoom, pan WASD/Arrow/MMB (đã bỏ edge-scroll), zoom bám con trỏ |

---

## 3. Hợp Đồng Kỹ Thuật & Quy Tắc Sống Còn

1. **Zero `StyleBoxFlat` / Code-Drawn UI (`SYS_10`)**: Mọi khung bảng, nút, thanh tiến độ và icon đều lấy từ `ui_mega_atlas.png` với `TextureFilterEnum.Nearest`. Khi cần bổ sung icon/khung mới -> cập nhật `tools/asset_pipeline/generate_raw_ui.ps1` & `slice_ui_assets.ps1` (`gpt-image-2` + Nearest-Neighbor).
2. **Strategic Zoom 3 Tầng (`0.35x .. 2.20x`, Hysteresis `±0.05x`)**:
   - **Tầng 1 (`VillageLife`)**: vào ở `>= 1.35x`, thoát xuống ở `< 1.30x`.
   - **Tầng 2 (`TacticalRts`)**: `0.65x .. 1.34x`.
   - **Tầng 3 (`EmpireAtlas`)**: vào ở `< 0.65x`, thoát lên ở `>= 0.70x`; bật `EmpireAtlasOverlay` vẽ lưới khu vực, màu theo `MapOverlayLens` và pin địa chính trị.
3. **Zero Blocking Popups (`Dispatch Feed`)**: Mọi sự kiện từ SimCore đẩy vào `UiViewStateSnapshot.DispatchRing[16]` (chỉ dùng struct cố định, không cấp phát chuỗi trong `SimStep`).
4. **Full-Viewport Control dưới `CanvasLayer`**: Mọi root `Control` nằm trực tiếp dưới `CanvasLayer` (`AetherMenuScreens`, `EmpireAtlasOverlay`, `_drawerOverlay`) bắt buộc dùng `SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect)` và đồng bộ `Size = GetViewportRect().Size` khi resize để không bị lệch trái khi chạy desktop/expand aspect.
5. **Dual Build Sync (`Debug` vs `Release`)**: `Godot_v4.7.2-stable_mono_win64_console.exe` chạy từ `.godot/mono/temp/bin/Debug/` nếu chạy trực tiếp editor/CLI; luôn chạy `dotnet build -c Debug` trước khi kiểm thử Godot desktop và `dotnet build -c Release` + `dotnet run -c Release --project tests\AetherCrown.Tests\AetherCrown.Tests.csproj` cho test suite.
6. **Zero-Alloc Actor / Monster / Boss / NPC Inspector & Thanh Kỹ Năng (Phase 09)**:
   - `UiViewStateSnapshot` + `InGameHudLogic.SnapshotInspector.cs` đồng bộ `0-alloc` hồ sơ `ActorProfileData`, kỹ năng Ngũ Hành, hồi chiêu, buff/debuff, `WorldMonsterStore` và `WorldNpcStore`.
   - `AetherInGameHud.RealmIcons.cs`, `.SelectionBar.Actor.cs` & `.SelectionBar.ActorActions.cs`: Avatar đầu nhân vật (`char/head/*.json`), icon kỹ năng thật (`class_{0..4}_skills.png`, `clan_{0..7}.png`, khung `sk31.png`), thanh HP/MP/EXP, nút lên/xuống ngựa, lệnh Dân Chibi (`Farm Tài Nguyên`, `Tự Săn Quái`, `Về Làng Nghỉ`, `Phong Sĩ Quan` giữ nguyên level & trang bị) và inspector Quái/Boss.
   - `AetherInGameHud.NpcDialogue.cs`: Tương tác NPC thế giới (`Greeting`, `AutoChats`, `MenuOptions`) kèm hành động RTS cho Phu Dịch Chuyển (`Zone Teleport`), Thợ Rèn (`Cường Hóa Vũ Khí`), Thương Nhân (`Giao Thương`) và Trưởng Làng (`Lễ Hội` / `Nhiệm Vụ Săn Boss`).
   - `GameBootstrap.Input.cs` / `.InputUx.cs` / `.Hotkeys.cs`: Click chọn Dân/Lính/Quái/Boss/NPC/Công trình; RMB đánh quái/boss, farm prop, nói chuyện NPC, hoặc chạy bộ/cưỡi ngựa; phím `J` bật `TriggerActiveJump` (giữ nguyên `Space` nhảy tới cảnh báo).
   - `AetherInGameHud.Minimap.cs`: Vẽ nền `ContinentalOverview`, vùng `WorldZones`, Làng, Dân Chibi, 36 Boss Thế Giới và tôn trọng Fog of War.
   - `AetherMenuScreens.Pages.cs` + `GameBootstrap.Match.cs` + `AetherInGameHud.SandboxPalette.ActorControls.cs` (`F11`): Chọn kích thước lục địa (`1024`/`2048`/`4096`), số Faction AI (`1..19`), thời tiết mặc định (`Auto`/`Clear`/`Leaf`/`Snow`/`Flower`/`Rain`/`Storm`), Class Tướng khởi đầu, toggle `UseOriginalBossStats`, và tạo Actor/Quái/Boss tùy biến.
   - `AetherMenuScreens.Pages.cs` (`CreateScrollableCardBody`) + `AetherTheme.cs` (`VScrollBar`/`HScrollBar` 9-Slice): Cột thiết lập trong `New Conquest` và `Sandbox` dùng `ScrollContainer` (`HorizontalScrollMode.Disabled`) + `HFlowContainer` cho hàng mode checkbox + `OptionButton` (`ClipText = true`, `FitToLongestItem = false`) để khung dialog luôn vừa `viewport_height=640` và giữ nút footer (`Launch Conquest` / `Enter Sandbox`) hiển thị đầy đủ.
