using System;
using Godot;
using AetherCrown.SimCore;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    public bool SuppressAutoQuickGuide { get; set; }
    public bool IsQuickGuideOpen => _quickGuideOverlay != null && _quickGuideOverlay.Visible;

    private Control _objAnchor = null!;
    private PanelContainer _objPanel = null!;
    private Label _objTitleLbl = null!;
    private Label _objSubLbl = null!;
    private Button _objJumpBtn = null!;
    private Button _objFoldBtn = null!;
    private bool _objCollapsed;

    private Control _quickGuideOverlay = null!;
    private Label _guideTitleLbl = null!;
    private readonly Label[] _guideCardTitles = new Label[4];
    private readonly Label[] _guideCardBodies = new Label[4];
    private CheckBox _guideSkipChk = null!;
    private Button _guidePlayBtn = null!;
    private bool _pausedByQuickGuide;

    private byte _shownObjStep = 255;
    private byte _shownObjMask = 255;
    private int _shownNightSec = -1;
    private float _pulseAccum;
    private float _lastLayoutWidth;

    private void BuildObjectiveTrackerAndQuickGuide()
    {
        // 1. Pinned Active Objective Tracker under TopBar (00:00 guidance)
        _objAnchor = new Control
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _objAnchor.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        _objAnchor.OffsetTop = 86f;
        _objAnchor.OffsetBottom = 134f;
        AddChild(_objAnchor);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _objAnchor.AddChild(center);

        _objPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(492, 44),
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            Visible = false
        };
        _objPanel.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(9, 5, 0.95f));
        center.AddChild(_objPanel);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        _objPanel.AddChild(row);

        var textBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(316, 0)
        };
        textBox.AddThemeConstantOverride("separation", 1);
        row.AddChild(textBox);

        _objTitleLbl = _theme.CreateLabel("", 11, AetherTheme.TextGold, bold: true);
        _objTitleLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        textBox.AddChild(_objTitleLbl);

        _objSubLbl = _theme.CreateLabel("", 10, AetherTheme.TextPrimary);
        _objSubLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        textBox.AddChild(_objSubLbl);

        _objJumpBtn = _theme.CreateButton(T("obj.jump", "Go to Target"), "primary", 10, null, JumpToActiveObjective, padX: 6);
        _objJumpBtn.CustomMinimumSize = new Vector2(88, 28);
        row.AddChild(_objJumpBtn);

        Button ptrToggleBtn = _theme.CreateButton("", "wood", 10, null, () =>
        {
            if (_settings != null)
            {
                _settings.ShowGuidedPointer = !_settings.ShowGuidedPointer;
                _settings.SaveToUserPaths();
                ShowToast(_settings.ShowGuidedPointer ? "Guided Pointer: ON" : "Guided Pointer: OFF");
            }
        }, padX: 2);
        ptrToggleBtn.CustomMinimumSize = new Vector2(26, 28);
        ptrToggleBtn.TooltipText = T("ptr.toggle_tip");
        if (_handPtrTex != null)
        {
            var pIco = new TextureRect
            {
                Texture = _handPtrTex,
                CustomMinimumSize = new Vector2(18, 18),
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            pIco.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
            ptrToggleBtn.AddChild(pIco);
        }
        else ptrToggleBtn.Text = "*";
        row.AddChild(ptrToggleBtn);

        _objFoldBtn = _theme.CreateButton("-", "wood", 10, null, () =>
        {
            _objCollapsed = !_objCollapsed;
            _objFoldBtn.Text = _objCollapsed ? "+" : "-";
            _objSubLbl.Visible = !_objCollapsed;
            _objPanel.CustomMinimumSize = _objCollapsed ? new Vector2(316, 30) : new Vector2(492, 44);
        }, padX: 4);
        _objFoldBtn.CustomMinimumSize = new Vector2(24, 28);
        row.AddChild(_objFoldBtn);

        // 2. One-Page Quick Guide Modal ([? Hướng Dẫn Nhanh])
        _quickGuideOverlay = new Control
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _quickGuideOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_quickGuideOverlay);

        var modalCenter = new CenterContainer();
        modalCenter.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _quickGuideOverlay.AddChild(modalCenter);

        var frame = new PanelContainer
        {
            CustomMinimumSize = new Vector2(820, 440),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        frame.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(18, 14, 0.97f));
        modalCenter.AddChild(frame);

        var outer = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        outer.AddThemeConstantOverride("separation", 12);
        frame.AddChild(outer);

        var hdr = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        hdr.AddThemeConstantOverride("separation", 10);
        outer.AddChild(hdr);

        if (_uiAtlas.GetIcon("ico_court") is { } qIco)
        {
            hdr.AddChild(new TextureRect
            {
                Texture = qIco,
                CustomMinimumSize = new Vector2(24, 24),
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            });
        }

        _guideTitleLbl = _theme.CreateLabel(T("guide.title"), 19, AetherTheme.TextGold, bold: true, title: true);
        _guideTitleLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        hdr.AddChild(_guideTitleLbl);

        Button xBtn = _theme.CreateButton("X", "danger", 12, null, CloseQuickGuide);
        xBtn.CustomMinimumSize = new Vector2(34, 30);
        hdr.AddChild(xBtn);

        var grid = new GridContainer { Columns = 2, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 12);
        outer.AddChild(grid);

        string[] icons = { "ico_society", "ico_corps", "ico_hatchery", "ico_settings" };
        for (int i = 0; i < 4; i++)
        {
            var card = new PanelContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ExpandFill
            };
            card.AddThemeStyleboxOverride("panel", _theme.PanelParchment(12, 10, 0.95f));
            grid.AddChild(card);

            var cb = new VBoxContainer();
            cb.AddThemeConstantOverride("separation", 6);
            card.AddChild(cb);

            var cHdr = new HBoxContainer();
            cHdr.AddThemeConstantOverride("separation", 8);
            cb.AddChild(cHdr);

            if (_uiAtlas.GetIcon(icons[i]) is { } cIco)
            {
                cHdr.AddChild(new TextureRect
                {
                    Texture = cIco,
                    CustomMinimumSize = new Vector2(22, 22),
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    TextureFilter = CanvasItem.TextureFilterEnum.Nearest
                });
            }

            _guideCardTitles[i] = _theme.CreateLabel(T($"guide.card{i + 1}.title"), 14, AetherTheme.TextGold, bold: true);
            cHdr.AddChild(_guideCardTitles[i]);

            _guideCardBodies[i] = _theme.CreateLabel(T($"guide.card{i + 1}.body"), 12, AetherTheme.TextPrimary);
            _guideCardBodies[i].AutowrapMode = TextServer.AutowrapMode.WordSmart;
            cb.AddChild(_guideCardBodies[i]);
        }

        var footer = new HBoxContainer();
        footer.AddThemeConstantOverride("separation", 12);
        outer.AddChild(footer);

        _guideSkipChk = new CheckBox
        {
            Text = T("guide.dont_show"),
            ButtonPressed = _settings?.SkipQuickGuide ?? false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _guideSkipChk.Toggled += on =>
        {
            if (_settings != null)
            {
                _settings.SkipQuickGuide = on;
                _settings.SaveToUserPaths();
            }
        };
        footer.AddChild(_guideSkipChk);

        _guidePlayBtn = _theme.CreateButton(T("guide.play_now"), "primary", 14, null, CloseQuickGuide);
        _guidePlayBtn.CustomMinimumSize = new Vector2(180, 38);
        footer.AddChild(_guidePlayBtn);
    }

    public void ToggleQuickGuide(bool? forceVisible = null)
    {
        if (_quickGuideOverlay == null) return;
        bool open = forceVisible ?? !_quickGuideOverlay.Visible;
        if (open)
        {
            RefreshQuickGuideLocalization();
            if (_guideSkipChk != null && _settings != null)
                _guideSkipChk.ButtonPressed = _settings.SkipQuickGuide;
            if (!_paused && !_isSandboxMode)
            {
                _paused = true;
                _pausedByQuickGuide = true;
            }
        }
        else if (_pausedByQuickGuide)
        {
            _paused = false;
            _pausedByQuickGuide = false;
        }
        _quickGuideOverlay.Visible = open;
        RefreshTopBarVisuals();
    }

    public void CloseQuickGuide() => ToggleQuickGuide(false);

    private void RefreshQuickGuideLocalization()
    {
        if (_guideTitleLbl != null) _guideTitleLbl.Text = T("guide.title");
        for (int i = 0; i < 4; i++)
        {
            if (_guideCardTitles[i] != null) _guideCardTitles[i].Text = T($"guide.card{i + 1}.title");
            if (_guideCardBodies[i] != null) _guideCardBodies[i].Text = T($"guide.card{i + 1}.body");
        }
        if (_guideSkipChk != null) _guideSkipChk.Text = T("guide.dont_show");
        if (_guidePlayBtn != null) _guidePlayBtn.Text = T("guide.play_now");
        if (_objJumpBtn != null) _objJumpBtn.Text = T("obj.jump", "Go to Target");
        _shownObjStep = 255;
        RefreshObjectiveTrackerVisuals();
    }

    private void RefreshObjectiveTrackerVisuals()
    {
        if (_objPanel == null) return;
        UpdateObjectiveAnchorLayout();

        byte step = _isSandboxMode ? (byte)0 : Snapshot.ObjectiveStep;
        if (step == 0 || step > 10)
        {
            _objPanel.Visible = false;
            return;
        }
        _objPanel.Visible = true;

        int nightSec = (int)MathF.Ceiling(Snapshot.ObjectiveNightCountdownSec);
        if (step == _shownObjStep && Snapshot.ObjectiveMask == _shownObjMask && (step != 3 || nightSec == _shownNightSec))
            return;

        _shownObjStep = step;
        _shownObjMask = Snapshot.ObjectiveMask;
        _shownNightSec = nightSec;

        int a = 0, b = 0;
        switch (step)
        {
            case 1: a = (_shownObjMask & (1 << 0)) != 0 ? 1 : 0; b = (_shownObjMask & (1 << 1)) != 0 ? 1 : 0; break;
            case 2: a = (_shownObjMask & (1 << 2)) != 0 ? 1 : 0; b = (_shownObjMask & (1 << 3)) != 0 ? 1 : 0; break;
            case 3: a = (_shownObjMask & (1 << 4)) != 0 ? 1 : 0; b = (_shownObjMask & (1 << 5)) != 0 ? 1 : 0; break;
            case 4: a = (_shownObjMask & (1 << 6)) != 0 ? 1 : 0; b = (_shownObjMask & (1 << 7)) != 0 ? 1 : 0; break;
            default: a = (_shownObjMask & (1 << 0)) != 0 ? 1 : 0; b = (_shownObjMask & (1 << 1)) != 0 ? 1 : 0; break;
        }

        string hdr = step <= 4
            ? Tf("obj.hdr", "STEP {0}/4", step)
            : (step <= 9 ? Tf("obj.ch_hdr", "CHAPTER {0}/5", step - 4) : T("obj.conquest_hdr", "CONQUEST"));
        string body = step <= 4
            ? Tf($"obj.step{step}.title", "Step {0}", a, b)
            : Tf($"obj.camp{step}.title", "Campaign Step {0}", a, b);
        string nightTag = step == 3 && nightSec > 0
            ? $" · {Tf("obj.night_cd", "Night #1: {0}", $"{nightSec / 60:00}:{nightSec % 60:00}")}"
            : "";
        _objTitleLbl.Text = $"[{hdr}] {body}{nightTag}";
        _objSubLbl.Text = step <= 4 ? T($"obj.step{step}.sub") : T($"obj.camp{step}.sub");
    }

    private void JumpToActiveObjective()
    {
        if (_world == null || _camera == null || Snapshot.ObjectiveTargetX <= 0f) return;
        if (Snapshot.ObjectiveStep == 4 && _civicBuildMenuOpen)
        {
            _civicBuildMenuOpen = false;
            _lastStructHash = int.MinValue;
        }
        _camera.FocusWorldPoint(new Vector2(Snapshot.ObjectiveTargetX, Snapshot.ObjectiveTargetY), zoom: 1.45f);
        if (Snapshot.ObjectiveTargetBldIdx >= 0)
        {
            UnitStore st = _world.Store;
            for (int i = 0; i < st.ActiveCount; i++)
                st.Flags[st.ActiveIndices[i]] &= ~UnitFlags.Selected;
            Snapshot.SelectedCitizenIdx = -1;
            Snapshot.SelectedWaygateIdx = -1;
            Snapshot.SelectedTerraStructIdx = -1;
            Snapshot.SelectedColonyBuildingIdx = Snapshot.ObjectiveTargetBldIdx;
            _lastStructHash = int.MinValue;
            RefreshSelectionBar();
        }
        else if (_world.Fog.FogEnabled && _world.CurrentMap != null)
        {
            int al = _world.Economy.GetTeam(_playerTeamId).Alliance;
            int tx = _world.Pathing.WorldToTileX(Snapshot.ObjectiveTargetX);
            int ty = _world.Pathing.WorldToTileY(Snapshot.ObjectiveTargetY);
            _world.Fog.ExploreCircle(al, tx, ty, 9);
        }
        ShowToast(_objTitleLbl.Text);
    }

    private void UpdateObjectiveAnchorLayout()
    {
        if (_objAnchor == null) return;
        _objAnchor.OffsetLeft = 0f;
        _objAnchor.OffsetRight = 0f;
    }

    private void StepObjectiveUiPulse(float dt)
    {
        _pulseAccum += dt;
        float w = 0.5f + 0.5f * MathF.Sin(_pulseAccum * 4.5f);
        Color glow = new(1.0f, 0.92f + 0.08f * w, 0.58f + 0.42f * w, 1.0f);

        if (_objJumpBtn != null && _objPanel.Visible)
            _objJumpBtn.Modulate = glow;
        if (_objHighlightBtn != null && IsInstanceValid(_objHighlightBtn))
            _objHighlightBtn.Modulate = glow;
        if (_ascendEraBtn != null && _ascendEraBtn.Visible)
            _ascendEraBtn.Modulate = glow;
    }
}
