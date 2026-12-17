using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.SimCore;

namespace AetherCrown;

public partial class GameBootstrap
{
    public const float TouchHoldToBoxSelectSec = 0.25f;

    private readonly Dictionary<int, Vector2> _activeTouches = new(4);
    private bool _touchPrimaryDown;
    private float _touchHoldTimerSec;
    private bool _touchBoxActive;
    private Vector2 _touchStartScreen;
    private Vector2 _touchStartWorld;
    private float _prevPinchDist;

    private void StepTouchHoldTimer(float dt)
    {
        if (!_touchPrimaryDown || _touchBoxActive || _activeTouches.Count != 1) return;
        _touchHoldTimerSec += dt;
        if (_touchHoldTimerSec >= TouchHoldToBoxSelectSec)
        {
            _touchBoxActive = true;
            _draggingBox = true;
            _dragStartWorld = _touchStartWorld;
            _unitRenderer.IsDragSelecting = true;
            _unitRenderer.DragStartWorld = _touchStartWorld;
            _unitRenderer.DragEndWorld = _touchStartWorld;
            _audioManager.PlayUiSfx("ui_dispatch_ping", 40f);
        }
    }

    private bool HandleTouchInputEvent(InputEvent @event)
    {
        if (@event is InputEventScreenTouch st)
        {
            if (st.Pressed)
            {
                _activeTouches[st.Index] = st.Position;
                if (_activeTouches.Count == 1)
                {
                    _touchPrimaryDown = true;
                    _touchHoldTimerSec = 0f;
                    _touchStartScreen = st.Position;
                    _touchStartWorld = ScreenToWorldPos(st.Position);
                    _touchBoxActive = _inGameHud.TouchBoxSelectMode;
                    if (_touchBoxActive)
                    {
                        _draggingBox = true;
                        _dragStartWorld = _touchStartWorld;
                        _unitRenderer.IsDragSelecting = true;
                        _unitRenderer.DragStartWorld = _touchStartWorld;
                        _unitRenderer.DragEndWorld = _touchStartWorld;
                    }
                }
                else if (_activeTouches.Count == 2)
                {
                    _touchPrimaryDown = false;
                    _touchBoxActive = false;
                    _draggingBox = false;
                    _unitRenderer.IsDragSelecting = false;
                    _prevPinchDist = ComputePinchDistance();
                }
            }
            else
            {
                _activeTouches.Remove(st.Index);
                if (st.Index == 0 || _activeTouches.Count == 0)
                {
                    Vector2 releaseWorld = ScreenToWorldPos(st.Position);
                    if (_touchBoxActive)
                    {
                        _draggingBox = false;
                        _unitRenderer.IsDragSelecting = false;
                        int myTeam = _inGameHud.PlayerTeamId;
                        _simWorld.SelectUnitsInWorldRectEx(
                            _touchStartWorld.X, _touchStartWorld.Y, releaseWorld.X, releaseWorld.Y,
                            additive: false, toggleOnClick: false, smartSelection: _settings.SmartSelectionV2, isBoxDrag: true,
                            restrictTeamId: _inGameHud.IsSandboxMode ? -99 : myTeam, restrictAllianceId: -99);
                    }
                    else if (_touchPrimaryDown && _touchStartScreen.DistanceTo(st.Position) < 16f)
                    {
                        // Single tap: select unit if hit, else context move/attack if units or citizen selected
                        int myTeam = _inGameHud.PlayerTeamId;
                        int hit = HandleSingleClickSelection(releaseWorld, 24f, false, false, _inGameHud.IsSandboxMode ? -99 : myTeam, -99);
                        if (hit == 0)
                        {
                            if (CollectSelectedUnitSlotsArray().Length > 0)
                                _simWorld.IssueMoveOrderSelected(releaseWorld.X, releaseWorld.Y);
                            else if (_inGameHud.Snapshot.SelectedCitizenIdx >= 0)
                                _simWorld.Colony.TryCommandVisualCitizenMove(_inGameHud.Snapshot.SelectedCitizenIdx, releaseWorld.X, releaseWorld.Y);
                        }
                    }
                    _touchPrimaryDown = false;
                    _touchBoxActive = false;
                    _touchHoldTimerSec = 0f;
                }
            }
            return true;
        }

        if (@event is InputEventScreenDrag sd)
        {
            _activeTouches[sd.Index] = sd.Position;
            if (_activeTouches.Count >= 2)
            {
                float d = ComputePinchDistance();
                if (_prevPinchDist > 10f && d > 10f)
                {
                    float factor = d / _prevPinchDist;
                    float z = Mathf.Clamp(_camera.Zoom.X * factor, 0.35f, 2.20f);
                    _camera.Zoom = new Vector2(z, z);
                }
                _prevPinchDist = d;
                return true;
            }

            if (_touchBoxActive)
            {
                _unitRenderer.DragEndWorld = ScreenToWorldPos(sd.Position);
            }
            else if (_touchPrimaryDown)
            {
                if (_touchStartScreen.DistanceTo(sd.Position) > 12f)
                {
                    // Pan camera in Pan mode before 0.25s hold threshold
                    _touchHoldTimerSec = 0f;
                    _camera.Position -= sd.Relative / MathF.Max(0.2f, _camera.Zoom.X);
                }
            }
            return true;
        }
        return false;
    }

    private Vector2 ScreenToWorldPos(Vector2 screenPos)
    {
        Vector2 vp = GetViewport().GetVisibleRect().Size;
        Vector2 zoom = _camera.Zoom;
        return _camera.Position + (screenPos - vp * 0.5f) / new Vector2(MathF.Max(0.1f, zoom.X), MathF.Max(0.1f, zoom.Y));
    }

    private float ComputePinchDistance()
    {
        Vector2 a = Vector2.Zero, b = Vector2.Zero;
        int idx = 0;
        foreach (var kv in _activeTouches)
        {
            if (idx == 0) a = kv.Value;
            else if (idx == 1) { b = kv.Value; break; }
            idx++;
        }
        return a.DistanceTo(b);
    }
}
