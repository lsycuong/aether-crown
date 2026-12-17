using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.Rendering;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.UI;

/// <summary>
/// Project AETHER CROWN Menu Shell (9-Slice Pixel Art, zero Aether Crown Battleroom/Campaign l010..l100):
/// Title Screen (over live world showcase) -> New Conquest / Sandbox / Load / Settings.
/// </summary>
public partial class AetherMenuScreens : Control
{
    public enum ScreenId
    {
        Title,
        NewConquest,
        Sandbox,
        Load,
        Settings,
        DebugLog
    }

    private RwAssetVfs _vfs = null!;
    private StringsLoader _strings = null!;
    private RwGameSettings _settings = null!;
    private RwUnitRegistry _registry = null!;
    private AetherUiAtlas _atlas = null!;
    private AetherTheme _theme = null!;

    private readonly MatchLaunchConfig _launchConfig = new();
    private readonly List<(PanelContainer Frame, Vector2 TargetSize)> _responsiveDialogs = new();
    private bool _hasActiveMatch;
    private bool _returnToMatchOnClose;

    private Control _titleScreen = null!;
    private Button _continueBtn = null!;
    private Control _conquestScreen = null!;
    private Control _sandboxScreen = null!;
    private Control _loadScreen = null!;
    private Control _settingsScreen = null!;
    private Control _debugLogScreen = null!;

    public MatchLaunchConfig CurrentLaunchConfig => _launchConfig;
    public ScreenId ActiveScreen { get; private set; } = ScreenId.Title;

    public event Action<MatchLaunchConfig>? StartMatchRequested;
    public event Action? ContinueMatchRequested;
    public event Action<int>? WindowModeChangeRequested;
    public event Action? SettingsSaved;
    public event Action? ExitRequested;

    public void Initialize(
        RwAssetVfs vfs,
        StringsLoader strings,
        RwGameSettings settings,
        RwUnitRegistry registry,
        RwMegaAtlas? _ = null)
    {
        _vfs = vfs;
        _strings = strings;
        _settings = settings;
        _registry = registry;
        _atlas = new AetherUiAtlas(vfs);
        _theme = new AetherTheme(_atlas);

        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = _theme.WidgetTheme;
        TextureFilter = TextureFilterEnum.Nearest;
        GetViewport().SizeChanged += OnViewportResized;

        BuildAllScreens();
        ShowScreen(ScreenId.Title);
    }

    public void SetHasActiveMatch(bool hasMatch)
    {
        _hasActiveMatch = hasMatch;
        if (_continueBtn != null) _continueBtn.Visible = hasMatch;
    }

    public void ShowTitleScreen()
    {
        _returnToMatchOnClose = false;
        Visible = true;
        ShowScreen(ScreenId.Title);
    }

    public void HideAll()
    {
        Visible = false;
        _returnToMatchOnClose = false;
    }

    public void OpenSettingsFromMatch()
    {
        _returnToMatchOnClose = true;
        Visible = true;
        ShowScreen(ScreenId.Settings);
    }

    public void OpenLoadSaveFromMatch()
    {
        _returnToMatchOnClose = true;
        Visible = true;
        RefreshSavesList();
        ShowScreen(ScreenId.Load);
    }

    public void OpenDebugLogFromMatch()
    {
        _returnToMatchOnClose = true;
        Visible = true;
        RefreshDebugLogView();
        ShowScreen(ScreenId.DebugLog);
    }

    public void ShowScreen(ScreenId id)
    {
        ActiveScreen = id;
        _titleScreen.Visible = id == ScreenId.Title;
        _conquestScreen.Visible = id == ScreenId.NewConquest;
        _sandboxScreen.Visible = id == ScreenId.Sandbox;
        _loadScreen.Visible = id == ScreenId.Load;
        _settingsScreen.Visible = id == ScreenId.Settings;
        _debugLogScreen.Visible = id == ScreenId.DebugLog;

        if (id == ScreenId.Load) RefreshSavesList();
        if (id == ScreenId.DebugLog) RefreshDebugLogView();
        OnViewportResized();
    }

