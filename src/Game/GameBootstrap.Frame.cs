using System;
using System.IO;
using System.Linq;
using Godot;
using AetherCrown.IO;
using AetherCrown.Net;
using AetherCrown.SimCore;

namespace AetherCrown;

public partial class GameBootstrap
{
    public override void _Process(double delta)
    {
        if (HasCmdFlag("--smoke-test")) return;
        _audioManager.BeginAudioFrame();

        _netSession?.PollIncoming();
        if (!_inMenuMode) StepTouchHoldTimer((float)delta);

        if (!string.IsNullOrEmpty(_qaCaptureDir))
            StepDesktopQa(delta);
        if (!string.IsNullOrEmpty(_perfQaDir))
            StepPerfQa(delta);

        float speed = _inMenuMode ? 1.0f : _inGameHud.GameSpeed;
        if (speed <= 0f) return;

        _simAccumulator = Math.Min(_simAccumulator + delta * speed, FixedStepDt * 4.0);
        while (_simAccumulator >= FixedStepDt)
        {
            if (!StepSimulationFixedTick(FixedStepDt))
            {
                _simAccumulator = FixedStepDt;
                break;
            }
            _simAccumulator -= FixedStepDt;
        }

        if (!_inMenuMode)
        {
            if (_simWorld.Economy.ClearedTerrainTiles.Count > 0)
            {
                _clearedTileScratch.Clear();
                _simWorld.Economy.DrainClearedTerrainTiles(_clearedTileScratch);
                for (int i = 0; i < _clearedTileScratch.Count; i++)
                    _mapRenderer.RefreshClearedTile(_clearedTileScratch[i].Tx, _clearedTileScratch[i].Ty);
            }

            bool replayObserver = _isReplayMode && _inGameHud.ReplayVisionTeamId < 0;
            int visTeam = _isReplayMode && _inGameHud.ReplayVisionTeamId >= 0
                ? _inGameHud.ReplayVisionTeamId
                : _inGameHud.PlayerTeamId;
            int viewerAlly = _simWorld.Economy.GetTeam(visTeam).Alliance;
            _unitRenderer.FilterByFog = !replayObserver && _simWorld.Fog.FogEnabled;
            _vfxRenderer.FilterByFog = _unitRenderer.FilterByFog;
            _unifiedYSortRenderer.FilterByFog = _unitRenderer.FilterByFog;
            _unitRenderer.ViewerAlliance = viewerAlly;
            _vfxRenderer.ViewerAlliance = viewerAlly;
            _unifiedYSortRenderer.ViewerAlliance = viewerAlly;

            _mapRenderer.UpdateDayNightLighting(_simWorld.Clock);
            var worldTint = new Color(_simWorld.Clock.TintR, _simWorld.Clock.TintG, _simWorld.Clock.TintB, 1f);
            _unitRenderer.Modulate = worldTint;
            _vfxRenderer.Modulate = worldTint;
            _mapRenderer.SyncProps(_simWorld.Props, _simWorld.Clock, _simWorld.Fog, replayObserver ? -1 : viewerAlly, _unitRenderer.FilterByFog);

            if (_simWorld.TickNumber % 6 == 0)
                _mapRenderer.UpdateFogOverlay(_simWorld.Fog, replayObserver ? -1 : viewerAlly);

            if (_simWorld.Triggers.ConsumeCameraPan() is { } pan)
                _camera.FocusWorldPoint(new Vector2(pan.WorldX, pan.WorldY), zoom: pan.Zoom ?? _camera.Zoom.X);

            if (_simWorld.SkillCombat.Vfx.ShakeEventCount > 0)
            {
                Span<SimCore.Combat.RealmCameraShakeEvent> shakes = stackalloc SimCore.Combat.RealmCameraShakeEvent[SimCore.Combat.RealmVfxAndPopupStore.MaxShakeEvents];
                int sc = _simWorld.SkillCombat.Vfx.DrainCameraShakes(shakes);
                Rect2 shakeVis = _camera.GetVisibleWorldRect().Grow(180f);
                for (int si = 0; si < sc; si++)
                {
                    if (shakeVis.HasPoint(new Vector2(shakes[si].WorldX, shakes[si].WorldY)))
                        _camera.TriggerShake(shakes[si].DurationSec, shakes[si].IntensityPx);
                }
            }

            var sounds = _simWorld.Combat.RecentSounds;
            if (sounds.Count < _consumedSoundCount) _consumedSoundCount = 0;
            if (_consumedSoundCount < sounds.Count)
            {
                Rect2 vis = _camera.GetVisibleWorldRect();
                float camZoom = _camera.Zoom.X;
                while (_consumedSoundCount < sounds.Count)
                {
                    SoundEvent ev = sounds[_consumedSoundCount++];
                    _audioManager.PlayWorldSfx(ev.SfxName, ev.X, ev.Y, vis, ev.AlwaysPlay, camZoom);
                    if (ev.SfxName is "nuke_launch" or "nuke_explode" or "warning" or "unit_explode" or "buiding_explode")
                        _camera.RecordAlert(new Vector2(ev.X, ev.Y));
                }
            }
        }

        float renderAlpha = (!_inMenuMode && _inGameHud.GameSpeed <= 0f)
            ? 1f
            : Math.Clamp((float)(_simAccumulator / FixedStepDt), 0f, 1f);
        _simWorld.Colony.CameraFocusX = _camera.Position.X;
        _simWorld.Colony.CameraFocusY = _camera.Position.Y;
        int activeVaultSlot = !_inMenuMode ? _simWorld.Dungeons.FindActiveArenaForTeam(_inGameHud.PlayerTeamId) : -1;
        byte viewArenaId = activeVaultSlot >= 0 ? (byte)(activeVaultSlot + 1) : (byte)0;
        _unitRenderer.ViewArenaId = viewArenaId;
        _colonyRenderer.ViewArenaId = viewArenaId;
        _unifiedYSortRenderer.ViewArenaId = viewArenaId;
        _unifiedYSortRenderer.SelectedCitizenIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
        if (_inMenuMode)
            _unifiedYSortRenderer.FilterByFog = false;
        _mapRenderer.Visible = viewArenaId == 0;
        if (_inMenuMode && _simWorld.CurrentMap != null && _simWorld.CurrentMap.IsContinentWorld)
            _mapRenderer.SyncProps(_simWorld.Props, _simWorld.Clock, null, -1, filterByFog: false);
        _weatherRenderer.UpdateWeather(delta, _simWorld.CurrentMap, _camera, _simWorld.Ecology.Season.CurrentSeason, visibleInWorld: viewArenaId == 0);
        _colonyRenderer.SelectedCitizenIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
        _colonyRenderer.SelectedColonyBuildingIdx = _inGameHud.Snapshot.SelectedColonyBuildingIdx;
        _colonyRenderer.ObjectiveStep = _inGameHud.Snapshot.ObjectiveStep;
        _colonyRenderer.ObjectiveTargetBldIdx = _inGameHud.Snapshot.ObjectiveTargetBldIdx;
        _colonyRenderer.ObjectiveTargetWorldPos = new Vector2(_inGameHud.Snapshot.ObjectiveTargetX, _inGameHud.Snapshot.ObjectiveTargetY);
        _unitRenderer.SelectedWaygateIdx = _inGameHud.Snapshot.SelectedWaygateIdx;
        _unitRenderer.SelectedTerraStructIdx = _inGameHud.Snapshot.SelectedTerraStructIdx;
        long colSyncTs = RwFrameProfiler.BeginScope();
        _colonyRenderer.SyncFromSim(renderAlpha, (float)delta);
        if (_unifiedYSortRenderer.IsActive)
            _unifiedYSortRenderer.SyncFromSim(renderAlpha);
        RwFrameProfiler.EndScope(PerfScope.MeshSync, colSyncTs);
        _vfxRenderer.RenderAlpha = renderAlpha;
        _unitRenderer.SyncFromSim(updateGpuBuffer: true, renderAlpha: renderAlpha, renderDelta: (float)delta);

        bool underAttack = !_inMenuMode && _simWorld.Combat.IsTeamUnderAttack(_inGameHud.PlayerTeamId, _simWorld.TickNumber);
        byte eraIdx = _simWorld.Empire.GetTeamEra(_inGameHud.PlayerTeamId);
        bool isFest = !_inMenuMode && _camera.Zoom.X >= 1.15f && _simWorld.Colony.Settlements.Active[0] && _simWorld.Colony.Settlements.FestivalTimerSec[0] > 0f;
        bool isEclipse = !_inMenuMode && (_simWorld.Ecology.IsBloodDuskOrActive || _simWorld.Director.Crisis.PhaseIndex is >= 1 and <= 4);
        _audioManager.StepDynamicMusic((float)delta, !_inMenuMode, _simWorld.Combat.CombatIntensity, underAttack, eraIdx, isFest, isEclipse);
        RwFrameProfiler.MarkFrameEnd();
    }

    public override void _ExitTree()
    {
        _netSession?.Dispose();
        _simWorld.Dispose();
        _vfs.Dispose();
    }

    private static RwAssetVfs ResolveVfs()
    {
        string[] allArgs = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).ToArray();
        for (int i = 0; i + 1 < allArgs.Length; i++)
        {
            if (string.Equals(allArgs[i], "--pack-path", StringComparison.OrdinalIgnoreCase) && File.Exists(allArgs[i + 1]))
            {
                return RwAssetVfs.OpenFromPack(allArgs[i + 1]);
            }
        }

        string exeDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? "";
        string projRoot = ProjectSettings.GlobalizePath("res://");
        return RwAssetVfs.AutoDetect(exeDir, AppContext.BaseDirectory, projRoot, System.Environment.CurrentDirectory);
    }

    private static bool HasCmdFlag(string flag)
    {
        foreach (string a in OS.GetCmdlineUserArgs())
            if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (string a in OS.GetCmdlineArgs())
            if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string? GetCmdValue(string prefix)
    {
        foreach (string a in OS.GetCmdlineUserArgs())
            if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return a[prefix.Length..];
        foreach (string a in OS.GetCmdlineArgs())
            if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return a[prefix.Length..];
        return null;
    }
}
