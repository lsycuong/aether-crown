using System;
using Godot;
using AetherCrown.IO;

namespace AetherCrown.UI;

public partial class AetherMenuScreens
{
    private OptionButton _setLang = null!;
    private OptionButton _setWinMode = null!;
    private CheckBox _setVsync = null!;
    private OptionButton _setFpsLimit = null!;
    private HSlider _setScroll = null!;
    private OptionButton _setMouseOrders = null!;
    private HSlider _setMasterVol = null!;
    private HSlider _setGameVol = null!;
    private HSlider _setUiVol = null!;
    private HSlider _setMusicVol = null!;

    private Control BuildSettingsScreen()
    {
        var (root, body, footer) = CreateDialogShell(
            new Vector2(720, 520), _strings.T("settings.title"), "ico_settings", HandleSubScreenBack);

        var card = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        card.AddThemeStyleboxOverride("panel", _theme.PanelParchment(16, 14));
        body.AddChild(card);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        card.AddChild(scroll);

        var vb = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vb.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(vb);

        vb.AddChild(_theme.CreateLabel(_strings.T("settings.sec.display"), 15, AetherTheme.TextGold, bold: true));

        _setLang = AddLabeledOption(vb, _strings.T("settings.language"), Array.ConvertAll(StringsLoader.SupportedLocales, x => $"{x.Label} ({x.Code})"), 0);
        for (int i = 0; i < StringsLoader.SupportedLocales.Length; i++)
        {
            if (StringsLoader.SupportedLocales[i].Code.Equals(_settings.Language, StringComparison.OrdinalIgnoreCase))
            {
                _setLang.Selected = i;
                break;
            }
        }

        _setWinMode = AddLabeledOption(vb, _strings.T("settings.window_mode"), new[]
        {
            _strings.T("settings.win.0"), _strings.T("settings.win.1"), _strings.T("settings.win.2")
        }, _settings.WindowModeIndex);
        _setVsync = new CheckBox { Text = _strings.T("settings.vsync"), ButtonPressed = _settings.RenderVsync };
        vb.AddChild(_setVsync);

        int[] fpsChoices = { 0, 60, 120, 144, 240 };
        int fpsSel = Array.IndexOf(fpsChoices, _settings.FpsLimit);
        _setFpsLimit = AddLabeledOption(vb, _strings.T("settings.fps_limit"), new[]
        {
            _strings.T("settings.fps_unlimited"), "60 FPS", "120 FPS", "144 FPS", "240 FPS"
        }, fpsSel < 0 ? 0 : fpsSel);

        vb.AddChild(_theme.CreateLabel(_strings.T("settings.sec.input"), 15, AetherTheme.TextGold, bold: true));
        _setScroll = AddLabeledSlider(vb, _strings.T("settings.pan_speed"), 0.5f, 3.0f, _settings.ScrollSpeed);
        _setMouseOrders = AddLabeledOption(vb, _strings.T("settings.mouse_orders"), new[]
        {
            _strings.T("settings.mouse.0"), _strings.T("settings.mouse.1")
        }, _settings.MouseOrders == 2 ? 1 : 0);

        vb.AddChild(_theme.CreateLabel(_strings.T("settings.sec.audio"), 15, AetherTheme.TextGold, bold: true));
        _setMasterVol = AddLabeledSlider(vb, _strings.T("settings.vol_master"), 0f, 1f, _settings.MasterVolume);
        _setGameVol = AddLabeledSlider(vb, _strings.T("settings.vol_sfx"), 0f, 1f, _settings.GameVolume);
        _setUiVol = AddLabeledSlider(vb, _strings.T("settings.vol_ui"), 0f, 1f, _settings.InterfaceVolume);
        _setMusicVol = AddLabeledSlider(vb, _strings.T("settings.vol_music"), 0f, 1f, _settings.MusicVolume);

        Button logBtn = _theme.CreateButton(_strings.T("settings.runtime_log"), "wood", 14, "ico_dispatch", () => ShowScreen(ScreenId.DebugLog));
        logBtn.CustomMinimumSize = new Vector2(140, 42);
        footer.AddChild(logBtn);

        Button saveBtn = _theme.CreateButton(_strings.T("settings.save_apply"), "primary", 15, null, ApplyAndSaveSettings);
        saveBtn.CustomMinimumSize = new Vector2(160, 44);
        footer.AddChild(saveBtn);

        return root;
    }

    private HSlider AddLabeledSlider(VBoxContainer parent, string label, float min, float max, float val)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        parent.AddChild(row);

        var lbl = _theme.CreateLabel(label, 14, AetherTheme.TextPrimary);
        lbl.CustomMinimumSize = new Vector2(165, 0);
        row.AddChild(lbl);

