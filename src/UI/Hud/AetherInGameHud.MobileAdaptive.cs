using System;
using Godot;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    public bool IsMobileLayout { get; private set; }
    public bool TouchBoxSelectMode { get; private set; }
    public bool MobilePreviewForced { get; set; }

    private Button? _mobileModeToggleBtn;
    private Button? _mobileRetreatBtn;
    private Control? _mobileTouchHintLbl;

    public void ConfigureMobileAdaptive(bool forcePreview = false)
    {
        MobilePreviewForced = forcePreview;
        bool isTouch = forcePreview || DisplayServer.IsTouchscreenAvailable() || OS.HasFeature("mobile") || OS.HasFeature("android") || OS.HasFeature("ios");
        Vector2 vp = GetViewport().GetVisibleRect().Size;
        bool isUltraWidePhone = vp.X > 0 && vp.Y > 0 && (vp.X / vp.Y) >= 2.05f && vp.Y <= 820f;
        IsMobileLayout = isTouch || isUltraWidePhone;

        if (_world != null)
            _world.Colony.EffectiveVisualCitizenCap = IsMobileLayout ? ColonySimulationSystem.MobileVisualCitizenCap : ColonySimulationSystem.MaxVisualCitizens;

        ApplyAdaptiveHudLayout();
    }

    public Rect2I GetEffectiveSafeArea()
    {
        Vector2 vp = GetViewport().GetVisibleRect().Size;
        int vw = Math.Max(320, (int)vp.X);
        int vh = Math.Max(240, (int)vp.Y);
        Rect2I sysSafe = DisplayServer.GetDisplaySafeArea();
        if (MobilePreviewForced || sysSafe.Size.X <= 0 || sysSafe.Size.Y <= 0 || (IsMobileLayout && sysSafe.Position == Vector2I.Zero))
        {
            // Simulated 20:9 notch/camera cutout left+right 24dp & bottom gesture bar 12dp
            return IsMobileLayout ? new Rect2I(24, 8, Math.Max(240, vw - 48), Math.Max(200, vh - 20)) : new Rect2I(0, 0, vw, vh);
        }
        return sysSafe;
    }

    private void BuildMobileAdaptiveControls()
    {
        // Thumb-Zone Bottom-Left Toggle: [Pan Camera] <-> [Box Select] (56x56 dp)
        _mobileModeToggleBtn = _theme.CreateButton("PAN", "primary", 12, null, () =>
        {
            TouchBoxSelectMode = !TouchBoxSelectMode;
            _mobileModeToggleBtn!.Text = TouchBoxSelectMode ? "BOX" : "PAN";
            ShowToast(TouchBoxSelectMode ? "Touch Mode: Drag Box Select" : "Touch Mode: Pan Camera (Hold 0.25s = Box)");
        }, padX: 8);
        _mobileModeToggleBtn.CustomMinimumSize = new Vector2(56, 56);
        _mobileModeToggleBtn.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _mobileModeToggleBtn.AnchorTop = 1f;
        _mobileModeToggleBtn.AnchorBottom = 1f;
        _mobileModeToggleBtn.OffsetLeft = 28f;
        _mobileModeToggleBtn.OffsetRight = 96f;
        _mobileModeToggleBtn.OffsetTop = -72f;
        _mobileModeToggleBtn.OffsetBottom = -16f;
        _mobileModeToggleBtn.Visible = false;
        AddChild(_mobileModeToggleBtn);

        // Thumb-Zone Bottom-Right Ordered Retreat (54x54 dp)
        _mobileRetreatBtn = _theme.CreateButton("RTR", "danger", 12, null, () =>
        {
            IssueRetreatSelectedUnits();
        }, padX: 8);
        _mobileRetreatBtn.CustomMinimumSize = new Vector2(54, 54);
        _mobileRetreatBtn.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        _mobileRetreatBtn.AnchorLeft = 1f;
        _mobileRetreatBtn.AnchorRight = 1f;
        _mobileRetreatBtn.AnchorTop = 1f;
        _mobileRetreatBtn.AnchorBottom = 1f;
        _mobileRetreatBtn.OffsetLeft = -88f;
        _mobileRetreatBtn.OffsetRight = -26f;
        _mobileRetreatBtn.OffsetTop = -170f;
        _mobileRetreatBtn.OffsetBottom = -114f;
        _mobileRetreatBtn.Visible = false;
        AddChild(_mobileRetreatBtn);

        _mobileTouchHintLbl = _theme.CreateLabel("MOBILE 20:9 SAFE-AREA • Hold 0.25s = Box Select • 52dp Thumb-Zone", 10, AetherTheme.TextCyan, bold: true);
        _mobileTouchHintLbl.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _mobileTouchHintLbl.AnchorTop = 1f;
        _mobileTouchHintLbl.AnchorBottom = 1f;
        _mobileTouchHintLbl.OffsetLeft = 104f;
        _mobileTouchHintLbl.OffsetTop = -126f;
        _mobileTouchHintLbl.OffsetBottom = -108f;
        _mobileTouchHintLbl.Visible = false;
        AddChild(_mobileTouchHintLbl);
    }

    public void ApplyAdaptiveHudLayout()
    {
        Rect2I safe = GetEffectiveSafeArea();
        bool mob = IsMobileLayout;

        if (_mobileModeToggleBtn != null)
        {
            _mobileModeToggleBtn.Visible = mob;
            _mobileModeToggleBtn.OffsetLeft = safe.Position.X + 8f;
            _mobileModeToggleBtn.OffsetRight = safe.Position.X + 76f;
            _mobileModeToggleBtn.OffsetBottom = -(GetViewport().GetVisibleRect().Size.Y - safe.End.Y + 8f);
            _mobileModeToggleBtn.OffsetTop = _mobileModeToggleBtn.OffsetBottom - 56f;
        }
        if (_mobileRetreatBtn != null)
        {
            _mobileRetreatBtn.Visible = mob;
            float rightInset = GetViewport().GetVisibleRect().Size.X - safe.End.X + 8f;
            _mobileRetreatBtn.OffsetRight = -rightInset;
            _mobileRetreatBtn.OffsetLeft = -rightInset - 60f;
        }
        if (_mobileTouchHintLbl != null)
        {
            _mobileTouchHintLbl.Visible = mob;
            _mobileTouchHintLbl.OffsetLeft = safe.Position.X + 88f;
            _mobileTouchHintLbl.OffsetTop = -142f;
            _mobileTouchHintLbl.OffsetBottom = -124f;
        }

        // Enforce >= 48dp hit targets on Drawer Tabs & non-overlapping TopLeft Minimap on Mobile
        for (int i = 0; i < _drawerTabBtns.Length; i++)
        {
            if (_drawerTabBtns[i] == null) continue;
            _drawerTabBtns[i].CustomMinimumSize = mob ? new Vector2(108, 48) : new Vector2(114, 34);
        }

        if (_minimapShell != null && _minimapShell.GetParent() is Control miniDock)
        {
            if (mob)
            {
                miniDock.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
                miniDock.OffsetLeft = safe.Position.X + 8f;
                miniDock.OffsetTop = 100f;
                miniDock.Scale = new Vector2(0.80f, 0.80f);
                _minimapShell.CustomMinimumSize = new Vector2(128, 128);
            }
            else
            {
                miniDock.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
                miniDock.AnchorTop = 1f;
                miniDock.AnchorBottom = 1f;
                miniDock.OffsetLeft = 10f;
                miniDock.OffsetBottom = -8f;
                miniDock.Scale = Vector2.One;
                float sz = _minimapExpanded ? 286f : 216f;
                miniDock.OffsetTop = -(sz + 30f);
                _minimapShell.CustomMinimumSize = new Vector2(sz, sz);
            }
        }

        if (_dispatchContainer != null)
        {
            float rightInset = mob ? (GetViewport().GetVisibleRect().Size.X - safe.End.X + 8f) : 10f;
            _dispatchContainer.OffsetRight = -rightInset;
            _dispatchContainer.OffsetLeft = -rightInset - 296f;
        }
        _renderedDispatchVersion = uint.MaxValue;
        RefreshDispatchFeedVisuals();

        if (_selectionBarPanel != null && _selectionBarPanel.GetParent()?.GetParent() is Control selAnchor)
        {
            if (mob)
            {
                selAnchor.OffsetLeft = safe.Position.X + 88f;
                selAnchor.OffsetRight = -(GetViewport().GetVisibleRect().Size.X - safe.End.X + 8f);
                selAnchor.OffsetTop = -104f;
                _selectionBarPanel.CustomMinimumSize = new Vector2(0, 88);
            }
            else
            {
                selAnchor.OffsetLeft = 236f;
                selAnchor.OffsetRight = -10f;
                selAnchor.OffsetTop = -142f;
                _selectionBarPanel.CustomMinimumSize = new Vector2(0, 96);
            }
        }
    }
}
