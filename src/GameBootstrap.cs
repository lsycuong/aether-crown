using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using AetherCrown.AI;
using AetherCrown.Audio;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.Rendering;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

/// <summary>
/// AETHER CROWN Runtime Coordinator:
/// Manages native desktop windowing, zoomed-in MainMenu live battle showcase,
/// Title -> Campaign / Open Conquest / Sandbox -> Load Chronicle -> InGame,
/// Creative Sandbox Palette, 50K SoA SimWorld, 20-Faction AetherKingdomBrain,
/// 3-pass GPU MultiMesh Renderers (Shadow + Hull + Turret), Audio Pool, Fog of War,
/// and automated headless/visual QA verification.
/// </summary>
public partial class GameBootstrap : Node2D
{
    private const float FixedStepDt = 1f / 30f;

    private RwAssetVfs _vfs = null!;
    private RwTmxLoader _tmxLoader = null!;
    private RwUnitRegistry _unitRegistry = null!;
    private StringsLoader _strings = new();
    private RwGameSettings _settings = new();
    private AetherAiConfig _aiConfig = new();
    private AetherKingdomBrain _aiBrain = new();

    private RwMapRenderer _mapRenderer = null!;
    private WorldWeatherRenderer _weatherRenderer = null!;
    private ColonyAndCitizenRenderer _colonyRenderer = null!;
    private UnifiedYSortRenderer _unifiedYSortRenderer = null!;
    private RwUnitBatchRenderer _unitRenderer = null!;
    private RwVfxRenderer _vfxRenderer = null!;
    private RwAudioManager _audioManager = null!;
    private RwCamera _camera = null!;

    private CanvasLayer _menuLayer = null!;
    private AetherMenuScreens _menuScreens = null!;
    private AetherInGameHud _inGameHud = null!;

    private readonly SimWorld _simWorld = new();
    private readonly RwMegaAtlas _megaAtlas = new();
    private RealmMasterCatalog? _realmCatalog;
    private readonly RealmSpriteAtlas _realmAtlas = new();

    public RealmMasterCatalog? RealmCatalog => _realmCatalog;
    public RealmSpriteAtlas RealmAtlas => _realmAtlas;
    private readonly List<int>[] _controlGroups = new List<int>[10];
    private readonly List<(int Tx, int Ty)> _clearedTileScratch = new(16);

    private AcLockstepNet? _netSession;
    private int _consumedSoundCount;

    private double _simAccumulator;
    private bool _draggingBox;
    private Vector2 _dragStartWorld;
    private Vector2 _dragStartScreen;
    private bool _inMenuMode = true;
    private bool _hasActiveMatch;
    private MatchLaunchConfig? _lastLaunchConfig;
    private double _incomeMultiplier = 1.0;

    public override void _Ready()
    {
        for (int i = 0; i < 10; i++) _controlGroups[i] = new List<int>();

        string? exeDir = Path.GetDirectoryName(OS.GetExecutablePath());
        AcUserPaths.Configure(OS.GetUserDataDir(), exeDir);
        AcUserPaths.EnsureDirectories();

        RwSteamPlatform.Instance.Initialize(exeDir);
        _vfs = ResolveVfs();
        _tmxLoader = new RwTmxLoader(_vfs);
        _settings = RwGameSettings.Load(_vfs);
        string? cliLang = GetCmdValue("--lang=");
        if (!string.IsNullOrEmpty(cliLang))
            _settings.Language = cliLang;
        _settings.PlayerName = RwSteamPlatform.Instance.GetPlayerNameFallback(_settings.PlayerName);
        _strings.Load(_vfs, _settings.Language);
        _aiConfig = AetherAiConfig.CreateDefault(_vfs);

        _unitRegistry = new RwUnitRegistry(_vfs);
        _unitRegistry.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);
        _aiBrain.Initialize(_aiConfig, _unitRegistry);
        _megaAtlas.BuildFromRegistry(_vfs, _unitRegistry);
        if (_vfs.Exists("assets/realm_pack/manifest.json"))
        {
            _realmCatalog = RealmMasterCatalog.Load(_vfs);
            _realmAtlas.BuildFromCatalog(_vfs, _realmCatalog);
            _simWorld.BindRealmCatalog(_realmCatalog);
        }

