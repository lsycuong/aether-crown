using System;
using Godot;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Net;
using AetherCrown.Rendering;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.UI;

/// <summary>
/// Project AETHER CROWN In-Game HUD (PC-First, 9-Slice Pixel Art, 0-alloc Snapshot Bridge):
/// - Top Resource & Era Bar (5 clusters) + 5 Empire Drawer tabs (F6..F10)
/// - Strategic Minimap & 5 Overlay Lenses (bottom-left)
/// - Contextual Selection Bar (bottom-center)
/// - Dispatch Alert Feed (top-right, max 4 non-blocking cards)
/// - 3-Tier Strategic Zoom Atlas Overlay + Pause Menu
/// </summary>
public partial class AetherInGameHud : CanvasLayer
{
    private SimWorld? _world;
    private RwUnitRegistry? _registry;
    private RwMegaAtlas? _atlas;
    private RwCamera? _camera;
    private RwMapRenderer? _mapRenderer;
    private AetherKingdomBrain? _brain;
    private RwGameSettings? _settings;
    private StringsLoader? _strings;
    private AetherUiAtlas _uiAtlas = null!;
    private AetherTheme _theme = null!;

    private int _playerTeamId;
    private float _gameSpeed = 1.0f;
    private bool _paused;
    private bool _isSandboxMode;
    private double _incomeMultiplier = 1.0;

    private float _snapshotAccum;
    private float _minimapAccum;
    private float _dispatchTimerAccum;
    private float _toastTimer;
    private float _perfAccum;
    private long _lastSnapshotTick = -1;

    public UiViewStateSnapshot Snapshot { get; } = new();
    public RwGameSettings? Settings => _settings;
    public int PlayerTeamId => _playerTeamId;
    public bool IsSandboxMode => _isSandboxMode;

    public string? PendingBuildUnitName { get; private set; }
    public int PendingColonyBuildKind { get; private set; } = -1;
    public int PendingColonyBuildSettlementId { get; private set; } = -1;
    public int PendingConvoySourceSid { get; private set; } = -1;
    public OrderType? PendingTargetOrder { get; private set; }
    public bool RallyModeActive { get; private set; }
    public bool UnloadTargetModeActive { get; private set; }
    public bool ReclaimModeActive { get; private set; }
    public bool GuardModeActive { get; private set; }
    public bool PingModeActive { get; private set; }
    public (int OwnerSlot, ActionDef Act)? PendingTargetedAction { get; private set; }
    public int ReplayVisionTeamId { get; set; } = -1;

    public bool IsPauseMenuOpen => _pauseOverlay != null && _pauseOverlay.Visible;
    public bool IsDrawerOpen => Snapshot.ActiveDrawer != EmpireDrawerKind.None;
    public float GameSpeed => (_paused || IsPauseMenuOpen || (_autoPauseOnDrawer && IsDrawerOpen)) ? 0f : _gameSpeed;

    public Func<bool>? HasNextMissionProvider { get; set; }

#pragma warning disable CS0067 // Reserved host-bridge events wired by GameBootstrap
    public event Action? ReturnToMainMenuPauseRequested;
    public event Action? ExitMatchToMenuRequested;
    public event Action? SurrenderRequested;
    public event Action? OpenSettingsRequested;
    public event Action? OpenLoadSaveRequested;
    public event Action? OpenDebugLogRequested;
    public event Action? ReloadUnitsRequested;
    public event Action? QuickSaveRequested;
    public event Action? QuickLoadRequested;
    public event Action<string>? NamedSaveRequested;
    public event Action<ReplayCommandKind, float, float, int[], ushort, string, bool>? HudCommandIssued;
    public event Action<string, bool>? InGameChatSubmitted;
#pragma warning restore CS0067

    public void BindSettings(RwGameSettings settings) => _settings = settings;
    public void BindStrings(StringsLoader strings) => _strings = strings;

    private string T(string key, string fallback = "")
        => _strings?.T(key, fallback) ?? (string.IsNullOrEmpty(fallback) ? key : fallback);

    private string Tf(string key, string fallback, params object[] args)
        => _strings?.Tf(key, fallback, args) ?? (args.Length > 0 ? string.Format(fallback, args) : fallback);

    public void RefreshLocalization()
    {
        if (_uiAtlas == null) return;
        _shownCrowns = long.MinValue;
        _shownRations = -1;
        _shownPop = -1;
        _shownHappy = -1;
        _shownEra = -1;
        _shownZoomTier = 0;
        _lastStructHash = int.MinValue;
        _renderedDispatchVersion = uint.MaxValue;
        RefreshTopBarLocalization();
        RefreshQuickGuideLocalization();
        RefreshNpcLocalization();
        RefreshMinimapLocalization();
        RefreshPauseMenuLocalization();
        RefreshSandboxPaletteLocalization();
        RefreshTopBarVisuals();
        RefreshZoomTierUi();
        RefreshSelectionBar();
        RefreshDispatchFeedVisuals();
        if (IsDrawerOpen) RefreshDrawerContents();
    }

