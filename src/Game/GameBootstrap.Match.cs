using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private void StartMenuBackgroundBattle()
    {
        _inMenuMode = true;
        _hasActiveMatch = false;
        _menuScreens.SetHasActiveMatch(false);
        _inGameHud.Visible = false;
        _menuScreens.ShowTitleScreen();

        RwTmxMap map = OpenWorldGenerator.Generate(OpenWorldGenerator.ShowcaseWidth, OpenWorldGenerator.ShowcaseHeight, matchSeed: 2026, vfs: _vfs, catalog: _realmCatalog);
        _simWorld.Initialize(map, _unitRegistry, startingCredits: 15000, maxScorchMarks: _aiConfig.MaxScorchMarks, fogEnabled: false);
        _simWorld.Colony.BootstrapDefaultColonyWorld(_simWorld, playerTeam: 0, seed: 2026, spawnRivalSettlement: false);
        _simWorld.Commanders.BootstrapDefaultCommanders(_simWorld, playerTeam: 0);
        _simWorld.WorldEcology.UseOriginalBossStats = false;
        _simWorld.WorldEcology.PopulateFromCatalog(_simWorld, _realmCatalog);
        _aiBrain.GlobalPaused = true;
        _aiBrain.Reset(_aiConfig);

        Vector2 focus = FindInitialCameraFocus(map, teamId: 0);
        SpawnShowcaseRealmHeroesAndBattle(focus);
        _weatherRenderer.ManualOverrideTypeId = -1;
        _mapRenderer.LoadMap(map, bakeGpuTextures: true, vfs: _vfs, focusWorldPos: focus);

        _unitRenderer.GhostUnitDef = null;
        _unitRenderer.FilterByFog = false;
        _vfxRenderer.FilterByFog = false;
        _consumedSoundCount = 0;
        _colonyRenderer.BindWorld(_simWorld);
        _unifiedYSortRenderer.BindWorld(_simWorld);
        _unifiedYSortRenderer.FilterByFog = false;
        _unitRenderer.BindWorld(_simWorld);
        _vfxRenderer.BindWorld(_simWorld);
        _camera.SetMapBounds(map.WorldWidth, map.WorldHeight);
        _camera.StartMenuShowcase(focus);
    }

    private void LaunchConfiguredMatch(MatchLaunchConfig cfg)
    {
        FlushActiveReplayToDisk();
        _replaySavedForCurrentMatch = false;
        _localPendingNetCmds.Clear();
        _playbackReplay = null;
        _replayCursor = 0;
        _isReplayMode = false;

        if (!string.IsNullOrEmpty(cfg.ReplayPath) && File.Exists(cfg.ReplayPath))
        {
            _playbackReplay = AcReplayLog.Deserialize(File.ReadAllBytes(cfg.ReplayPath));
            _isReplayMode = true;
            cfg = _playbackReplay.Header.ToLaunchConfig();
        }

        bool isLoadSave = !string.IsNullOrEmpty(cfg.LoadSavePath) && File.Exists(cfg.LoadSavePath);
        _lastLaunchConfig = cfg;
        _inMenuMode = false;
        _hasActiveMatch = true;
        _menuScreens.SetHasActiveMatch(true);
        _menuScreens.HideAll();
        _incomeMultiplier = cfg.IncomeMultiplier;

        int matchSeed = _isReplayMode && _playbackReplay != null
            ? _playbackReplay.Header.MatchSeed
            : (_netSession != null ? _netSession.MatchSeed : (cfg.MatchSeed != 0 ? cfg.MatchSeed : 4242));

        _aiConfig.AllowNukes = cfg.AllowNukes;
        _aiBrain.Initialize(_aiConfig, _unitRegistry, matchSeed);
        _aiBrain.GlobalPaused = false;

        RwTmxMap map;
        RwTmxMap? prevRendererMap = _mapRenderer.CurrentMap;
        int localTeam = 0;
        if (isLoadSave)
        {
            AcSaveGame.LoadFromBytes(File.ReadAllBytes(cfg.LoadSavePath!), _simWorld, _unitRegistry, _tmxLoader, _aiBrain);
            map = _simWorld.CurrentMap!;
            _weatherRenderer.ManualOverrideTypeId = _simWorld.WeatherOverrideTypeId;
            _activeReplayLog = null;
        }
        else
        {
            int w = cfg.WorldWidth >= 128 ? cfg.WorldWidth : OpenWorldGenerator.StandardWidth;
            int h = cfg.WorldHeight >= 128 ? cfg.WorldHeight : OpenWorldGenerator.StandardHeight;
            map = OpenWorldGenerator.Generate(w, h, matchSeed, vfs: _vfs, catalog: _realmCatalog);
            string mapPath = map.FilePath;
            cfg.MapVfsPath = mapPath;

            bool fogOn = cfg.FogEnabled && cfg.FogMode != FogMode.NoFog;
            _simWorld.Initialize(map, _unitRegistry, cfg.StartingCredits, _aiConfig.MaxScorchMarks, fogOn);
            _simWorld.IncomeMultiplier = cfg.IncomeMultiplier;
            _simWorld.MatchSeed = matchSeed;
            if (_simWorld.Pathing.FlowCache != null)
                _simWorld.Pathing.FlowCache.DeterministicSync = cfg.IsMultiplayer || _isReplayMode;
            _simWorld.Triggers.SuspendWinLose = true; // Open-world shell does not end prematurely on empty map
            _simWorld.SharedControl = cfg.SharedControl;
            _simWorld.Economy.TeamUnitCap = cfg.TeamUnitCap > 0 ? cfg.TeamUnitCap : _settings.TeamUnitCapSinglePlayer;
            _simWorld.Fog.Mode = fogOn ? cfg.FogMode : FogMode.NoFog;

            RwTeamColors.ClearOverrides();
            bool hasRival = !cfg.IsSandboxMode || cfg.Slots[1].IsOccupied;
            _simWorld.Colony.BootstrapDefaultColonyWorld(_simWorld, localTeam, matchSeed, spawnRivalSettlement: hasRival);
            _simWorld.Commanders.BootstrapDefaultCommanders(_simWorld, localTeam);
            ApplyStartingCommanderClass(localTeam, cfg.StartingCommanderClass);
            _simWorld.WorldEcology.UseOriginalBossStats = cfg.UseOriginalBossStats;
            _simWorld.WorldEcology.PopulateFromCatalog(_simWorld, _realmCatalog);
            _weatherRenderer.ManualOverrideTypeId = cfg.DefaultWeatherOverride;
            _simWorld.WeatherOverrideTypeId = cfg.DefaultWeatherOverride;

            var mode = cfg.IsSandboxMode ? SimCore.Campaign.GamePlayMode.CreativeSandbox : cfg.PlayMode;
            _simWorld.Director.Reset(
                matchSeed, mode, cfg.AscensionTier, cfg.WinCondition,
                cfg.SeasonPressure, cfg.MonsterDensity, cfg.StartingHouseId);
            _simWorld.Director.PlayerTeamId = localTeam;
            if (cfg.VeteranSkip && !cfg.IsSandboxMode)
                _simWorld.Director.ApplyVeteranSkip(_simWorld, localTeam);
            if (!cfg.IsSandboxMode && cfg.AscensionTier > 0)
                _simWorld.Director.ApplyDynastyVaultLoadout(_simWorld, localTeam, DynastyVaultStore.Load());
            _simWorld.Director.InitializeOnboardingOnMatchStart(_simWorld);
            bool anyAiKingdom = false;
            for (int i = 0; i < 20; i++)
            {
                MatchSlotConfig slot = cfg.Slots[i];
                TeamState team = _simWorld.Economy.GetTeam(i);
                team.Alliance = slot.Alliance;
                team.IsSpectator = slot.IsSpectator;
                bool aiOn = slot.IsOccupied && slot.IsAi && i != localTeam;
                team.IsAi = aiOn;
                team.AiDifficulty = cfg.AiDifficulty;
                if (aiOn)
                {
                    anyAiKingdom = true;
                    _aiBrain.ConfigureKingdom(i, (byte)(i - 1), isAi: true, cfg.AiDifficulty);
                    SpawnStarterKingdomOutpostForSlot(i, map);
                }
                else
                {
                    _aiBrain.SetTeamAi(i, false);
                }
            }
            _aiConfig.EnableLivingDiplomacy = anyAiKingdom;
            if (anyAiKingdom)
                _aiBrain.Diplomacy.SyncWorldMasks(_simWorld);

            if (!_isReplayMode)
                _activeReplayLog = new AcReplayLog { Header = ReplayHeader.FromLaunchConfig(cfg, _simWorld.MatchSeed, ComputeMapVfsHash(mapPath)) };
        }

        _unitRenderer.GhostUnitDef = null;
        _simWorld.Triggers.LocalPlayerTeamId = localTeam;
        bool filterFog = !_isReplayMode && _simWorld.Fog.FogEnabled;
        _unitRenderer.FilterByFog = filterFog;
        _unitRenderer.ViewerAlliance = _simWorld.Economy.GetTeam(localTeam).Alliance;
        _vfxRenderer.FilterByFog = filterFog;
        _vfxRenderer.ViewerAlliance = _simWorld.Economy.GetTeam(localTeam).Alliance;
        _consumedSoundCount = 0;

        _audioManager.ApplyVolumes(_settings.MasterVolume, _settings.GameVolume, _settings.InterfaceVolume, _settings.MusicVolume);
        _camera.KeyboardScrollSpeedMultiplier = _settings.ScrollSpeed;
        _camera.CommandCenterProvider = FindPlayerCommandCenters;
        _unitRenderer.BindSettings(_settings);
        _vfxRenderer.BindSettings(_settings);
        _inGameHud.BindSettings(_settings);
        _colonyRenderer.BindWorld(_simWorld);
        _unifiedYSortRenderer.BindWorld(_simWorld);
        _unifiedYSortRenderer.FilterByFog = filterFog;
        _unifiedYSortRenderer.ViewerAlliance = _simWorld.Economy.GetTeam(localTeam).Alliance;
        _unitRenderer.BindWorld(_simWorld);
        _vfxRenderer.BindWorld(_simWorld);
        _camera.SetMapBounds(map.WorldWidth, map.WorldHeight);

        Vector2 startFocus = FindInitialCameraFocus(map, teamId: localTeam);
        if (!ReferenceEquals(prevRendererMap, map))
            _mapRenderer.LoadMap(map, bakeGpuTextures: true, vfs: _vfs, focusWorldPos: startFocus);
        else
            _mapRenderer.InvalidateFogOverlay();

        _camera.FallbackHomeWorldPos = startFocus;
        _camera.FocusWorldPoint(startFocus, zoom: 1.0f);
        _camera.RecordAlert(startFocus);

        _inGameHud.SuppressAutoQuickGuide = !string.IsNullOrEmpty(_qaCaptureDir);
        _inGameHud.BindMatch(
            _simWorld, _unitRegistry, _megaAtlas, _camera, _mapRenderer, _aiBrain,
            playerTeam: localTeam, isSandboxMode: cfg.IsSandboxMode, incomeMultiplier: _incomeMultiplier);
        _audioManager.BeginMatchMusic(Math.Max(1, map.MapName.GetHashCode() & 0x7FFF));
    }

    private Vector2 FindInitialCameraFocus(RwTmxMap map, int teamId)
    {
        if (_simWorld.Triggers.HasCameraStart)
            return new Vector2(_simWorld.Triggers.CameraStartX, _simWorld.Triggers.CameraStartY);

        var ss = _simWorld.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == teamId)
                return new Vector2(ss.PosX[sid], ss.PosY[sid]);
        }

        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            if (_simWorld.Store.TeamId[s] == teamId)
                return new Vector2(_simWorld.Store.PosX[s], _simWorld.Store.PosY[s]);
        }
        return new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);
    }

    private void SpawnStarterKingdomOutpostForSlot(int teamId, RwTmxMap map)
    {
        int regIdx = Math.Min(Math.Max(1, teamId), Math.Max(0, map.Regions.Count - 1));
        int tx = map.Regions.Count > regIdx ? map.Regions[regIdx].CenterTileX : Math.Clamp(20 + teamId * 24, 12, map.Width - 12);
        int ty = map.Regions.Count > regIdx ? map.Regions[regIdx].CenterTileY : Math.Clamp(20 + (teamId % 3) * 28, 12, map.Height - 12);
        Pathing.PathingWorld.TryFindNearestPassableTile(_simWorld.Pathing.GetLayer(MovementType.Land), tx, ty, 36, out tx, out ty);
        float wx = (tx + 0.5f) * map.TileWidth;
        float wy = (ty + 0.5f) * map.TileHeight;

        if (_unitRegistry.GetUnit("bld_command_citadel") is { } ccDef)
            _simWorld.Economy.SpawnFromDef(_simWorld, ccDef, wx, wy, teamId, builtInstant: true);
        if (_unitRegistry.GetUnit("t1_gatherer") is { } bldDef)
        {
            _simWorld.Economy.SpawnFromDef(_simWorld, bldDef, wx + 46f, wy + 18f, teamId, builtInstant: true);
            _simWorld.Economy.SpawnFromDef(_simWorld, bldDef, wx - 46f, wy + 18f, teamId, builtInstant: true);
        }
        if (_unitRegistry.GetUnit("bld_barracks") is { } barDef)
            _simWorld.Economy.SpawnFromDef(_simWorld, barDef, wx + 75f, wy - 48f, teamId, builtInstant: true);
    }

    private void ApplyStartingCommanderClass(int teamId, byte classId)
    {
        if (classId > 4) return;
        var cs = _simWorld.Commanders.Store;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref readonly var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != teamId || c.UnitSlot < 0) continue;
            int uSlot = c.UnitSlot;
            ref var p = ref _simWorld.Actors.UnitProfiles[uSlot];
            SimCore.Actors.GenderGearResolver.ApplyClassDefaults(_realmCatalog, ref p, (RealmData.ClassId)classId, p.GenderEnum);
            SimCore.Actors.ActorProgressionSystem.SyncAttributesToCurrentLevel(ref p);
            SimCore.Actors.ActorProgressionSystem.AutoAllocateSkills(_realmCatalog, ref p, 100 + uSlot);
            SimCore.Actors.ActorProgressionSystem.ApplyEquipmentProgressionForLevel(_realmCatalog, _simWorld.Actors.GearTiers, ref p, 100 + uSlot, isCitizen: false);
            SimCore.Actors.ActorProgressionSystem.RecomputeStats(ref p, out _);
            break;
        }
    }

    private void SpawnShowcaseRealmHeroesAndBattle(Vector2 focus)
    {
        RwUnitDef? heroDef = _unitRegistry.GetUnit("hum_knight") ?? _unitRegistry.GetUnit("t1_spear");
        if (heroDef == null || _realmCatalog == null || _simWorld.CurrentMap == null) return;

        float bx = focus.X + 90f;
        float by = focus.Y + 40f;
        var wms = _simWorld.WorldEcology.Monsters;
        float bestD2 = 1200f * 1200f;
        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int ms = wms.ActiveSlots[i];
            if (!wms.IsAliveSlot(ms)) continue;
            float dx = wms.PosX[ms] - focus.X;
            float dy = wms.PosY[ms] - focus.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; bx = wms.PosX[ms]; by = wms.PosY[ms]; }
        }

        Span<int> squad = stackalloc int[5];
        int count = 0;
        for (int c = 0; c < 5; c++)
        {
            float sx = Math.Clamp(focus.X - 80f + c * 36f, 40f, _simWorld.CurrentMap.WorldWidth - 40f);
            float sy = Math.Clamp(focus.Y + 48f - (c & 1) * 28f, 40f, _simWorld.CurrentMap.WorldHeight - 40f);
            UnitHandle h = _simWorld.Economy.SpawnFromDef(_simWorld, heroDef, sx, sy, 0, builtInstant: true);
            if (!h.IsValid) continue;

            int s = h.Index;
            squad[count++] = s;
            ref var prof = ref _simWorld.Actors.UnitProfiles[s];
            var gender = (c & 1) == 1 ? RealmData.CharacterGender.Female : RealmData.CharacterGender.Male;
            SimCore.Actors.GenderGearResolver.ApplyClassDefaults(_realmCatalog, ref prof, (RealmData.ClassId)c, gender);
            prof.Level = (byte)(65 + c * 6);
            prof.EnhanceLevel = (byte)(10 + (c % 5));
            prof.WeaponColorIdx = SimCore.Actors.GenderGearResolver.ResolveWeaponColorIndex(_realmCatalog, prof.ClassId, prof.WeaponStyleId, prof.EnhanceLevel);
            if (c == 0 && _realmCatalog.AllDragons.Length > 0)
            { prof.MountKind = (byte)SimCore.Actors.MountCategory.Dragon; prof.MountIndex = 0; }
            else if (c == 2 && _realmCatalog.AllThanThus.Length > 0)
            { prof.MountKind = (byte)SimCore.Actors.MountCategory.ThanThu; prof.MountIndex = 0; }
            else if (_realmCatalog.AllMounts.Length > 0)
            { prof.MountKind = (byte)SimCore.Actors.MountCategory.NormalMount; prof.MountIndex = (sbyte)(c % _realmCatalog.AllMounts.Length); }
            if (_realmCatalog.AllPets.Length > 0)
                prof.PetIndex = (sbyte)(c % _realmCatalog.AllPets.Length);
            prof.SetManualGearLock(true);
            SimCore.Actors.ActorProgressionSystem.SyncAttributesToCurrentLevel(ref prof);
            SimCore.Actors.ActorProgressionSystem.AutoAllocateSkills(_realmCatalog, ref prof, s * 19 + c);
            SimCore.Actors.ActorProgressionSystem.RecomputeStats(ref prof, out int showcaseHp);
            _simWorld.Store.MaxHp[s] = MathF.Max(_simWorld.Store.MaxHp[s], showcaseHp);
            _simWorld.Store.Hp[s] = _simWorld.Store.MaxHp[s];
            _simWorld.Store.MaxSpeed[s] = SimCore.Actors.ActorProgressionSystem.ComputeMountMoveSpeed(_realmCatalog, in prof);
        }
        if (count > 0)
            _simWorld.IssueAttackMoveOrder(squad[..count], bx, by);
    }

    private IReadOnlyList<Vector2> FindPlayerCommandCenters()
    {
        int teamId = _inGameHud != null ? _inGameHud.PlayerTeamId : 0;
        var list = new List<Vector2>();
        UnitStore st = _simWorld.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if (st.TeamId[s] == teamId && (st.Flags[s] & UnitFlags.Dead) == 0 && (st.Flags[s] & UnitFlags.Building) != 0)
                list.Add(new Vector2(st.PosX[s], st.PosY[s]));
        }
        return list;
    }

    private void OpenMainMenuKeepingMatch()
    {
        _inMenuMode = true;
        _inGameHud.Visible = false;
        _menuScreens.SetHasActiveMatch(_hasActiveMatch);
        _menuScreens.ShowTitleScreen();
    }

    private void ResumeActiveMatchFromMenu()
    {
        if (!_hasActiveMatch) return;
        _inMenuMode = false;
        _menuScreens.HideAll();
        _inGameHud.Visible = true;
    }

    private void ReturnToMainMenuReset()
    {
        FlushActiveReplayToDisk();
        _isReplayMode = false;
        _playbackReplay = null;
        if (_netSession != null) _netSession.InGame = false;
        StartMenuBackgroundBattle();
    }

    private void RunSmokeTest()
    {
        var sw = Stopwatch.StartNew();
        RwTmxMap map = OpenWorldGenerator.Generate(OpenWorldGenerator.StandardWidth, OpenWorldGenerator.StandardHeight, matchSeed: 4242, vfs: _vfs, catalog: _realmCatalog);
        Vector2 startFocus = new(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);
        int chunks = _mapRenderer.LoadMap(map, bakeGpuTextures: true, vfs: _vfs, focusWorldPos: startFocus);
        _simWorld.Initialize(map, _unitRegistry, startingCredits: 8000, maxScorchMarks: _aiConfig.MaxScorchMarks);
        int spawned = _simWorld.SpawnDemoArmy(10000);
        _simWorld.IssueMoveOrderAll(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f, waitForFlowField: true);

        for (int t = 0; t < 20; t++)
            _simWorld.Step(FixedStepDt);

        _unifiedYSortRenderer.BindWorld(_simWorld);
        _unitRenderer.BindWorld(_simWorld);
        _vfxRenderer.BindWorld(_simWorld);
        _inGameHud.SuppressAutoQuickGuide = !string.IsNullOrEmpty(_qaCaptureDir);
        _inGameHud.BindMatch(_simWorld, _unitRegistry, _megaAtlas, _camera, _mapRenderer, _aiBrain, 0, isSandboxMode: true);
        sw.Stop();

        Shader shader = ResourceLoader.Load<Shader>("res://shaders/rw_unit_instanced.gdshader");
        if (shader == null || chunks <= 0 || spawned != 10000 ||
            _unitRenderer.BufferStrideFloats < 12 ||
            _unitRegistry.ParseErrors.Count > 0 ||
            _megaAtlas.PackedUnitCount < 50 ||
            _audioManager.LoadedSfxCount < 20 ||
            _strings.KeyCount < 100)
        {
            GD.PushError($"[SMOKE_FAIL] shader={shader != null} chunks={chunks} spawned={spawned} atlas={_megaAtlas.PackedUnitCount}");
            GetTree().Quit(2);
            return;
        }

        GD.Print($"[SMOKE_OK] vfs={_vfs.SourceDescription} map={map.MapName} chunks={chunks} spawned={spawned} totalMs={sw.ElapsedMilliseconds}");
        _simWorld.Dispose();
        _vfs.Dispose();
        GetTree().Quit(0);
    }
}