        bool isHeadless = HasCmdFlag("--smoke-test") || DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase);
        if (!isHeadless)
        {
            ConfigureDesktopWindow();
            if (_settings.WindowModeIndex != 0)
                ApplyWindowMode(_settings.WindowModeIndex);
            ApplyFrameRateSettings();
            InitContextCursors();
        }
        ApplyWindowIcon();

        _camera = new RwCamera { Name = "RtsCamera" };
        AddChild(_camera);

        _mapRenderer = new RwMapRenderer { Name = "MapRenderer", UnifiedPropYSortEnabled = true };
        AddChild(_mapRenderer);
        _mapRenderer.BindCamera(_camera);
        _mapRenderer.BindRealmAssets(_vfs, _realmCatalog, _realmAtlas);

        _weatherRenderer = new WorldWeatherRenderer { Name = "WorldWeatherRenderer" };
        AddChild(_weatherRenderer);
        if (_realmCatalog != null)
            _weatherRenderer.BindCatalogAndAtlas(_realmCatalog, _realmAtlas);

        _unifiedYSortRenderer = new UnifiedYSortRenderer { Name = "UnifiedYSortRenderer" };
        AddChild(_unifiedYSortRenderer);
        _unifiedYSortRenderer.BindCamera(_camera);
        _unifiedYSortRenderer.BindWorld(_simWorld);
        _unifiedYSortRenderer.BindWorldPropRenderer(_mapRenderer.WorldPropRenderer);
        if (_realmCatalog != null && _realmAtlas.IsBuilt)
            _unifiedYSortRenderer.BindAssets(_realmCatalog, _realmAtlas);

        bool unifiedActive = _unifiedYSortRenderer.IsActive;
        _colonyRenderer = new ColonyAndCitizenRenderer { Name = "ColonyAndCitizenRenderer" };
        AddChild(_colonyRenderer);
        _colonyRenderer.LoadAssets(_vfs, loadLegacyPropAtlas: !unifiedActive);
        _colonyRenderer.BindCamera(_camera);
        _colonyRenderer.BindWorld(_simWorld);

        _unitRenderer = new RwUnitBatchRenderer { Name = "UnitBatchRenderer" };
        AddChild(_unitRenderer);
        _unitRenderer.BindAtlas(_megaAtlas);
        _unitRenderer.LoadSession12Textures(_vfs);
        _unitRenderer.LoadSession13Textures(_vfs);
        _unitRenderer.BindCamera(_camera);

        if (_mapRenderer.WorldPropRenderer != null)
            _mapRenderer.WorldPropRenderer.UnifiedCharacterPropYSortActive = unifiedActive;
        _colonyRenderer.SkipRealmActors = unifiedActive;
        _unitRenderer.SkipRealmActors = unifiedActive;

        _vfxRenderer = new RwVfxRenderer { Name = "VfxRenderer" };
        AddChild(_vfxRenderer);
        _vfxRenderer.LoadVfxSprites(_vfs);
        _vfxRenderer.BindRegistry(_unitRegistry);
        _vfxRenderer.BindAtlas(_megaAtlas);
        _vfxRenderer.BindCamera(_camera);
        _vfxRenderer.BindSettings(_settings);
        if (_realmCatalog != null && _realmAtlas.IsBuilt)
            _vfxRenderer.BindRealmAssets(_realmCatalog, _realmAtlas);

        _audioManager = new RwAudioManager { Name = "AudioManager" };
        AddChild(_audioManager);
        _audioManager.Initialize(_vfs);
        _audioManager.ApplyVolumes(_settings.MasterVolume, _settings.GameVolume, _settings.InterfaceVolume, _settings.MusicVolume);
        _camera.KeyboardScrollSpeedMultiplier = _settings.ScrollSpeed;

        _menuLayer = new CanvasLayer { Name = "MenuLayer", Layer = 20 };
        AddChild(_menuLayer);

        _menuScreens = new AetherMenuScreens { Name = "AetherMenuScreens" };
        _menuLayer.AddChild(_menuScreens);
        _menuScreens.Initialize(_vfs, _strings, _settings, _unitRegistry, _megaAtlas);
        _menuScreens.StartMatchRequested += LaunchConfiguredMatch;
        _menuScreens.ContinueMatchRequested += ResumeActiveMatchFromMenu;
        _menuScreens.WindowModeChangeRequested += ApplyWindowMode;
        _menuScreens.SettingsSaved += () =>
        {
            _audioManager.ApplyVolumes(_settings.MasterVolume, _settings.GameVolume, _settings.InterfaceVolume, _settings.MusicVolume);
            _camera.KeyboardScrollSpeedMultiplier = _settings.ScrollSpeed;
            ApplyFrameRateSettings();
            _inGameHud.RefreshLocalization();
        };
        _menuScreens.ExitRequested += () => GetTree().Quit(0);

        _inGameHud = new AetherInGameHud { Name = "AetherInGameHud", Layer = 15 };
        AddChild(_inGameHud);
        _inGameHud.BindStrings(_strings);
        _inGameHud.BindSettings(_settings);
        _inGameHud.InitializeTheme(_vfs);
        _inGameHud.BindRealmAssets(_realmCatalog, _realmAtlas);
        _inGameHud.SetWeatherOverrideCallback = typeId =>
        {
            _weatherRenderer.ManualOverrideTypeId = typeId;
            _simWorld.WeatherOverrideTypeId = typeId;
        };
        InitializeNetAndReplayHooks();
        _inGameHud.ReturnToMainMenuPauseRequested += OpenMainMenuKeepingMatch;
        _inGameHud.ExitMatchToMenuRequested += ReturnToMainMenuReset;
        _inGameHud.SurrenderRequested += () =>
        {
            _simWorld.SurrenderTeam(_inGameHud.PlayerTeamId);
            RecordOrQueuePlayerCommand(ReplayCommandKind.Surrender, 0f, 0f, Array.Empty<int>());
        };
        _inGameHud.OpenDebugLogRequested += () =>
        {
            _inMenuMode = true;
            _inGameHud.Visible = false;
            _menuScreens.OpenDebugLogFromMatch();
        };
        _inGameHud.OpenSettingsRequested += () =>
        {
            _inMenuMode = true;
            _inGameHud.Visible = false;
            _menuScreens.OpenSettingsFromMatch();
        };
        _inGameHud.OpenLoadSaveRequested += () =>
        {
            _inMenuMode = true;
            _inGameHud.Visible = false;
            _menuScreens.OpenLoadSaveFromMatch();
        };
        _inGameHud.ReloadUnitsRequested += ReloadUnits;

        if (HasCmdFlag("--smoke-test"))
        {
            RunSmokeTest();
            return;
        }

        if (TryInitPerfQa())
            return;

        string? cliMap = GetCmdValue("--map=");
        if (!string.IsNullOrEmpty(cliMap) && _vfs.Exists(cliMap))
        {
            InitDesktopQaArgs();

            bool isPhase3Qa = HasCmdFlag("--qa-phase3");
            LaunchConfiguredMatch(new MatchLaunchConfig
            {
                MapVfsPath = cliMap,
                FogEnabled = !HasCmdFlag("--nofog"),
                IsSandboxMode = isPhase3Qa,
                StartingCredits = isPhase3Qa ? 100000 : 12000,
                EnableVoidLeviathans = true
            });
            if (isPhase3Qa)
                SetupPhase3QaSandbox();
            else if (HasCmdFlag("--qa-phase4"))
                SetupPhase4QaShowcase();
            else if (HasCmdFlag("--qa-phase10"))
                SetupPhase10QaShowcase();
            return;
        }

        string? qaAetherDir = GetCmdValue("--qa-aether=");
        string? qaWorldDir = GetCmdValue("--qa-world=");
        string? qaSiegeDir = GetCmdValue("--qa-siege=");
        string? qaAiDir = GetCmdValue("--qa-ai=");
        string? qaRigDir = GetCmdValue("--qa-rig=");
        string? qaMonstersDir = GetCmdValue("--qa-monsters=");
        string? qaSession9Dir = GetCmdValue("--qa-session9=");
        string? qaSession10Dir = GetCmdValue("--qa-session10=");
        string? qaSession11Dir = GetCmdValue("--qa-session11=");
        string? qaSession12Dir = GetCmdValue("--qa-session12=");
        string? qaSession13Dir = GetCmdValue("--qa-session13=");
        if (HasCmdFlag("--mobile-preview"))
            _inGameHud.MobilePreviewForced = true;

        string? qaSession17Dir = GetCmdValue("--qa-session17=");
        string? qaSession16Dir = GetCmdValue("--qa-session16=");
        string? qaSession15Dir = GetCmdValue("--qa-session15=");
        string? qaSession14Dir = GetCmdValue("--qa-session14=");
        if (!string.IsNullOrEmpty(qaSession17Dir))
        {
            _qaCaptureDir = qaSession17Dir;
            _qaTag = "session17";
            Directory.CreateDirectory(qaSession17Dir);
        }
        else if (!string.IsNullOrEmpty(qaSession16Dir))
        {
            _qaCaptureDir = qaSession16Dir;
            _qaTag = "session16";
            Directory.CreateDirectory(qaSession16Dir);
        }
        else if (!string.IsNullOrEmpty(qaSession15Dir))
        {
            _qaCaptureDir = qaSession15Dir;
            _qaTag = "session15";
            Directory.CreateDirectory(qaSession15Dir);
        }
        else if (!string.IsNullOrEmpty(qaSession14Dir))
        {
            _qaCaptureDir = qaSession14Dir;
            _qaTag = "session14";
            Directory.CreateDirectory(qaSession14Dir);
        }
        else if (!string.IsNullOrEmpty(qaSession13Dir))
        {
            _qaCaptureDir = qaSession13Dir;
            _qaTag = "session13";
            Directory.CreateDirectory(qaSession13Dir);
        }
        else if (!string.IsNullOrEmpty(qaSession12Dir))
        {
            _qaCaptureDir = qaSession12Dir;
            _qaTag = "session12";
            Directory.CreateDirectory(qaSession12Dir);
        }
        else if (!string.IsNullOrEmpty(qaSession11Dir))
        {
            _qaCaptureDir = qaSession11Dir;
            _qaTag = "session11";
            Directory.CreateDirectory(qaSession11Dir);
        }
        else if (!string.IsNullOrEmpty(qaSession10Dir))
        {
            _qaCaptureDir = qaSession10Dir;
            _qaTag = "session10";
            Directory.CreateDirectory(qaSession10Dir);
        }
        else if (!string.IsNullOrEmpty(qaSession9Dir))
        {
            _qaCaptureDir = qaSession9Dir;
            _qaTag = "session9";
            Directory.CreateDirectory(qaSession9Dir);
        }
        else if (!string.IsNullOrEmpty(qaMonstersDir))
        {
            _qaCaptureDir = qaMonstersDir;
            _qaTag = "monsters";
            Directory.CreateDirectory(qaMonstersDir);
        }
        else if (!string.IsNullOrEmpty(qaRigDir))
        {
            _qaCaptureDir = qaRigDir;
            _qaTag = "rig";
            Directory.CreateDirectory(qaRigDir);
        }
        else if (!string.IsNullOrEmpty(qaAiDir))
        {
            _qaCaptureDir = qaAiDir;
            _qaTag = "ai";
            Directory.CreateDirectory(qaAiDir);
        }
        else if (!string.IsNullOrEmpty(qaSiegeDir))
        {
            _qaCaptureDir = qaSiegeDir;
            _qaTag = "siege";
            Directory.CreateDirectory(qaSiegeDir);
        }
        else if (!string.IsNullOrEmpty(qaWorldDir))
        {
            _qaCaptureDir = qaWorldDir;
            _qaTag = "world";
            Directory.CreateDirectory(qaWorldDir);
        }
        else if (!string.IsNullOrEmpty(qaAetherDir))
        {
            _qaCaptureDir = qaAetherDir;
            _qaTag = "aether";
            Directory.CreateDirectory(qaAetherDir);
        }
        else
        {
            InitDesktopQaArgs();
        }

        StartMenuBackgroundBattle();

        if (HasCmdFlag("--qa-sandbox"))
        {
            LaunchConfiguredMatch(new MatchLaunchConfig
            {
                UseProceduralWorld = true,
                WorldWidth = 2560,
                WorldHeight = 2560,
                MatchSeed = 4242,
                FogEnabled = false,
                FogMode = FogMode.NoFog,
                IsSandboxMode = true,
                StartingCredits = 100000,
                EnableVoidLeviathans = false
            });
        }
    }

    private void ConfigureDesktopWindow()
    {
        DisplayServer.WindowSetTitle("AETHER CROWN");
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, false);
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.ResizeDisabled, false);
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);

        int screen = DisplayServer.WindowGetCurrentScreen();
        Rect2I usable = DisplayServer.ScreenGetUsableRect(screen);
        if (usable.Size.X <= 0 || usable.Size.Y <= 0)
            usable = new Rect2I(0, 0, 1280, 720);

        int maxW = Math.Max(640, (int)(usable.Size.X * 0.85f));
        int maxH = Math.Max(480, (int)(usable.Size.Y * 0.82f));
        int winW = Math.Clamp(1120, 640, maxW);
        int winH = Math.Clamp(680, 480, maxH);

        DisplayServer.WindowSetSize(new Vector2I(winW, winH));
        int posX = usable.Position.X + Math.Max(0, (usable.Size.X - winW) / 2);
        int posY = Math.Max(usable.Position.Y + 38, usable.Position.Y + (usable.Size.Y - winH) / 2);
        DisplayServer.WindowSetPosition(new Vector2I(posX, posY));
    }

    private void ApplyWindowIcon()
    {
        if (_vfs.Exists("assets/ui/aether_crown/aether_crown_crest.png"))
        {
            using var icon = new Godot.Image();
            if (icon.LoadPngFromBuffer(_vfs.ReadAllBytes("assets/ui/aether_crown/aether_crown_crest.png")) == Error.Ok)
            {
                DisplayServer.SetIcon(icon);
                return;
            }
        }
        if (ResourceLoader.Load<Texture2D>("res://icon.png") is { } tex && tex.GetImage() is { } fallbackImg)
            DisplayServer.SetIcon(fallbackImg);
    }

    private void ApplyFrameRateSettings()
    {
        DisplayServer.WindowSetVsyncMode(_settings.RenderVsync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = _settings.FpsLimit;
    }

    private void ApplyWindowMode(int modeIdx)
    {
        switch (modeIdx)
        {
            case 1:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized);
                break;
            case 2:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
                break;
            default:
                ConfigureDesktopWindow();
                break;
        }
    }
}