        var slider = new HSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = 0.05,
            Value = val,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 26)
        };
        row.AddChild(slider);

        var valLbl = _theme.CreateLabel($"{val:0.00}", 13, AetherTheme.TextGold);
        valLbl.CustomMinimumSize = new Vector2(46, 0);
        slider.ValueChanged += v => valLbl.Text = $"{v:0.00}";
        row.AddChild(valLbl);
        return slider;
    }

    private void ApplyAndSaveSettings()
    {
        int prevWin = _settings.WindowModeIndex;
        _settings.Language = StringsLoader.SupportedLocales[Math.Clamp(_setLang.Selected, 0, StringsLoader.SupportedLocales.Length - 1)].Code;
        _settings.WindowModeIndex = _setWinMode.Selected;
        _settings.RenderVsync = _setVsync.ButtonPressed;
        int[] fpsChoices = { 0, 60, 120, 144, 240 };
        _settings.FpsLimit = fpsChoices[Math.Clamp(_setFpsLimit.Selected, 0, fpsChoices.Length - 1)];
        _settings.ScrollSpeed = (float)_setScroll.Value;
        _settings.MouseOrders = _setMouseOrders.Selected == 1 ? 2 : 1;
        _settings.MasterVolume = (float)_setMasterVol.Value;
        _settings.GameVolume = (float)_setGameVol.Value;
        _settings.InterfaceVolume = (float)_setUiVol.Value;
        _settings.MusicVolume = (float)_setMusicVol.Value;

        _settings.SaveToUserPaths();
        _strings.Load(_vfs, _settings.Language);
        SettingsSaved?.Invoke();
        if (prevWin != _settings.WindowModeIndex)
            WindowModeChangeRequested?.Invoke(_settings.WindowModeIndex);

        RebuildAllScreens();
        HandleSubScreenBack();
    }

    private Control BuildLoadScreen()
    {
        var (root, body, _) = CreateDialogShell(
            new Vector2(680, 480), _strings.T("menu.load.title"), "ico_court", HandleSubScreenBack);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddChild(scroll);

        _loadRowsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _loadRowsBox.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_loadRowsBox);

        return root;
    }

    private void RefreshSavesList()
    {
        if (_loadRowsBox == null) return;
        foreach (Node ch in _loadRowsBox.GetChildren())
        {
            _loadRowsBox.RemoveChild(ch);
            ch.QueueFree();
        }

        AcUserPaths.EnsureDirectories();
        string[] files = System.IO.Directory.Exists(AcUserPaths.SavesDir)
            ? System.Array.Empty<string>()
            : System.Array.Empty<string>();
        if (System.IO.Directory.Exists(AcUserPaths.SavesDir))
        {
            var raw = System.IO.Directory.GetFiles(AcUserPaths.SavesDir, "*.acsave");
            System.Array.Sort(raw, (a, b) => System.IO.File.GetLastWriteTimeUtc(b).CompareTo(System.IO.File.GetLastWriteTimeUtc(a)));
            files = raw;
        }

        if (files.Length == 0)
        {
            _loadRowsBox.AddChild(_theme.CreateLabel(
                _strings.Tf("menu.load.empty", "No saved chronicles found in:\n{0}", AcUserPaths.SavesDir), 14, AetherTheme.TextMuted));
            return;
        }

        foreach (string path in files)
        {
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", _theme.PanelParchment(12, 10));
            _loadRowsBox.AddChild(card);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            card.AddChild(row);

            var info = new System.IO.FileInfo(path);
            var lbl = _theme.CreateLabel(
                $"{System.IO.Path.GetFileNameWithoutExtension(path)}   •   {info.LastWriteTime:yyyy-MM-dd HH:mm}   ({info.Length / 1024} KB)",
                14, AetherTheme.TextPrimary, bold: true);
            lbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(lbl);

            string captured = path;
            Button loadBtn = _theme.CreateButton(_strings.T("menu.load.btn"), "primary", 13, null, () =>
            {
                _launchConfig.LoadSavePath = captured;
                _launchConfig.ReplayPath = null;
                StartMatchRequested?.Invoke(_launchConfig);
            });
            loadBtn.CustomMinimumSize = new Vector2(88, 36);
            row.AddChild(loadBtn);

            Button delBtn = _theme.CreateButton(_strings.T("menu.load.delete"), "danger", 13, null, () =>
            {
                try { System.IO.File.Delete(captured); } catch { }
                RefreshSavesList();
            });
            delBtn.CustomMinimumSize = new Vector2(88, 36);
            row.AddChild(delBtn);
        }
    }

    private Control BuildDebugLogScreen()
    {
        var (root, body, footer) = CreateDialogShell(
            new Vector2(760, 500), _strings.T("menu.log.title"), "ico_dispatch", HandleSubScreenBack);

        _debugLogBox = new TextEdit
        {
            Editable = false,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        body.AddChild(_debugLogBox);

        footer.AddChild(_theme.CreateButton(_strings.T("menu.log.export"), "wood", 14, null, () =>
        {
            RwGameLog.ExportToUserLog("Exported from AETHER CROWN UI");
        }));
        return root;
    }

    private void RefreshDebugLogView()
    {
        if (_debugLogBox != null)
            _debugLogBox.Text = RwGameLog.BuildFormattedLog();
    }
}
