using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private readonly int[] _cycleCursors = new int[5];
    private int _lastRecallGroup = -1;
    private ulong _lastRecallMs;

    private void SetSelectedFactoryRally(Vector2 worldPos)
    {
        int count = 0;
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            if ((_simWorld.Store.Flags[s] & (UnitFlags.Selected | UnitFlags.Building)) == (UnitFlags.Selected | UnitFlags.Building))
            {
                _simWorld.Economy.SetFactoryRally(new UnitHandle(s, _simWorld.Store.Gen[s]), worldPos.X, worldPos.Y);
                RecordOrQueuePlayerCommand(ReplayCommandKind.SetRally, worldPos.X, worldPos.Y, new[] { s });
                count++;
            }
        }
        _inGameHud.ClearPendingBuild();
        if (count > 0) _audioManager.PlayUiSfx("click_add");
    }

    private void IssueGuardOrderAtWorld(Vector2 worldPos)
    {
        Span<int> candidates = stackalloc int[64];
        UnitStore store = _simWorld.Store;
        int myAlliance = _simWorld.Economy.GetTeam(_inGameHud.PlayerTeamId).Alliance;
        UnitHandle guardTarget = UnitHandle.Invalid;
        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = _simWorld.SpatialGrid.QueryRadius(store, worldPos.X, worldPos.Y, 38f, plane, candidates);
            for (int i = 0; i < n; i++)
            {
                int c = candidates[i];
                if (_simWorld.Economy.GetTeam(store.TeamId[c]).Alliance != myAlliance) continue;
                guardTarget = new UnitHandle(c, store.Gen[c]);
                break;
            }
            if (guardTarget.IsValid) break;
        }

        int[] sel = CollectSelectedUnitSlotsArray();
        _inGameHud.ClearPendingBuild();
        if (sel.Length > 0 && _simWorld.IssueGuardOrder(sel, guardTarget, worldPos.X, worldPos.Y) > 0)
        {
            _audioManager.PlayUiSfx("move", 85f);
            RecordOrQueuePlayerCommand(ReplayCommandKind.Guard, worldPos.X, worldPos.Y, sel,
                targetSlot: guardTarget.IsValid ? guardTarget.Index : -1,
                targetGen: guardTarget.IsValid ? guardTarget.Generation : 0u);
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo || _inMenuMode) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;

        bool ctrl = key.CtrlPressed;
        bool shift = key.ShiftPressed;
        bool alt = key.AltPressed;
        string kTok = KeycodeToToken(key.Keycode);
        var binds = _settings.KeyBindings;
        _ = binds;

        if (KeyBindingCatalog.Matches(_settings, "show_menu", kTok, ctrl, shift, alt))
        {
            HandleEscapeOrMenuKey();
            return;
        }

        if (KeyBindingCatalog.Matches(_settings, "save_game", kTok, ctrl, shift, alt)) { QuickSave(); return; }
        if (KeyBindingCatalog.Matches(_settings, "quick_load", kTok, ctrl, shift, alt)) { QuickLoad(); return; }
        if (KeyBindingCatalog.Matches(_settings, "send_team_chat", kTok, ctrl, shift, alt))
        {
            _inGameHud.ToggleChatPanel(forceVisible: true, alliesOnly: true);
            return;
        }
        if (KeyBindingCatalog.Matches(_settings, "send_chat", kTok, ctrl, shift, alt))
        {
            _inGameHud.ToggleChatPanel(forceVisible: null, alliesOnly: false);
            return;
        }
        if (KeyBindingCatalog.Matches(_settings, "ping_map", kTok, ctrl, shift, alt))
        {
            _inGameHud.EnterPingMode();
            return;
        }

        if (KeyBindingCatalog.Matches(_settings, "pause_game", kTok, ctrl, shift, alt)) { _inGameHud.TogglePaused(); return; }
        if (KeyBindingCatalog.Matches(_settings, "slower", kTok, ctrl, shift, alt)) { _inGameHud.AdjustGameSpeed(-1); return; }
        if (KeyBindingCatalog.Matches(_settings, "faster", kTok, ctrl, shift, alt)) { _inGameHud.AdjustGameSpeed(1); return; }

        if (KeyBindingCatalog.Matches(_settings, "go_to_notification", kTok, ctrl, shift, alt)) { _camera.JumpToLastAlert(); return; }
        if (KeyBindingCatalog.Matches(_settings, "deselect_units", kTok, ctrl, shift, alt))
        {
            ClearAllSelectedUnits();
            return;
        }

        if (KeyBindingCatalog.Matches(_settings, "select_whole_army", kTok, ctrl, shift, alt)) { SelectWholeArmy(); return; }
        if (KeyBindingCatalog.Matches(_settings, "select_command_center", kTok, ctrl, shift, alt)) { SelectAndFocusCommandCenter(); return; }
        if (KeyBindingCatalog.Matches(_settings, "cycle_builders", kTok, ctrl, shift, alt)) { CycleSelectUnit(0, d => d.Core.IsBuilder && !d.Core.IsBuilding, "Builder"); return; }
        if (KeyBindingCatalog.Matches(_settings, "cycle_extractors", kTok, ctrl, shift, alt)) { CycleSelectUnit(1, d => d.Core.ResourceRate > 0f || d.Core.Name.Contains("extractor", StringComparison.OrdinalIgnoreCase), "Extractor"); return; }
        if (KeyBindingCatalog.Matches(_settings, "cycle_upgradable_fabricators", kTok, ctrl, shift, alt)) { CycleSelectUnit(2, d => d.Core.IsBuilding && !d.Core.IsBuilding ? false : (d.Core.GenerationCredits > 0 && !d.Core.Name.Contains("citadel", StringComparison.OrdinalIgnoreCase) && d.Core.ResourceRate <= 0f), "Income Hall"); return; }
        if (KeyBindingCatalog.Matches(_settings, "cycle_land_factories", kTok, ctrl, shift, alt)) { CycleSelectUnit(3, d => d.Core.IsBuilding && (d.Core.Name.Equals("bld_barracks", StringComparison.OrdinalIgnoreCase) || d.Core.Name.Equals("bld_foundry", StringComparison.OrdinalIgnoreCase) || d.Core.Name.Contains("landFactory", StringComparison.OrdinalIgnoreCase)), "Barracks / Foundry"); return; }
        if (KeyBindingCatalog.Matches(_settings, "cycle_air_factories", kTok, ctrl, shift, alt)) { CycleSelectUnit(4, d => d.Core.IsBuilding && (d.Core.Name.Equals("bld_aether_sanctum", StringComparison.OrdinalIgnoreCase) || d.Core.Name.Contains("airFactory", StringComparison.OrdinalIgnoreCase)), "Aether Sanctum"); return; }
        if (KeyBindingCatalog.Matches(_settings, "next_music_track", kTok, ctrl, shift, alt)) { _audioManager.PlayNextMusicTrack(); return; }

        if (KeyBindingCatalog.Matches(_settings, "attack_move", kTok, ctrl, shift, alt)) { _inGameHud.EnterAttackMoveModeShortcut(); return; }
        if (KeyBindingCatalog.Matches(_settings, "patrol", kTok, ctrl, shift, alt)) { _inGameHud.EnterPatrolModeShortcut(); return; }
        if (KeyBindingCatalog.Matches(_settings, "guard_unit", kTok, ctrl, shift, alt)) { _inGameHud.EnterGuardMode(); return; }
        if (KeyBindingCatalog.Matches(_settings, "stop", kTok, ctrl, shift, alt))
        {
            if (_simWorld.IssueStopOrderSelected() > 0)
                RecordOrQueuePlayerCommand(ReplayCommandKind.Stop, 0f, 0f, CollectSelectedUnitSlotsArray());
            int citIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
            if (citIdx >= 0 && _simWorld.Colony.CancelCitizenCurrentTask(citIdx, lockManualIdle: true))
            {
                _inGameHud.Snapshot.SelectionManualLocked = true;
                _audioManager.PlayUiSfx("click", 75f);
            }
            return;
        }
        if (KeyBindingCatalog.Matches(_settings, "reclaim", kTok, ctrl, shift, alt)) { _inGameHud.EnterReclaimMode(); return; }
        if (KeyBindingCatalog.Matches(_settings, "action_set_rally", kTok, ctrl, shift, alt)) { _inGameHud.EnterRallyMode(); return; }

        if (!ctrl && !shift && !alt)
        {
            if (kTok == "TAB") { _inGameHud.ToggleMinimapSize(); return; }
            if (kTok == "F1") { _inGameHud.SetOverlayLens(MapOverlayLens.MilitarySupply); return; }
            if (kTok == "F2") { _inGameHud.SetOverlayLens(MapOverlayLens.LifeAndHealth); return; }
            if (kTok == "F3") { _inGameHud.SetOverlayLens(MapOverlayLens.DiplomacyAndRaces); return; }
            if (kTok == "F4") { _inGameHud.SetOverlayLens(MapOverlayLens.ResourcesAndEcology); return; }
            if (kTok == "F5") { _inGameHud.SetOverlayLens(MapOverlayLens.SeasonAndDisaster); return; }
            if (kTok == "F6") { _inGameHud.ToggleDrawer(EmpireDrawerKind.RoyalCourt); return; }
            if (kTok == "F7") { _inGameHud.ToggleDrawer(EmpireDrawerKind.Society); return; }
            if (kTok == "F8") { _inGameHud.ToggleDrawer(EmpireDrawerKind.WarForge); return; }
            if (kTok == "F9") { _inGameHud.ToggleDrawer(EmpireDrawerKind.Hatchery); return; }
            if (kTok == "F10") { _inGameHud.ToggleDrawer(EmpireDrawerKind.AstralSpire); return; }
            if (kTok == "F11")
            {
                _inGameHud.ToggleSandboxPalette();
                return;
            }
            if (kTok == "F12")
            {
                _inGameHud.ToggleChronicleBook();
                return;
            }
            if (kTok == "J")
            {
                if (TriggerActiveJumpForSelected() > 0)
                    return;
            }
            if (kTok == "G")
            {
                _unitRenderer.ShowDelegationOverlay = !_unitRenderer.ShowDelegationOverlay;
                _inGameHud.ShowToast(_unitRenderer.ShowDelegationOverlay ? _strings.T("toast.delegation_on", "Delegation Overlay: ON") : _strings.T("toast.delegation_off", "Delegation Overlay: OFF"));
                return;
            }
            if (kTok is "Q" or "W" or "E")
            {
                int cmdId = FindFirstSelectedCommanderId();
                if (cmdId >= 0)
                {
                    Vector2 mp = GetGlobalMousePosition();
                    var sk = kTok == "Q" ? SimCore.Command.CommanderSkillSlot.SkillQ
                        : (kTok == "W" ? SimCore.Command.CommanderSkillSlot.SkillW : SimCore.Command.CommanderSkillSlot.SkillE);
                    if (_simWorld.Commanders.TryCastSkill(_simWorld, cmdId, sk, mp.X, mp.Y))
                        _inGameHud.ShowToast($"Commander cast {sk}!");
                    else
                        _inGameHud.ShowToast($"{sk} not ready (Energy/Cooldown/Lv10)");
                    return;
                }
                int skillSlot = kTok == "Q" ? 0 : (kTok == "W" ? 1 : 2);
                Vector2 worldMp = GetGlobalMousePosition();
                if (_simWorld.SkillCombat.TryCastHotkeyForSelected(_simWorld, skillSlot, worldMp.X, worldMp.Y, _inGameHud.Snapshot.SelectedCitizenIdx) > 0)
                    return;
            }
            if (kTok == "R")
            {
                Vector2 worldMp = GetGlobalMousePosition();
                if (_simWorld.SkillCombat.TryCastHotkeyForSelected(_simWorld, 3, worldMp.X, worldMp.Y, _inGameHud.Snapshot.SelectedCitizenIdx) > 0)
                    return;
                int[] sel = CollectSelectedUnitSlotsArray();
                if (sel.Length > 0 && _simWorld.Commanders.IssueOrderedRetreatUnits(_simWorld, _inGameHud.PlayerTeamId, sel))
                {
                    _inGameHud.ShowToast(_strings.Tf("toast.retreat", "Ordered Retreat"));
                    return;
                }
            }
            if (kTok == "H" || kTok == "HOME")
            {
                if (CollectSelectedUnitSlotsArray().Length > 0 && kTok == "H")
                {
                    if (_simWorld.IssueHoldPositionSelected() > 0)
                        RecordOrQueuePlayerCommand(ReplayCommandKind.HoldPosition, 0f, 0f, CollectSelectedUnitSlotsArray());
                }
                else
                {
                    _camera.JumpToCommandCenter();
                }
                return;
            }
            if (kTok == "U") { _inGameHud.OnUnloadButtonPressed(); return; }
            if (kTok == "D")
            {
                int[] sel = CollectSelectedUnitSlotsArray();
                bool acted = false;
                for (int i = 0; i < sel.Length; i++)
                {
                    if (_simWorld.Titans.BeginToggleDeployByUnit(_simWorld, sel[i])) acted = true;
                    else if (_simWorld.Naval.ToggleSubmarineDive(_simWorld, sel[i])) acted = true;
                }
                if (acted)
                {
                    _inGameHud.ShowToast(_strings.T("toast.titan_sub", "Titan Deploy / Sub Dive toggled"));
                    return;
                }
            }
        }
        else if (ctrl && !shift && !alt && kTok == "F3")
        {
            RwFrameProfiler.Enabled = !RwFrameProfiler.Enabled;
            if (RwFrameProfiler.Enabled) RwFrameProfiler.ResetSessionBaseline();
            return;
        }
        else if (ctrl && !shift && !alt && kTok == "T")
        {
            float nextT = (_simWorld.Clock.NormalizedTime + 0.25f) % 1.0f;
            _simWorld.Clock.SetTimeOfDay(nextT);
            _inGameHud.ShowToast($"World Clock: {_simWorld.Clock.CurrentPhase} ({nextT:P0})");
            return;
        }
        else if (shift && !ctrl && !alt && kTok == "F3")
        {
            _mapRenderer.ShowPassabilityOverlay = !_mapRenderer.ShowPassabilityOverlay;
            return;
        }
        else if (shift && !ctrl && !alt && kTok == "G")
        {
            int rel = _simWorld.Commanders.ReleaseManualLockSelectedOrAll(_simWorld, _inGameHud.PlayerTeamId);
            int citIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
            if (citIdx >= 0 && _simWorld.Colony.ReleaseCitizenManualLock(citIdx))
                rel++;
            _inGameHud.Snapshot.SelectionManualLocked = false;
            _inGameHud.ShowToast(_strings.Tf("toast.returned_ai", "Returned {0} unit(s) to Commander AI", rel));
            return;
        }

        for (int gIdx = 0; gIdx < 10; gIdx++)
        {
            int gNum = gIdx == 9 ? 10 : gIdx + 1;
            if (KeyBindingCatalog.Matches(_settings, $"create_group_{gNum}", kTok, ctrl, shift, alt)) { AssignControlGroup(gIdx); return; }
            if (KeyBindingCatalog.Matches(_settings, $"add_group_to_selection_{gNum}", kTok, ctrl, shift, alt)) { RecallControlGroup(gIdx, additive: true); return; }
            if (KeyBindingCatalog.Matches(_settings, $"select_group_{gNum}", kTok, ctrl, shift, alt))
            {
                if (_controlGroups[gIdx].Count > 0)
                {
                    RecallControlGroup(gIdx, additive: false);
                    return;
                }
                if (gIdx < 10)
                {
                    Vector2 worldMp = GetGlobalMousePosition();
                    if (_simWorld.SkillCombat.TryCastHotkeyForSelected(_simWorld, gIdx, worldMp.X, worldMp.Y, _inGameHud.Snapshot.SelectedCitizenIdx) > 0)
                        return;
                }
                return;
            }
        }

        if (!ctrl && !shift && !alt && kTok == "MINUS")
        {
            Vector2 worldMp = GetGlobalMousePosition();
            if (_simWorld.SkillCombat.TryCastHotkeyForSelected(_simWorld, 10, worldMp.X, worldMp.Y, _inGameHud.Snapshot.SelectedCitizenIdx) > 0)
                return;
        }

        for (int i = 0; i < 10; i++)
        {
            if (KeyBindingCatalog.Matches(_settings, $"unit_action_{i + 1}", kTok, ctrl, shift, alt))
            {
                if (_inGameHud.TriggerActionHotkeySlot(i))
                {
                    _audioManager.PlayUiSfx("click", 70f);
                    return;
                }
                if (i == 2 && kTok == "C")
                {
                    Vector2 worldMp = GetGlobalMousePosition();
                    _simWorld.SkillCombat.TryCastHotkeyForSelected(_simWorld, -2, worldMp.X, worldMp.Y, _inGameHud.Snapshot.SelectedCitizenIdx);
                }
                return;
            }
        }
    }

    private void HandleEscapeOrMenuKey()
    {
        if (!string.IsNullOrEmpty(_inGameHud.PendingBuildUnitName) ||
            _inGameHud.PendingColonyBuildKind >= 0 ||
            _inGameHud.PendingConvoySourceSid >= 0 ||
            (_inGameHud.PendingTargetOrder ?? OrderType.None) != OrderType.None ||
            _inGameHud.RallyModeActive || _inGameHud.UnloadTargetModeActive ||
            _inGameHud.ReclaimModeActive || _inGameHud.GuardModeActive || _inGameHud.PingModeActive ||
            _inGameHud.PendingTargetedAction != null)
        {
            _inGameHud.ClearPendingBuild();
            _inGameHud.ClearTargetedAction();
            _unitRenderer.GhostUnitDef = null;
            _colonyRenderer.GhostColonyKind = -1;
        }
        else
        {
            _inGameHud.TogglePauseMenu();
        }
    }

    private void ClearAllSelectedUnits()
    {
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
            _simWorld.Store.Flags[_simWorld.Store.ActiveIndices[i]] &= ~UnitFlags.Selected;
        _inGameHud.Snapshot.SelectedCitizenIdx = -1;
        _inGameHud.Snapshot.SelectedColonyBuildingIdx = -1;
        _inGameHud.Snapshot.SelectedWaygateIdx = -1;
        _inGameHud.Snapshot.SelectedTerraStructIdx = -1;
        _inGameHud.Snapshot.ClearSelectedWorldTargets();
        _inGameHud.ClearPendingBuild();
        _colonyRenderer.GhostColonyKind = -1;
        _unitRenderer.GhostUnitDef = null;
    }

    private int TriggerActiveJumpForSelected()
    {
        int jumped = 0;
        UnitStore store = _simWorld.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.Selected) == 0 || (store.Flags[s] & (UnitFlags.Dead | UnitFlags.Building)) != 0)
                continue;
            SimCore.Actors.ActorMotionSystem.TriggerActiveJump(ref _simWorld.ActorMotions.UnitMotions[s], doubleJump: true);
            jumped++;
        }

        int citIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
        if (citIdx >= 0 && citIdx < _simWorld.Colony.VisualCitizenCount && _simWorld.Colony.Citizens[citIdx].Alive != 0)
        {
            SimCore.Actors.ActorMotionSystem.TriggerActiveJump(ref _simWorld.Colony.Motions.CitizenMotions[citIdx], doubleJump: true);
            jumped++;
        }
        return jumped;
    }

    private void SelectWholeArmy()
    {
        int team = _inGameHud.PlayerTeamId;
        int n = 0;
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            bool pick = _simWorld.Store.TeamId[s] == team && (_simWorld.Store.Flags[s] & UnitFlags.Building) == 0;
            if (pick) { _simWorld.Store.Flags[s] |= UnitFlags.Selected; n++; }
            else _simWorld.Store.Flags[s] &= ~UnitFlags.Selected;
        }
        if (n > 0) _inGameHud.ShowToast($"Selected Whole Army ({n})");
    }

    private void SelectAndFocusCommandCenter()
    {
        int team = _inGameHud.PlayerTeamId;
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            _simWorld.Store.Flags[s] &= ~UnitFlags.Selected;
            RwUnitDef? def = _unitRegistry.GetUnitById(_simWorld.Store.TypeId[s]);
            if (_simWorld.Store.TeamId[s] == team && def != null &&
                (def.Core.Name.Equals("bld_command_citadel", StringComparison.OrdinalIgnoreCase) ||
                 def.Core.Name.Equals("commandCenter", StringComparison.OrdinalIgnoreCase)))
                _simWorld.Store.Flags[s] |= UnitFlags.Selected;
        }
        _camera.JumpToCommandCenter();
    }

    private void CycleSelectUnit(int cursorSlot, Func<RwUnitDef, bool> predicate, string label)
    {
        int team = _inGameHud.PlayerTeamId;
        var matches = new List<int>(16);
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            if (_simWorld.Store.TeamId[s] != team || (_simWorld.Store.Flags[s] & UnitFlags.Dead) != 0) continue;
            RwUnitDef? def = _unitRegistry.GetUnitById(_simWorld.Store.TypeId[s]);
            if (def != null && predicate(def)) matches.Add(s);
        }
        if (matches.Count == 0) { _inGameHud.ShowToast($"No {label} found"); return; }

        int idx = _cycleCursors[cursorSlot] % matches.Count;
        _cycleCursors[cursorSlot] = idx + 1;
        int picked = matches[idx];

        ClearAllSelectedUnits();
        _simWorld.Store.Flags[picked] |= UnitFlags.Selected;
        _camera.FocusWorldPoint(new Vector2(_simWorld.Store.PosX[picked], _simWorld.Store.PosY[picked]));
        _audioManager.PlayUiSfx("click", 70f);
    }

    private void AssignControlGroup(int idx)
    {
        _controlGroups[idx].Clear();
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            if ((_simWorld.Store.Flags[s] & UnitFlags.Selected) != 0)
                _controlGroups[idx].Add(s);
        }
        if (_controlGroups[idx].Count > 0)
            _inGameHud.ShowToast($"Group {(idx == 9 ? 0 : idx + 1)}: {_controlGroups[idx].Count} unit(s)");
    }

    private void RecallControlGroup(int idx, bool additive)
    {
        if (_controlGroups[idx].Count == 0) return;
        if (!additive) ClearAllSelectedUnits();

        int validCount = 0;
        float sumX = 0f, sumY = 0f;
        for (int i = _controlGroups[idx].Count - 1; i >= 0; i--)
        {
            int s = _controlGroups[idx][i];
            if ((uint)s >= UnitStore.Capacity || (_simWorld.Store.Flags[s] & UnitFlags.Active) == 0 || (_simWorld.Store.Flags[s] & UnitFlags.Dead) != 0)
            {
                _controlGroups[idx].RemoveAt(i);
                continue;
            }
            _simWorld.Store.Flags[s] |= UnitFlags.Selected;
            sumX += _simWorld.Store.PosX[s];
            sumY += _simWorld.Store.PosY[s];
            validCount++;
        }
        if (validCount == 0) return;

        ulong now = Time.GetTicksMsec();
        if (_lastRecallGroup == idx && now - _lastRecallMs < 400)
            _camera.FocusWorldPoint(new Vector2(sumX / validCount, sumY / validCount));
        _lastRecallGroup = idx;
        _lastRecallMs = now;
    }

    private int FindFirstSelectedCommanderId()
    {
        UnitStore st = _simWorld.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if ((st.Flags[s] & UnitFlags.Selected) != 0 && (st.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0)
            {
                int cmdId = _simWorld.Commanders.Store.FindByUnitSlot(s, st.Gen[s]);
                if (cmdId >= 0) return cmdId;
            }
        }
        return -1;
    }

    private static string KeycodeToToken(Key k) => k switch
    {
        Key.Escape => "ESCAPE", Key.Space => "SPACE", Key.Enter or Key.KpEnter => "ENTER",
        Key.Tab => "TAB",
        Key.Pause => "PAUSE", Key.Home => "HOME", Key.Minus or Key.KpSubtract => "MINUS",
        Key.Equal or Key.KpAdd => "EQUALS",
        >= Key.Key0 and <= Key.Key9 => ((char)('0' + (k - Key.Key0))).ToString(),
        >= Key.Kp0 and <= Key.Kp9 => ((char)('0' + (k - Key.Kp0))).ToString(),
        >= Key.A and <= Key.Z => ((char)('A' + (k - Key.A))).ToString(),
        >= Key.F1 and <= Key.F12 => $"F{1 + (k - Key.F1)}",
        _ => k.ToString().ToUpperInvariant()
    };
}
