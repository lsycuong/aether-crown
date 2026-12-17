# 09 — Save/Load, Replay, Campaign Director, Endgame, Steam Release & Cleanroom v1.0

> **Trạng thái**: `[Complete Edition + Realm Phase 10 — Đã đồng bộ 100% với code thật: .acsave v15 (ACSV), .acreplay (ACRP2), AcLockstepNet (ACN2/ACLNINFO2 + Hot-Reconnect SnapshotChunk), Async 128B & Weekly Seed, Campaign 5 Chương, Aether Gauntlet, Build .acpack/.apk ASTC, --realm10 & Cleanroom IP Audit 0 hits]`

## Phạm vi file trên đĩa thuộc tài liệu này
- `src/Net/AcSaveGame.cs`, `.Read.cs`, `.RealmWorld.cs`, `.ActorMotion.cs`, `.MapUri.cs`, `src/Net/AcReplay.cs`, `.Checksum.cs`, `src/Net/AcReplay.Execution.cs`, `.Late.cs`
- `src/Net/AcLockstepNet.cs`, `src/Net/AcLockstepNet.Protocol.cs`, `.Protocol.Reliable.cs`, `src/Net/AcLockstepNet.Serialization.cs`
- `src/SimCore/Campaign/CampaignAndDirectorEnums.cs`, `CampaignAndDirectorSystem.cs`, `CampaignAndDirectorSystem.Events.cs`, `CampaignAndDirectorSystem.Crisis.cs`
- `src/SimCore/Colony/ColonySimulationSystem.SaveLoad.cs`, `src/SimCore/Combat/CombatSystem.SaveLoad.cs`, `src/SimCore/Economy/EconomyAndBuildSystem.SaveLoad.cs`, `src/SimCore/Ecology/EcologySystem.SaveLoad.cs`, `src/SimCore/Empire/EmpireProgressionSystem.cs`, `src/SimCore/Triggers/TriggerEngine.SaveLoad.cs`, `src/SimCore/FogOfWarSystem.cs`, `src/AI/AetherKingdomBrain.SaveLoad.cs`
- `src/IO/AcUserPaths.cs`, `src/IO/DynastyVaultStore.cs`, `src/IO/AcPackArchive.cs`, `src/IO/RwCampaignProgress.cs`, `src/IO/RwSteamPlatform.cs`
- `src/Game/GameBootstrap.NetAndReplay.cs`, `GameBootstrap.Match.cs`, `GameBootstrap.Hotkeys.cs`, `GameBootstrap.QaSession10.cs`
- `tests/AetherCrown.Tests/AetherCrown.Tests.csproj`, `Program.cs`, `Phase0Tests.cs`, `Phase8And9Tests.cs`, `Phase16Tests.cs`, `Phase26Session10Tests.cs`, `RealmPhase10FinalAuditTests.cs` (`--realm10`)
- `tools/build_exe.ps1`, `tools/AcPackTool/Program.cs`, `export_presets.cfg`, `project.godot`, `THIRD_PARTY_NOTICES.txt`, `docs/ASSETS_CREDITS_AND_LICENSES.md`

---

## 1. Kiến trúc Save/Load, Replay, Lockstep, Campaign & Release v1.0

