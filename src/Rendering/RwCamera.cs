using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.UI;

namespace AetherCrown.Rendering;

/// <summary>
/// AETHER CROWN RTS Camera with 3-Tier Strategic Zoom (0.35x .. 2.20x, ±0.05x hysteresis):
/// Tier 1 VillageLife (>= 1.35x) | Tier 2 TacticalRts (0.65x..1.34x) | Tier 3 EmpireAtlas (< 0.65x),
/// plus smooth WASD/Arrow/MMB panning, cursor-anchored wheel & PageUp/PageDown/+- zoom.
/// </summary>
public partial class RwCamera : Camera2D
{
    private const float PanSpeedPx = 720f;
    private const float ZoomStep = 1.18f;
    private const float ZoomLerpSpeed = 14.5f;
    private const float MinZoom = 0.04f;
    private const float MaxZoom = 2.20f;
    private const int MaxAlertHistory = 12;

    private Vector2 _worldSize = new(14000f, 14000f);
    private bool _dragging;
    private Vector2 _lastMouseScreen;
    private Vector2 _showcaseCenter;
    private float _showcaseTime;
    private float _targetZoom = 1.0f;
    private Vector2 _zoomAnchorScreen;
    private bool _hasZoomAnchor;
    private StrategicZoomTier _zoomTier = StrategicZoomTier.TacticalRts;

    private readonly List<Vector2> _alertHistory = new();
    private int _alertCycleIndex;
    private int _homeCycleIndex;

    // 1:1 symmetric camera tremor (never drifts Position; resets cleanly to Vector2.Zero)
    private float _shakeRemainingSec;
    private float _shakeIntensityPx;
    private int _shakeTick;

    public bool MenuShowcaseMode { get; private set; }
    public float ShakeRemainingSec => _shakeRemainingSec;
    public bool IsShaking => _shakeRemainingSec > 0f;
    public float ShakeOffsetX { get; private set; }
    public float ShakeOffsetY { get; private set; }
    public StrategicZoomTier CurrentZoomTier => _zoomTier;
    public event Action<StrategicZoomTier>? ZoomTierChanged;
    public float KeyboardScrollSpeedMultiplier { get; set; } = 1.5f;
    public Func<IReadOnlyList<Vector2>>? CommandCenterProvider { get; set; }
    public Vector2 FallbackHomeWorldPos { get; set; }

    public override void _Ready()
    {
        Enabled = true;
        GetViewport().SizeChanged += OnViewportSizeChanged;
    }

    private void OnViewportSizeChanged()
    {
        if (MenuShowcaseMode)
            EnforceMenuCoverZoom();
        else
            _targetZoom = Mathf.Max(_targetZoom, GetMinGameplayZoom(GetSafeViewportSize()));
        ClampPosition();
    }

    public void SetMapBounds(float worldW, float worldH)
    {
        _worldSize = new Vector2(Mathf.Max(64f, worldW), Mathf.Max(64f, worldH));
        FallbackHomeWorldPos = _worldSize * 0.5f;
        _alertHistory.Clear();
        _alertCycleIndex = 0;
        _homeCycleIndex = 0;

        if (MenuShowcaseMode)
            EnforceMenuCoverZoom();
        else
            _targetZoom = Mathf.Max(_targetZoom, GetMinGameplayZoom(GetSafeViewportSize()));
        ClampPosition();
    }

    public void RecordAlert(Vector2 worldPos)
    {
        if (_alertHistory.Count > 0 && _alertHistory[0].DistanceSquaredTo(worldPos) < 160f * 160f)
        {
            _alertHistory[0] = worldPos;
            _alertCycleIndex = 0;
            return;
        }

        _alertHistory.Insert(0, worldPos);
        if (_alertHistory.Count > MaxAlertHistory)
            _alertHistory.RemoveAt(_alertHistory.Count - 1);
        _alertCycleIndex = 0;
    }

    public bool JumpToLastAlert()
    {
        if (MenuShowcaseMode || _alertHistory.Count == 0)
            return false;

        int idx = _alertCycleIndex % _alertHistory.Count;
        Position = _alertHistory[idx];
        _alertCycleIndex = (idx + 1) % _alertHistory.Count;
        ClampPosition();
        return true;
    }