    private void BuildAllScreens()
    {
        _responsiveDialogs.Clear();
        foreach (Node ch in GetChildren())
        {
            RemoveChild(ch);
            ch.QueueFree();
        }

        _titleScreen = BuildTitleScreen();
        _conquestScreen = BuildNewConquestScreen();
        _sandboxScreen = BuildSandboxScreen();
        _loadScreen = BuildLoadScreen();
        _settingsScreen = BuildSettingsScreen();
        _debugLogScreen = BuildDebugLogScreen();

        AddChild(_titleScreen);
        AddChild(_conquestScreen);
        AddChild(_sandboxScreen);
        AddChild(_loadScreen);
        AddChild(_settingsScreen);
        AddChild(_debugLogScreen);
    }

    private void RebuildAllScreens()
    {
        ScreenId cur = ActiveScreen;
        BuildAllScreens();
        SetHasActiveMatch(_hasActiveMatch);
        ShowScreen(cur);
    }

    private Control BuildTitleScreen()
    {
        var root = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore,
            TextureFilter = TextureFilterEnum.Nearest
        };
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        root.AddChild(center);

        var card = new PanelContainer
        {
            CustomMinimumSize = new Vector2(510, 0),
            MouseFilter = MouseFilterEnum.Stop,
            TextureFilter = TextureFilterEnum.Nearest
        };
        card.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(22, 16, 0.95f));
        center.AddChild(card);
        _responsiveDialogs.Add((card, new Vector2(510, 620)));

        var vb = new VBoxContainer();
        vb.AddThemeConstantOverride("separation", 8);
        card.AddChild(vb);

        if (_atlas.GetIcon("aether_crown_crest") is { } crestTex)
        {
            var crest = new TextureRect
            {
                Texture = crestTex,
                CustomMinimumSize = new Vector2(92, 92),
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = TextureFilterEnum.Nearest
            };
            vb.AddChild(crest);
        }

        var title = _theme.CreateLabel(_strings.T("game.title", "AETHER CROWN"), 28, AetherTheme.TextGold, bold: true, title: true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        vb.AddChild(title);

        var sub = _theme.CreateLabel(_strings.T("game.subtitle"), 13, AetherTheme.TextCyan, bold: true);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        vb.AddChild(sub);

        var lorePanel = new PanelContainer();
        lorePanel.AddThemeStyleboxOverride("panel", _theme.PanelParchment(12, 8, 0.90f));
        vb.AddChild(lorePanel);

        var loreLbl = _theme.CreateLabel(_strings.T("game.lore"), 12, AetherTheme.TextPrimary);
        loreLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        loreLbl.HorizontalAlignment = HorizontalAlignment.Center;
        lorePanel.AddChild(loreLbl);

        // Primary CTAs (Continue / Story Campaign / New Conquest)
        _continueBtn = _theme.CreateButton(_strings.T("menu.continue"), "primary", 15, "ico_era", () => ContinueMatchRequested?.Invoke());
        _continueBtn.CustomMinimumSize = new Vector2(0, 44);
        _continueBtn.TooltipText = _strings.T("menu.continue_desc");
        _continueBtn.Visible = _hasActiveMatch;
        vb.AddChild(_continueBtn);

        Button campaignBtn = _theme.CreateButton(
            $"{_strings.T("menu.campaign")}  •  {_strings.T("menu.campaign_desc")}",
            "primary", 14, "ico_era", () => OpenConquestPreset(isCampaign: true));
        campaignBtn.CustomMinimumSize = new Vector2(0, 44);
        campaignBtn.TooltipText = _strings.T("menu.campaign_desc");
        vb.AddChild(campaignBtn);

        Button newConquestBtn = _theme.CreateButton(
            $"{_strings.T("menu.new_conquest")}  •  {_strings.T("menu.new_conquest_desc")}",
            "primary", 14, "ico_corps", () => OpenConquestPreset(isCampaign: false));
        newConquestBtn.CustomMinimumSize = new Vector2(0, 44);
        newConquestBtn.TooltipText = _strings.T("menu.new_conquest_desc");
        vb.AddChild(newConquestBtn);

        // Secondary 2x2 Grid (Sandbox / Load / Settings / Exit)
        var secGrid = new GridContainer { Columns = 2 };
        secGrid.AddThemeConstantOverride("h_separation", 8);
        secGrid.AddThemeConstantOverride("v_separation", 8);
        vb.AddChild(secGrid);

        Button MakeSecBtn(string label, string fam, string? ico, string tip, Action act)
        {
            Button b = _theme.CreateButton(label, fam, 13, ico, act);
            b.CustomMinimumSize = new Vector2(0, 38);
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.TooltipText = tip;
            secGrid.AddChild(b);
            return b;
        }

        MakeSecBtn(_strings.T("menu.sandbox"), "wood", "ico_atlas", _strings.T("menu.sandbox_desc"), () => ShowScreen(ScreenId.Sandbox));
        MakeSecBtn(_strings.T("menu.load"), "wood", "ico_court", _strings.T("menu.load_desc"), () => ShowScreen(ScreenId.Load));
        MakeSecBtn(_strings.T("menu.settings"), "wood", "ico_settings", _strings.T("settings.title"), () => ShowScreen(ScreenId.Settings));
        MakeSecBtn(_strings.T("menu.exit"), "danger", null, _strings.T("menu.exit"), () => ExitRequested?.Invoke());

        var ver = _theme.CreateLabel(_strings.T("game.footer"), 11, AetherTheme.TextMuted);
        ver.HorizontalAlignment = HorizontalAlignment.Center;
        vb.AddChild(ver);

        return root;
    }

    private void OpenConquestPreset(bool isCampaign)
    {
        if (_conquestCampaignChk != null)
            _conquestCampaignChk.ButtonPressed = isCampaign;
        ShowScreen(ScreenId.NewConquest);
    }

    private (Control Root, VBoxContainer Body, HBoxContainer Footer) CreateDialogShell(
        Vector2 targetSize,
        string heading,
        string? iconRegion,
        Action onBack)
    {
        var root = new Control
        {
            MouseFilter = MouseFilterEnum.Stop,
            TextureFilter = TextureFilterEnum.Nearest
        };
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var dim = new TextureRect
        {
            Texture = _atlas.GetIcon("ui_tooltip_9s"),
            Modulate = new Color(0.03f, 0.04f, 0.06f, 0.62f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale
        };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        root.AddChild(dim);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        root.AddChild(center);

        var frame = new PanelContainer
        {
            CustomMinimumSize = targetSize,
            TextureFilter = TextureFilterEnum.Nearest
        };
        frame.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(20, 18, 0.97f));
        center.AddChild(frame);
        _responsiveDialogs.Add((frame, targetSize));

        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 12);
        frame.AddChild(outer);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 10);
        outer.AddChild(header);

        if (!string.IsNullOrEmpty(iconRegion) && _atlas.GetIcon(iconRegion) is { } ico)
        {
            header.AddChild(new TextureRect
            {
                Texture = ico,
                CustomMinimumSize = new Vector2(24, 24),
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = TextureFilterEnum.Nearest
            });
        }
        var titleLbl = _theme.CreateLabel(heading, 21, AetherTheme.TextGold, bold: true, title: true);
        titleLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(titleLbl);

        Button closeBtn = _theme.CreateButton(_strings.T("menu.back"), "wood", 13, null, onBack);
        closeBtn.CustomMinimumSize = new Vector2(92, 36);
        header.AddChild(closeBtn);

        var body = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 10);
        outer.AddChild(body);

        var footer = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        footer.AddThemeConstantOverride("separation", 10);
        outer.AddChild(footer);

        return (root, body, footer);
    }

    private void HandleSubScreenBack()
    {
        if (_returnToMatchOnClose)
        {
            HideAll();
            ContinueMatchRequested?.Invoke();
        }
        else
        {
            ShowScreen(ScreenId.Title);
        }
    }

    private void OnViewportResized()
    {
        Vector2 vp = GetViewportRect().Size;
        if (vp.X <= 1f || vp.Y <= 1f) return;
        foreach (var (frame, target) in _responsiveDialogs)
        {
            if (!IsInstanceValid(frame)) continue;
            float w = MathF.Min(target.X, MathF.Max(340f, vp.X - 28f));
            float h = MathF.Min(target.Y, MathF.Max(260f, vp.Y - 28f));
            frame.CustomMinimumSize = new Vector2(w, h);
        }
    }
}