    public void InitializeTheme(RwAssetVfs vfs)
    {
        _realmVfs = vfs;
        _uiAtlas = new AetherUiAtlas(vfs);
        _theme = new AetherTheme(_uiAtlas);
        LoadSession12UiTextures(vfs);
        LoadSession13UiTextures(vfs);
        LoadSession15UiTextures(vfs);
        _handPtrTex = LoadPngTex(vfs, "assets/ui/aether_crown/guide_hand_pointer.png");

        BuildAtlasOverlay();
        BuildTopBarAndDrawerTabs();
        BuildDungeonHudStrip();
        BuildMinimapAndLenses();
        BuildSelectionBar();
        BuildDispatchFeed();
        BuildEmpireDrawerShell();
        BuildSandboxPalette();
        BuildPauseAndPerfOverlays();
        BuildObjectiveTrackerAndQuickGuide();
        BuildNpcDialogueBanner();
        BuildMobileAdaptiveControls();
        BuildGuidedPointerOverlay();
        Visible = false;
    }

    public void BindMatch(
        SimWorld world,
        RwUnitRegistry registry,
        RwMegaAtlas atlas,
        RwCamera camera,
        RwMapRenderer mapRenderer,
        AetherKingdomBrain brain,
        int playerTeam = 0,
        bool isSandboxMode = false,
        double incomeMultiplier = 1.0)
    {
        _world = world;
        _registry = registry;
        _world.Economy.BindRegistry(registry);
        _atlas = atlas;
        _camera = camera;
        _mapRenderer = mapRenderer;
        _brain = brain;
        _playerTeamId = playerTeam;
        _isSandboxMode = isSandboxMode;
        _incomeMultiplier = incomeMultiplier;
        _gameSpeed = 1.0f;
        _paused = false;
        ClearPendingBuild();
        ClearTargetedAction();

        Snapshot.ClearDispatches();
        Snapshot.SetActiveDrawer(EmpireDrawerKind.None);
        Snapshot.UpdateCameraZoom(camera.Zoom.X);
        _renderedDispatchVersion = uint.MaxValue;
        _lastStructHash = int.MinValue;
        _lastSnapshotTick = -1;
        _snapshotAccum = 1f;
        _minimapAccum = 1f;

        if (_pauseOverlay != null) _pauseOverlay.Visible = false;
        if (_drawerOverlay != null) _drawerOverlay.Visible = false;
        if (_sandboxQuickBar != null) _sandboxQuickBar.Visible = false;
        if (_sandboxToggleBtn != null) _sandboxToggleBtn.Visible = isSandboxMode;

        _minimap.BakeTerrainPreview(world.CurrentMap);
        _shownObjStep = 255;
        ResetNpcGuideState();
        SyncSnapshotFromSim(0f);
        RefreshTopBarVisuals();
        RefreshObjectiveTrackerVisuals();
        RefreshZoomTierUi();
        RefreshSelectionBar();
        RefreshDispatchFeedVisuals();
        ConfigureMobileAdaptive(MobilePreviewForced);

        bool autoGuide = !isSandboxMode && !SuppressAutoQuickGuide && (_settings == null || !_settings.SkipQuickGuide);
        ToggleQuickGuide(autoGuide);
        Visible = true;
    }

    public void SetPlayerTeam(int teamId)
    {
        _playerTeamId = teamId;
        _lastStructHash = int.MinValue;
    }

    public void TogglePaused()
    {
        _paused = !_paused;
        RefreshTopBarVisuals();
        ShowToast(_paused ? T("hud.toast.paused", "Tactical Pause") : Tf("hud.toast.resumed", "Resumed ({0}x)", $"{_gameSpeed:0.#}"));
    }

    public void AdjustGameSpeed(int direction)
    {
        float[] steps = { 0.5f, 1.0f, 1.5f, 2.0f, 4.0f };
        int cur = 1;
        for (int i = 0; i < steps.Length; i++)
            if (MathF.Abs(steps[i] - _gameSpeed) < 0.08f) { cur = i; break; }
        int next = Math.Clamp(cur + direction, 0, steps.Length - 1);
        _paused = false;
        _gameSpeed = steps[next];
        RefreshTopBarVisuals();
        ShowToast(Tf("hud.toast.speed", "Speed: {0}x", $"{_gameSpeed:0.#}"));
    }