    public bool JumpToCommandCenter()
    {
        if (MenuShowcaseMode) return false;

        IReadOnlyList<Vector2>? centers = CommandCenterProvider?.Invoke();
        if (centers != null && centers.Count > 0)
        {
            // First press snaps to nearest Command Center; repeated presses within 48px cycle others
            int bestIdx = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < centers.Count; i++)
            {
                float d = Position.DistanceSquaredTo(centers[i]);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }

            if (bestDist < 48f * 48f && centers.Count > 1)
            {
                _homeCycleIndex = (bestIdx + 1) % centers.Count;
                Position = centers[_homeCycleIndex];
            }
            else
            {
                _homeCycleIndex = bestIdx;
                Position = centers[bestIdx];
            }
            ClampPosition();
            return true;
        }

        Position = FallbackHomeWorldPos;
        ClampPosition();
        return false;
    }

    public void StartMenuShowcase(Vector2 focusPos)
    {
        MenuShowcaseMode = true;
        _showcaseCenter = focusPos;
        _showcaseTime = 0f;
        _hasZoomAnchor = false;
        EnforceMenuCoverZoom();
        Position = _showcaseCenter;
        ClampPosition();
    }

    public void FocusWorldPoint(Vector2 worldPos, float zoom = 1.0f)
    {
        MenuShowcaseMode = false;
        _hasZoomAnchor = false;
        Vector2 vp = GetSafeViewportSize();
        float minCover = GetMinGameplayZoom(vp);
        float z = Mathf.Clamp(zoom, minCover, MaxZoom);
        _targetZoom = z;
        Zoom = new Vector2(z, z);
        Position = worldPos;
        ClampPosition();
        RefreshZoomTier();
    }

    public void SetStrategicZoomTier(StrategicZoomTier tier, bool immediate = false)
    {
        float z = tier switch
        {
            StrategicZoomTier.VillageLife => 1.55f,
            StrategicZoomTier.EmpireAtlas => 0.24f,
            _ => 1.00f
        };
        MenuShowcaseMode = false;
        Vector2 vp = GetSafeViewportSize();
        float minCover = GetMinGameplayZoom(vp);
        float clamped = Mathf.Clamp(z, minCover, MaxZoom);
        _targetZoom = clamped;
        if (immediate)
        {
            Zoom = new Vector2(clamped, clamped);
            _hasZoomAnchor = false;
            ClampPosition();
        }
        else
        {
            _zoomAnchorScreen = vp * 0.5f;
            _hasZoomAnchor = true;
        }
        RefreshZoomTier();
    }

    public void FitMap()
    {
        MenuShowcaseMode = false;
        _hasZoomAnchor = false;
        Vector2 vp = GetSafeViewportSize();
        float minZoom = GetMinGameplayZoom(vp);
        _targetZoom = minZoom;
        Zoom = new Vector2(minZoom, minZoom);
        Position = _worldSize * 0.5f;
        ClampPosition();
    }

    public void StepZoom(bool zoomIn, Vector2? screenAnchor = null)
    {
        if (MenuShowcaseMode) return;
        Vector2 vp = GetSafeViewportSize();
        float minZoom = GetMinGameplayZoom(vp);
        float factor = zoomIn ? ZoomStep : (1f / ZoomStep);
        _targetZoom = Mathf.Clamp(_targetZoom * factor, minZoom, MaxZoom);
        _zoomAnchorScreen = screenAnchor ?? (vp * 0.5f);
        _hasZoomAnchor = true;
    }

    public void TriggerShake(float durationSec = 0.40f, float intensityPx = 2.0f)
    {
        if (durationSec <= 0f || intensityPx <= 0f) return;
        _shakeRemainingSec = MathF.Max(_shakeRemainingSec, durationSec);
        _shakeIntensityPx = MathF.Max(_shakeIntensityPx, Math.Clamp(intensityPx, 0.5f, 4.0f));
    }

    public void UpdateShake(double dtSeconds)
    {
        if (dtSeconds <= 0.0) return;
        if (_shakeRemainingSec <= 0f)
        {
            if (ShakeOffsetX != 0f || ShakeOffsetY != 0f || Offset != Vector2.Zero)
            {
                ShakeOffsetX = 0f;
                ShakeOffsetY = 0f;
                Offset = Vector2.Zero;
            }
            return;
        }

        _shakeRemainingSec -= (float)dtSeconds;
        if (_shakeRemainingSec <= 0f)
        {
            _shakeRemainingSec = 0f;
            _shakeIntensityPx = 0f;
            ShakeOffsetX = 0f;
            ShakeOffsetY = 0f;
            Offset = Vector2.Zero;
            return;
        }

        _shakeTick++;
        float sign = (_shakeTick % 2 == 0) ? 1f : -1f;
        float decay = Math.Clamp(_shakeRemainingSec / 0.35f, 0.25f, 1f);
        float amp = _shakeIntensityPx * decay;
        ShakeOffsetX = sign * amp;
        ShakeOffsetY = -sign * amp * 0.75f;
        Offset = new Vector2(ShakeOffsetX, ShakeOffsetY);
    }

    public void ClearShake()
    {
        _shakeRemainingSec = 0f;
        _shakeIntensityPx = 0f;
        ShakeOffsetX = 0f;
        ShakeOffsetY = 0f;
        Offset = Vector2.Zero;
    }

    public Rect2 GetVisibleWorldRect()
    {
        Vector2 vp = GetSafeViewportSize();
        Vector2 half = vp / (2f * Zoom);
        return new Rect2(Position - half, half * 2f);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (MenuShowcaseMode) return;

        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Middle)
            {
                _dragging = mb.Pressed;
                _lastMouseScreen = mb.Position;
            }
            else if (mb.Pressed && (mb.ButtonIndex == MouseButton.WheelUp || mb.ButtonIndex == MouseButton.WheelDown))
            {
                StepZoom(mb.ButtonIndex == MouseButton.WheelUp, mb.Position);
            }
        }
        else if (@event is InputEventMouseMotion mm)
        {
            if (_dragging)
            {
                Vector2 delta = mm.Position - _lastMouseScreen;
                _lastMouseScreen = mm.Position;
                Position -= delta / Zoom;
                ClampPosition();
            }
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;

        if (MenuShowcaseMode)
        {
            UpdateShake(delta);
            _showcaseTime += dt;
            // Gentle slow pan across active menu_background battle without ever revealing map edges
            Vector2 orbit = new(
                MathF.Sin(_showcaseTime * 0.11f) * MathF.Min(260f, _worldSize.X * 0.14f),
                MathF.Cos(_showcaseTime * 0.08f) * MathF.Min(180f, _worldSize.Y * 0.12f));
            Position = _showcaseCenter + orbit;
            ClampPosition();
            return;
        }

        // Smooth cursor-anchored zoom interpolation matching RW game.i (cV -> cX keeping da/db pinned)
        if (Mathf.Abs(_targetZoom - Zoom.X) > 0.0004f)
        {
            Vector2 vp = GetSafeViewportSize();
            Vector2 anchor = _hasZoomAnchor ? _zoomAnchorScreen : (vp * 0.5f);
            float oldZ = Mathf.Max(0.01f, Zoom.X);
            Vector2 beforeWorld = Position + (anchor - vp * 0.5f) / oldZ;

            float t = 1f - Mathf.Exp(-ZoomLerpSpeed * dt);
            float nextZ = Mathf.Abs(_targetZoom - oldZ) < 0.001f
                ? _targetZoom
                : Mathf.Lerp(oldZ, _targetZoom, t);

            Zoom = new Vector2(nextZ, nextZ);
            Vector2 afterWorld = Position + (anchor - vp * 0.5f) / nextZ;
            Position += beforeWorld - afterWorld;
            ClampPosition();
            RefreshZoomTier();
        }
        else if (_hasZoomAnchor)
        {
            Zoom = new Vector2(_targetZoom, _targetZoom);
            _hasZoomAnchor = false;
            RefreshZoomTier();
        }

        // Smooth exponential keyboard +/- and PageUp/PageDown zoom support
        if (Input.IsKeyPressed(Key.Equal) || Input.IsKeyPressed(Key.KpAdd) || Input.IsKeyPressed(Key.Pageup))
        {
            float minZoom = GetMinGameplayZoom(GetSafeViewportSize());
            _targetZoom = Mathf.Clamp(_targetZoom * Mathf.Exp(1.5f * dt), minZoom, MaxZoom);
            _zoomAnchorScreen = GetSafeViewportSize() * 0.5f;
            _hasZoomAnchor = true;
        }
        else if (Input.IsKeyPressed(Key.Minus) || Input.IsKeyPressed(Key.KpSubtract) || Input.IsKeyPressed(Key.Pagedown))
        {
            float minZoom = GetMinGameplayZoom(GetSafeViewportSize());
            _targetZoom = Mathf.Clamp(_targetZoom * Mathf.Exp(-1.5f * dt), minZoom, MaxZoom);
            _zoomAnchorScreen = GetSafeViewportSize() * 0.5f;
            _hasZoomAnchor = true;
        }

        Vector2 keyMove = Vector2.Zero;
        if (GetViewport().GuiGetFocusOwner() is not LineEdit and not TextEdit)
        {
            if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up) || Input.IsKeyPressed(Key.Kp8)) keyMove.Y -= 1f;
            if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down) || Input.IsKeyPressed(Key.Kp2)) keyMove.Y += 1f;
            if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left) || Input.IsKeyPressed(Key.Kp4)) keyMove.X -= 1f;
            if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right) || Input.IsKeyPressed(Key.Kp6)) keyMove.X += 1f;
        }

        float invZoom = 1f / Mathf.Max(0.03f, Zoom.X);
        Vector2 totalDelta = Vector2.Zero;
        if (keyMove != Vector2.Zero)
            totalDelta += keyMove.Normalized() * PanSpeedPx * MathF.Max(0.2f, KeyboardScrollSpeedMultiplier / 1.5f) * invZoom * dt;

        if (totalDelta != Vector2.Zero)
        {
            Position += totalDelta;
            ClampPosition();
        }
        UpdateShake(delta);
    }

    private void EnforceMenuCoverZoom()
    {
        Vector2 vp = GetSafeViewportSize();
        float coverZoom = Mathf.Max(vp.X / _worldSize.X, vp.Y / _worldSize.Y);
        float targetZoom = Mathf.Clamp(Mathf.Max(1.25f, coverZoom * 1.05f), coverZoom, MaxZoom);
        _targetZoom = targetZoom;
        Zoom = new Vector2(targetZoom, targetZoom);
    }

    private float GetMinGameplayZoom(Vector2 vp)
    {
        float coverAll = Mathf.Max(vp.X / _worldSize.X, vp.Y / _worldSize.Y);
        return Mathf.Clamp(coverAll, MinZoom, 0.50f);
    }

    private void RefreshZoomTier()
    {
        StrategicZoomTier next = UiViewStateSnapshot.ResolveZoomTier(Zoom.X, _zoomTier);
        if (next != _zoomTier)
        {
            _zoomTier = next;
            ZoomTierChanged?.Invoke(next);
        }
    }

    private Vector2 GetSafeViewportSize()
    {
        Vector2 vp = GetViewportRect().Size;
        return (vp.X > 1f && vp.Y > 1f) ? vp : new Vector2(1280f, 720f);
    }

    private void ClampPosition()
    {
        Vector2 vp = GetSafeViewportSize();
        float halfW = vp.X / (2f * Mathf.Max(0.01f, Zoom.X));
        float halfH = vp.Y / (2f * Mathf.Max(0.01f, Zoom.Y));

        float x = _worldSize.X > halfW * 2f
            ? Mathf.Clamp(Position.X, halfW, _worldSize.X - halfW)
            : _worldSize.X * 0.5f;

        float y = _worldSize.Y > halfH * 2f
            ? Mathf.Clamp(Position.Y, halfH, _worldSize.Y - halfH)
            : _worldSize.Y * 0.5f;

        Position = new Vector2(x, y);
    }
}
