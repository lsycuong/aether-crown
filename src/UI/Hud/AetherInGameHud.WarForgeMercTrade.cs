using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Mercenaries;
using AetherCrown.SimCore.Trade;
using AetherCrown.SimCore.WarForge;
using AetherCrown.Units;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private int _wfEditSlot;
    private CustomPatternBlueprint _wfDraft;
    private bool _wfDraftInit;
    private string _wfShareCodeOut = "";
    private string _wfProvingText = "";

    private void DrainSession14Dispatches()
    {
        if (_world == null) return;

        Span<PendingWarForgeDispatch> wfList = stackalloc PendingWarForgeDispatch[8];
        int wfCount = _world.WarForge.DrainPendingDispatches(wfList);
        for (int i = 0; i < wfCount; i++)
        {
            ref readonly var d = ref wfList[i];
            if (d.TeamId != _playerTeamId && d.TeamId != 255) continue;
            ushort cardId = d.Kind switch
            {
                PendingWarForgeDispatchKind.DecodeComplete => 129,
                PendingWarForgeDispatchKind.RareWreckFound => 130,
                _ => 131
            };
            ref readonly var tmpl = ref DispatchCatalog.Get(cardId);
            Snapshot.PushDispatch(cardId, tmpl.Severity, tmpl.DefaultAction, d.PartIndex, tmpl.DefaultGraceSec, d.WorldX, d.WorldY, d.TeamId, 0, deduplicate: true);
        }

        Span<PendingMercDispatch> mercList = stackalloc PendingMercDispatch[8];
        int mercCount = _world.Mercenaries.DrainPendingDispatches(mercList);
        for (int i = 0; i < mercCount; i++)
        {
            ref readonly var d = ref mercList[i];
            if (d.TeamId != _playerTeamId && d.TeamId != 255) continue;
            ushort cardId = d.Kind switch
            {
                PendingMercDispatchKind.CounterBidAlert => 132,
                PendingMercDispatchKind.ContractStatus => 133,
                PendingMercDispatchKind.NemesisReturn => 134,
                PendingMercDispatchKind.NewBounty => 135,
                _ => 136
            };
            ref readonly var tmpl = ref DispatchCatalog.Get(cardId);
            Snapshot.PushDispatch(cardId, tmpl.Severity, tmpl.DefaultAction, d.TargetId, tmpl.DefaultGraceSec, d.WorldX, d.WorldY, d.TeamId, 0, deduplicate: true);
        }

        Span<PendingTradeDispatch> trList = stackalloc PendingTradeDispatch[8];
        int trCount = _world.Trade.DrainPendingDispatches(trList);
        for (int i = 0; i < trCount; i++)
        {
            ref readonly var d = ref trList[i];
            if (d.TeamId != _playerTeamId && d.TeamId != 255) continue;
            ushort cardId = d.Kind switch
            {
                PendingTradeDispatchKind.PriceSpike => 137,
                PendingTradeDispatchKind.CaravanBlockaded => 138,
                _ => 139
            };
            ref readonly var tmpl = ref DispatchCatalog.Get(cardId);
            Snapshot.PushDispatch(cardId, tmpl.Severity, tmpl.DefaultAction, d.TargetId, tmpl.DefaultGraceSec, d.WorldX, d.WorldY, d.TeamId, 0, deduplicate: true);
        }
    }

    private void EnsureWfDraftLoaded()
    {
        if (_world == null) return;
        ref readonly var cur = ref _world.WarForge.Patterns[_playerTeamId, Math.Clamp(_wfEditSlot, 0, 15)];
        if (!_wfDraftInit)
        {
            _wfDraft = cur.ChassisId != 0
                ? cur
                : WarForgeCatalogs.FactionPresets[_playerTeamId % 4, 0];
            _wfDraftInit = true;
        }
    }

    private void BuildLiveWarForgeAssemblyTab(VBoxContainer list)
    {
        if (_world == null) return;
        EnsureWfDraftLoaded();

        WarForgeComputedStats st = WarForgeSystem.EvaluateBlueprint(in _wfDraft);
        ref readonly var chSpec = ref WarForgeCatalogs.GetChassis(_wfDraft.ChassisId);
        ref readonly var crSpec = ref WarForgeCatalogs.GetCore(_wfDraft.CoreId);

        list.AddChild(_theme.CreateLabel(
            $"ARCANE WAR-FORGE (Slot #{_wfEditSlot + 1}/16) · Chassis: {chSpec.Code} · Core: {crSpec.Code} · Tags: 0x{st.TacticalTagMask:X4}",
            12, AetherTheme.TextGold, bold: true));

        // 1. Slot & Preset Switcher
        var presetRow = AddSectionRow(list);
        for (int p = 0; p < 3; p++)
        {
            int pi = p;
            Button pb = _theme.CreateButton($"Preset #{p + 1}", _wfEditSlot == p ? "primary" : "wood", 10, null, () =>
            {
                _wfEditSlot = pi;
                _wfDraft = _world.WarForge.Patterns[_playerTeamId, pi];
                if (_wfDraft.ChassisId == 0) _wfDraft = WarForgeCatalogs.FactionPresets[_playerTeamId % 4, pi];
                _wfShareCodeOut = WarForgeSystem.EncodeShareCode(in _wfDraft);
                RefreshDrawerContents();
            });
            pb.CustomMinimumSize = new Vector2(88, 24);
            presetRow.AddChild(pb);
        }
        Button nextSlotBtn = _theme.CreateButton($"Slot #{_wfEditSlot + 1} Next", "wood", 10, null, () =>
        {
            _wfEditSlot = (_wfEditSlot + 1) % 16;
            ref readonly var loaded = ref _world.WarForge.Patterns[_playerTeamId, _wfEditSlot];
            if (loaded.ChassisId != 0) _wfDraft = loaded;
            RefreshDrawerContents();
        });
        nextSlotBtn.CustomMinimumSize = new Vector2(96, 24);
        presetRow.AddChild(nextSlotBtn);

        // 2. Chassis (CH_01..10) - Faction-exclusive locks respected
        list.AddChild(_theme.CreateLabel("1. CHASSIS (8 Faction-Exclusive + 2 Universal)", 10, AetherTheme.TextCyan, bold: true));
        var chGrid = new HBoxContainer();
        chGrid.AddThemeConstantOverride("separation", 4);
        list.AddChild(chGrid);
        for (int i = 0; i < WarForgeCatalogs.MaxChassis; i++)
        {
            ref readonly var ch = ref WarForgeCatalogs.Chassis[i];
            byte cid = (byte)ch.Id;
            bool unlocked = _world.WarForge.IsPartUnlocked(_playerTeamId, WarForgeSystem.PartBitForChassis(cid)) || _world.UnlockAllTech;
            bool exclusiveLocked = ch.IsExclusiveLock && ch.FactionOwnerId != (_playerTeamId % 4);
            bool active = _wfDraft.ChassisId == cid;
            string lbl = exclusiveLocked ? $"{ch.Code}[X]" : (unlocked ? ch.Code : $"{ch.Code}?");
            Button b = _theme.CreateButton(lbl, active ? "primary" : "wood", 9, null, () =>
            {
                if (exclusiveLocked) { ShowToast("Enemy Exclusive Chassis (Locked)!"); return; }
                _wfDraft.ChassisId = cid;
                if (WarForgeCatalogs.GetChassis(cid).HardpointCount < 3) _wfDraft.WeaponId2 = 0;
                if (WarForgeCatalogs.GetChassis(cid).HardpointCount < 2) _wfDraft.WeaponId1 = 0;
                RefreshDrawerContents();
            });
            b.CustomMinimumSize = new Vector2(54, 22);
            chGrid.AddChild(b);
        }

        // 3. Core (CR_01..08) & Weapons (WP_01..16)
        list.AddChild(_theme.CreateLabel("2. AETHER CORE (8) & HARDPOINT WEAPONS (16)", 10, AetherTheme.TextCyan, bold: true));
        var crRow = AddSectionRow(list);
        for (int c = 0; c < WarForgeCatalogs.MaxCores; c++)
        {
            ref readonly var cr = ref WarForgeCatalogs.Cores[c];
            byte crId = (byte)cr.Id;
            bool active = _wfDraft.CoreId == crId;
            Button cb = _theme.CreateButton(cr.Code, active ? "primary" : "wood", 9, null, () =>
            {
                _wfDraft.CoreId = crId;
                RefreshDrawerContents();
            });
            cb.CustomMinimumSize = new Vector2(58, 22);
            crRow.AddChild(cb);
        }

        var wRow1 = AddSectionRow(list);
        for (int w = 0; w < 8; w++)
        {
            byte wid = (byte)(w + 1);
            bool eq = _wfDraft.WeaponId0 == wid || _wfDraft.WeaponId1 == wid;
            Button wb = _theme.CreateButton($"WP{wid:00}", eq ? "primary" : "wood", 9, null, () =>
            {
                _wfDraft.WeaponId0 = wid;
                RefreshDrawerContents();
            });
            wb.CustomMinimumSize = new Vector2(54, 22);
            wRow1.AddChild(wb);
        }
        byte chHardpoints = chSpec.HardpointCount;
        var wRow2 = AddSectionRow(list);
        for (int w = 8; w < 16; w++)
        {
            byte wid = (byte)(w + 1);
            bool eq = _wfDraft.WeaponId0 == wid || _wfDraft.WeaponId1 == wid;
            Button wb = _theme.CreateButton($"WP{wid:00}", eq ? "primary" : "wood", 9, null, () =>
            {
                if (chHardpoints >= 2) _wfDraft.WeaponId1 = wid;
                else _wfDraft.WeaponId0 = wid;
                RefreshDrawerContents();
            });
            wb.CustomMinimumSize = new Vector2(54, 22);
            wRow2.AddChild(wb);
        }

        // 4. Live Metrics + Save / Deploy / Proving Grounds / Share Code
        string warn = !st.CanSave ? $"[ERR:{st.ErrorCode}]" : (st.IsOverloaded ? "[OVERLOAD!]" : "[READY]");
        Color statCol = !st.CanSave ? AetherTheme.TextDanger : (st.IsOverloaded ? AetherTheme.TextGold : AetherTheme.TextGreen);
        list.AddChild(_theme.CreateLabel(
            $"{warn} Power {st.PowerUsed}/{st.PowerMax} · Weight {st.WeightUsed}/{st.WeightCap} ({st.WeightRatio:P0}) · EHP {st.TotalEhp:F0} · DPS {st.TotalDps:F1} · Cost {st.CostCrowns}c/{st.CostAlloy}a",
            11, statCol, bold: true));

        var actRow = AddSectionRow(list);
        Button saveBtn = _theme.CreateButton("Save & Compile", "primary", 10, null, () =>
        {
            if (_world.WarForge.TrySavePattern(_world, _playerTeamId, _wfEditSlot, _wfDraft, out string err, bypassUnlockCheck: _world.UnlockAllTech || IsSandboxMode))
            {
                _wfShareCodeOut = WarForgeSystem.EncodeShareCode(in _world.WarForge.Patterns[_playerTeamId, _wfEditSlot]);
                ShowToast($"Saved War-Forge Slot #{_wfEditSlot + 1} ({_wfShareCodeOut})");
            }
            else ShowToast($"Save failed: {err}");
            RefreshDrawerContents();
        });
        saveBtn.CustomMinimumSize = new Vector2(118, 26);
        actRow.AddChild(saveBtn);

        Button depBtn = _theme.CreateButton("Deploy Test Unit", "primary", 10, null, () =>
        {
            _world.WarForge.TrySavePattern(_world, _playerTeamId, _wfEditSlot, _wfDraft, out _, bypassUnlockCheck: true);
            ushort tid = (ushort)(WarForgeSystem.RuntimeTypeIdBase + (_playerTeamId % WarForgeSystem.MaxFactions) * WarForgeSystem.MaxSlotsPerFaction + _wfEditSlot);
            RwUnitDef? def = _world.Registry?.GetUnitById(tid);
            if (def != null)
            {
                Vector2 pt = _camera?.Position ?? new Vector2(400f, 400f);
                _world.SpawnUnitByDef(def, pt.X, pt.Y, _playerTeamId, builtInstant: true);
                ShowToast($"Deployed {def.Core.DisplayText}!");
            }
        });
        depBtn.CustomMinimumSize = new Vector2(124, 26);
        actRow.AddChild(depBtn);

        Button pgBtn = _theme.CreateButton("Proving Grounds", "wood", 10, null, () =>
        {
            var pg = WarForgeSystem.RunProvingGroundsSample(in _wfDraft);
            _wfProvingText = $"15sSim DPS:{pg.EffectiveDps15s:F1} | TTK Heavy:{pg.TtkHeavySec:F1}s | Air:{(pg.CanHitAir ? $"{pg.TtkAirSec:F1}s" : "N/A")}";
            RefreshDrawerContents();
        });
        pgBtn.CustomMinimumSize = new Vector2(116, 26);
        actRow.AddChild(pgBtn);

        Button iniBtn = _theme.CreateButton("Export .INI", "wood", 10, null, () =>
        {
            string ini = WarForgeSystem.ExportToIni(_playerTeamId, _wfEditSlot, in _wfDraft);
            DisplayServer.ClipboardSet(ini);
            _wfShareCodeOut = WarForgeSystem.EncodeShareCode(in _wfDraft);
            ShowToast($"Exported .INI & ShareCode ({_wfShareCodeOut}) to clipboard!");
            RefreshDrawerContents();
        });
        iniBtn.CustomMinimumSize = new Vector2(92, 26);
        actRow.AddChild(iniBtn);

        if (!string.IsNullOrEmpty(_wfShareCodeOut) || !string.IsNullOrEmpty(_wfProvingText))
            list.AddChild(_theme.CreateLabel($"Share: {_wfShareCodeOut}  {_wfProvingText}", 10, AetherTheme.TextMuted));
    }

    private void BuildMercAndTradeSection(VBoxContainer list)
    {
        if (_world == null) return;

        // A. MERCENARY GUILD & BOUNTY BOARD
        GuildRank rank = _world.Mercenaries.GetTeamRank(_playerTeamId);
        ref readonly var rSpec = ref MercenaryCatalogs.GetRankSpec(rank);
        int hiredCount = _world.Mercenaries.CountActiveHired(_playerTeamId);
        list.AddChild(_theme.CreateLabel(
            $"MERCENARY GUILD & NEMESIS BOARD  •  Rank {rSpec.Code} ({rSpec.Name})  •  Rep: {_world.Mercenaries.TeamGuildRep[_playerTeamId]}  •  Hired: {hiredCount}/{rSpec.MaxCompanies}",
            12, AetherTheme.TextGold, bold: true));

        var hireRow = AddSectionRow(list);
        for (int c = 0; c < 5; c++)
        {
            ref readonly var mc = ref MercenaryCatalogs.Companies[c];
            byte cid = mc.Id;
            var mcMission = mc.DefaultMission;
            string mcName = mc.Name;
            Button hb = _theme.CreateButton($"Hire {mc.Code} ({mc.HireCostCrowns}c)", "wood", 9, null, () =>
            {
                int slot = _world.Mercenaries.TryHireCompany(_world, _playerTeamId, cid, mcMission, 0);
                ShowToast(slot >= 0 ? $"Hired {mcName}!" : "Rank cap / Crowns insufficient");
                RefreshDrawerContents();
            });
            hb.CustomMinimumSize = new Vector2(124, 24);
            hireRow.AddChild(hb);
        }

        // Active Mercs + Counter-Bid Resolution
        for (int i = 0; i < MercenaryAndNemesisSystem.MaxHiredSlots; i++)
        {
            ref readonly var hm = ref _world.Mercenaries.HiredSlots[i];
            if (hm.Active == 0 || hm.HiredByTeamId != _playerTeamId) continue;
            int slotIdx = i;
            var mRow = AddSectionRow(list);
            string cbInfo = hm.CounterBidTicksLeft > 0 ? $" [COUNTER-BID {hm.CounterBidTicksLeft / 30}s!]" : "";
            mRow.AddChild(_theme.CreateLabel($"Company #{hm.CompanyCatalogId} · {hm.MissionType} · {hm.ContractTicksLeft / 30}s{cbInfo}", 10,
                hm.CounterBidTicksLeft > 0 ? AetherTheme.TextDanger : AetherTheme.TextPrimary));
            if (hm.CounterBidTicksLeft > 0)
            {
                Button matchBtn = _theme.CreateButton("Match Bid", "primary", 9, null, () =>
                {
                    _world.Mercenaries.ResolveCounterBid(_world, _playerTeamId, slotIdx, 0);
                    RefreshDrawerContents();
                });
                matchBtn.CustomMinimumSize = new Vector2(78, 22);
                mRow.AddChild(matchBtn);
            }
        }

        // Active KneelingDuel / Top Nemesis
        for (int i = 0; i < MercenaryAndNemesisSystem.MaxNemeses; i++)
        {
            ref readonly var nem = ref _world.Mercenaries.Nemeses[i];
            if (nem.State != NemesisLifecycleState.Active && nem.State != NemesisLifecycleState.KneelingDuel) continue;
            int nIdx = i;
            var nRow = AddSectionRow(list);
            nRow.AddChild(_theme.CreateLabel(
                $"Nemesis #{nem.NemesisUid} T-{nem.Tier} · Bounty {nem.BountyCrowns}c · Scars: 0x{nem.ScarMask:X} · {nem.State}",
                10, nem.State == NemesisLifecycleState.KneelingDuel ? AetherTheme.TextGold : AetherTheme.TextDanger));
            if (nem.State == NemesisLifecycleState.KneelingDuel)
            {
                Button exBtn = _theme.CreateButton("EXECUTE", "primary", 9, null, () => { _world.Mercenaries.ResolveKneelingDuel(_world, _playerTeamId, nIdx, true); RefreshDrawerContents(); });
                Button spBtn = _theme.CreateButton("Spare/Recruit", "wood", 9, null, () => { _world.Mercenaries.ResolveKneelingDuel(_world, _playerTeamId, nIdx, false); RefreshDrawerContents(); });
                exBtn.CustomMinimumSize = new Vector2(72, 22);
                spBtn.CustomMinimumSize = new Vector2(92, 22);
                nRow.AddChild(exBtn);
                nRow.AddChild(spBtn);
            }
            break;
        }

        // B. TRADE GUILDS & ECONOMIC WARFARE (F4 Market Lens)
        ushort wkShards = _world.Trade.TeamGuilds[_playerTeamId].WeeklyShardEarnedFromTrade;
        list.AddChild(_theme.CreateLabel(
            $"TRADE GUILDS & REGIONAL MARKET  •  Shards {wkShards}/{TradeCatalogs.WeeklyRelicShardCap}/wk  •  Routes: {_world.Trade.CountTeamRoutes(_playerTeamId)}",
            12, AetherTheme.TextGold, bold: true));

        ref readonly var rSlot = ref _world.Trade.GetSlot(0, CommodityKind.Rations);
        ref readonly var eSlot = ref _world.Trade.GetSlot(0, CommodityKind.Exotic);
        list.AddChild(_theme.CreateLabel(
            $"Region #0 Market: Rations {rSlot.CurrentPrice:F0}c ({rSlot.PriceDeltaPct:+0;-0;0}%) · Exotics {eSlot.CurrentPrice:F0}c · Slip {rSlot.SlippageBuffer:F1}",
            10, AetherTheme.TextCyan));

        var trRow = AddSectionRow(list);
        Button launchBtn = _theme.CreateButton("Launch Exotic Trade", "primary", 9, null, () =>
        {
            int dst = _world.Colony.Settlements.SettlementCount > 1 ? 1 : 0;
            int rt = _world.Trade.TryCreateTradeRoute(_world, _playerTeamId, 0, dst, CommodityKind.Exotic, exotic: ExoticBiomeItemId.EXO_01_HoneyBreadAle);
            ShowToast(rt >= 0 ? "Dispatched Exotic Trade Caravan!" : "Need >= 2 active Settlements or Crowns");
            RefreshDrawerContents();
        });
        Button cornerBtn = _theme.CreateButton("Market Corner (R0)", "wood", 9, null, () =>
        {
            ShowToast(_world.Trade.TryExecuteEconomicWarfare(_world, _playerTeamId, EconomicWarfareActionKind.MarketCornering, 0, CommodityKind.Rations)
                ? "Market Cornered (Rations +35%)!"
                : "Need Runeforge Rank or Crowns");
            RefreshDrawerContents();
        });
        Button lensBtn = _theme.CreateButton("F4 Market Lens", "wood", 9, null, () =>
        {
            SetOverlayLens(MapOverlayLens.ResourcesAndEcology);
            CloseActiveDrawer();
        });
        launchBtn.CustomMinimumSize = new Vector2(132, 24);
        cornerBtn.CustomMinimumSize = new Vector2(132, 24);
        lensBtn.CustomMinimumSize = new Vector2(106, 24);
        trRow.AddChild(launchBtn);
        trRow.AddChild(cornerBtn);
        trRow.AddChild(lensBtn);
    }
}