    public void TogglePauseMenu()
    {
        if (IsQuickGuideOpen)
        {
            CloseQuickGuide();
            return;
        }
        if (IsDrawerOpen)
        {
            CloseActiveDrawer();
            return;
        }
        if (_pauseOverlay != null)
            _pauseOverlay.Visible = !_pauseOverlay.Visible;
    }

    public void ClearPendingBuild()
    {
        PendingBuildUnitName = null;
        PendingColonyBuildKind = -1;
        PendingColonyBuildSettlementId = -1;
        PendingConvoySourceSid = -1;
        PendingTargetOrder = OrderType.None;
        RallyModeActive = false;
        UnloadTargetModeActive = false;
        ReclaimModeActive = false;
        GuardModeActive = false;
        PingModeActive = false;
    }

    public void ClearTargetedAction() => PendingTargetedAction = null;
    public void EnterAttackMoveModeShortcut() { ClearPendingBuild(); PendingTargetOrder = OrderType.AttackMove; ShowToast(T("hud.toast.attack_move", "Attack-Move: LMB target")); }
    public void EnterPatrolModeShortcut() { ClearPendingBuild(); PendingTargetOrder = OrderType.Patrol; ShowToast(T("hud.toast.patrol", "Patrol: LMB target")); }
    public void EnterGuardMode() { ClearPendingBuild(); GuardModeActive = true; ShowToast(T("hud.toast.guard", "Guard: LMB friendly unit")); }
    public void EnterReclaimMode() { ClearPendingBuild(); ReclaimModeActive = true; ShowToast(T("hud.toast.reclaim", "Reclaim: LMB tree or unit")); }
    public void EnterRallyMode() { ClearPendingBuild(); RallyModeActive = true; ShowToast(T("hud.toast.rally", "Set Rally: LMB ground")); }
    public void EnterPingMode() { ClearPendingBuild(); PingModeActive = true; ShowToast(T("hud.toast.ping", "Map Ping: LMB map")); }
    public void OnUnloadButtonPressed() { ClearPendingBuild(); UnloadTargetModeActive = true; ShowToast(T("hud.toast.unload", "Unload: LMB drop point")); }

    public int OrderSelectedTransportsUnloadAt(Vector2 worldPos)
    {
        ClearPendingBuild();
        return 0;
    }

    public void ShowToast(string msg)
    {
        if (_toastLbl == null) return;
        _toastLbl.Text = msg;
        _toastTimer = 2.6f;
        _toastPanel.Visible = !IsDrawerOpen && !IsPauseMenuOpen;
    }

    public void ConfigureReplayHud(bool isReplay, long totalTicks) { }
    public void SetDesyncBanner(bool visible, string details) { if (visible) ShowToast($"DESYNC: {details}"); }
    public void ToggleChatPanel(bool? forceVisible = null, bool alliesOnly = false) { }
    public void AppendInGameChat(string sender, string msg, bool alliesOnly) => ShowToast($"{sender}: {msg}");

    public override void _Process(double delta)
    {
        if (!Visible || _world == null || _registry == null) return;
        float dt = (float)delta;
        long perfTs = RwFrameProfiler.BeginScope();
        try
        {
            if (_toastTimer > 0f)
            {
                _toastTimer -= dt;
                if (_toastPanel != null)
                    _toastPanel.Visible = _toastTimer > 0f && !IsDrawerOpen && !IsPauseMenuOpen;
            }

            if (_camera != null)
            {
                StrategicZoomTier prevTier = Snapshot.ZoomTier;
                Snapshot.UpdateCameraZoom(_camera.Zoom.X);
                if (Snapshot.ZoomTier != prevTier)
                    RefreshZoomTierUi();
            }

            _snapshotAccum += dt;
            if (_snapshotAccum >= 0.10f || _world.TickNumber != _lastSnapshotTick && _snapshotAccum >= 0.10f)
            {
                _snapshotAccum = 0f;
                SyncSnapshotFromSim(dt);
                RefreshTopBarVisuals();
                RefreshObjectiveTrackerVisuals();
            }

            StepObjectiveUiPulse(dt);

            _dispatchTimerAccum += dt;
            if (_dispatchTimerAccum >= 0.25f)
            {
                Snapshot.TickDispatches(_dispatchTimerAccum);
                _dispatchTimerAccum = 0f;
                if (Snapshot.DispatchVersion != _renderedDispatchVersion)
                    RefreshDispatchFeedVisuals();
                else
                    RefreshDispatchCountdowns();
            }

            _minimapAccum += dt;
            if (_minimapAccum >= 0.066f)
            {
                _minimapAccum = 0f;
                _minimap.StepPings(0.066f);
                _minimap.QueueRedraw();
                if (Snapshot.ZoomTier == StrategicZoomTier.EmpireAtlas ||
                    Snapshot.ActiveLens is MapOverlayLens.DiplomacyAndRaces or MapOverlayLens.SeasonAndDisaster)
                    _atlasOverlay.QueueRedraw();
            }

            RefreshSelectionBar();
            StepNpcDialogue(dt);
            StepGuidedPointer(dt);
            RefreshDungeonHudStrip();
            UpdatePerfOverlay(dt);
        }
        finally
        {
            RwFrameProfiler.EndScope(PerfScope.Hud, perfTs);
        }
    }

