using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class TriggerEngine
{
    public MatchOutcome Outcome { get; private set; } = MatchOutcome.Ongoing;
    public int LocalPlayerTeamId { get; set; }
    public bool SuspendWinLose { get; set; }
    public string MapType { get; private set; } = "skirmish";
    public WinConditionMode WinCondition { get; private set; } = WinConditionMode.AllUnitsAndBuildings;
    public WinConditionMode LoseCondition { get; private set; } = WinConditionMode.AllUnitsAndBuildings;
    public bool ShareFogWithAllies { get; private set; } = true;
    public bool HasExplicitFogMode { get; private set; }
    public string IntroText { get; private set; } = "";

    public bool HasCameraStart { get; private set; }
    public float CameraStartX { get; private set; }
    public float CameraStartY { get; private set; }
    public float? CameraStartZoom { get; private set; }
    public CameraPanRequest? PendingCameraPan { get; private set; }

    public int TriggeredCount { get; private set; }
    public int SurvivalAiTeam { get; private set; } = 1;
    public int SurvivalWave { get; private set; }
    public float SurvivalTimerSec { get; private set; }
    public float SurvivalWaveIntervalSec { get; private set; } = 50f;
    public bool SurvivalNoTimer { get; private set; }
    public bool SurvivalIsPaused { get; private set; }
    public string NextWaveName { get; private set; } = "";
    public string NextWaveSummary { get; private set; } = "";

    public List<MissionObjective> Objectives { get; } = new();
    public List<string> MessageLog { get; } = new();
    public List<GlobalBannerMessage> GlobalBanners { get; } = new();
    public List<MinimapPingEvent> RecentPings { get; } = new();
    public List<ActiveMapTextItem> ActiveMapTexts { get; } = new();

    private readonly List<RuntimeTrigger> _triggers = new();
    private readonly Dictionary<string, RuntimeTrigger> _triggerById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (float X, float Y)> _points = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(float X, float Y)> _survivalAttackPoints = new();
    private readonly List<MapObjectData> _pendingUnitSetupObjects = new();
    private readonly bool[] _hasTeamInfo = new bool[EconomyAndBuildSystem.MaxTeams];

    public bool HasTeamInfo(int teamId)
        => (uint)teamId < EconomyAndBuildSystem.MaxTeams && _hasTeamInfo[teamId];

    private float _triggerPollAccumSec;
    private float _winCheckAccumSec;
    private bool _firstTickPending;
    private bool _postSpawnApplied;

    public void ForceVictory(int teamId)
    {
        if (teamId == LocalPlayerTeamId)
            Outcome = MatchOutcome.Victory;
    }

    public CameraPanRequest? ConsumeCameraPan()
    {
        CameraPanRequest? p = PendingCameraPan;
        PendingCameraPan = null;
        return p;
    }

    public void Step(SimWorld world, RwUnitRegistry? registry, float dt)
    {
        if (world.CurrentMap == null) return;

        if (!_postSpawnApplied && world.Store.ActiveCount > 0)
        {
            ApplyPendingUnitObjectModifiers(world);
            _postSpawnApplied = true;
        }

        if (Outcome != MatchOutcome.Ongoing) return;

        // Java n.f.a(int) ticks triggers every 250ms (+ immediate step at match start for delay=0 triggers)
        _triggerPollAccumSec += dt;
        if (_firstTickPending || _triggerPollAccumSec >= 0.25f)
        {
            float stepDelta = _firstTickPending ? MathF.Max(dt, 0.001f) : _triggerPollAccumSec;
            _triggerPollAccumSec = 0f;
            _firstTickPending = false;
            StepTriggers(world, registry, stepDelta);
        }

        // Java n.f.c(float) evaluates neutral capture & win/lose conditions every 1000ms
        _winCheckAccumSec += dt;
        if (_winCheckAccumSec >= 1.0f)
        {
            _winCheckAccumSec -= 1.0f;
            CaptureNeutralUnitsNearPlayer(world);
            EvaluateWinLoseConditions(world);
        }

        if (MapType == "survival" && registry != null)
            StepSurvival(world, registry, dt);
    }

    private void StepTriggers(SimWorld world, RwUnitRegistry? registry, float intervalSec)
    {
        for (int i = 0; i < _triggers.Count; i++)
        {
            RuntimeTrigger tr = _triggers[i];
            if (IsDeactivated(tr)) continue;

            if (tr.ResetActivationAfterSec >= 0f && tr.CurrentlyActive)
            {
                tr.TimeSinceFirstActivateSec += intervalSec;
                if (tr.TimeSinceFirstActivateSec >= tr.ResetActivationAfterSec)
                {
                    tr.CurrentlyActive = false;
                    tr.DelayStarted = false;
                    tr.DelayTimerSec = 0f;
                    tr.TimeSinceFirstActivateSec = 0f;
                }
            }

            bool ready = CheckActivationPrerequisites(tr, world, registry);
            if (!ready)
            {
                tr.CurrentlyActive = false;
                continue;
            }

            if (tr.EverActivated)
            {
                // Repeat handling when repeatDelay >= 0 (Java n.a.d() lines 1134-1215)
                if (tr.RepeatDelaySec < 0f || tr.RemainingRepeats == 0)
                    continue;

                tr.TimeSinceLastFireSec += intervalSec;
                if (tr.TimeSinceLastFireSec < tr.RepeatDelaySec)
                    continue;

                tr.TimeSinceLastFireSec = 0f;
                if (tr.RemainingRepeats > 0) tr.RemainingRepeats--;
                FireTrigger(tr, world, registry);
                continue;
            }

            if (tr.WarmupSec > 0f)
            {
                tr.WarmupTimerSec += intervalSec;
                if (tr.WarmupTimerSec < tr.WarmupSec)
                    continue;
            }

            if (tr.DelaySec > 0f)
            {
                tr.DelayTimerSec += intervalSec;
                if (tr.DelayTimerSec < tr.DelaySec)
                    continue;
            }

            FireTrigger(tr, world, registry);
        }
    }

    private void FireTrigger(RuntimeTrigger tr, SimWorld world, RwUnitRegistry? registry)
    {
        tr.CurrentlyActive = true;
        tr.EverActivated = true;
        tr.TimeSinceLastFireSec = 0f;
        tr.TimeSinceFirstActivateSec = 0f;
        TriggeredCount++;

        if (!string.IsNullOrEmpty(tr.GlobalMessage))
        {
            MessageLog.Add(tr.GlobalMessage);
            GlobalBanners.Add(new GlobalBannerMessage(tr.GlobalMessage, tr.GlobalMessageColor, tr.GlobalMessageSlow));
        }

        if (!string.IsNullOrEmpty(tr.DebugMessage))
            MessageLog.Add("Debug: " + tr.DebugMessage);

        if (tr.ShowOnMap)
            RecentPings.Add(new MinimapPingEvent(tr.CenterX, tr.CenterY, "trigger"));

        // Propagate activation to downstream listeners (`activatedBy` / `alsoActivate`)
        for (int i = 0; i < tr.AlsoActivateIds.Count; i++)
        {
            if (_triggerById.TryGetValue(tr.AlsoActivateIds[i], out var target))
            {
                target.FiredSourceIds.Add(tr.Id);
                target.LinkedFireCount++;
            }
        }
        for (int i = 0; i < _triggers.Count; i++)
        {
            RuntimeTrigger listener = _triggers[i];
            for (int j = 0; j < listener.ActivatedByIds.Count; j++)
            {
                if (string.Equals(listener.ActivatedByIds[j], tr.Id, StringComparison.OrdinalIgnoreCase))
                {
                    listener.FiredSourceIds.Add(tr.Id);
                    listener.LinkedFireCount++;
                }
            }
        }

        switch (tr.Kind)
        {
            case TriggerKind.Objective:
                for (int i = 0; i < Objectives.Count; i++)
                    if (string.Equals(Objectives[i].Id, tr.Id, StringComparison.OrdinalIgnoreCase))
                        Objectives[i].Completed = true;
                break;
            case TriggerKind.EventMove:
                ExecuteMoveTrigger(tr, world, registry);
                break;
            case TriggerKind.EventChangeCredits:
                ExecuteChangeCreditsTrigger(tr, world);
                break;
            case TriggerKind.EventTeamTags:
                ExecuteTeamTagsTrigger(tr, world);
                break;
            case TriggerKind.EventUnitAdd:
                ExecuteUnitAddTrigger(tr, world, registry);
                break;
            case TriggerKind.EventUnitRemove:
                ExecuteUnitRemoveTrigger(tr, world, registry);
                break;
            case TriggerKind.MapText:
                ActivateMapText(tr);
                break;
            case TriggerKind.MoveCamera:
                PendingCameraPan = new CameraPanRequest(tr.CenterX, tr.CenterY);
                break;
            case TriggerKind.WinAlias:
                Outcome = MatchOutcome.Victory;
                break;
            case TriggerKind.LoseAlias:
                Outcome = MatchOutcome.Defeat;
                break;
        }
    }
}
