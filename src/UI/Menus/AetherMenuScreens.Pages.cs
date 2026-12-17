using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.UI;

public partial class AetherMenuScreens
{
    private static readonly (int W, int H, string Key)[] WorldSizePresets =
    {
        (2048, 2048, "menu.conquest.scale.0"),
        (4096, 4096, "menu.conquest.scale.1"),
        (1024, 1024, "menu.conquest.scale.2")
    };

    private int _conquestWorldPresetIdx;
    private int _sandboxWorldPresetIdx;
    private int _selectedMatchSeed = 4242;
    private ImageTexture? _previewWorldTex;

    private TextureRect _conquestThumb = null!;
    private Label _conquestMapName = null!;
    private OptionButton _conquestWorldSizeOpt = null!;
    private OptionButton _conquestFactionOpt = null!;
    private OptionButton _conquestSeasonOpt = null!;
    private OptionButton _conquestMonsterOpt = null!;
    private OptionButton _conquestWinOpt = null!;
    private OptionButton _conquestDiffOpt = null!;
    private OptionButton _conquestAiCountOpt = null!;
    private OptionButton _conquestWeatherOpt = null!;
    private OptionButton _conquestCmdClassOpt = null!;
    private OptionButton _conquestAscensionOpt = null!;
    private OptionButton _conquestFogOpt = null!;
    private CheckBox _conquestCampaignChk = null!;
    private CheckBox _conquestVeteranSkipChk = null!;

    private TextureRect _sandboxThumb = null!;
    private Label _sandboxMapName = null!;
    private OptionButton _sandboxWorldSizeOpt = null!;
    private OptionButton _sandboxGoldOpt = null!;
    private OptionButton _sandboxFogOpt = null!;
    private CheckBox _sandboxAiChk = null!;

    private VBoxContainer _loadRowsBox = null!;
    private TextEdit _debugLogBox = null!;

    private void DiscoverMaps()
    {
        // Open-World is generated procedurally from MatchSeed (zero .tmx dependency)
    }