    private void SyncSnapshotFromSim(float _)
    {
        if (_world == null) return;
        _lastSnapshotTick = _world.TickNumber;
        TeamState team = _world.Economy.GetTeam(_playerTeamId);
        Snapshot.Crowns = (int)Math.Floor(team.Credits);
        _world.Colony.SyncToUiSnapshot(Snapshot, _playerTeamId);
        _world.Commanders.SyncToUiSnapshot(Snapshot, _playerTeamId);
        InGameHudLogic.SyncSelectedActorAndWorldInspector(
            _world,
            _realmCatalog,
            Snapshot,
            Snapshot.SelectedMonsterSlot,
            Snapshot.SelectedNpcSlot);
        if (_brain != null)
        {
            _brain.PlayerTeamId = _playerTeamId;
            _brain.Diplomacy.PlayerTeamId = _playerTeamId;
            if (_camera != null)
            {
                _brain.CameraFocusX = _camera.Position.X;
                _brain.CameraFocusY = _camera.Position.Y;
            }
        }
        Snapshot.EraIndex = _world.Empire.GetTeamEra(_playerTeamId);
        _world.Empire.CountMilestonesForNextEra(_world, _playerTeamId, out byte eraMask);
        Snapshot.EraMilestoneBits = eraMask;
        Snapshot.EraAscendReady = _world.Empire.CanAdvanceEra(_world, _playerTeamId, false, out int _, out int _, out int _);
        Snapshot.PeacefulFallbackReady = _world.Empire.CanAdvanceEra(_world, _playerTeamId, true, out int _, out int _, out int _);
        Snapshot.DayPhase = (byte)_world.Clock.CurrentPhase;
        Snapshot.EclipsePhase = (byte)_world.Ecology.Eclipse.Phase;
        ref readonly var loot = ref _world.Ecology.TeamLoot[_playerTeamId];
        Snapshot.GloryTokens = loot.GloryTokens;
        Snapshot.RelicCores = loot.CrystalCores;
        Snapshot.RelicShards = loot.RelicShards;

        ref readonly var ef = ref _world.Empire.ErasAndFaith[_playerTeamId];
        Snapshot.Faith = ef.Faith;
        Snapshot.PatronDeityId = ef.PatronDeityId;
        Snapshot.MiracleCooldownSec = ef.GlobalMiracleCdTicks / 30f;
        int totalEggs = 0;
        for (int e = 0; e < SimCore.Empire.EmpireCatalogs.MaxBeasts; e++)
            totalEggs += ef.GetEggCount(e);
        Snapshot.TotalEggs = totalEggs;

        byte incCount = 0;
        int incBase = _playerTeamId * SimCore.Empire.EmpireProgressionSystem.IncubatorsPerTeam;
        for (int k = 0; k < SimCore.Empire.EmpireProgressionSystem.IncubatorsPerTeam; k++)
            if (_world.Empire.Incubators[incBase + k].Active != 0) incCount++;
        Snapshot.IncubationActiveCount = incCount;

        byte rebCount = 0;
        int bstBase = _playerTeamId * SimCore.Empire.EmpireProgressionSystem.BeastsPerTeam;
        for (int k = 0; k < SimCore.Empire.EmpireProgressionSystem.BeastsPerTeam; k++)
        {
            ref readonly var bSlot = ref _world.Empire.TamedBeasts[bstBase + k];
            if (bSlot.Active != 0 && (bSlot.Flags & SimCore.Empire.BeastFlags.RecoveringEgg) != 0)
                rebCount++;
        }
        Snapshot.RebirthEggCount = rebCount;

        ref readonly var mr = ref _world.Empire.Multiracial[_playerTeamId];
        Snapshot.AuxSupplyUsed = (byte)Math.Clamp((int)mr.ActiveAuxSupply, 0, 255);
        Snapshot.AuxSupplyCap = (byte)Math.Clamp(_world.Empire.ComputeMaxAuxSupplyCap(_world, _playerTeamId), 0, 255);
        Snapshot.RaceLawId = (byte)mr.ImperialLaw;
        Snapshot.UnityFestivalActive = (byte)(mr.UnityFestivalCdTicks > 0 ? 1 : 0);

        ref readonly var fs = ref _world.Empire.ForgeStates[_playerTeamId];
        Snapshot.Crests = fs.AetherCrests;
        Snapshot.BlueprintCount = (byte)System.Numerics.BitOperations.PopCount(fs.BlueprintUnlockedMask);

        Snapshot.BossActive = false;
        for (int bi = 0; bi < SimCore.Ecology.EcologySystem.MaxBossEncounters; bi++)
        {
            ref readonly var b = ref _world.Ecology.Bosses[bi];
            if (b.Active == 0 || !_world.Store.IsAlive(new UnitHandle(b.BossSlot, b.BossGen))) continue;
            ref readonly var bSpec = ref SimCore.Ecology.EcologyCatalogs.GetBossSpec(b.BossKind);
            Snapshot.BossActive = true;
            Snapshot.BossTitle = $"{bSpec.DisplayName} (P{b.PhaseIndex + 1})";
            Snapshot.BossHpRatio = Math.Clamp(_world.Store.Hp[b.BossSlot] / MathF.Max(1f, _world.Store.MaxHp[b.BossSlot]), 0f, 1f);
            Snapshot.BossShieldRatio = _world.Store.MaxShield[b.BossSlot] > 1f
                ? Math.Clamp(_world.Store.Shield[b.BossSlot] / _world.Store.MaxShield[b.BossSlot], 0f, 1f) : 0f;
            Snapshot.BossWingBreak01 = Math.Clamp(b.WingBreakAccum / 100f, 0f, 1f);
            Snapshot.BossInterrupt01 = b.InterruptRemainingTicks > 0 ? Math.Clamp(b.InterruptRemainingTicks / 90f, 0f, 1f) : 0f;
            Snapshot.BossStaggered = (byte)(b.StaggeredTicks > 0 ? 1 : 0);
            break;
        }

        // Reflect real ManualLock status of selected units
        bool anyManualLock = false;
        UnitStore st = _world.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if ((st.Flags[s] & UnitFlags.Selected) != 0 && (st.ControlLockFlags[s] & (uint)ControlLockFlags.ManualLock) != 0)
            {
                anyManualLock = true;
                break;
            }
        }
        bool citManualLock = Snapshot.SelectedCitizenIdx >= 0 &&
                             Snapshot.SelectedCitizenIdx < _world.Colony.VisualCitizenCount &&
                             _world.Colony.Citizens[Snapshot.SelectedCitizenIdx].Alive != 0 &&
                             _world.Colony.Citizens[Snapshot.SelectedCitizenIdx].ManualLocked != 0;
        Snapshot.SelectionManualLocked = anyManualLock || citManualLock;

