using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Command;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private PanelContainer _topBarPanel = null!;
    private Label _crownsLbl = null!;
    private Label _shardsLbl = null!;
    private Label _popLbl = null!;
    private Label _happyLbl = null!;
    private Label _eraLbl = null!;
    private Button _ascendEraBtn = null!;
    private Label _zoomBadgeLbl = null!;
    private Button _pauseBtn = null!;
    private Button _speedBtn = null!;
    private Button _menuBtn = null!;
    private Button _guideBtn = null!;
    private readonly Button[] _drawerTabBtns = new Button[5];

    private PanelContainer _bossBarPanel = null!;
    private Label _bossBarTitleLbl = null!;
    private ProgressBar _bossHpBar = null!;
    private ProgressBar _bossInterruptBar = null!;

    private long _shownCrowns = long.MinValue;
    private int _shownRations = -1;
    private int _shownAlloy = -1;
    private int _shownFaith = -1;
    private int _shownPop = -1;
    private int _shownPopCap = -1;
    private int _shownHappy = -1;
    private int _shownEra = -1;
    private byte _shownEraBits = 255;
    private bool _shownEraReady;
    private int _shownSeason = -1;
    private int _shownDayPhase = -1;
    private int _shownEclipsePhase = -1;
    private StrategicZoomTier _shownZoomTier;

    private static readonly string[] SeasonNames = { "Spring", "Summer", "Autumn", "Winter" };
    private static readonly string[] DayPhaseNames = { "Day", "Dusk", "Night", "Dawn" };
    private static readonly string[] RomanEras = { "I", "II", "III", "IV" };

    private void BuildTopBarAndDrawerTabs()
    {
        // 1. Top-Center Resource & Era Bar (PHASE_09 §3.1: 5 concise clusters)
        var topAnchor = new CenterContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        topAnchor.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        topAnchor.OffsetTop = 6f;
        topAnchor.OffsetBottom = 50f;
        AddChild(topAnchor);

        _topBarPanel = new PanelContainer
        {
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _topBarPanel.AddThemeStyleboxOverride("panel", _theme.PanelTopBar(14, 5));
        topAnchor.AddChild(_topBarPanel);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        _topBarPanel.AddChild(row);

        _crownsLbl = AddTopCluster(row, "ico_crowns", "4,000", AetherTheme.TextGold, T("tooltip.crowns"));
        _shardsLbl = AddTopCluster(row, "ico_rations", "0 / 0", AetherTheme.TextCyan, "");
        _popLbl = AddTopCluster(row, "ico_pop", "0/18", AetherTheme.TextPrimary, "");
        _happyLbl = AddTopCluster(row, "ico_happiness", "78%", AetherTheme.TextGreen, T("tooltip.mood"));
        _eraLbl = AddTopCluster(row, "ico_era", "Kỷ I · Xuân", AetherTheme.TextPrimary, "");

        _ascendEraBtn = _theme.CreateButton(T("hud.ascend", "Ascend"), "primary", 11, null, () =>
        {
            if (_world == null) return;
            bool peaceFallback = !Snapshot.EraAscendReady && Snapshot.PeacefulFallbackReady;
            if (_world.Empire.TryAdvanceEra(_world, _playerTeamId, usePeacefulFallback: peaceFallback))
            {
                ShowToast(Tf("hud.toast.ascended", "Era -> {0}!", _world.Empire.GetTeamEra(_playerTeamId)));
                RefreshDrawerContents();
            }
            else
            {
                ShowToast(T("hud.toast.ascend_need"));
            }
        });
        _ascendEraBtn.CustomMinimumSize = new Vector2(74, 26);
        _ascendEraBtn.Visible = false;
        row.AddChild(_ascendEraBtn);

        _zoomBadgeLbl = _theme.CreateLabel(T("hud.zoom.t2", "T2 RTS"), 11, AetherTheme.TextCyan, bold: true);
        _zoomBadgeLbl.CustomMinimumSize = new Vector2(56, 0);
        row.AddChild(_zoomBadgeLbl);

        _pauseBtn = _theme.CreateButton("||", "wood", 11, null, TogglePaused);
        _pauseBtn.CustomMinimumSize = new Vector2(30, 26);
        row.AddChild(_pauseBtn);

        _speedBtn = _theme.CreateButton("1x", "wood", 11, null, () => AdjustGameSpeed(1));
        _speedBtn.CustomMinimumSize = new Vector2(36, 26);
        row.AddChild(_speedBtn);

        _menuBtn = _theme.CreateButton(T("hud.menu", "Menu"), "primary", 11, null, TogglePauseMenu);
        _menuBtn.CustomMinimumSize = new Vector2(54, 26);
        row.AddChild(_menuBtn);

        _guideBtn = _theme.CreateButton("?", "wood", 11, null, () => ToggleQuickGuide());
        _guideBtn.CustomMinimumSize = new Vector2(28, 26);
        _guideBtn.TooltipText = T("tooltip.guide_btn");
        row.AddChild(_guideBtn);

        // 2. Top-Left 5 Empire Drawer Tabs (F6..F10 — clean icon + short title + tooltip)
        var drawerRow = new HBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        drawerRow.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        drawerRow.Position = new Vector2(10, 52);
        drawerRow.AddThemeConstantOverride("separation", 3);
        AddChild(drawerRow);

        (EmpireDrawerKind Kind, string Key, string TipKey, string Icon)[] tabs =
        {
            (EmpireDrawerKind.RoyalCourt,  "hud.court",    "tooltip.drawer_f6",  "ico_court"),
            (EmpireDrawerKind.Society,     "hud.society",  "tooltip.drawer_f7",  "ico_society"),
            (EmpireDrawerKind.WarForge,    "hud.forge",    "tooltip.drawer_f8",  "ico_forge"),
            (EmpireDrawerKind.Hatchery,    "hud.hatchery", "tooltip.drawer_f9",  "ico_hatchery"),
            (EmpireDrawerKind.AstralSpire, "hud.spire",    "tooltip.drawer_f10", "ico_spire")
        };

        for (int i = 0; i < tabs.Length; i++)
        {
            var tab = tabs[i];
            Button btn = _theme.CreateButton(T(tab.Key), "wood", 10, tab.Icon, () => ToggleDrawer(tab.Kind), padX: 3);
            btn.CustomMinimumSize = new Vector2(82, 28);
            btn.TooltipText = T(tab.TipKey);
            drawerRow.AddChild(btn);
            _drawerTabBtns[i] = btn;
        }
        RefreshTopBarLocalization();

        // 3. Compact World Boss Bar under Top-Center Pill (visible only when World Boss active)
        var bossAnchor = new CenterContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        bossAnchor.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        bossAnchor.OffsetTop = 138f;
        bossAnchor.OffsetBottom = 190f;
        AddChild(bossAnchor);

        _bossBarPanel = new PanelContainer
        {
            Visible = false,
            CustomMinimumSize = new Vector2(390, 42),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _bossBarPanel.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(10, 6, 0.94f));
        bossAnchor.AddChild(_bossBarPanel);

        var bossBox = new VBoxContainer();
        bossBox.AddThemeConstantOverride("separation", 3);
        _bossBarPanel.AddChild(bossBox);

        _bossBarTitleLbl = _theme.CreateLabel("WORLD BOSS", 11, AetherTheme.TextGold, bold: true);
        _bossBarTitleLbl.HorizontalAlignment = HorizontalAlignment.Center;
        bossBox.AddChild(_bossBarTitleLbl);

        _bossHpBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(360, 8) };
        bossBox.AddChild(_bossHpBar);

        _bossInterruptBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(360, 5), Visible = false };
        bossBox.AddChild(_bossInterruptBar);
    }

    private Label AddTopCluster(HBoxContainer parent, string iconRegion, string initialText, Color color, string tooltip)
    {
        var box = new HBoxContainer { TooltipText = tooltip, MouseFilter = Control.MouseFilterEnum.Pass };
        box.AddThemeConstantOverride("separation", 4);
        parent.AddChild(box);

        if (_uiAtlas.GetIcon(iconRegion) is { } ico)
        {
            box.AddChild(new TextureRect
            {
                Texture = ico,
                CustomMinimumSize = new Vector2(18, 18),
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            });
        }

        Label lbl = _theme.CreateLabel(initialText, 12, color, bold: true);
        lbl.TooltipText = tooltip;
        box.AddChild(lbl);
        return lbl;
    }

    private void RefreshTopBarLocalization()
    {
        if (_menuBtn != null) _menuBtn.Text = T("hud.menu", "Menu");
        if (_guideBtn != null) _guideBtn.TooltipText = T("tooltip.guide_btn");
        string[] tabKeys = { "hud.court", "hud.society", "hud.forge", "hud.hatchery", "hud.spire" };
        string[] tipKeys = { "tooltip.drawer_f6", "tooltip.drawer_f7", "tooltip.drawer_f8", "tooltip.drawer_f9", "tooltip.drawer_f10" };
        for (int i = 0; i < _drawerTabBtns.Length; i++)
        {
            if (_drawerTabBtns[i] == null) continue;
            _drawerTabBtns[i].Text = T(tabKeys[i]);
            string stepHint = i switch
            {
                1 => T("tooltip.drawer_step1"),
                2 => T("tooltip.drawer_step3"),
                _ => T("tooltip.drawer_step4")
            };
            _drawerTabBtns[i].TooltipText = $"{T(tipKeys[i])}\n{stepHint}";
        }
        if (_crownsLbl?.GetParent() is Control cBox) cBox.TooltipText = T("tooltip.crowns");
        if (_happyLbl?.GetParent() is Control hBox) hBox.TooltipText = T("tooltip.mood");
    }

    private void RefreshTopBarVisuals()
    {
        if (Snapshot.Crowns != _shownCrowns)
        {
            _shownCrowns = Snapshot.Crowns;
            _crownsLbl.Text = $"{_shownCrowns:N0}";
        }
        if (Snapshot.RationsTotal != _shownRations || Snapshot.AlloyTotal != _shownAlloy || Snapshot.Faith != _shownFaith)
        {
            _shownRations = Snapshot.RationsTotal;
            _shownAlloy = Snapshot.AlloyTotal;
            _shownFaith = Snapshot.Faith;
            _shardsLbl.Text = $"{_shownRations} · {_shownAlloy}";
            if (_shardsLbl.GetParent() is Control sBox)
                sBox.TooltipText = Tf("tooltip.rations_alloy", "Rations {0} | Alloy {1} | Fuel {2} | Faith {3}",
                    _shownRations, _shownAlloy, Snapshot.AetherFuelTotal, _shownFaith);
        }
        if (Snapshot.CitizenTotal != _shownPop || Snapshot.PopCap != _shownPopCap)
        {
            _shownPop = Snapshot.CitizenTotal;
            _shownPopCap = Snapshot.PopCap;
            _popLbl.Text = $"{_shownPop}/{_shownPopCap}";
            if (_popLbl.GetParent() is Control pBox)
                pBox.TooltipText = Tf("tooltip.pop", "Population {0}/{1}", _shownPop, _shownPopCap);
        }
        if (Snapshot.HappinessAvg != _shownHappy)
        {
            _shownHappy = Snapshot.HappinessAvg;
            _happyLbl.Text = $"{_shownHappy}%";
            _happyLbl.AddThemeColorOverride("font_color", _shownHappy >= 60 ? AetherTheme.TextGreen : (_shownHappy >= 35 ? AetherTheme.TextGold : AetherTheme.TextDanger));
        }
        bool eraReady = Snapshot.EraAscendReady || Snapshot.PeacefulFallbackReady;
        if (Snapshot.EraIndex != _shownEra || Snapshot.EraMilestoneBits != _shownEraBits || eraReady != _shownEraReady || Snapshot.SeasonIndex != _shownSeason || Snapshot.DayPhase != _shownDayPhase || Snapshot.EclipsePhase != _shownEclipsePhase)
        {
            _shownEra = Snapshot.EraIndex;
            _shownEraBits = Snapshot.EraMilestoneBits;
            _shownEraReady = eraReady;
            _shownSeason = Snapshot.SeasonIndex;
            _shownDayPhase = Snapshot.DayPhase;
            _shownEclipsePhase = Snapshot.EclipsePhase;
            string era = RomanEras[Math.Clamp(_shownEra - 1, 0, RomanEras.Length - 1)];
            int doneMilestones = System.Numerics.BitOperations.PopCount(_shownEraBits);
            string sea = T($"season.{Math.Clamp(_shownSeason, 0, 3)}", SeasonNames[Math.Clamp(_shownSeason, 0, 3)]);
            string dayP = T($"day.{Math.Clamp(_shownDayPhase, 0, 3)}", DayPhaseNames[Math.Clamp(_shownDayPhase, 0, 3)]);
            string ecl = _shownEclipsePhase >= 1 && _shownEclipsePhase <= 3 ? T($"eclipse.{_shownEclipsePhase}", "") : "";
            string chTag = Snapshot.CampaignChapter > 0 ? $" · Ch{Snapshot.CampaignChapter}" : "";
            string criTag = Snapshot.ActiveCrisisTrack != 0 ? $" · {Tf("hud.crisis_short", "Crisis {0}%", Snapshot.CrisisProgressPct)}" : "";
            _eraLbl.Text = $"{Tf("hud.era_short", "Era {0}", era)}{chTag} · {sea} · {dayP}{ecl}{criTag}";
            if (_eraLbl.GetParent() is Control eBox)
                eBox.TooltipText = Tf("tooltip.era", "Era {0} | Milestones {1}/3 | {2} ({3})", era, doneMilestones, sea, dayP);
            _eraLbl.AddThemeColorOverride("font_color", _shownEclipsePhase >= 2 ? AetherTheme.TextDanger : (_shownEraReady ? AetherTheme.TextGold : (_shownSeason == 3 ? AetherTheme.TextCyan : AetherTheme.TextPrimary)));
            _ascendEraBtn.Visible = _shownEra < 4 && _shownEraReady;
            _ascendEraBtn.Text = Snapshot.EraAscendReady ? T("hud.ascend", "Ascend") : T("hud.peace_ascend", "Peace+50%");
        }

        if (_bossBarPanel != null)
        {
            _bossBarPanel.Visible = Snapshot.BossActive;
            if (Snapshot.BossActive)
            {
                string stg = Snapshot.BossStaggered != 0 ? " [STAGGERED +35%]" : (Snapshot.BossInterrupt01 > 0.01f ? " [INTERRUPT!]" : "");
                string wb = Snapshot.BossWingBreak01 > 0.05f ? $"  WingBreak {Snapshot.BossWingBreak01 * 100f:0}%" : "";
                _bossBarTitleLbl.Text = $"{Snapshot.BossTitle}{stg}{wb}";
                _bossHpBar.Value = Snapshot.BossHpRatio * 100.0;
                _bossInterruptBar.Visible = Snapshot.BossInterrupt01 > 0.01f;
                if (_bossInterruptBar.Visible)
                    _bossInterruptBar.Value = Snapshot.BossInterrupt01 * 100.0;
            }
        }
        _pauseBtn.Text = _paused ? ">" : "||";
        _speedBtn.Text = $"{_gameSpeed:0.#}x";
    }

    private void RefreshZoomTierUi()
    {
        if (_shownZoomTier == Snapshot.ZoomTier) return;
        _shownZoomTier = Snapshot.ZoomTier;
        _zoomBadgeLbl.Text = Snapshot.ZoomTier switch
        {
            StrategicZoomTier.VillageLife => T("hud.zoom.t1", "T1 Village"),
            StrategicZoomTier.EmpireAtlas => T("hud.zoom.t3", "T3 Atlas"),
            _ => T("hud.zoom.t2", "T2 RTS")
        };
        _zoomBadgeLbl.AddThemeColorOverride("font_color", Snapshot.ZoomTier switch
        {
            StrategicZoomTier.VillageLife => AetherTheme.TextGreen,
            StrategicZoomTier.EmpireAtlas => AetherTheme.TextGold,
            _ => AetherTheme.TextCyan
        });
        _atlasOverlay.Visible = Snapshot.ZoomTier == StrategicZoomTier.EmpireAtlas || Snapshot.ActiveLens == MapOverlayLens.DiplomacyAndRaces;
        _atlasOverlay.QueueRedraw();
    }
}