    private Control BuildNewConquestScreen()
    {
        var (root, body, footer) = CreateDialogShell(
            new Vector2(840, 560), _strings.T("menu.conquest.title"), "ico_corps", HandleSubScreenBack);

        var split = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        split.AddThemeConstantOverride("separation", 16);
        body.AddChild(split);

        // Left: Procedural Continent Preview & Seed Selector
        var leftCard = new PanelContainer { CustomMinimumSize = new Vector2(300, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
        leftCard.AddThemeStyleboxOverride("panel", _theme.PanelParchment(14, 14));
        split.AddChild(leftCard);

        var lvb = new VBoxContainer();
        lvb.AddThemeConstantOverride("separation", 8);
        leftCard.AddChild(lvb);

        lvb.AddChild(_theme.CreateLabel(_strings.T("menu.conquest.continent"), 15, AetherTheme.TextGold, bold: true));

        _conquestThumb = new TextureRect
        {
            CustomMinimumSize = new Vector2(240, 170),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        lvb.AddChild(_conquestThumb);

        _conquestMapName = _theme.CreateLabel("", 13, AetherTheme.TextPrimary, bold: true);
        _conquestMapName.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        lvb.AddChild(_conquestMapName);

        var mapBtns = new HBoxContainer();
        mapBtns.AddThemeConstantOverride("separation", 8);
        lvb.AddChild(mapBtns);
        Button prevC = _theme.CreateButton(_strings.T("menu.conquest.seed_prev"), "wood", 13, null, () => StepSeed(-1, _conquestWorldPresetIdx, _conquestMapName, _conquestThumb), padX: 8);
        prevC.CustomMinimumSize = new Vector2(82, 34);
        Button nextC = _theme.CreateButton(_strings.T("menu.conquest.seed_next"), "wood", 13, null, () => StepSeed(+1, _conquestWorldPresetIdx, _conquestMapName, _conquestThumb), padX: 8);
        nextC.CustomMinimumSize = new Vector2(82, 34);
        Button randC = _theme.CreateButton(_strings.T("menu.conquest.seed_rand"), "primary", 13, null, () => RandomizeSeed(_conquestWorldPresetIdx, _conquestMapName, _conquestThumb), padX: 8);
        randC.CustomMinimumSize = new Vector2(82, 34);
        mapBtns.AddChild(prevC);
        mapBtns.AddChild(nextC);
        mapBtns.AddChild(randC);
        RefreshWorldPreview(_conquestWorldPresetIdx, _conquestMapName, _conquestThumb);

        // Right: Kingdom & Campaign Rules (scrollable so footer launch button stays pinned inside viewport)
        var rightCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        rightCard.AddThemeStyleboxOverride("panel", _theme.PanelParchment(16, 14));
        split.AddChild(rightCard);

        VBoxContainer rvb = CreateScrollableCardBody(rightCard, _strings.T("menu.conquest.rules_hdr"), AetherTheme.TextGold, 8);
        var charterLore = _theme.CreateLabel(_strings.T("menu.conquest.lore"), 12, AetherTheme.TextMuted);
        charterLore.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        rvb.AddChild(charterLore);

        var modeRow = new HFlowContainer();
        modeRow.AddThemeConstantOverride("h_separation", 12);
        modeRow.AddThemeConstantOverride("v_separation", 6);
        rvb.AddChild(modeRow);
        _conquestCampaignChk = new CheckBox { Text = _strings.T("menu.campaign_5ch"), ButtonPressed = true };
        _conquestVeteranSkipChk = new CheckBox { Text = _strings.T("menu.veteran_skip"), ButtonPressed = false };
        modeRow.AddChild(_conquestCampaignChk);
        modeRow.AddChild(_conquestVeteranSkipChk);

        _conquestFactionOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.race"), new[]
        {
            _strings.T("menu.conquest.race.0"), _strings.T("menu.conquest.race.1"),
            _strings.T("menu.conquest.race.2"), _strings.T("menu.conquest.race.3")
        }, 0);

        _conquestWorldSizeOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.scale"), new[]
        {
            _strings.T(WorldSizePresets[0].Key), _strings.T(WorldSizePresets[1].Key), _strings.T(WorldSizePresets[2].Key)
        }, 0);
        _conquestWorldSizeOpt.ItemSelected += idx =>
        {
            _conquestWorldPresetIdx = (int)idx;
            RefreshWorldPreview(_conquestWorldPresetIdx, _conquestMapName, _conquestThumb);
        };

        _conquestSeasonOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.season"), new[]
        {
            _strings.T("menu.conquest.season.0"), _strings.T("menu.conquest.season.1"), _strings.T("menu.conquest.season.2")
        }, 1);

        _conquestMonsterOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.hives"), new[]
        {
            _strings.T("menu.conquest.hives.0"), _strings.T("menu.conquest.hives.1"), _strings.T("menu.conquest.hives.2")
        }, 1);

