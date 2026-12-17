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
    public override void _UnhandledInput(InputEvent @event)
    {
        if (_inMenuMode || _isReplayMode) return;
        if (HandleTouchInputEvent(@event)) return;

        if (@event is InputEventMouseMotion)
        {
            Vector2 wp = GetGlobalMousePosition();
            UpdatePlacementGhost(wp);
            UpdateContextCursor(wp);
        }

        if (@event is InputEventMouseButton mb)
        {
            Vector2 worldPos = GetGlobalMousePosition();
            int orderMode = InGameHudLogic.GetEffectiveMouseOrders(_settings.MouseOrders);
            int placeMode = InGameHudLogic.GetEffectiveMousePlacement(_settings.MousePlacement);
            MouseButton primarySelBtn = orderMode == 2 ? MouseButton.Right : MouseButton.Left;
            MouseButton primaryOrdBtn = orderMode == 2 ? MouseButton.Left : MouseButton.Right;

            bool hasActivePlacement =
                !string.IsNullOrEmpty(_inGameHud.PendingBuildUnitName) ||
                _inGameHud.PendingColonyBuildKind >= 0 ||
                _inGameHud.PendingConvoySourceSid >= 0 ||
                _inGameHud.PendingTargetedAction != null ||
                (_inGameHud.PendingTargetOrder ?? OrderType.None) != OrderType.None ||
                _inGameHud.RallyModeActive ||
                _inGameHud.UnloadTargetModeActive ||
                _inGameHud.ReclaimModeActive ||
                _inGameHud.GuardModeActive ||
                _inGameHud.PingModeActive;

            MouseButton applyBtn = placeMode == 2 ? MouseButton.Right : MouseButton.Left;
            MouseButton cancelBtn = placeMode == 2 ? MouseButton.Left : MouseButton.Right;

            if (hasActivePlacement && mb.Pressed && mb.ButtonIndex == cancelBtn)
            {
                _inGameHud.ClearPendingBuild();
                _inGameHud.ClearTargetedAction();
                _unitRenderer.GhostUnitDef = null;
                _colonyRenderer.GhostColonyKind = -1;
                _audioManager.PlayUiSfx("click_remove", 60f);
                return;
            }

            if (hasActivePlacement && mb.Pressed && mb.ButtonIndex == applyBtn)
            {
                if (_inGameHud.PendingColonyBuildKind >= 0)
                {
                    bool keepMode = Input.IsKeyPressed(Key.Shift);
                    if (_inGameHud.TryPlacePendingColonyBuilding(worldPos, keepMode))
                    {
                        _audioManager.PlayUiSfx("click_add");
                        if (!keepMode) _colonyRenderer.GhostColonyKind = -1;
                    }
                    else
                    {
                        _audioManager.PlayUiSfx("interface_error", 75f);
                    }
                    return;
                }

                if (_inGameHud.PendingConvoySourceSid >= 0)
                {
                    if (_inGameHud.TryLinkPendingConvoyAt(worldPos))
                        _audioManager.PlayUiSfx("click_add");
                    else
                        _audioManager.PlayUiSfx("interface_error", 75f);
                    return;
                }

                if (_inGameHud.PendingTargetedAction is { } targeted)
                {
                    var th = new UnitHandle(targeted.OwnerSlot, _simWorld.Store.Gen[targeted.OwnerSlot]);
                    if (_simWorld.Economy.TryExecuteAction(_simWorld, _unitRegistry, th, targeted.Act, worldPos.X, worldPos.Y))
                        RecordOrQueuePlayerCommand(ReplayCommandKind.ExecuteAction, worldPos.X, worldPos.Y, new[] { targeted.OwnerSlot }, stringArg: targeted.Act.Name);
                    _inGameHud.ClearTargetedAction();
                    return;
                }

                if (_inGameHud.GuardModeActive)
                {
                    IssueGuardOrderAtWorld(worldPos);
                    return;
                }

                if (_inGameHud.PingModeActive)
                {
                    IssueMapPingAtWorld(worldPos, alliesOnly: Input.IsKeyPressed(Key.Shift));
                    return;
                }

                if (_inGameHud.PendingTargetOrder is OrderType pendingOrd && pendingOrd != OrderType.None)
                {
                    bool queueShift = Input.IsKeyPressed(Key.Shift);
                    if (!queueShift) _inGameHud.ClearPendingBuild();
                    int issued = queueShift
                        ? _simWorld.EnqueueWaypointOrderSelected(pendingOrd, worldPos.X, worldPos.Y)
                        : (pendingOrd == OrderType.Patrol
                            ? _simWorld.IssuePatrolOrderSelected(worldPos.X, worldPos.Y)
                            : _simWorld.IssueAttackMoveOrderSelected(worldPos.X, worldPos.Y));
                    if (issued > 0)
                    {
                        _audioManager.PlayUiSfx("move", 90f);
                        RecordOrQueuePlayerCommand(pendingOrd == OrderType.Patrol ? ReplayCommandKind.Patrol : ReplayCommandKind.AttackMove,
                            worldPos.X, worldPos.Y, CollectSelectedUnitSlotsArray(), boolArg: queueShift);
                    }
                    else if (pendingOrd == OrderType.AttackMove && _inGameHud.Snapshot.SelectedCitizenIdx >= 0)
                    {
                        if (!TryOrderAttackEnemyAt(worldPos) && !TryOrderEngageWorldMonsterAt(worldPos))
                        {
                            _simWorld.Colony.TryCommandVisualCitizenMove(_inGameHud.Snapshot.SelectedCitizenIdx, worldPos.X, worldPos.Y);
                        }
                        _audioManager.PlayUiSfx("attack", 90f);
                        _unitRenderer.TriggerOrderPulse(worldPos, 1);
                    }
                    return;
                }

                if (_inGameHud.RallyModeActive) { SetSelectedFactoryRally(worldPos); return; }

                if (_inGameHud.UnloadTargetModeActive)
                {
                    if (_inGameHud.OrderSelectedTransportsUnloadAt(worldPos) > 0)
                        _audioManager.PlayUiSfx("move", 90f);
                    return;
                }

                if (_inGameHud.ReclaimModeActive)
                {
                    if (ExecuteTargetedReclaimAt(worldPos)) _audioManager.PlayUiSfx("move", 85f);
                    else _audioManager.PlayUiSfx("interface_error", 70f);
                    _inGameHud.ClearPendingBuild();
                    return;
                }

                if (!string.IsNullOrEmpty(_inGameHud.PendingBuildUnitName))
                {
                    PlacePendingBuilding(worldPos);
                    return;
                }
            }

            if (mb.ButtonIndex == primarySelBtn && mb.Pressed)
            {
                _draggingBox = true;
                _dragStartWorld = worldPos;
                _dragStartScreen = mb.Position;
                _unitRenderer.IsDragSelecting = true;
                _unitRenderer.DragStartWorld = worldPos;
                _unitRenderer.DragEndWorld = worldPos;
            }
            else if (mb.ButtonIndex == primarySelBtn && !mb.Pressed && _draggingBox)
            {
                _draggingBox = false;
                _unitRenderer.IsDragSelecting = false;
                bool clickOnly = _dragStartScreen.DistanceTo(mb.Position) < 6f;
                float clickRadiusWorld = Math.Clamp(16f / MathF.Sqrt(MathF.Max(0.25f, _camera.Zoom.X)), 12f, 28f);
                float pad = clickOnly ? clickRadiusWorld : 0f;
                bool sandboxOpen = _inGameHud.IsSandboxMode;
                int myTeam = _inGameHud.PlayerTeamId;
                int restrictTeam = sandboxOpen || _simWorld.SharedControl ? -99 : myTeam;
                int restrictAll = !sandboxOpen && _simWorld.SharedControl ? _simWorld.Economy.GetTeam(myTeam).Alliance : -99;
                bool shift = Input.IsKeyPressed(Key.Shift);
                bool ctrl = Input.IsKeyPressed(Key.Ctrl);

                int selN = clickOnly
                    ? HandleSingleClickSelection(worldPos, pad, shift, ctrl, restrictTeam, restrictAll)
                    : _simWorld.SelectUnitsInWorldRectEx(
                        _dragStartWorld.X, _dragStartWorld.Y, worldPos.X, worldPos.Y,
                        additive: shift, toggleOnClick: false,
                        smartSelection: _settings.SmartSelectionV2 && !shift, isBoxDrag: true,
                        restrictTeamId: restrictTeam, restrictAllianceId: restrictAll);
                if (!clickOnly && selN > 0)
                {
                    _inGameHud.Snapshot.SelectedCitizenIdx = -1;
                    _inGameHud.Snapshot.SelectedColonyBuildingIdx = -1;
                    _inGameHud.Snapshot.SelectedWaygateIdx = -1;
                    _inGameHud.Snapshot.SelectedTerraStructIdx = -1;
                    _inGameHud.Snapshot.ClearSelectedWorldTargets();
                }
                if (selN > 0) _audioManager.PlayUiSfx("click", 60f);
            }
            else if (mb.ButtonIndex == primaryOrdBtn && mb.Pressed)
            {
                if (TryOrderAssistBuildOrRepairAt(worldPos)) { _audioManager.PlayUiSfx("click_add", 80f); _unitRenderer.TriggerOrderPulse(worldPos, 2); return; }
                if (TryOrderBoardFriendlyTransportAt(worldPos)) { _audioManager.PlayUiSfx("move", 90f); _unitRenderer.TriggerOrderPulse(worldPos, 3); return; }
                if (TryOrderAttackEnemyAt(worldPos) || TryOrderEngageWorldMonsterAt(worldPos))
                {
                    _audioManager.PlayUiSfx(((uint)Time.GetTicksMsec() & 1u) == 0 ? "attack" : "attack2", 90f);
                    _unitRenderer.TriggerOrderPulse(worldPos, 1);
                    return;
                }
                if (TryOrderInteractWorldNpcAt(worldPos))
                {
                    _audioManager.PlayUiSfx("click", 80f);
                    _unitRenderer.TriggerOrderPulse(worldPos, 3);
                    return;
                }
                if (TryOrderReclaimTileAt(worldPos)) { _audioManager.PlayUiSfx("move", 85f); _unitRenderer.TriggerOrderPulse(worldPos, 2); return; }

                if (_settings.QuickRally && HasOnlyBuildingsSelected())
                {
                    SetSelectedFactoryRally(worldPos);
                    _unitRenderer.TriggerOrderPulse(worldPos, 3);
                    return;
                }

                bool queueShift = Input.IsKeyPressed(Key.Shift);
                bool doubleClickAttackMove = _settings.DoubleClickToAttackMove && mb.DoubleClick;
                OrderType ordKind = doubleClickAttackMove ? OrderType.AttackMove : OrderType.Move;
                int issued = queueShift
                    ? _simWorld.EnqueueWaypointOrderSelected(ordKind, worldPos.X, worldPos.Y)
                    : (doubleClickAttackMove
                        ? _simWorld.IssueAttackMoveOrderSelected(worldPos.X, worldPos.Y)
                        : _simWorld.IssueMoveOrderSelected(worldPos.X, worldPos.Y));
                if (issued > 0)
                {
                    _audioManager.PlayUiSfx("move", 90f);
                    _unitRenderer.TriggerOrderPulse(worldPos, (byte)(doubleClickAttackMove ? 1 : 0));
                    _inGameHud.Snapshot.SelectionManualLocked = true;
                    RecordOrQueuePlayerCommand(doubleClickAttackMove ? ReplayCommandKind.AttackMove : ReplayCommandKind.Move,
                        worldPos.X, worldPos.Y, CollectSelectedUnitSlotsArray(), boolArg: queueShift);
                }
                else if (_inGameHud.Snapshot.SelectedCitizenIdx >= 0)
                {
                    int cIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
                    if (_simWorld.Colony.TryCommandCitizenFarmWorldProp(_simWorld, cIdx, worldPos.X, worldPos.Y))
                    {
                        _audioManager.PlayUiSfx("click_add", 85f);
                        _unitRenderer.TriggerOrderPulse(worldPos, 2);
                    }
                    else if (_simWorld.Colony.TryCommandVisualCitizenMove(cIdx, worldPos.X, worldPos.Y))
                    {
                        _audioManager.PlayUiSfx("move", 85f);
                        _unitRenderer.TriggerOrderPulse(worldPos, 0);
                    }
                    else if ((uint)cIdx < (uint)_simWorld.Colony.VisualCitizenCount &&
                             _simWorld.Colony.Citizens[cIdx].State == SimCore.Colony.CitizenState.Strike)
                        _inGameHud.ShowToast("Citizen on Strike — build Kitchen or DanceFloor!");
                }
            }
        }
        else if (@event is InputEventMouseMotion && _draggingBox)
        {
            _unitRenderer.DragEndWorld = GetGlobalMousePosition();
        }
    }

    private void UpdatePlacementGhost(Vector2 worldPos)
    {
        if (_inGameHud.PendingColonyBuildKind >= 0)
        {
            _unitRenderer.GhostUnitDef = null;
            var kind = (SimCore.Colony.ColonyBuildingKind)_inGameHud.PendingColonyBuildKind;
            int sid = _inGameHud.PendingColonyBuildSettlementId;
            _colonyRenderer.GhostColonyKind = _inGameHud.PendingColonyBuildKind;
            _colonyRenderer.GhostColonySid = sid;
            _colonyRenderer.GhostColonyWorldPos = worldPos;
            _colonyRenderer.GhostColonyValid = _simWorld.Colony.CanPlaceColonyBuildingAtWorld(_simWorld, sid, kind, worldPos.X, worldPos.Y);
            return;
        }
        _colonyRenderer.GhostColonyKind = -1;

        if (!string.IsNullOrEmpty(_inGameHud.PendingBuildUnitName) &&
            _unitRegistry.GetUnit(_inGameHud.PendingBuildUnitName) is { } bDef)
        {
            float tx = worldPos.X;
            float ty = worldPos.Y;
            bool ok = _simWorld.Economy.CanPlaceBuilding(_simWorld, bDef, ref tx, ref ty);
            _unitRenderer.GhostUnitDef = bDef;
            _unitRenderer.GhostWorldPos = new Vector2(tx, ty);
            _unitRenderer.GhostValid = ok;
            return;
        }

        _unitRenderer.GhostUnitDef = null;
    }

    private void PlacePendingBuilding(Vector2 worldPos)
    {
        string? name = _inGameHud.PendingBuildUnitName;
        if (string.IsNullOrEmpty(name)) return;
        RwUnitDef? def = _unitRegistry.GetUnit(name);
        if (def == null) return;

        var selectedBuilders = new List<int>(16);
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            if ((_simWorld.Store.Flags[s] & (UnitFlags.Selected | UnitFlags.Builder)) == (UnitFlags.Selected | UnitFlags.Builder) &&
                (_simWorld.Store.Flags[s] & UnitFlags.Building) == 0 &&
                IsControllableTeam(_simWorld.Store.TeamId[s]))
                selectedBuilders.Add(s);
        }

        if (selectedBuilders.Count == 0)
        {
            int bestBuilder = -1;
            float bestD2 = float.MaxValue;
            for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
            {
                int s = _simWorld.Store.ActiveIndices[i];
                if ((_simWorld.Store.Flags[s] & UnitFlags.Builder) == 0 || (_simWorld.Store.Flags[s] & UnitFlags.Building) != 0) continue;
                if (!IsControllableTeam(_simWorld.Store.TeamId[s])) continue;
                float dx = _simWorld.Store.PosX[s] - worldPos.X, dy = _simWorld.Store.PosY[s] - worldPos.Y;
                float d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; bestBuilder = s; }
            }
            if (bestBuilder >= 0) selectedBuilders.Add(bestBuilder);
        }

        bool queueShift = Input.IsKeyPressed(Key.Shift);
        if (selectedBuilders.Count > 0)
        {
            int primary = selectedBuilders[0];
            var bh = new UnitHandle(primary, _simWorld.Store.Gen[primary]);
            UnitHandle site = _simWorld.Economy.TryStartBuild(_simWorld, bh, def, worldPos.X, worldPos.Y, appendQueue: queueShift);
            if (site.IsValid)
            {
                if (selectedBuilders.Count > 1 && (_simWorld.Store.Flags[site.Index] & UnitFlags.UnderConstruction) != 0)
                {
                    Span<int> others = selectedBuilders.ToArray().AsSpan(1);
                    if (queueShift)
                        _simWorld.EnqueueWaypointOrder(others, OrderType.Build, worldPos.X, worldPos.Y, site.Index, site.Generation, def.RuntimeTypeId);
                    else
                        _simWorld.IssueAssistBuildOrRepairOrder(others, site);
                }

                RecordOrQueuePlayerCommand(ReplayCommandKind.Build, worldPos.X, worldPos.Y, selectedBuilders.ToArray(),
                    typeId: def.RuntimeTypeId, stringArg: def.Core.Name, boolArg: queueShift);
                _audioManager.PlayUiSfx("click_add");
                if (!queueShift)
                {
                    _inGameHud.ClearPendingBuild();
                    _unitRenderer.GhostUnitDef = null;
                }
                return;
            }
        }
        else
        {
            float wx = worldPos.X, wy = worldPos.Y;
            int myTeam = _inGameHud.PlayerTeamId;
            TeamState team = _simWorld.Economy.GetTeam(myTeam);
            if (_simWorld.Economy.CanPlaceBuilding(_simWorld, def, ref wx, ref wy) &&
                (_simWorld.InstantBuildEnabled || team.Credits >= def.Core.Price))
            {
                if (!_simWorld.InstantBuildEnabled) team.Credits -= def.Core.Price;
                UnitHandle site = _simWorld.Economy.SpawnFromDef(_simWorld, def, wx, wy, myTeam, builtInstant: true);
                if (site.IsValid)
                {
                    _audioManager.PlayUiSfx("click_add");
                    if (!queueShift)
                    {
                        _inGameHud.ClearPendingBuild();
                        _unitRenderer.GhostUnitDef = null;
                    }
                    return;
                }
            }
        }
        _audioManager.PlayUiSfx("interface_error");
    }

    private bool IsControllableTeam(int unitTeam)
    {
        if (_inGameHud.IsSandboxMode) return true;
        int myTeam = _inGameHud.PlayerTeamId;
        if (unitTeam == myTeam) return true;
        return _simWorld.SharedControl &&
               _simWorld.Economy.GetTeam(unitTeam).Alliance == _simWorld.Economy.GetTeam(myTeam).Alliance;
    }

    private bool TryOrderAssistBuildOrRepairAt(Vector2 worldPos)
    {
        UnitStore store = _simWorld.Store;
        int myTeam = _inGameHud.PlayerTeamId;
        int myAlliance = _simWorld.Economy.GetTeam(myTeam).Alliance;
        var builders = new List<int>(16);
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & (UnitFlags.Selected | UnitFlags.Builder)) == (UnitFlags.Selected | UnitFlags.Builder) &&
                (store.Flags[s] & UnitFlags.Building) == 0 &&
                IsControllableTeam(store.TeamId[s]))
                builders.Add(s);
        }
        if (builders.Count == 0) return false;

        Span<int> candidates = stackalloc int[64];
        int targetSlot = -1;
        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = _simWorld.SpatialGrid.QueryRadius(store, worldPos.X, worldPos.Y, 36f, plane, candidates);
            for (int i = 0; i < n; i++)
            {
                int c = candidates[i];
                if (_simWorld.Economy.GetTeam(store.TeamId[c]).Alliance != myAlliance) continue;
                bool needsAssist = (store.Flags[c] & UnitFlags.UnderConstruction) != 0 || store.Hp[c] < store.MaxHp[c] - 0.5f;
                if (!needsAssist) continue;
                float dx = store.PosX[c] - worldPos.X, dy = store.PosY[c] - worldPos.Y;
                float pickR = MathF.Max(20f, store.Radius[c] + 10f);
                if (dx * dx + dy * dy <= pickR * pickR) { targetSlot = c; break; }
            }
            if (targetSlot >= 0) break;
        }
        if (targetSlot < 0) return false;
        var targetH = new UnitHandle(targetSlot, store.Gen[targetSlot]);
        if (_simWorld.IssueAssistBuildOrRepairOrder(builders.ToArray(), targetH) > 0)
        {
            RecordOrQueuePlayerCommand(ReplayCommandKind.AssistBuild, worldPos.X, worldPos.Y, builders.ToArray(), targetSlot, targetH.Generation);
            return true;
        }
        return false;
    }

    private bool TryOrderAttackEnemyAt(Vector2 worldPos)
    {
        Span<int> candidates = stackalloc int[64];
        UnitStore store = _simWorld.Store;
        int myTeam = _inGameHud.PlayerTeamId;
        int myAlliance = _simWorld.Economy.GetTeam(myTeam).Alliance;
        int enemySlot = -1;
        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = _simWorld.SpatialGrid.QueryRadius(store, worldPos.X, worldPos.Y, 34f, plane, candidates);
            for (int i = 0; i < n; i++)
            {
                int c = candidates[i];
                if (store.TeamId[c] == myTeam || _simWorld.Economy.GetTeam(store.TeamId[c]).Alliance == myAlliance) continue;
                float dx = store.PosX[c] - worldPos.X;
                float dy = store.PosY[c] - worldPos.Y;
                float pickR = MathF.Max(18f, store.Radius[c] + 10f);
                if (dx * dx + dy * dy <= pickR * pickR) { enemySlot = c; break; }
            }
            if (enemySlot >= 0) break;
        }
        if (enemySlot < 0) return false;

        var attackers = new List<int>(64);
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.Selected) != 0 && IsControllableTeam(store.TeamId[s]))
                attackers.Add(s);
        }
        if (attackers.Count == 0)
        {
            int cIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
            if (cIdx >= 0 && _simWorld.Colony.TryCommandCitizenAttackEnemyUnit(_simWorld, cIdx, new UnitHandle(enemySlot, store.Gen[enemySlot])))
                return true;
            return false;
        }

        var targetH = new UnitHandle(enemySlot, store.Gen[enemySlot]);
        if (_simWorld.IssueAttackTargetOrder(attackers.ToArray(), targetH) > 0)
        {
            RecordOrQueuePlayerCommand(ReplayCommandKind.AttackTarget, worldPos.X, worldPos.Y, attackers.ToArray(), enemySlot, targetH.Generation);
            return true;
        }
        return false;
    }
}
