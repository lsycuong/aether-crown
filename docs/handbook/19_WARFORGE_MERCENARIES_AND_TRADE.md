# 19. ARCANE WAR-FORGE, MERCENARY GUILDS, NEMESIS & TRADE WARFARE (SESSION #14)

Tài liệu kỹ thuật cho Phase 18, 19 và 22 trên codebase **AETHER CROWN**: hệ thống lắp ghép đơn vị cơ giới/huyền thuật **Arcane War-Forge**, **Hội Đánh Thuê & Nemesis Warlords**, và **Thương Hội + Chiến Tranh Kinh Tế**.

---

## 1. Arcane War-Forge (`PHASE_19` · `Drawer 3 Tab 3` · `src/SimCore/WarForge/`)

- **Catalog & Ngân sách (`WarForgeCatalogs.cs`)**:
  - **10 Khung thân (`CH_01..10`)**: `8` khung độc quyền phe (`CH_01..02` Human, `CH_03..04` Elf, `CH_05..06` Dwarf, `CH_07..08` Orc — **khóa cứng theo phe, không bao giờ mở qua Reclaim/Steal/Share Code chéo phe, Watchlist #4**) + `2` khung trung lập (`CH_09` Spider Walker, `CH_10` Nautilus Sub).
  - **8 Lõi năng lượng (`CR_01..08`)** chỉnh `PowerCap`, `WeightCap`, tốc độ, giáp/khiên, tàng hình (`CR_04`), tự reclaim (`CR_08`).
  - **16 Vũ khí (`WP_01..16`)** phân hạng Light/Medium/Heavy (`HardpointSize`) + hệ sát thương 5x5 (`Kinetic`, `Pierce`, `Arcane`, `Siege`, `SkyPiercer`).
  - **11 Cổ ngữ + 4 Boss Cores (`R01..11`, `BC_01..04`)** (`BC` giới hạn tối đa `2` đơn vị active/phe).
- **Công thức Validate & Overload (`WarForgeSystem.EvaluateBlueprint`)**:
  - Tổng Power không vượt `PowerCap`. Trọng lượng `WeightUsed <= WeightCap * 1.15f`; trong khoảng `100%..115%` bật cờ `IsOverloaded` (giảm tốc độ + tăng tản đạn).
- **Tự động gắn Tag & AI Counter (`ComputeWarForgeTags`)**:
  - Tự tổng hợp `ushort TacticalTagMask` 16-bit khi lưu/compile thành `RwUnitDef` động (`RuntimeTypeId >= 1024`, slot `16/phe`).
  - `WWDoctrine.UpdateEnemyTagExposure` quan sát đơn vị War-Forge qua Fog-of-War và `ComputeTacticalTagCounterMultiplier` phản hồi counter chuẩn xác (`AntiArmor`, `Stealth`/`Detector`, `AntiAir`, `Siege`).
- **Reverse-Engineering, Share Code & Proving Grounds**:
  - `OnWreckReclaimed`: chặn unit triệu hồi (`0%`), chặn mảnh phe mình (`0%`), chặn khung độc quyền phe khác (`0%` khung và chuyển hướng tối đa `+20%` vào vũ khí/lõi), trần chống spam `+50%/phút`.
  - Share Code chuẩn `ACWF-XXXX-XXXX-XXXX-XXXX` (Base32 + CRC16) và xuất `.ini` (`ExportToIni`) + mô phỏng thử 15s (`RunProvingGroundsSample`).
- **Render 0 VRAM thừa (`ProceduralBoneRigEvaluator.WarForgeAndNemesis.cs` + `RwMegaAtlas`)**:
  - Lắp ghép trực tiếp `PartAtlasSheet.WarForgeChassis` (`256x256`, `64px/ô`) và `PartAtlasSheet.WarForgeWeapons` (`128x128`, `32px/ô`) lên `DragonBones` Keyframe Rig bằng `TurretAnchors[dir5, slot]` mà không tạo texture/GPU page phát sinh.

---

## 2. Hội Đánh Thuê, Bảng Truy Nã & Nemesis Warlords (`PHASE_18` · `Drawer 1 Tab 3` · `src/SimCore/Mercenaries/`)

- **6 Hạng Guild (`E..S`) & 10 Đại đội (`MC_01..10`)**:
  - Giới hạn chặt **1 Đại đội** ở Rank `E..C`, nâng tối đa **2 Đại đội** ở Rank `B..S` (`ExcludeAsyncPinned` chỉ mở thêm slot bạn Async ở Rank `S`).
  - Mỗi slot chạy hợp đồng chuẩn `14,400` ticks (`480s @ 30Hz`), cho phép gia hạn `+360s`, kích hoạt **AI Phản Thầu (`TryTriggerCounterBid`)** trong `90s` cuối với Grace Timer `2,700` ticks (`DSP_32`).
- **10 Khế Ước (`CTR_01..10`)**: hỗ trợ giao tranh chiến tuyến, hộ tống đoàn buôn, đốt kho địch, săn Alpha Pack & hành quyết Nemesis T-5. Chống farm abandonment qua lockout `180s` sau 2 lần hủy liên tiếp.
- **Snapshot `128B` (`MercenaryCompanySnapshot`)**:
  - Struct tuần tự đúng **128 bytes** (`ReservedTail[43]`, `CRC32` trên `85B` payload), từ chối snapshot mod/sandbox và kẹp trần sức mạnh theo soft-cap `TotalSupply <= 36`.
- **Nemesis 5 Bậc, 16 Vết Sẹo (`SCR_01..16`) & Watchlist #8**:
  - Ghi nhận sát thương theo từng kênh vũ khí (`RecordNemesisDamageByUnit`) để gắn sẹo + Counter-Rune khi thoát chết.
  - `HandleNemesisZeroHp`: kẹp chặt **0% thoát** nếu đang bị khóa không gian / bao vây `>= 6/8` hướng; ngược lại có cửa sổ **12s KneelingDuel** (`DSP_36`) để Hành quyết hoặc Thu phục. `BountyRewardedMask` chống farm cùng bậc.
  - Miễn nhiễm Gacha (`StarRank >= 4` và `Vaelen`/`Lyra`/`Mira` không bao giờ trở thành Nemesis, Watchlist #13).
  - **`OnKingdomCollapsed` (Watchlist #8)**: khi quốc gia AI sụp đổ, `60%` Nemesis còn sống đầu quân sang phe thù địch sống sót, `40%` biến thành `RebelOrCorsair` đi kèm `DSP_35`.
  - Hiển thị sẹo trực tiếp qua `PartAtlasSheet.MercScars` (`merc_scars_atlas.png`, `24px/ô`) và vòng aura Tier `I..V` trên `SelectionOverlayNode`.

---

## 3. Thương Hội, Thị Trường Cung–Cầu & Chiến Tranh Kinh Tế (`PHASE_22` · `Lens F4` · `src/SimCore/Trade/`)

- **Thị trường Vùng (`RegionCommoditySlot`, 32 Vùng × 4 Nhóm hàng)**:
  - Nhóm hàng: `Rations`, `HerbOre`, `Aether`, `Exotic` (tự sinh **8 Đặc sản `EXO_01..08`** theo Biome, lãi **+25%** khi bán liên vùng; và **4 Hàng Tinh Chế `REF_01..04`** lãi `3.0x..3.8x`).
  - **Chống Arbitrage & Titan (`Watchlist #1, #5`)**: cấm route thương mại nội bộ cùng phe (trừ `LendLease`), cấm tuyệt đối Titan / Pioneer chạy buôn, giới hạn **<= 120 Relic Shards/tuần** từ Thương Hội (`WeeklyRelicShardCap`).
  - **Price Slippage thực tế**: bán lượng lớn làm `SlippageBuffer` tăng tức thì đẩy giá giảm, và **`SlippageBuffer` chỉ tan dần nhờ tiêu thụ thực của dân số / Bếp / Trạm Y tế (`CitizenCohortStore`)**.
- **3 Thương Hội & 12 Khế Ước (`TGC_01..12`)**:
  - `Runeforge Syndicate`, `Golden Granary`, `Velvet Ledger` (5 bậc đứng vững). Khi thành phố đích thất thủ (`OnSettlementFallen`), hợp đồng hủy sạch không phạt Rep.
- **Buôn lậu & Chiến tranh Kinh tế (`TradeAndMarketSystem.Warfare.cs`)**:
  - **Smuggling**: né thuế và chạy qua vùng bị phong tỏa (`Blockaded`), có tỷ lệ bị tịch thu ban đêm/Rank (Rank V Velvet hoàn 50% bảo hiểm).
  - **4 Đòn Chiến tranh Kinh Tế**: `MarketCornering` (đẩy giá +65%), `MarketDumping` (phá giá -45%), `TradeBlockade` (+40% thuế/tắc đường), `LendLeaseProxy` (tiếp tế lương/hợp kim đồng minh).
  - **Lens `F4` (`ResourcesAndEcology`)**: vẽ mũi tên biến động giá vùng (`+Pct%^` / `-Pct%v`) và ghim Truy nã trên bản đồ chiến lược.

---

## 4. Lưu trữ, Lockstep & Kiểm thử (`FormatVersion = 11`)

- `AcSaveGame.cs` (`FormatVersion = 11`): tuần tự hóa đầy đủ `WarForge`, `Mercenaries` (Nemeses + HiredSlots + Bounties), và `Trade` (MarketSlots + Guilds + Routes) với tốc độ `< 5ms`.
- `AcReplay.cs`: bổ sung opcodes Lockstep deterministic `49..54` (Mercenary/Nemesis/War-Forge) và `60..62` (Trade/Contract/EconomicWarfare).
- Kiểm thử: `Phase30Session14Tests.cs` (`--phase30`) xác minh Share Code CRC16, khóa chassis phe, AI counter tag, cap 1–2 đại đội, `128B` snapshot CRC32, Nemesis defection/collapse, Price Slippage, Shard cap, Save/Load v11 và Replay opcodes.