        _conquestWinOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.victory"), new[]
        {
            _strings.T("menu.conquest.victory.0"), _strings.T("menu.conquest.victory.1"), _strings.T("menu.conquest.victory.2")
        }, 0);

        _conquestDiffOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.ai"), new[]
        {
            _strings.T("menu.conquest.ai.0"), _strings.T("menu.conquest.ai.1"),
            _strings.T("menu.conquest.ai.2"), _strings.T("menu.conquest.ai.3")
        }, 1);

        DynastyVaultData vault = DynastyVaultStore.Load();
        var ascItems = new List<string> { _strings.T("menu.conquest.ascension_normal") };
        for (int t = 1; t <= Math.Max(1, (int)vault.MaxUnlockedAscension); t++)
            ascItems.Add(_strings.Tf("menu.conquest.ascension_tier", "Ascension Tier {0}", t));
        _conquestAscensionOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.ascension"), ascItems.ToArray(), Math.Min((int)vault.ActiveAscensionTier, (int)vault.MaxUnlockedAscension));

        _conquestFogOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.fog"), new[]
        {
            _strings.T("menu.conquest.fog.0"), _strings.T("menu.conquest.fog.1"), _strings.T("menu.conquest.fog.2")
        }, 0);

        _conquestAiCountOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.ai_factions", "AI Factions"), new[]
        {
            "1 AI", "4 AI", "8 AI", "12 AI", "19 AI"
        }, 1);

        _conquestWeatherOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.weather", "Default Weather"), new[]
        {
            _strings.T("menu.weather.auto", "Auto (By Zone)"),
            _strings.T("menu.weather.0", "Clear"),
            _strings.T("menu.weather.1", "Leaf"),
            _strings.T("menu.weather.2", "Snow"),
            _strings.T("menu.weather.3", "Flower"),
            _strings.T("menu.weather.4", "Rain"),
            _strings.T("menu.weather.5", "Storm")
        }, 0);

        _conquestCmdClassOpt = AddLabeledOption(rvb, _strings.T("menu.conquest.cmd_class", "Commander Class"), new[]
        {
            _strings.T("realm.class.0", "Kiếm Khách (Kim)"),
            _strings.T("realm.class.1", "Chiến Binh (Mộc)"),
            _strings.T("realm.class.2", "Pháp Sư (Thủy)"),
            _strings.T("realm.class.3", "Đấu Sĩ (Hỏa)"),
            _strings.T("realm.class.4", "Cung Thủ (Thổ)")
        }, 0);

        Button launchBtn = _theme.CreateButton(_strings.T("menu.conquest.launch"), "primary", 15, "ico_era", LaunchConquestMatch);
        launchBtn.CustomMinimumSize = new Vector2(210, 44);
        footer.AddChild(launchBtn);

        return root;
    }

    private Control BuildSandboxScreen()
    {
        var (root, body, footer) = CreateDialogShell(
            new Vector2(720, 460), _strings.T("menu.sandbox.title"), "ico_atlas", HandleSubScreenBack);

        var split = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        split.AddThemeConstantOverride("separation", 16);
        body.AddChild(split);

        var leftCard = new PanelContainer { CustomMinimumSize = new Vector2(280, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
        leftCard.AddThemeStyleboxOverride("panel", _theme.PanelParchment(14, 14));
        split.AddChild(leftCard);

        var lvb = new VBoxContainer();
        lvb.AddThemeConstantOverride("separation", 8);
        leftCard.AddChild(lvb);
        lvb.AddChild(_theme.CreateLabel(_strings.T("menu.sandbox.terrain"), 15, AetherTheme.TextCyan, bold: true));

        _sandboxThumb = new TextureRect
        {
            CustomMinimumSize = new Vector2(240, 180),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        lvb.AddChild(_sandboxThumb);

        _sandboxMapName = _theme.CreateLabel("", 13, AetherTheme.TextPrimary, bold: true);
        _sandboxMapName.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        lvb.AddChild(_sandboxMapName);

        var mapBtns = new HBoxContainer();
        mapBtns.AddThemeConstantOverride("separation", 8);
        lvb.AddChild(mapBtns);
        Button prevS = _theme.CreateButton(_strings.T("menu.conquest.seed_prev"), "wood", 13, null, () => StepSeed(-1, _sandboxWorldPresetIdx, _sandboxMapName, _sandboxThumb), padX: 8);
        prevS.CustomMinimumSize = new Vector2(76, 34);
        Button nextS = _theme.CreateButton(_strings.T("menu.conquest.seed_next"), "wood", 13, null, () => StepSeed(+1, _sandboxWorldPresetIdx, _sandboxMapName, _sandboxThumb), padX: 8);
        nextS.CustomMinimumSize = new Vector2(76, 34);
        Button randS = _theme.CreateButton(_strings.T("menu.conquest.seed_rand"), "primary", 13, null, () => RandomizeSeed(_sandboxWorldPresetIdx, _sandboxMapName, _sandboxThumb), padX: 8);
        randS.CustomMinimumSize = new Vector2(76, 34);
        mapBtns.AddChild(prevS);
        mapBtns.AddChild(nextS);
        mapBtns.AddChild(randS);
        RefreshWorldPreview(_sandboxWorldPresetIdx, _sandboxMapName, _sandboxThumb);

        var rightCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        rightCard.AddThemeStyleboxOverride("panel", _theme.PanelParchment(16, 14));
        split.AddChild(rightCard);

        VBoxContainer rvb = CreateScrollableCardBody(rightCard, _strings.T("menu.sandbox.params"), AetherTheme.TextCyan, 12);

        _sandboxWorldSizeOpt = AddLabeledOption(rvb, _strings.T("menu.sandbox.world_size"), new[]
        {
            _strings.T(WorldSizePresets[0].Key), _strings.T(WorldSizePresets[1].Key), _strings.T(WorldSizePresets[2].Key)
        }, 0);
        _sandboxWorldSizeOpt.ItemSelected += idx =>
        {
            _sandboxWorldPresetIdx = (int)idx;
            RefreshWorldPreview(_sandboxWorldPresetIdx, _sandboxMapName, _sandboxThumb);
        };

        _sandboxGoldOpt = AddLabeledOption(rvb, _strings.T("menu.sandbox.treasury"), new[]
        {
            _strings.T("menu.sandbox.gold.0"), _strings.T("menu.sandbox.gold.1"), _strings.T("menu.sandbox.gold.2")
        }, 1);

        _sandboxFogOpt = AddLabeledOption(rvb, _strings.T("menu.sandbox.visibility"), new[]
        {
            _strings.T("menu.sandbox.fog.0"), _strings.T("menu.sandbox.fog.1")
        }, 0);

        _sandboxAiChk = new CheckBox
        {
            Text = _strings.T("menu.sandbox.enable_ai"),
            ButtonPressed = false
        };
        rvb.AddChild(_sandboxAiChk);

        var sbNote = _theme.CreateLabel(_strings.T("menu.sandbox.note"), 12, AetherTheme.TextMuted);
        sbNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        rvb.AddChild(sbNote);

        Button goBtn = _theme.CreateButton(_strings.T("menu.sandbox.enter"), "primary", 15, "ico_atlas", LaunchSandboxMatch);
        goBtn.CustomMinimumSize = new Vector2(200, 44);
        footer.AddChild(goBtn);

        return root;
    }

    private void LaunchConquestMatch()
    {
        var preset = WorldSizePresets[Math.Clamp(_conquestWorldPresetIdx, 0, WorldSizePresets.Length - 1)];
        _launchConfig.UseProceduralWorld = true;
        _launchConfig.WorldWidth = preset.W;
        _launchConfig.WorldHeight = preset.H;
        _launchConfig.MatchSeed = _selectedMatchSeed;
        _launchConfig.MapVfsPath = $"proc://{preset.W}x{preset.H}?seed={_selectedMatchSeed}";
        _launchConfig.LoadSavePath = null;
        _launchConfig.ReplayPath = null;
        _launchConfig.IsSandboxMode = false;
        _launchConfig.IsMultiplayer = false;
        _launchConfig.PlayMode = _conquestCampaignChk.ButtonPressed
            ? SimCore.Campaign.GamePlayMode.Campaign5Chapter
            : SimCore.Campaign.GamePlayMode.OpenConquestSeed;
        _launchConfig.VeteranSkip = _conquestVeteranSkipChk.ButtonPressed;
        _launchConfig.StartingHouseId = (byte)Math.Clamp(_conquestFactionOpt.Selected, 0, 3);
        _launchConfig.SeasonPressure = (SimCore.Campaign.SeasonPressurePreset)Math.Clamp(_conquestSeasonOpt.Selected, 0, 2);
        _launchConfig.MonsterDensity = (SimCore.Campaign.MonsterDensityPreset)Math.Clamp(_conquestMonsterOpt.Selected, 0, 2);
        _launchConfig.WinCondition = _conquestCampaignChk.ButtonPressed
            ? SimCore.Campaign.WinConditionMode.CampaignStory
            : _conquestWinOpt.Selected switch
            {
                1 => SimCore.Campaign.WinConditionMode.SlayVaelNyx,
                2 => SimCore.Campaign.WinConditionMode.EconomicCouncil,
                _ => SimCore.Campaign.WinConditionMode.ConquerCapitals
            };
        DynastyVaultData vault = DynastyVaultStore.Load();
        _launchConfig.AscensionTier = (byte)Math.Clamp(_conquestAscensionOpt.Selected, 0, (int)vault.MaxUnlockedAscension);
        _launchConfig.StartingCredits = 4000;
        _launchConfig.AiDifficulty = _conquestDiffOpt.Selected switch { 0 => -2, 2 => 2, 3 => 3, _ => 0 };
        _launchConfig.FogMode = _conquestFogOpt.Selected switch
        {
            1 => FogMode.BasicFog,
            2 => FogMode.NoFog,
            _ => FogMode.LosFog
        };
        _launchConfig.FogEnabled = _launchConfig.FogMode != FogMode.NoFog;
        _launchConfig.TeamUnitCap = _settings.TeamUnitCapSinglePlayer;

        int aiFactions = _conquestAiCountOpt.Selected switch { 0 => 1, 2 => 8, 3 => 12, 4 => 19, _ => 4 };
        _launchConfig.AiFactionCount = aiFactions;
        _launchConfig.DefaultWeatherOverride = _conquestWeatherOpt.Selected - 1;
        _launchConfig.StartingCommanderClass = (byte)Math.Clamp(_conquestCmdClassOpt.Selected, 0, 4);

        int totalKingdomSlots = _conquestDiffOpt.Selected == 0 && _conquestAiCountOpt.Selected == 1 ? 2 : Math.Clamp(1 + aiFactions, 2, 20);
        for (int i = 0; i < 20; i++)
        {
            _launchConfig.Slots[i].IsOccupied = i < totalKingdomSlots;
            _launchConfig.Slots[i].IsAi = i != 0 && i < totalKingdomSlots;
            _launchConfig.Slots[i].IsSpectator = false;
            _launchConfig.Slots[i].Alliance = i;
        }
        StartMatchRequested?.Invoke(_launchConfig);
    }

    private void LaunchSandboxMatch()
    {
        var preset = WorldSizePresets[Math.Clamp(_sandboxWorldPresetIdx, 0, WorldSizePresets.Length - 1)];
        _launchConfig.UseProceduralWorld = true;
        _launchConfig.WorldWidth = preset.W;
        _launchConfig.WorldHeight = preset.H;
        _launchConfig.MatchSeed = _selectedMatchSeed;
        _launchConfig.MapVfsPath = $"proc://{preset.W}x{preset.H}?seed={_selectedMatchSeed}";
        _launchConfig.LoadSavePath = null;
        _launchConfig.ReplayPath = null;
        _launchConfig.IsSandboxMode = true;
        _launchConfig.PlayMode = SimCore.Campaign.GamePlayMode.CreativeSandbox;
        _launchConfig.VeteranSkip = false;
        _launchConfig.AscensionTier = 0;
        _launchConfig.IsMultiplayer = false;
        _launchConfig.DefaultWeatherOverride = -1;
        _launchConfig.StartingCommanderClass = 0;
        _launchConfig.StartingCredits = _sandboxGoldOpt.Selected switch { 0 => 25000, 2 => 500000, _ => 100000 };
        _launchConfig.FogMode = _sandboxFogOpt.Selected == 1 ? FogMode.LosFog : FogMode.NoFog;
        _launchConfig.FogEnabled = _launchConfig.FogMode != FogMode.NoFog;
        _launchConfig.TeamUnitCap = Math.Max(2000, _settings.TeamUnitCapSinglePlayer);

        bool aiEnabled = _sandboxAiChk.ButtonPressed;
        for (int i = 0; i < 20; i++)
        {
            _launchConfig.Slots[i].IsOccupied = i == 0 || (aiEnabled && i == 1);
            _launchConfig.Slots[i].IsAi = i != 0 && aiEnabled;
            _launchConfig.Slots[i].IsSpectator = false;
            _launchConfig.Slots[i].Alliance = i;
        }
        StartMatchRequested?.Invoke(_launchConfig);
    }

    private void StepSeed(int delta, int presetIdx, Label nameLbl, TextureRect thumb)
    {
        _selectedMatchSeed = Math.Clamp(_selectedMatchSeed + delta * 101, 1, 9999999);
        RefreshWorldPreview(presetIdx, nameLbl, thumb);
    }

    private void RandomizeSeed(int presetIdx, Label nameLbl, TextureRect thumb)
    {
        _selectedMatchSeed = Random.Shared.Next(1000, 999999);
        RefreshWorldPreview(presetIdx, nameLbl, thumb);
    }

    private void RefreshWorldPreview(int presetIdx, Label nameLbl, TextureRect thumb)
    {
        var preset = WorldSizePresets[Math.Clamp(presetIdx, 0, WorldSizePresets.Length - 1)];
        string seed8 = $"AC{(_selectedMatchSeed & 0xFFFFFF):X6}";
        nameLbl.Text = $"Seed {seed8} (#{_selectedMatchSeed}) · {preset.W}x{preset.H}";

        const int pv = 128;
        RwTmxMap previewMap = OpenWorldGenerator.Generate(pv, pv, _selectedMatchSeed);
        byte[] rgba = new byte[pv * pv * 4];
        for (int i = 0; i < pv * pv; i++)
        {
            TileTerrainFlags tf = previewMap.TerrainGrid[i];
            ref readonly BiomeSpec spec = ref BiomeCatalog.Get(previewMap.BiomeGrid[i]);
            byte r = spec.MinimapR, g = spec.MinimapG, b = spec.MinimapB;
            if ((tf & TileTerrainFlags.Lava) != 0) { r = 228; g = 82; b = 26; }
            else if ((tf & (TileTerrainFlags.Cliff | TileTerrainFlags.LavaCliff)) != 0) { r = (byte)(r * 55 / 100); g = (byte)(g * 55 / 100); b = (byte)(b * 55 / 100); }
            else if ((tf & TileTerrainFlags.Water) != 0 && (tf & TileTerrainFlags.WaterBridge) == 0) { r = 36; g = 88; b = 148; }
            int p = i * 4;
            rgba[p] = r; rgba[p + 1] = g; rgba[p + 2] = b; rgba[p + 3] = 255;
        }
        using var img = Godot.Image.CreateFromData(pv, pv, false, Godot.Image.Format.Rgba8, rgba);
        _previewWorldTex?.Dispose();
        _previewWorldTex = ImageTexture.CreateFromImage(img);
        thumb.Texture = _previewWorldTex;
    }

    private VBoxContainer CreateScrollableCardBody(PanelContainer card, string heading, Color headingColor, int separation)
    {
        var outer = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        outer.AddThemeConstantOverride("separation", 8);
        card.AddChild(outer);

        outer.AddChild(_theme.CreateLabel(heading, 15, headingColor, bold: true));

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        outer.AddChild(scroll);

        var pad = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        pad.AddThemeConstantOverride("margin_right", 6);
        scroll.AddChild(pad);

        var vb = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vb.AddThemeConstantOverride("separation", separation);
        pad.AddChild(vb);
        return vb;
    }

    private OptionButton AddLabeledOption(VBoxContainer parent, string label, string[] items, int defaultIdx)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        parent.AddChild(row);

        var lbl = _theme.CreateLabel(label, 14, AetherTheme.TextPrimary);
        lbl.CustomMinimumSize = new Vector2(160, 0);
        lbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.AddChild(lbl);

        var opt = new OptionButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 34),
            ClipText = true,
            FitToLongestItem = false
        };
        foreach (string it in items) opt.AddItem(it);
        opt.Selected = Math.Clamp(defaultIdx, 0, items.Length - 1);
        row.AddChild(opt);
        return opt;
    }
}
