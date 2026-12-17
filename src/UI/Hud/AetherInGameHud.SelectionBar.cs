using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private PanelContainer _selectionBarPanel = null!;
    private HBoxContainer _selPortraitsBox = null!;
    private Label _selTitleLbl = null!;
    private Label _selSubLbl = null!;
    private ProgressBar _selHpBar = null!;
    private Button _manualLockBtn = null!;
    private Control _cmdGridBox = null!;
    private PanelContainer _sandboxQuickBar = null!;
    private Button? _sandboxToggleBtn;

    private int _lastStructHash = int.MinValue;
    private readonly List<Action> _hotkeySlotCallbacks = new(10);
    private bool _civicBuildMenuOpen;
    private int _lastCivicMenuSid = -1;

    private void BuildSelectionBar()
    {
        var anchor = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        anchor.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        anchor.AnchorTop = 1f;
        anchor.AnchorBottom = 1f;
        anchor.GrowVertical = Control.GrowDirection.Begin;
        anchor.OffsetLeft = 236f;
        anchor.OffsetRight = -10f;
        anchor.OffsetTop = -168f;
        anchor.OffsetBottom = -10f;
        AddChild(anchor);

        var col = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        col.AddThemeConstantOverride("separation", 4);
        anchor.AddChild(col);

        // Collapsible Sandbox bar (hidden by default so battlefield stays clean)
        var sbWrap = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End, MouseFilter = Control.MouseFilterEnum.Ignore };
        sbWrap.AddThemeConstantOverride("separation", 4);
        col.AddChild(sbWrap);

        _sandboxQuickBar = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _sandboxQuickBar.AddThemeStyleboxOverride("panel", _theme.PanelTopBar(8, 3));
        sbWrap.AddChild(_sandboxQuickBar);

        var sbRow = new HBoxContainer();
        sbRow.AddThemeConstantOverride("separation", 4);
        _sandboxQuickBar.AddChild(sbRow);
        sbRow.AddChild(MakeSbBtn("+Info", () =>
            Snapshot.PushDispatch(2, DispatchSeverity.Green, DispatchActionType.JumpCamera, 0, 6f, _camera?.Position.X ?? 0f, _camera?.Position.Y ?? 0f)));
        sbRow.AddChild(MakeSbBtn("+Warn", () =>
            Snapshot.PushDispatch(5, DispatchSeverity.Yellow, DispatchActionType.PumpRations, 0, 180f, _camera?.Position.X ?? 0f, _camera?.Position.Y ?? 0f)));
        sbRow.AddChild(MakeSbBtn("+Alert", () =>
            Snapshot.PushDispatch(16, DispatchSeverity.Red, DispatchActionType.JumpCamera, 0, 0f, _camera?.Position.X ?? 0f, _camera?.Position.Y ?? 0f)));
        sbRow.AddChild(MakeSbBtn(T("sandbox.new_village", "New Village"), SpawnSandboxSettlementAndConvoy));
        sbRow.AddChild(MakeSbBtn(T("sandbox.festival", "Festival"), () =>
        {
            if (_world != null && _world.Colony.TryHoldFestival(_world, 0))
                ShowToast(T("colony.toast.festival_ok", "Village Festival begun!"));
        }));
        sbRow.AddChild(MakeSbBtn(T("sandbox.palette_btn", "F11"), ToggleSandboxPalette));

        _sandboxToggleBtn = _theme.CreateButton(T("hud.sandbox_tools", "Sandbox"), "wood", 10, "ico_atlas", () =>
        {
            if (_sandboxQuickBar != null)
                _sandboxQuickBar.Visible = !_sandboxQuickBar.Visible;
        }, padX: 6);
        _sandboxToggleBtn.CustomMinimumSize = new Vector2(84, 24);
        _sandboxToggleBtn.Visible = false;
        sbWrap.AddChild(_sandboxToggleBtn);

        // Main Selection Bar (fits cleanly right of 216px Minimap at 1280x720..1920x1080)
        BuildActorSkillHotbar(col);
        _selectionBarPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, 96),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _selectionBarPanel.AddThemeStyleboxOverride("panel", _theme.PanelParchment(10, 7, 0.96f));
        col.AddChild(_selectionBarPanel);

        var hbox = new HBoxContainer();
        hbox.AddThemeConstantOverride("separation", 8);
        _selectionBarPanel.AddChild(hbox);

        // Zone 1: Portraits / Grouped summary
        _selPortraitsBox = new HBoxContainer { CustomMinimumSize = new Vector2(60, 0) };
        _selPortraitsBox.AddThemeConstantOverride("separation", 4);
        hbox.AddChild(_selPortraitsBox);

        // Zone 2: Info + HP + ManualLock Badge
        var infoCol = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(220, 0)
        };
        infoCol.AddThemeConstantOverride("separation", 3);
        hbox.AddChild(infoCol);

        var topInfoRow = new HBoxContainer();
        topInfoRow.AddThemeConstantOverride("separation", 6);
        infoCol.AddChild(topInfoRow);

        _selTitleLbl = _theme.CreateLabel(T("sel.empty_title"), 12, AetherTheme.TextGold, bold: true);
        _selTitleLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _selTitleLbl.ClipText = true;
        topInfoRow.AddChild(_selTitleLbl);

        _manualLockBtn = _theme.CreateButton(T("sel.return_ai"), "primary", 10, "ico_lock", () =>
        {
            if (_world != null)
            {
                _world.Commanders.ReleaseManualLockSelectedOrAll(_world, _playerTeamId);
                if (Snapshot.SelectedCitizenIdx >= 0)
                    _world.Colony.ReleaseCitizenManualLock(Snapshot.SelectedCitizenIdx);
            }
            Snapshot.SelectionManualLocked = false;
            _manualLockBtn.Visible = false;
            _lastStructHash = int.MinValue;
            ShowToast(T("hud.toast.return_ai"));
        });
        _manualLockBtn.CustomMinimumSize = new Vector2(124, 24);
        _manualLockBtn.Visible = false;
        topInfoRow.AddChild(_manualLockBtn);

        _selHpBar = _theme.CreatePixelProgressBar(new Color(0.28f, 0.85f, 0.36f, 1f), 7f);
        infoCol.AddChild(_selHpBar);
        BuildActorBarsAndGearRow(infoCol);

        _selSubLbl = _theme.CreateLabel(T("sel.empty_sub"), 11, AetherTheme.TextMuted);
        _selSubLbl.ClipText = true;
        infoCol.AddChild(_selSubLbl);

        // Zone 3: Tactical Command Strip / Building & Production Grid
        _cmdGridBox = new GridContainer { Columns = 4 };
        _cmdGridBox.AddThemeConstantOverride("h_separation", 4);
        _cmdGridBox.AddThemeConstantOverride("v_separation", 4);
        hbox.AddChild(_cmdGridBox);
        RebuildTacticalCmdStrip(selectedCmdId: -1, hasSelectedUnits: false);
    }

    private void ClearCmdGrid()
    {
        _hotkeySlotCallbacks.Clear();
        foreach (Node ch in _cmdGridBox.GetChildren())
        {
            _cmdGridBox.RemoveChild(ch);
            ch.QueueFree();
        }
        if (_cmdGridBox is GridContainer gc) gc.Columns = 4;
    }

    private void RebuildTacticalCmdStrip(int selectedCmdId, bool hasSelectedUnits)
    {
        ClearCmdGrid();

        if (selectedCmdId >= 0 && _world != null && selectedCmdId < _world.Commanders.Store.CommanderCount)
        {
            ref readonly var cmd = ref _world.Commanders.Store.Commanders[selectedCmdId];
            int cId = selectedCmdId;
            _cmdGridBox.AddChild(MakeCmdBtn($"[Q] {(cmd.SkillQCdSec > 0f ? $"{cmd.SkillQCdSec:0}s" : "30E")}", () => TryCastSelectedCommanderSkill(cId, CommanderSkillSlot.SkillQ), "primary"));
            _cmdGridBox.AddChild(MakeCmdBtn($"[W] {(cmd.SkillWCdSec > 0f ? $"{cmd.SkillWCdSec:0}s" : "45E")}", () => TryCastSelectedCommanderSkill(cId, CommanderSkillSlot.SkillW), "primary"));
            string eTxt = cmd.IsFieldOfficer != 0 ? "[E] N/A" : (cmd.Level < 10 ? "[E] Lv10" : (cmd.SkillECdSec > 0f ? $"[E] {cmd.SkillECdSec:0}s" : "[E] 80E"));
            _cmdGridBox.AddChild(MakeCmdBtn(eTxt, () => TryCastSelectedCommanderSkill(cId, CommanderSkillSlot.SkillE), cmd.Level >= 10 && cmd.IsFieldOfficer == 0 ? "primary" : "wood"));
        }
        else
        {
            _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.atk"), EnterAttackMoveModeShortcut));
            _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.stop"), () => _world?.IssueStopOrderSelected()));
            if (hasSelectedUnits && _world != null)
            {
                int firstSel = FindFirstSelectedSlot();
                if (firstSel >= 0 && SimCore.Titans.TitanAndRailSystem.IsTitanUnit(_world.Store, firstSel))
                {
                    int tIdx = _world.Titans.FindTitanIndexByUnit(firstSel);
                    string depLbl = tIdx >= 0 && _world.Titans.Titans[tIdx].DeployState == SimCore.Titans.TitanDeployState.Deployed
                        ? T("sel.cmd.pack") : T("sel.cmd.deploy");
                    _cmdGridBox.AddChild(MakeCmdBtn(depLbl, () =>
                    {
                        if (_world.Titans.BeginToggleDeployByUnit(_world, firstSel))
                            ShowToast(depLbl);
                        _lastStructHash = int.MinValue;
                    }, "primary"));
                    _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.deck"), () => ToggleDrawer(EmpireDrawerKind.WarForge), "wood"));
                }
                else if (firstSel >= 0 && _world.Naval.SubStamina[firstSel].Active != 0)
                {
                    _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.dive"), () =>
                    {
                        _world.Naval.ToggleSubmarineDive(_world, firstSel);
                        _lastStructHash = int.MinValue;
                    }, "primary"));
                }
            }
            else
            {
                _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.sync"), () => ShowToast(T("sel.cmd.sync"))));
            }
        }
        _cmdGridBox.AddChild(MakeCmdBtn(T("sel.cmd.retreat"), IssueRetreatSelectedUnits, "danger"));
    }

    public bool TryCastSelectedCommanderSkill(int cmdId, CommanderSkillSlot slot)
    {
        if (_world == null || cmdId < 0 || cmdId >= _world.Commanders.Store.CommanderCount) return false;
        ref readonly var c = ref _world.Commanders.Store.Commanders[cmdId];
        float tx = _camera?.Position.X ?? c.PosX;
        float ty = _camera?.Position.Y ?? c.PosY;
        if (_world.Commanders.TryCastSkill(_world, cmdId, slot, tx, ty))
        {
            ShowToast($"{CommanderStore.GetShortName(in c, cmdId)} -> {slot}!");
            _lastStructHash = int.MinValue;
            return true;
        }
        ShowToast($"{slot}: CD / Energy / Lv10");
        return false;
    }

    private void IssueRetreatSelectedUnits()
    {
        if (_world == null) return;
        int[] sel = _world.CollectSelectedSlots();
        if (sel.Length > 0 && _world.Commanders.IssueOrderedRetreatUnits(_world, _playerTeamId, sel))
            ShowToast(T("sel.cmd.retreat", "Retreat"));
    }

    private int FindFirstSelectedSlot()
    {
        if (_world == null) return -1;
        UnitStore st = _world.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if ((st.Flags[s] & (UnitFlags.Selected | UnitFlags.Dead)) == UnitFlags.Selected)
                return s;
        }
        return -1;
    }

    private Button MakeSbBtn(string text, Action onClick)
    {
        Button b = _theme.CreateButton(text, "wood", 10, null, onClick, padX: 5);
        b.CustomMinimumSize = new Vector2(58, 24);
        return b;
    }

    private Button MakeCmdBtn(string text, Action onClick, string family = "wood", int minW = 76, int minH = 34, string? tooltip = null)
    {
        Button b = _theme.CreateButton(text, family, 10, null, onClick, padX: 4);
        b.CustomMinimumSize = IsMobileLayout ? new Vector2(Math.Max(68, minW), 44) : new Vector2(minW, minH);
        if (!string.IsNullOrEmpty(tooltip)) b.TooltipText = tooltip;
        return b;
    }

    private void SpawnSandboxSettlementAndConvoy()
    {
        if (_world == null || _camera == null) return;
        float wx = _camera.Position.X;
        float wy = _camera.Position.Y;
        int tx = _world.Pathing.WorldToTileX(wx);
        int ty = _world.Pathing.WorldToTileY(wy);
        int sid = _world.Colony.Settlements.CreateSettlement(
            (byte)_playerTeamId, SettlementTier.HamletT1,
            SettlementProfession.CaravanBazaar, wx, wy, tx, ty);
        if (sid < 0) return;

        _world.Colony.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.Farm4Season);
        _world.Colony.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.Kitchen);
        _world.Colony.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.Tent);
        _world.Colony.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.FlowerBush);
        if (sid > 0)
            _world.Colony.CreateSupplyRoute((byte)_playerTeamId, 0, sid, ColonyResourceKind.Rations);
        _world.Colony.SpawnVisualCitizen((byte)_playerTeamId, (ushort)sid, CitizenGender.Male, 24, wx - 24f, wy + 20f);
        _world.Colony.SpawnVisualCitizen((byte)_playerTeamId, (ushort)sid, CitizenGender.Female, 22, wx + 24f, wy + 20f);
        ShowToast(Tf("colony.village_name", "Settlement #{0}", sid + 1));
    }

    public bool TriggerActionHotkeySlot(int index)
    {
        if ((uint)index >= (uint)_hotkeySlotCallbacks.Count) return false;
        _hotkeySlotCallbacks[index]?.Invoke();
        return true;
    }

    private void RefreshSelectionBar()
    {
        if (_world == null || _registry == null) return;
        UnitStore st = _world.Store;

        int selCount = 0;
        int primarySlot = -1;
        ushort primaryType = 0;
        int selectedCmdId = -1;
        float hpSum = 0f, maxHpSum = 0f;

        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if ((st.Flags[s] & UnitFlags.Selected) == 0 || (st.Flags[s] & UnitFlags.Dead) != 0) continue;
            selCount++;
            if (selectedCmdId < 0 && (st.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0)
                selectedCmdId = _world.Commanders.Store.FindByUnitSlot(s, st.Gen[s]);
            if (primarySlot < 0)
            {
                primarySlot = s;
                primaryType = st.TypeId[s];
            }
            hpSum += st.Hp[s];
            maxHpSum += st.MaxHp[s];
        }

        int selCitIdx = selCount == 0 ? Snapshot.SelectedCitizenIdx : -1;
        int selBldIdx = selCount == 0 && selCitIdx < 0 ? Snapshot.SelectedColonyBuildingIdx : -1;
        int selTerIdx = selCount == 0 && selCitIdx < 0 && selBldIdx < 0 ? Snapshot.SelectedTerraStructIdx : -1;
        int selWgIdx = selCount == 0 && selCitIdx < 0 && selBldIdx < 0 && selTerIdx < 0 ? Snapshot.SelectedWaygateIdx : -1;

        int citHash = 0;
        if (selCitIdx >= 0 && selCitIdx < _world.Colony.VisualCitizenCount && _world.Colony.Citizens[selCitIdx].Alive != 0)
        {
            ref readonly var cu = ref _world.Colony.Citizens[selCitIdx];
            citHash = HashCode.Combine(selCitIdx, (int)cu.JobId, cu.JobLevel, cu.JobManualLock, cu.AgeYears, (int)cu.State);
        }
        else if (selCitIdx >= 0) { Snapshot.SelectedCitizenIdx = -1; selCitIdx = -1; }

        int bldHash = 0;
        if (selBldIdx >= 0 && selBldIdx < _world.Colony.Settlements.BuildingCount && _world.Colony.Settlements.Buildings[selBldIdx].Active != 0)
        {
            ref readonly var b = ref _world.Colony.Settlements.Buildings[selBldIdx];
            int sid = b.SettlementId;
            if (_lastCivicMenuSid != sid) { _civicBuildMenuOpen = false; _lastCivicMenuSid = sid; }
            bldHash = HashCode.Combine(
                selBldIdx, (int)b.Kind, (int)_world.Colony.Settlements.Tier[sid],
                _world.Colony.Settlements.MainHallLevel[sid],
                HashCode.Combine(b.Level, b.IsUpgrading, (int)MathF.Ceiling(b.UpgradeRemainingSec)),
                _world.Colony.Settlements.KitchenMealMode[sid],
                _world.Colony.Settlements.FestivalTimerSec[sid] > 0f,
                HashCode.Combine(_world.Colony.Settlements.FestivalCooldownSec[sid] > 0f, _civicBuildMenuOpen, _world.Empire.ErasAndFaith[_playerTeamId].AutoFeedEnabled));
        }
        else if (selBldIdx >= 0) { Snapshot.SelectedColonyBuildingIdx = -1; selBldIdx = -1; _civicBuildMenuOpen = false; }

        int facQueueHash = primarySlot >= 0 ? HashCode.Combine(_world.Economy.GetQueueCount(primarySlot), _world.Economy.IsInfiniteQueue(primarySlot), (int)(_world.Economy.TryGetHeadQueueItem(primarySlot, out _, out float qr) ? qr * 10f : -1)) : 0;
        int cmdEnergyBucket = selectedCmdId >= 0 ? (int)(_world.Commanders.Store.Commanders[selectedCmdId].Energy / 5f) : -1;
        int actorHash = HashCode.Combine(
            Snapshot.SelectedActorIndex,
            Snapshot.SelectedActorProfile.Level,
            Snapshot.SelectedActorProfile.ClassId,
            Snapshot.SelectedActorProfile.EnhanceLevel,
            Snapshot.SelectedActorProfile.MountIndex,
            Snapshot.SelectedActorProfile.PetIndex,
            Snapshot.SelectedActorProfile.SkinIndex,
            Snapshot.SelectedActorBuffCount);
        int worldSelHash = HashCode.Combine(Snapshot.SelectedMonsterSlot, Snapshot.SelectedMonsterBuffCount, Snapshot.SelectedNpcSlot, Snapshot.SelectedNpcChatIdx);
        int structHash = HashCode.Combine(selCount, primarySlot, primaryType, selectedCmdId, cmdEnergyBucket, Snapshot.SelectionManualLocked, HashCode.Combine(citHash, bldHash, selTerIdx, selWgIdx, facQueueHash, actorHash, worldSelHash, _strings?.ActiveLocaleCode));

        if (structHash == _lastStructHash)
        {
            if (selCount > 0 && maxHpSum > 0.01f)
                _selHpBar.Value = Math.Clamp((hpSum / maxHpSum) * 100.0, 0.0, 100.0);
            else if (selCitIdx >= 0)
            {
                ref readonly var cu = ref _world.Colony.Citizens[selCitIdx];
                _selHpBar.Value = cu.MaxHp > 0.01f ? Math.Clamp((cu.Hp / cu.MaxHp) * 100.0, 0.0, 100.0) : 100.0;
            }
            UpdateActorLiveBarsAndCooldowns();
            return;
        }
        _lastStructHash = structHash;

        foreach (Node ch in _selPortraitsBox.GetChildren())
        {
            _selPortraitsBox.RemoveChild(ch);
            ch.QueueFree();
        }
        _objHighlightBtn = null;
        _objProdBtn = null;
        _selectedColonyKind = -1;
        _selectedFactorySlot = -1;
        _selectedFactoryEmptyQueue = false;

        if (selCount == 0 && selBldIdx >= 0) { RestoreDefaultSelectionTheme(); HideActorBarsAndSkillHotbar(); BuildSelectedColonyBuildingBar(selBldIdx); return; }
        if (selCount == 0 && selTerIdx >= 0) { RestoreDefaultSelectionTheme(); HideActorBarsAndSkillHotbar(); BuildSelectedTerraStructureBar(selTerIdx); return; }
        if (selCount == 0 && selWgIdx >= 0) { RestoreDefaultSelectionTheme(); HideActorBarsAndSkillHotbar(); BuildSelectedWaygateBar(selWgIdx); return; }
        if (selCount == 0 && selCitIdx >= 0) { ApplyKpahSelectionTheme(); BuildSelectedCitizenBar(selCitIdx); return; }
        if (selCount == 0 && Snapshot.SelectedMonsterSlot >= 0) { ApplyKpahSelectionTheme(); BuildSelectedMonsterInspector(Snapshot.SelectedMonsterSlot); return; }

        if (selCount == 0)
        {
            RestoreDefaultSelectionTheme();
            HideActorBarsAndSkillHotbar();
            _selTitleLbl.Text = T("sel.empty_title");
            _selSubLbl.Text = T("sel.empty_sub");
            _selHpBar.Value = 0;
            _manualLockBtn.Visible = false;
            RebuildTacticalCmdStrip(-1, false);
            return;
        }

        if (selectedCmdId >= 0)
        {
            ApplyKpahSelectionTheme();
            BuildSelectedActorInspector(primarySlot, selectedCmdId, null, hpSum, maxHpSum, selCount);
            return;
        }

        RwUnitDef? pDef = _registry.GetUnitById(primaryType);
        bool isFactoryOrBuilder = pDef != null && (pDef.Core.IsBuilding || pDef.Core.IsBuilder || pDef.Core.CanBuildUnits.Count > 0 || pDef.Actions.Count > 0);
        if (!isFactoryOrBuilder && Snapshot.SelectedActorProfile.Enabled != 0)
        {
            ApplyKpahSelectionTheme();
            BuildSelectedActorInspector(primarySlot, -1, pDef, hpSum, maxHpSum, selCount);
            return;
        }

        RestoreDefaultSelectionTheme();
        List<SelectedUnitGroupSummary> groups = InGameHudLogic.BuildSelectedSelectionSummary(_world, _registry, maxIndividualCards: 8);
        int shown = Math.Min(3, groups.Count);
        for (int i = 0; i < shown; i++)
        {
            var g = groups[i];
            string label = g.Count > 1 ? $"{g.DisplayName}\nx{g.Count}" : g.DisplayName;
            Button card = _theme.CreateButton(label, "wood", 10, "ico_corps", null);
            card.CustomMinimumSize = new Vector2(78, 52);
            _selPortraitsBox.AddChild(card);
        }

        _selTitleLbl.Text = selCount == 1
            ? (pDef?.Core.DisplayText ?? $"Unit #{primaryType}")
            : $"{selCount} ({groups.Count})";
        _selHpBar.Value = maxHpSum > 0.01f ? Math.Clamp((hpSum / maxHpSum) * 100.0, 0.0, 100.0) : 100.0;
        _manualLockBtn.Visible = Snapshot.SelectionManualLocked;

        if (isFactoryOrBuilder)
        {
            HideActorBarsAndSkillHotbar();
            BuildSelectedUnitOrFactoryBar(primarySlot, pDef!, hpSum, maxHpSum);
            return;
        }

        HideActorBarsAndSkillHotbar();
        _selSubLbl.Text = $"HP {hpSum:0}/{maxHpSum:0}  •  T{_playerTeamId + 1}  •  {T($"hud.zoom.t{(int)Snapshot.ZoomTier}")}";
        RebuildTacticalCmdStrip(-1, true);
    }

    private void ApplyKpahSelectionTheme()
    {
        if (_selectionBarPanel != null && _kpahPanelStyle != null)
            _selectionBarPanel.AddThemeStyleboxOverride("panel", _kpahPanelStyle);
    }

    private void RestoreDefaultSelectionTheme()
    {
        if (_selectionBarPanel != null)
            _selectionBarPanel.AddThemeStyleboxOverride("panel", _theme.PanelParchment(10, 7, 0.96f));
    }
}
