using System;
using Godot;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Empire;
using AetherCrown.SimCore.Exploration;
using AetherCrown.SimCore.Terraforming;
using AetherCrown.Units;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private Button? _objHighlightBtn;
    private Button? _objProdBtn;
    private Button? _autoLinkConvoyBtn;
    private int _selectedColonyKind = -1;
    private int _selectedFactorySlot = -1;
    private bool _selectedFactoryEmptyQueue;

    internal void QaSetCivicBuildMenuOpen(bool open)
    {
        _civicBuildMenuOpen = open;
        _lastStructHash = int.MinValue;
    }

    private void BuildSelectedColonyBuildingBar(int bldIdx)
    {
        if (_world == null || (uint)bldIdx >= (uint)_world.Colony.Settlements.BuildingCount) return;
        SettlementStore ss = _world.Colony.Settlements;
        ref readonly var b = ref ss.Buildings[bldIdx];
        if (b.Active == 0) return;

        float bx = b.PosX, by = b.PosY;
        int sid = b.SettlementId;
        SettlementTier tier = (uint)sid < SettlementStore.MaxSettlements ? ss.Tier[sid] : SettlementTier.HamletT1;
        ref readonly var coh = ref ss.Cohorts[sid];
        string bName = T($"colony.bld.{(int)b.Kind}", b.Kind.ToString());
        string vName = Tf("colony.village_name", "Settlement #{0}", sid + 1);
        string tierName = T($"colony.tier.{(int)tier}", tier.ToString());

        Button card = _theme.CreateButton($"{bName}\n{vName}", "primary", 10, "ico_society", null);
        card.CustomMinimumSize = new Vector2(92, 52);
        _selPortraitsBox.AddChild(card);

        _selHpBar.Value = b.MaxHp > 0.01f ? Math.Clamp((b.Hp / b.MaxHp) * 100.0, 0.0, 100.0) : 100.0;
        _manualLockBtn.Visible = false;
        _objHighlightBtn = null;
        _objProdBtn = null;
        _autoLinkConvoyBtn = null;
        _selectedFactorySlot = -1;
        _selectedColonyKind = (int)b.Kind;
        if (b.Kind == ColonyBuildingKind.Kitchen)
            NotifyNpcContextualSelection(1);
        ClearCmdGrid();

        if (b.Kind == ColonyBuildingKind.SettlementHall)
        {
            byte hallLv = Math.Clamp(ss.MainHallLevel[sid], (byte)1, SettlementStore.MaxMainHallLevel);
            bool hallUpg = ss.IsMainHallUpgrading[sid] != 0;
            float hallRem = MathF.Max(0f, ss.MainHallUpgradeRemainingSec[sid]);
            float wardW = SettlementStore.GetMainHallWardHalfExtentPx(hallLv) * 2f;
            _selTitleLbl.Text = $"{vName} • Lv {hallLv}/10 ({tierName})";
            _selSubLbl.Text = $"{T("hud.pop")}: {coh.TotalPopulation}/{coh.PopCap} · {T("hud.rations")}: {ss.StockRations[sid]:0} · {T("hud.alloy")}: {ss.StockAlloy[sid]:0} · Ward {wardW:0}x{wardW:0}";
            if (_cmdGridBox is GridContainer gc) gc.Columns = _civicBuildMenuOpen ? 4 : 2;
            byte oStep = Snapshot.ObjectiveStep, oMask = Snapshot.ObjectiveMask;

            if (_civicBuildMenuOpen)
            {
                AddColonyGhostBtn(sid, ColonyBuildingKind.Tent, "colony.btn.build_tent");
                Button kitBtn = AddColonyGhostBtn(sid, ColonyBuildingKind.Kitchen, "colony.btn.build_kitchen");
                Button farmBtn = AddColonyGhostBtn(sid, ColonyBuildingKind.Farm4Season, "colony.btn.build_farm");
                Button dncBtn = AddColonyGhostBtn(sid, ColonyBuildingKind.DanceFloor, "colony.btn.build_dance");
                AddColonyGhostBtn(sid, ColonyBuildingKind.HospitalSanctum, "colony.btn.build_hospital");
                AddColonyGhostBtn(sid, ColonyBuildingKind.WardBanner, "colony.btn.build_ward");
                Button twrBtn = MakeCmdBtn(T("colony.btn.build_tower"), () =>
                {
                    ClearPendingBuild();
                    PendingBuildUnitName = "bld_watchtower";
                    ShowToast(Tf("colony.toast.place_hint", "Place Watchtower", T("colony.btn.build_tower")));
                }, "primary", 94, 34);
                _cmdGridBox.AddChild(twrBtn);
                if (!_world.Colony.SingleMainHallPerTeam) AddColonyGhostBtn(sid, ColonyBuildingKind.SettlementHall, "colony.btn.found_village");
                Button backBtn = MakeCmdBtn(T("menu.back", "Back"), () => { _civicBuildMenuOpen = false; _lastStructHash = int.MinValue; }, "wood", 72, 34);
                _cmdGridBox.AddChild(backBtn);

                if (oStep == 1) _objHighlightBtn = (oMask & (1 << 0)) == 0 ? farmBtn : kitBtn;
                else if (oStep == 2 && (oMask & (1 << 2)) == 0) _objHighlightBtn = dncBtn;
                else if (oStep == 3 && (oMask & (1 << 4)) == 0) _objHighlightBtn = twrBtn;
                else if (oStep == 4 && (oMask & (1 << 6)) == 0) _objHighlightBtn = backBtn;
            }
            else
            {
                bool maxLv = hallLv >= SettlementStore.MaxMainHallLevel;
                SettlementStore.GetMainHallUpgradeCost(hallLv, out float uAlloy, out double uCrowns, out float uRations, out float uFuel, out float uSec);
                string upgLbl = maxLv
                    ? T("colony.btn.upgrade_max_lv", "Max Lv 10")
                    : (hallUpg ? Tf("colony.btn.upgrading_lv", "Lv {0} ({1}s)", hallLv + 1, (int)MathF.Ceiling(hallRem)) : Tf("colony.btn.upgrade_lv", "Upgrade Lv {0}", hallLv + 1));
                string upgTip = maxLv ? "" : $"{uAlloy:0} {T("hud.alloy")} + {uCrowns:0} {T("hud.crowns")} + {uRations:0} {T("hud.rations")}" + (uFuel > 0f ? $" + {uFuel:0} Fuel" : "") + $" · {uSec:0}s";
                Button upgBtn = MakeCmdBtn(upgLbl, () =>
                {
                    if (_world.Colony.TryStartMainHallUpgrade(_world, sid))
                        ShowToast(Tf("colony.toast.upgrade_started", "Upgrading to Lv {0} ({1}s)...", hallLv + 1, (int)uSec));
                    else
                        ShowToast(Tf("colony.toast.upgrade_fail", "Need {0} Alloy & {1} Crowns", uAlloy, uCrowns));
                    _lastStructHash = int.MinValue;
                }, (maxLv || hallUpg) ? "wood" : "primary", 118, 34, upgTip);
                upgBtn.Disabled = maxLv || hallUpg;
                _cmdGridBox.AddChild(upgBtn);

                Button buildBtn = MakeCmdBtn(T("colony.btn.build_civic"), () => { _civicBuildMenuOpen = true; _lastStructHash = int.MinValue; }, "primary", 118, 34);
                int altSid = FindNearestOtherPlayerSettlement(sid);
                Button convoyBtn;
                if (PendingConvoySourceSid == sid && altSid >= 0)
                {
                    convoyBtn = MakeCmdBtn(Tf("colony.btn.auto_convoy", "Link #{0}", altSid + 1), () => TryLinkConvoyPair(sid, altSid), "primary", 118, 34);
                    _autoLinkConvoyBtn = convoyBtn;
                }
                else
                {
                    convoyBtn = MakeCmdBtn(T("colony.btn.convoy"), () => BeginConvoyLinkPlacement(sid), "wood", 118, 34);
                }
                _cmdGridBox.AddChild(buildBtn);
                _cmdGridBox.AddChild(convoyBtn);
                _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.governor"), () => AssignNextGovernorToSettlement(sid), "wood", 118, 34));

                if ((oStep == 1) || (oStep == 2 && (oMask & (1 << 2)) == 0) || (oStep == 3 && (oMask & (1 << 4)) == 0))
                    _objHighlightBtn = buildBtn;
                else if (oStep == 4 && (oMask & (1 << 6)) == 0)
                    _objHighlightBtn = convoyBtn;
            }
            return;
        }

        if (b.Kind == ColonyBuildingKind.WardBanner)
        {
            byte wLv = Math.Clamp(b.Level == 0 ? (byte)1 : b.Level, (byte)1, SettlementStore.MaxWardBannerLevel);
            byte hallLv = (uint)sid < SettlementStore.MaxSettlements && ss.Active[sid] ? Math.Clamp(ss.MainHallLevel[sid], (byte)1, SettlementStore.MaxMainHallLevel) : (byte)1;
            bool wUpg = b.IsUpgrading != 0;
            bool cappedByHall = wLv >= hallLv;
            bool maxW = wLv >= SettlementStore.MaxWardBannerLevel;
            float wardW = SettlementStore.GetWardBannerHalfExtentPx(wLv) * 2f;
            _selTitleLbl.Text = $"{bName} Lv {wLv}/10 • {vName}";
            _selSubLbl.Text = $"Ward {wardW:0}x{wardW:0} · Cap Lv {hallLv} · HP {b.Hp:0}/{b.MaxHp:0}";
            SettlementStore.GetWardBannerUpgradeCost(wLv, out float uAlloy, out double uCrowns, out float uRations, out float uFuel, out float uSec);
            string wLbl = maxW ? T("colony.btn.upgrade_max_lv", "Max Lv 10")
                : (wUpg ? Tf("colony.btn.upgrading_lv", "Lv {0} ({1}s)", wLv + 1, (int)MathF.Ceiling(MathF.Max(0f, b.UpgradeRemainingSec)))
                : (cappedByHall ? Tf("colony.toast.ward_cap", "Need Hall Lv {0}", wLv + 1) : Tf("colony.btn.upgrade_lv", "Upgrade Lv {0}", wLv + 1)));
            string wTip = (maxW || cappedByHall) ? Tf("colony.toast.ward_cap", "Need Hall Lv {0}", wLv + 1) : $"{uAlloy:0} {T("hud.alloy")} + {uCrowns:0} {T("hud.crowns")} + {uRations:0} {T("hud.rations")}" + (uFuel > 0f ? $" + {uFuel:0} Fuel" : "") + $" · {uSec:0}s";
            int capturedIdx = bldIdx;
            Button wBtn = MakeCmdBtn(wLbl, () =>
            {
                if (_world.Colony.TryStartWardBannerUpgrade(_world, capturedIdx))
                    ShowToast(Tf("colony.toast.upgrade_started", "Upgrading to Lv {0} ({1}s)...", wLv + 1, (int)uSec));
                else
                    ShowToast(cappedByHall ? Tf("colony.toast.ward_cap", "Need Hall Lv {0}", wLv + 1) : Tf("colony.toast.upgrade_fail", "Need {0} Alloy & {1} Crowns", uAlloy, uCrowns));
                _lastStructHash = int.MinValue;
            }, (maxW || wUpg || cappedByHall) ? "wood" : "primary", 122, 34, wTip);
            wBtn.Disabled = maxW || wUpg || cappedByHall;
            _cmdGridBox.AddChild(wBtn);
            AddColonyGhostBtn(sid, ColonyBuildingKind.WardBanner, "colony.btn.build_ward");
            return;
        }

        if (b.Kind == ColonyBuildingKind.Kitchen)
        {
            byte meal = ss.KitchenMealMode[sid];
            string mealLbl = T($"colony.meal.{meal}", "Hearty");
            _selTitleLbl.Text = $"{bName} • {vName}";
            _selSubLbl.Text = $"{b.OccupiedSlots}/{b.MaxServiceSlots} · {T("hud.rations")}: {ss.StockRations[sid]:0} · {mealLbl}";
            for (byte m = 0; m < 3; m++)
            {
                byte mode = m;
                string mName = T($"colony.meal.{m}");
                _cmdGridBox.AddChild(MakeCmdBtn(mName, () =>
                {
                    _world.Colony.SetKitchenMealMode(sid, mode);
                    _lastStructHash = int.MinValue;
                    ShowToast(Tf("colony.toast.meal_set", "Meal: {0}", mName));
                }, meal == m ? "primary" : "wood", 82, 34));
            }
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.pump_rations"), () =>
            {
                ShowToast(_world.Colony.TryPumpEmergencyRations(_world, sid) ? T("colony.toast.rations_ok") : T("colony.toast.rations_fail"));
                _lastStructHash = int.MinValue;
            }, "primary", 116, 34));
            return;
        }

        if (b.Kind == ColonyBuildingKind.DanceFloor)
        {
            float festSec = ss.FestivalTimerSec[sid], cdSec = ss.FestivalCooldownSec[sid];
            string stateTxt = festSec > 0f ? $"{festSec:0}s" : (cdSec > 0f ? $"CD {cdSec:0}s" : "OK");
            _selTitleLbl.Text = $"{bName} • {vName}";
            _selSubLbl.Text = $"{b.OccupiedSlots}/{b.MaxServiceSlots} · {T("hud.happiness")}: {coh.AvgMood}% · {stateTxt}";
            Button festBtn = MakeCmdBtn(T("colony.btn.festival"), () =>
            {
                ShowToast(_world.Colony.TryHoldFestival(_world, sid) ? T("colony.toast.festival_ok") : T("colony.toast.festival_fail"));
                _lastStructHash = int.MinValue;
            }, festSec <= 0f && cdSec <= 0f ? "primary" : "wood", 104, 34);
            _cmdGridBox.AddChild(festBtn);
            if (Snapshot.ObjectiveStep == 2 && (Snapshot.ObjectiveMask & (1 << 3)) == 0)
                _objHighlightBtn = festBtn;
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.unity_fest"), () =>
            {
                bool ok = _world.Empire.TryHoldGrandUnityFestival(_world, sid, out ushort rId);
                ShowToast(ok ? (rId > 0 ? $"Relic #{rId}!" : T("colony.toast.festival_ok")) : T("colony.toast.festival_fail"));
                _lastStructHash = int.MinValue;
            }, "wood", 104, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.open_society"), () => ToggleDrawer(EmpireDrawerKind.Society), "wood", 104, 34));
            return;
        }

        if (b.Kind is ColonyBuildingKind.Hatchery or ColonyBuildingKind.BreedingPen)
        {
            int cap = _world.Empire.GetIncubatorNestCap(_playerTeamId);
            int incBase = _playerTeamId * EmpireProgressionSystem.IncubatorsPerTeam;
            int activeNests = 0;
            for (int n = 0; n < cap; n++) if (_world.Empire.Incubators[incBase + n].Active != 0) activeNests++;
            bool af = _world.Empire.ErasAndFaith[_playerTeamId].AutoFeedEnabled != 0;
            _selTitleLbl.Text = $"{bName} • {vName}";
            _selSubLbl.Text = $"{activeNests}/{cap} · Eggs: {Snapshot.TotalEggs} · AutoFeed: {(af ? "ON" : "OFF")}";
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.incubate"), () =>
            {
                var sp = BeastSpeciesId.Wolf;
                if (_world.InstantBuildEnabled && _world.Empire.ErasAndFaith[_playerTeamId].GetEggCount((int)sp) == 0)
                    _world.Empire.GrantEgg(_playerTeamId, sp, 1);
                ShowToast(_world.Empire.InsertEggIntoIncubator(_world, _playerTeamId, sp) >= 0 ? "Egg +1" : "No Eggs");
                _lastStructHash = int.MinValue;
            }, "primary", 98, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.feed_nest"), () => { _world.Empire.TryFeedIncubator(_world, _playerTeamId, 0); _lastStructHash = int.MinValue; }, "wood", 86, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(Tf("colony.btn.autofeed", "Auto: {0}", af ? "ON" : "OFF"), () =>
            {
                _world.Empire.ErasAndFaith[_playerTeamId].AutoFeedEnabled ^= 1;
                _lastStructHash = int.MinValue;
            }, af ? "primary" : "wood", 96, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.open_hatchery"), () => ToggleDrawer(EmpireDrawerKind.Hatchery), "wood", 106, 34));
            return;
        }

        // Remaining Colony buildings (Farm, Tent, Hospital, Cemetery, Sanctum, Enclaves)
        _selTitleLbl.Text = $"{bName} • {vName}";
        _selSubLbl.Text = b.Kind switch
        {
            ColonyBuildingKind.Farm4Season => $"{T($"season.{(int)_world.Colony.CurrentSeason}")} x{ColonySimulationSystem.GetSeasonFarmMultiplier(_world.Colony.CurrentSeason):0.0} · {T("hud.rations")}: {ss.StockRations[sid]:0}",
            ColonyBuildingKind.Tent => $"+6 {T("hud.pop")} · {coh.TotalPopulation}/{coh.PopCap}",
            ColonyBuildingKind.HospitalSanctum => $"{b.OccupiedSlots}/{b.MaxServiceSlots} · Sick: {coh.SickCount}",
            ColonyBuildingKind.Cemetery => $"Tombs: {coh.TombstoneCount}/5 (+{Math.Min(5, (int)coh.TombstoneCount) * 2}%)",
            ColonyBuildingKind.GrandSanctum or ColonyBuildingKind.Wayshrine => $"{T("hud.faith")}: {Snapshot.Faith} · CD {Snapshot.MiracleCooldownSec:0}s",
            _ => $"{T("hud.pop")}: {coh.TotalPopulation}/{coh.PopCap} · {T("hud.happiness")}: {coh.AvgMood}%"
        };

        if (b.Kind is ColonyBuildingKind.GrandSanctum or ColonyBuildingKind.Wayshrine)
        {
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.minor_miracle"), () =>
            {
                _world.Empire.TryCastMiracle(_world, _playerTeamId, 0, bx, by);
                _lastStructHash = int.MinValue;
            }, "primary", 98, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.major_miracle"), () =>
            {
                _world.Empire.TryCastMiracle(_world, _playerTeamId, 1, bx, by);
                _lastStructHash = int.MinValue;
            }, "primary", 98, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.open_hatchery"), () => OpenDrawerSubTab(EmpireDrawerKind.Hatchery, 1), "wood", 106, 34));
        }
        else if (b.Kind is ColonyBuildingKind.EnclaveHuman or ColonyBuildingKind.EnclaveElf or ColonyBuildingKind.EnclaveDwarf or ColonyBuildingKind.EnclaveOrc)
        {
            int rIdx = (int)b.Kind - (int)ColonyBuildingKind.EnclaveHuman;
            ref readonly var eSpec = ref EmpireCatalogs.GetEnclaveSpec(rIdx);
            string unitA = eSpec.AuxUnitA, unitB = eSpec.AuxUnitB;
            _cmdGridBox.AddChild(MakeCmdBtn($"+{unitA}", () =>
            {
                var h = _world.Empire.TryRecruitAuxiliaryUnit(_world, sid, rIdx, 0);
                ShowToast(h.IsValid ? $"+{unitA}" : T("colony.toast.aux_err", "Need Enclave / Era II+"));
                _lastStructHash = int.MinValue;
            }, "primary", 108, 34));
            _cmdGridBox.AddChild(MakeCmdBtn($"+{unitB}", () =>
            {
                var h = _world.Empire.TryRecruitAuxiliaryUnit(_world, sid, rIdx, 1);
                ShowToast(h.IsValid ? $"+{unitB}" : T("colony.toast.aux_err", "Need Enclave / Era II+"));
                _lastStructHash = int.MinValue;
            }, "wood", 108, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.open_court"), () => OpenDrawerSubTab(EmpireDrawerKind.RoyalCourt, 1), "wood", 108, 34));
        }
        else
        {
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.build_tent"), () => BeginColonyBuildPlacement(sid, ColonyBuildingKind.Tent), "wood", 92, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.pump_rations"), () =>
            {
                ShowToast(_world.Colony.TryPumpEmergencyRations(_world, sid) ? T("colony.toast.rations_ok") : T("colony.toast.rations_fail"));
                _lastStructHash = int.MinValue;
            }, "primary", 112, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("colony.btn.open_society"), () => ToggleDrawer(EmpireDrawerKind.Society), "wood", 106, 34));
        }
    }

    private Button AddColonyGhostBtn(int sid, ColonyBuildingKind kind, string labelKey)
    {
        ColonySimulationSystem.GetColonyBuildingCost(kind, out float alloy, out double crowns);
        Button btn = MakeCmdBtn(T(labelKey), () => BeginColonyBuildPlacement(sid, kind), "wood", 92, 34, $"{alloy:0} {T("hud.alloy")} + {crowns:0} {T("hud.crowns")}");
        _cmdGridBox.AddChild(btn);
        return btn;
    }

    private void AssignNextGovernorToSettlement(int sid)
    {
        if (_world == null) return;
        CommanderStore cs = _world.Commanders.Store;
        int chosen = -1;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref readonly var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != _playerTeamId || c.AssignedSettlementId == sid) continue;
            chosen = i;
            if (c.AssignedSettlementId < 0) break;
        }
        if (chosen >= 0 && _world.Commanders.AssignGovernor(_world, chosen, sid))
            ShowToast(Tf("colony.toast.gov_set", "{0} -> #{1}", CommanderStore.GetShortName(in cs.Commanders[chosen], chosen), sid + 1));
        else
            ShowToast(T("colony.toast.gov_none"));
        _lastStructHash = int.MinValue;
    }

    private void BuildSelectedWaygateBar(int wgIdx)
    {
        if (_world == null || (uint)wgIdx >= (uint)_world.Waygates.WaygateCount) return;
        ref readonly var g = ref _world.Waygates.Waygates[wgIdx];
        ref readonly var spec = ref WaygateAndSecretsCatalogs.GetTierSpec(g.Tier);
        string owner = g.OwnerFactionId == 255 ? "Neutral" : $"T{g.OwnerFactionId + 1}";
        Button wgCard = _theme.CreateButton($"WG\n{spec.Code}", "primary", 10, "ico_spire", null);
        wgCard.CustomMinimumSize = new Vector2(82, 52);
        _selPortraitsBox.AddChild(wgCard);
        _selTitleLbl.Text = Tf("waygate.title", "Waygate #{0} ({1})", g.GateId, spec.Code);
        _selSubLbl.Text = $"{owner} · Fuel: {g.FuelBuffer:0} · Cap: {spec.SupplyCap}";
        _selHpBar.Value = g.MaxHp > 0.01f ? Math.Clamp((g.Hp / g.MaxHp) * 100.0, 0.0, 100.0) : 100.0;
        _manualLockBtn.Visible = false;
        ClearCmdGrid();

        if (g.OwnerFactionId != _playerTeamId)
            _cmdGridBox.AddChild(MakeCmdBtn(T("waygate.btn.activate"), () => { _world.Waygates.TryActivateWaygate(_world, wgIdx, _playerTeamId); _lastStructHash = int.MinValue; }, "primary", 98, 34));
        else
        {
            _cmdGridBox.AddChild(MakeCmdBtn(T("waygate.btn.upgrade"), () => { _world.Waygates.TryUpgradeWaygate(_world, wgIdx, _playerTeamId); _lastStructHash = int.MinValue; }, "primary", 94, 34));
            _cmdGridBox.AddChild(MakeCmdBtn(T("waygate.btn.refuel"), () => { _world.Waygates.TryRefuelWaygate(_world, wgIdx, _playerTeamId); _lastStructHash = int.MinValue; }, "wood", 104, 34));
        }
    }

    private void BuildSelectedTerraStructureBar(int terIdx)
    {
        if (_world == null || (uint)terIdx >= (uint)_world.Terraforming.StructureCount) return;
        ref readonly var st = ref _world.Terraforming.Structures[terIdx];
        int stTileX = st.TileX, stTileY = st.TileY;
        ref readonly var spec = ref TerraformingCatalogs.GetStructure(st.Kind);
        Button stCard = _theme.CreateButton(spec.Code, "primary", 10, "ico_forge", null);
        stCard.CustomMinimumSize = new Vector2(82, 52);
        _selPortraitsBox.AddChild(stCard);
        _selTitleLbl.Text = Tf("terra.title", "{0} (Team {1})", spec.Name, st.TeamId + 1);
        _selSubLbl.Text = $"HP {st.Hp:0}/{st.MaxHp:0} · ({st.TileX},{st.TileY})";
        _selHpBar.Value = st.MaxHp > 0.01f ? Math.Clamp((st.Hp / st.MaxHp) * 100.0, 0.0, 100.0) : 100.0;
        _manualLockBtn.Visible = false;
        ClearCmdGrid();

        if (st.Kind == TerraformKind.TER_12_GeoEngineSpire)
            _cmdGridBox.AddChild(MakeCmdBtn(T("terra.btn.thaw"), () => { _world.Terraforming.TryActivateGeoEngineSpire(_world, _playerTeamId, terIdx, GeoEngineMode.InstantThaw, stTileX, stTileY); _lastStructHash = int.MinValue; }, "primary", 122, 34));
        else if (st.Kind == TerraformKind.TER_09_HydroAetherDam)
            _cmdGridBox.AddChild(MakeCmdBtn(T("terra.btn.sluice"), () => { _world.Terraforming.TryTriggerDamSluice(_world, _playerTeamId, terIdx); _lastStructHash = int.MinValue; }, "primary", 122, 34));
        _cmdGridBox.AddChild(MakeCmdBtn(T("lens.4_tip"), () => SetOverlayLens(MapOverlayLens.SeasonAndDisaster), "wood", 110, 34));
    }

    private void BuildSelectedUnitOrFactoryBar(int primarySlot, RwUnitDef pDef, float hpSum, float maxHpSum)
    {
        if (_world == null || _registry == null) return;
        ClearCmdGrid();
        bool isFactory = pDef.Core.IsBuilding && pDef.Core.CanBuildUnits.Count > 0;
        bool isBuilder = pDef.Core.IsBuilder && !pDef.Core.IsBuilding && pDef.Core.CanBuildUnits.Count > 0;

        if (isFactory)
        {
            int qCnt = _world.Economy.GetQueueCount(primarySlot);
            _selectedFactorySlot = primarySlot;
            _selectedFactoryEmptyQueue = qCnt == 0;
            NotifyNpcContextualSelection(0);
            string qTxt = _world.Economy.TryGetHeadQueueItem(primarySlot, out ushort prodTid, out float qRatio)
                ? $" • {(_registry.GetUnitById(prodTid)?.Core.DisplayText ?? "...")} {qRatio * 100f:0}% (Q:{qCnt})"
                : (qCnt > 0 ? $" • Q:{qCnt}" : "");
            _selSubLbl.Text = $"HP {hpSum:0}/{maxHpSum:0}{qTxt}";
        }
        else if (pDef.Core.IsBuilding)
        {
            float dps = InGameHudLogic.EstimateUnitDps(pDef);
            _selSubLbl.Text = $"HP {hpSum:0}/{maxHpSum:0}" + (pDef.Attack.MaxAttackRange > 0 ? $" · Rng {pDef.Attack.MaxAttackRange:0} · DPS {dps:0.#}" : "");
        }
        else
        {
            _selSubLbl.Text = $"HP {hpSum:0}/{maxHpSum:0} · T{_playerTeamId + 1}";
        }

        if (_cmdGridBox is GridContainer gc) gc.Columns = 5;
        double credits = _world.Economy.GetTeam(_playerTeamId).Credits;
        int slotsAdded = 0;

        foreach (string childName in pDef.Core.CanBuildUnits)
        {
            if (slotsAdded >= 8) break;
            RwUnitDef? childDef = _registry.GetUnit(childName);
            if (childDef == null) continue;

            int qCount = isFactory ? _world.Economy.GetQueuedCountForType(primarySlot, childDef.RuntimeTypeId) : 0;
            string badge = qCount > 0 ? $" x{qCount}" : "";
            string shortTxt = childDef.Core.DisplayText.Length > 12 ? childDef.Core.DisplayText[..12] : childDef.Core.DisplayText;
            var tip = InGameHudLogic.BuildUnitTooltip(childDef, pDef, credits, pDef.Core.TechLevel, _world.UnlockAllTech, qCount, 1, false);

            Action clickAct = () =>
            {
                if (isBuilder)
                {
                    ClearPendingBuild();
                    PendingBuildUnitName = childDef.Core.Name;
                    ShowToast(Tf("colony.toast.place_hint", "Place {0}", childDef.Core.DisplayText));
                }
                else
                {
                    int batch = InGameHudLogic.ResolveBatchQueueCount(Input.IsKeyPressed(Key.Shift), Input.IsKeyPressed(Key.Ctrl));
                    var fh = new UnitHandle(primarySlot, _world.Store.Gen[primarySlot]);
                    int ok = 0;
                    for (int k = 0; k < batch; k++)
                        if (_world.Economy.TryEnqueueProduction(_world, fh, childDef)) ok++;
                    if (ok > 0)
                    {
                        HudCommandIssued?.Invoke(ReplayCommandKind.Produce, 0f, 0f, new[] { primarySlot }, childDef.RuntimeTypeId, childDef.Core.Name, false);
                        ShowToast($"+{ok} {childDef.Core.DisplayText}");
                    }
                    else ShowToast(tip.LockReason);
                    _lastStructHash = int.MinValue;
                }
            };

            Button b = MakeCmdBtn($"{shortTxt}{badge}\n${childDef.Core.Price:0}", clickAct, tip.CanAfford ? "wood" : "danger", 82, 38,
                $"{tip.Title}\n{tip.CostLine}\n{tip.StatsLine}\n{tip.Description}");
            if (isFactory)
            {
                ushort tid = childDef.RuntimeTypeId;
                b.GuiInput += ev =>
                {
                    if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Right)
                    {
                        var fh = new UnitHandle(primarySlot, _world.Store.Gen[primarySlot]);
                        if (_world.Economy.TryCancelLastQueueItemByType(_world, _registry, fh, tid))
                            _lastStructHash = int.MinValue;
                    }
                };
            }
            _hotkeySlotCallbacks.Add(clickAct);
            _cmdGridBox.AddChild(b);
            if (isFactory && _objProdBtn == null && tip.CanAfford)
                _objProdBtn = b;
            slotsAdded++;
        }

        // Custom [action_*] buttons (Gate open/close, upgrades, etc.)
        var visActs = _world.Economy.GetVisibleUiActions(_world, _registry, primarySlot);
        for (int i = 0; i < visActs.Count && slotsAdded < 8; i++)
        {
            var (ownerSlot, act, _) = visActs[i];
            Action actCb = () =>
            {
                var uh = new UnitHandle(ownerSlot, _world.Store.Gen[ownerSlot]);
                _world.Economy.TryExecuteAction(_world, _registry, uh, act);
                _lastStructHash = int.MinValue;
            };
            _hotkeySlotCallbacks.Add(actCb);
            _cmdGridBox.AddChild(MakeCmdBtn(act.Text, actCb, "primary", 82, 38, act.Description));
            slotsAdded++;
        }

        if (isFactory)
        {
            bool inf = _world.Economy.IsInfiniteQueue(primarySlot);
            _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.rally"), EnterRallyMode, "primary", 74, 38));
            _cmdGridBox.AddChild(MakeCmdBtn(inf ? T("sel.cmd.infinite_on") : T("sel.cmd.infinite"), () =>
            {
                _world.Economy.ToggleInfiniteQueue(new UnitHandle(primarySlot, _world.Store.Gen[primarySlot]), _world);
                _lastStructHash = int.MinValue;
            }, inf ? "primary" : "wood", 74, 38));
        }
        else if (isBuilder)
        {
            _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.reclaim"), EnterReclaimMode, "wood", 74, 38));
            _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.stop"), () => _world.IssueStopOrderSelected(), "wood", 68, 38));
        }
        else
        {
            _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.atk"), EnterAttackMoveModeShortcut, "wood", 74, 38));
            _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.stop"), () => _world.IssueStopOrderSelected(), "wood", 68, 38));
        }
    }
}