1. **Save/Load nhị phân nén (`.acsave` v15 — Magic `ACSV`)**:
   - Đóng gói toàn bộ `SimWorld` + mọi subsystem (`Fog`, `Economy`, `Combat`, `Triggers`, `AetherKingdomBrain`, `Ecology`, `Empire`, `_queuedUnitOrders`, `_recentSingleSlots`, `Director`, `Colony` + `CitizenSpawnSerial`/`LastWorldTick`/`StepTick`, `Naval`, `Titans`, `Dungeons`, `Waygates`, `Governance`, `Terraforming`, `WarForge`, `Mercenaries`, `Trade`, `Academy`, `Progression`, `Commanders`, `WorldClock`, `Gauntlet`, `BuildingAndPropStore`, `FlowField` goals & `DeterministicSync`), cộng **toàn bộ trạng thái Realm Phase 10 (`v15`)**: `MatchSeed`, `WeatherOverrideTypeId`, `DefaultWeatherTypeId`, `WorldZones[].WeatherTypeId`, RLE `ZoneTilesetIdGrid`/ground edits, `ActorProfileData`, `ActorMotionState` + `HuntTargetKind == 3`, `WorldEcology.Monsters/Npcs` v15 details, và `ActorSkillCombatSystem` (`Buffs`/`Projectiles`/`Vfx` qua `ActorSaveCodec`) qua `GZipStream` (`CompressionLevel.Optimal`). Checksum `AcReplayLog.ComputeStateChecksum` (`src/Net/AcReplay.Checksum.cs`) hash đủ `UnitProfiles`, `ActorMotions`, `Citizens.Profile`, `WorldEcology`, `SkillCombat` & `WeatherOverrideTypeId`; kiểm định 100% save/load + 300-tick resume + 1800-tick determinism trong `RealmPhase10FinalAuditTests.cs` (`--realm10`).
   - Toàn bộ con trỏ `UnitSlot` (`TargetSlot`, `CargoParentSlot`, `AttachedParentSlot`, `LastAttackerSlot`, `MeleeRingTargetSlot`, `StatusLastBurnAttacker`, `TurretTargetSlots`, `BossUnitSlot`, `CommanderUnitSlot`, `AcademyBuildingSlot`, `EscortUnitSlots`, `TitanUnitSlot`, `SquadBackups`...) được remap qua `slotToIdx` <-> `spawnedHandles`; kiểm định 100% checksum parity (`AcReplayLog.ComputeStateChecksum`) qua Save/Load giữa lúc cận chiến, ấp trứng, Sư–Đồ/Ủy thác, Thủy triều/Thảm họa (`600` tick), Dungeon `Tactical Stasis` (`180` tick) và Co-op Lockstep `SnapshotChunk` (`180` tick) trong `Phase34Session18Tests.cs`.
2. **Deterministic Replay (`.acreplay` — Magic `ACRP2` / `ACRP`)**:
   - Hỗ trợ đầy đủ `ReplayCommandKind` (1..26 + `32..48` + `49..59` + `60..67` + `70..81`). Checksum trạng thái FNV-1a 64-bit đối chiếu mỗi `60` tick.
3. **Lockstep Multiplayer & Online Async (`AcLockstepNet` + `LocalAsyncSocialBridge`)**:
   - UDP port `5123`, Broadcast Discovery (`ACLNPING` / `ACLNINFO2`), reliable turn/lobby packet (`ACN2`, `ACNT` fallback), `InputDelayTicks = 4`, ACK retransmit `80ms`, timeout `10s`, kick/ban `60s`, **Hot-Reconnect Snapshot (`NetPacketKind.SnapshotChunk = 13`)**, Co-op `2–4` người chơi (`IsCoopMode` Dungeon Arena không pause thế giới), xuất/thuê `128B` `MercenaryCompanySnapshot` và bảng xếp hạng `Weekly Seed`.
4. **30-Min Onboarding, 5-Chapter Campaign, Events/Contracts & Endgame (`CampaignAndDirectorSystem`)**:
   - **Onboarding `00:00 -> 30:00`**: Stages `0..4`, Night #1 (tick `6750`), Safety Net (~06:30 tick `11700`), Vaelen/Wolf egg (Hive #1), Lyra (Convoy #1), Mira + `10 Glory Tokens` (Era II), Mini-Eclipse (`50400 -> 54000`), Veteran Skip & Wounded recovery `45s` trong 15 phút đầu.
   - **Chiến dịch 5 Chương (*The Sundered Reach* — `CampaignAndDirectorSystem.Chapters.cs` & `.Crisis.cs`)**: *Vaelen, Lyra, Mira, Thane Brok, Krag, Malakor, Vael-Nyx* dẫn chuyện qua Dispatch Feed + nhánh chọn Chương II/III/V với mục tiêu thực trên 4 vành đai (bỏ điều kiện tắt `era >= 2..4` / `KillCount >= 12` / spawn sát nhà), thời lượng thiết kế `6–10 giờ`.
   - **`EventDirector`**: `20` Dynamic Events + `8` Contracts, cooldown `240s` (`7200` ticks), ring buffer 8-slot chống lặp, `UnderSiege` grace, Daily Firewall tối đa `4` Glory Tokens/ngày (dư quy đổi Crowns + RelicShards).
   - **Endgame Crisis & `DynastyVaultStore` (`Ascension NG+` `I..X`)**: Track `AbyssalAwakening` (`2400` Supply + 3 pillars + Vael-Nyx) và `GrandCoalition` (`2000` Supply + Exhaustion%); Era-scaled Heirlooms (`0.50x` Era I, `0.75x` Era II, `1.00x` Era III+, Set bonus mở từ Era II); `CreativeSandbox` (`F11`) & Modded combat bị khóa ghi `DynastyVault`.
