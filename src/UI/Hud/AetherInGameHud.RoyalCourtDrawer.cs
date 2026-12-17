using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private void BuildLiveRoyalCourtContent()
    {
        if (_world == null) return;
        CommanderSimulationSystem cmds = _world.Commanders;
        CommanderStore cs = cmds.Store;
        SettlementStore ss = _world.Colony.Settlements;

        _drawerStubBody.AddChild(_theme.CreateLabel(
            T("court.hdr", "ROYAL CABINET, COMMANDERS, GOVERNORS & STANDING ORDERS (F6)"),
            14, AetherTheme.TextGold, bold: true));

        var diploShortcutRow = new HBoxContainer();
        diploShortcutRow.AddThemeConstantOverride("separation", 8);
        _drawerStubBody.AddChild(diploShortcutRow);
        Button openDiploTabBtn = _theme.CreateButton(T("court.open_diplo", "Open Kingdom Diplomacy & Espionage Matrix (Tab 3)"), "primary", 11, "ico_dispatch", () =>
        {
            _activeSubTab = 2;
            RefreshDrawerContents();
        }, padX: 8);
        openDiploTabBtn.CustomMinimumSize = new Vector2(310, 30);
        diploShortcutRow.AddChild(openDiploTabBtn);

        // 1. Royal Cabinet 4 Seats (clean 2x2 or 4-col grid)
        var cabRow = new GridContainer { Columns = 4 };
        cabRow.AddThemeConstantOverride("h_separation", 6);
        cabRow.AddThemeConstantOverride("v_separation", 4);
        _drawerStubBody.AddChild(cabRow);

        for (int r = 0; r < 4; r++)
        {
            RoyalCabinetRole role = (RoyalCabinetRole)r;
            short assigned = cs.GetCabinetCommander(_playerTeamId, role);
            string holder = (assigned >= 0 && assigned < cs.CommanderCount && cs.Commanders[assigned].Active != 0)
                ? CommanderStore.GetShortName(in cs.Commanders[assigned], assigned)
                : T("court.vacant", "Vacant");
            string roleLbl = T($"court.role.{r}", role.ToString());
            Button seatBtn = _theme.CreateButton($"{roleLbl}: {holder}", "wood", 11, "ico_court", () =>
            {
                short nextCmd = FindNextTeamCommanderId(cs, _playerTeamId, assigned);
                cs.SetCabinetCommander(_playerTeamId, role, nextCmd);
                RefreshDrawerContents();
            }, padX: 6);
            seatBtn.CustomMinimumSize = new Vector2(180, 32);
            seatBtn.TooltipText = T("tooltip.cabinet_seat", "Assign a Commander to boost Imperial Cabinet bonuses");
            cabRow.AddChild(seatBtn);
        }

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);

        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(list);

        // 2. Active Commanders & Governors
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref readonly var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != _playerTeamId) continue;
            int cmdId = i;

            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(10, 8, 0.94f));
            list.AddChild(card);

            var colBox = new VBoxContainer();
            colBox.AddThemeConstantOverride("separation", 5);
            card.AddChild(colBox);

            int maxGear = c.IsFieldOfficer != 0 ? 4 : 6;
            int filledGear = 0;
            for (int g = 0; g < maxGear; g++)
                if (cs.EquippedItems[cmdId * CommanderStore.GearSlotsPerCommander + g] != 0) filledGear++;

            string govTxt = c.AssignedSettlementId >= 0
                ? Tf("court.gov_of", "Gov: #{0}", c.AssignedSettlementId + 1)
                : T("court.marshal", "Field Marshal");
            colBox.AddChild(_theme.CreateLabel(
                $"{CommanderStore.GetDisplayName(in c, cmdId)}  •  Lv {c.Level} ({c.StarRank}★)  •  {govTxt}  •  E {c.Energy:0}/100  •  {c.Loyalty:0}%  •  {filledGear}/{maxGear}",
                13, c.RoleMode == CommanderRoleMode.Wounded ? AetherTheme.TextDanger : AetherTheme.TextGold, bold: true));

            var btnRow = new HBoxContainer();
            btnRow.AddThemeConstantOverride("separation", 5);
            colBox.AddChild(btnRow);

            Button focusBtn = _theme.CreateButton(T("society.btn.jump", "Focus"), "primary", 11, null, () =>
            {
                float px = cs.Commanders[cmdId].PosX;
                float py = cs.Commanders[cmdId].PosY;
                CloseActiveDrawer();
                _camera?.FocusWorldPoint(new Vector2(px, py), zoom: 1.55f);
            }, padX: 6);
            focusBtn.CustomMinimumSize = new Vector2(74, 30);
            btnRow.AddChild(focusBtn);

            if (ss.SettlementCount > 0)
            {
                int nextSid = FindNextTeamSettlementId(ss, _playerTeamId, c.AssignedSettlementId);
                if (nextSid >= 0)
                {
                    Button govBtn = _theme.CreateButton(Tf("court.assign_gov", "Gov (#{0})", nextSid + 1), "wood", 11, null, () =>
                    {
                        if (cmds.AssignGovernor(_world, cmdId, nextSid))
                        {
                            ShowToast(Tf("colony.toast.gov_set", "{0} -> #{1}", CommanderStore.GetShortName(in cs.Commanders[cmdId], cmdId), nextSid + 1));
                            RefreshDrawerContents();
                        }
                    }, padX: 6);
                    govBtn.CustomMinimumSize = new Vector2(124, 30);
                    govBtn.TooltipText = T("tooltip.governor", "Assign Commander to govern a town (+auto-build & defense)");
                    btnRow.AddChild(govBtn);
                }
            }

            StandingOrderStance curSt = c.PrimaryStance;
            StandingOrderStance nextSt = (StandingOrderStance)(((int)curSt + 1) % 4);
            Button stBtn = _theme.CreateButton($"Order: {curSt}", "wood", 11, null, () =>
            {
                cmds.SetCommanderStandingOrder(cmdId, nextSt, cs.Commanders[cmdId].AutoToggles);
                RefreshDrawerContents();
            }, padX: 6);
            stBtn.CustomMinimumSize = new Vector2(146, 30);
            btnRow.AddChild(stBtn);

            bool civicOn = (c.AutoToggles & StandingOrderFlags.CivicCare) != 0;
            Button ccBtn = _theme.CreateButton(civicOn ? "CivicCare: ON" : "CivicCare: OFF", civicOn ? "primary" : "wood", 11, null, () =>
            {
                var nextFlags = cs.Commanders[cmdId].AutoToggles ^ StandingOrderFlags.CivicCare;
                cmds.SetCommanderStandingOrder(cmdId, cs.Commanders[cmdId].PrimaryStance, nextFlags);
                RefreshDrawerContents();
            }, padX: 6);
            ccBtn.CustomMinimumSize = new Vector2(114, 30);
            btnRow.AddChild(ccBtn);

            Button gearBtn = _theme.CreateButton("+Equip Rune", "wood", 11, null, () =>
            {
                for (int g = 0; g < maxGear; g++)
                {
                    if (cs.EquippedItems[cmdId * CommanderStore.GearSlotsPerCommander + g] == 0)
                    {
                        cmds.TryEquipItem(cmdId, g, 100 + g + cmdId);
                        RefreshDrawerContents();
                        return;
                    }
                }
            }, padX: 6);
            gearBtn.CustomMinimumSize = new Vector2(102, 30);
            btnRow.AddChild(gearBtn);
        }

        // 3. Officer Promotion (Lv5 Soldiers & Citizens)
        var promoCard = new PanelContainer();
        promoCard.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(10, 8, 0.94f));
        list.AddChild(promoCard);

        var promoBox = new HBoxContainer();
        promoBox.AddThemeConstantOverride("separation", 8);
        promoCard.AddChild(promoBox);

        promoBox.AddChild(_theme.CreateLabel(T("court.officer_hdr", "OFFICER COMMISSION (Lv5 Veteran / Citizen Artisan):"), 12, AetherTheme.TextCyan, bold: true));

        Button promoteUnitBtn = _theme.CreateButton(T("court.promote_unit", "Promote Lv5 / Selected Unit"), "primary", 11, null, () =>
        {
            int candidate = FindEligibleOfficerUnit(_world, _playerTeamId, _isSandboxMode);
            if (candidate >= 0 && cmds.CommissionOfficerFromUnit(_world, candidate, bypassLv5ForSandbox: _isSandboxMode) >= 0)
            {
                ShowToast(T("court.promote_unit_ok", "Promoted unit to Field Officer!"));
                RefreshDrawerContents();
            }
            else
            {
                ShowToast(T("court.promote_unit_fail", "No Lv5 Veteran unit (or select a unit in Sandbox)"));
            }
        }, padX: 6);
        promoteUnitBtn.CustomMinimumSize = new Vector2(190, 32);
        promoBox.AddChild(promoteUnitBtn);

        Button promoteCitBtn = _theme.CreateButton(T("court.promote_cit", "Promote Citizen"), "wood", 11, null, () =>
        {
            int citIdx = FindEligibleCitizen(_world.Colony, _playerTeamId);
            if (citIdx >= 0 && cmds.CommissionOfficerFromCitizen(_world, citIdx) >= 0)
            {
                ShowToast(T("court.promote_cit_ok", "Promoted Citizen to Civic Officer & Governor!"));
                RefreshDrawerContents();
            }
            else
            {
                ShowToast(T("court.promote_cit_fail", "No eligible adult Citizen"));
            }
        }, padX: 6);
        promoteCitBtn.CustomMinimumSize = new Vector2(165, 32);
        promoBox.AddChild(promoteCitBtn);
    }

    private static short FindNextTeamCommanderId(CommanderStore cs, int teamId, short current)
    {
        int start = current >= 0 ? current + 1 : 0;
        for (int pass = 0; pass < 2; pass++)
        {
            int lo = pass == 0 ? start : 0;
            int hi = pass == 0 ? cs.CommanderCount : Math.Min(start, cs.CommanderCount);
            for (int i = lo; i < hi; i++)
            {
                if (cs.Commanders[i].Active != 0 && cs.Commanders[i].TeamId == teamId)
                    return (short)i;
            }
        }
        return -1;
    }

    private static int FindNextTeamSettlementId(SettlementStore ss, int teamId, short current)
    {
        int start = current >= 0 ? current + 1 : 0;
        for (int pass = 0; pass < 2; pass++)
        {
            int lo = pass == 0 ? start : 0;
            int hi = pass == 0 ? ss.SettlementCount : Math.Min(start, ss.SettlementCount);
            for (int i = lo; i < hi; i++)
            {
                if (ss.Active[i] && ss.OwnerTeam[i] == teamId)
                    return i;
            }
        }
        return -1;
    }

    private static int FindEligibleOfficerUnit(SimWorld world, int teamId, bool allowSandbox)
    {
        UnitStore st = world.Store;
        int fallbackSelected = -1;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if (st.TeamId[s] != teamId || (st.Flags[s] & (UnitFlags.Dead | UnitFlags.Building)) != 0) continue;
            if ((st.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0) continue;
            if (st.VeterancyRank[s] >= 5) return s;
            if (allowSandbox && fallbackSelected < 0 && (st.Flags[s] & UnitFlags.Selected) != 0)
                fallbackSelected = s;
        }
        return fallbackSelected;
    }

    private static int FindEligibleCitizen(ColonySimulationSystem col, int teamId)
    {
        for (int i = 0; i < col.VisualCitizenCount; i++)
        {
            ref readonly var c = ref col.Citizens[i];
            if (c.Alive != 0 && c.TeamId == teamId && c.AgeGroup != SimCore.Colony.CitizenAgeGroup.Child)
                return i;
        }
        return -1;
    }
}