        DrainCoreDispatches();
        DrainTitansAndNavalDispatches();
        DrainGovernanceAndTerraDispatches();
        DrainSession14Dispatches();
        DrainSession15Dispatches();

        Snapshot.CampaignChapter = _world.Director.Campaign.CurrentChapter;
        Snapshot.OnboardingStage = _world.Director.Onboarding.StageIndex;
        Snapshot.UnlockedDrawerMask = _world.Director.Onboarding.UnlockedDrawerMask;
        _world.Director.EvaluateActiveObjective(_world);
        Snapshot.ObjectiveStep = _world.Director.ActiveObjectiveStep;
        Snapshot.ObjectiveMask = _world.Director.ActiveObjectiveMask;
        Snapshot.ObjectiveTargetX = _world.Director.ObjectiveTargetX;
        Snapshot.ObjectiveTargetY = _world.Director.ObjectiveTargetY;
        Snapshot.ObjectiveTargetBldIdx = _world.Director.ObjectiveTargetBldIdx;
        Snapshot.ObjectiveNightCountdownSec = MathF.Max(0f, (6750L - _world.TickNumber) / 30f);
        Snapshot.ActiveCrisisTrack = _world.Director.Crisis.CrisisTrack;
        Snapshot.ActiveAscensionTier = _world.Director.ActiveAscensionTier;
        Snapshot.CrisisProgressPct = _world.Director.Crisis.CrisisTrack == 2
            ? _world.Director.Crisis.CoalitionExhaustionPct
            : (byte)Math.Clamp((4 - _world.Director.Crisis.WavesSpawned) * 25, 0, 100);
    }
}