5. **UserData, Localization, Audio CC0 & Release `.acpack`**:
   - **`AcUserPaths`**: phân giải `RootDir` (cạnh `game_data.acpack` -> `portable.txt`/`.portable` `user_data/` -> `OS.GetUserDataDir()` -> `AppData/AetherCrown`), lưu `aether_settings.ini`, `dynasty_vault.json`, `saves/*.acsave`, `replays/*.acreplay`, `mods/*.acmod`.
   - **Cleanroom Asset Stack**: 15 locale JSON (`game_data/assets/localization/ac_*.json`, 222 keys/file), 78 SFX (`-14 LUFS`) + 11 music tracks trên 5 buckets (`-16 LUFS` normalized Ogg Vorbis), `PartAtlas` 60 FPS rig thay thế hoàn toàn sprite sheet cũ; giấy phép ghi rõ tại [ASSETS_CREDITS_AND_LICENSES.md](../ASSETS_CREDITS_AND_LICENSES.md) & `THIRD_PARTY_NOTICES.txt`.

---

## 2. Hợp đồng Hiệu năng, Determinism & Quy trình Release Steam PC v1.0

- **Determinism Gate**: Mọi RNG dùng `MatchSeed` (`SplitMix64` / `TeamState.RngState`), duyệt `ActiveIndices` có thứ tự, `FlowFieldCache.DeterministicSync = true` cho Replay/Multiplayer/Save-Load audit, toàn bộ subsystem tới Realm `WorldEcology`/`SkillCombat`/`Colony.CitizenSpawnSerial` tham gia `.acsave` v15.
- **Hot-Path `0-alloc` Gate**: `ProceduralBoneRigEvaluator.Evaluate` `0B` heap allocs across 500 evals; `SimStep <= 16.6ms`; Benchmark Release (`AetherCrown.exe` Intel Iris Xe): `--perf-qa --perf-heavy` đạt **415.5 FPS @158**, **233.0 FPS @271**, **187.6 FPS @2003**, **173.4 FPS @10003** (`p50=4.47ms`); `--perf-stress` (`4096x4096` + 6 `CitadelT3` + 100 dân + 1635–3235 quân Rig + 2 Boss + Titan + Cataclysm) đạt **85.3–86.8 FPS avg / P50=8.61–8.72ms (~115–116 FPS)**, `Sim=2.68–3.09ms`, `Sync=3.66–3.78ms`, `HullCap=4096->4096`, `ColCap=1024->1024`, headless `--phase34` 3600-tick soak `SimStep avg=3.81ms p95=7.23ms p99=8.41ms max=10.09ms`.
- **Cleanroom IP Gate**: Quét toàn bộ mã nguồn, shaders, scenes, tools, configs, docs & `build/dist` tìm từ khóa IP cũ -> **`0` hits**.
- **Lệnh build & kiểm định phát hành Steam PC v1.0**:
  ```powershell
  dotnet build AetherCrown.csproj -c Release
  dotnet run -c Release --project tests\AetherCrown.Tests\AetherCrown.Tests.csproj
  powershell -ExecutionPolicy Bypass -File .\tools\build_exe.ps1 -Mode Release
  ```
