using System;
using System.Collections.Generic;
using AetherCrown.Map;

namespace AetherCrown.SimCore;

public enum MatchOutcome
{
    Ongoing = 0,
    Victory = 1,
    Defeat = 2
}

public enum WinConditionMode
{
    None = 0,
    AllUnitsAndBuildings = 1,
    AllBuildings = 2,
    MainBuildings = 3,
    CommandCenter = 4,
    NoConstructionOrTech = 5,
    RequiredObjectives = 6
}

public enum TriggerKind
{
    Unknown = 0,
    Objective,
    EventMove,
    EventChangeCredits,
    EventTeamTags,
    EventUnitAdd,
    EventUnitRemove,
    MapText,
    MoveCamera,
    TriggerUnitDetect,
    TriggerTeamTagDetect,
    TriggerBasic,
    WinAlias,
    LoseAlias
}

public sealed class MissionObjective
{
    public string Id { get; init; } = "";
    public string Text { get; set; } = "";
    public int TeamId { get; init; } = 0;
    public bool Completed { get; set; }
    public bool Optional { get; init; }
}

public readonly record struct GlobalBannerMessage(
    string Text,
    string? ColorHex,
    bool Slow);

public readonly record struct MinimapPingEvent(
    float WorldX,
    float WorldY,
    string Kind,
    uint ColorRgba = 0xFFFFFFFFu);

public readonly record struct CameraPanRequest(
    float WorldX,
    float WorldY,
    float? Zoom = null);

public sealed class ActiveMapTextItem
{
    public string Id { get; init; } = "";
    public float WorldX { get; init; }
    public float WorldY { get; init; }
    public float OffsetX { get; init; }
    public float OffsetY { get; init; }
    public string Text { get; set; } = "";
    public string? TextColorHex { get; init; }
    public int TextSize { get; init; } = 18;
    public bool IsArrowStyle { get; init; }
    public bool Visible { get; set; }
}

public sealed class UnitDetectFilter
{
    public int? MinUnits;
    public int? MaxUnits;
    public int TeamId = -999; // -999 = any, -1 = neutral/aggressive check
    public string? UnitType;
    public bool OnlyBuildings;
    public bool OnlyMainBuildings;
    public bool OnlyOnResourcePool;
    public bool OnlyIdle;
    public int OnlyTechLevel = -1;
    public bool OnlyBuilders;
    public bool OnlyEmptyQueue;
    public bool OnlyAttack;
    public bool OnlyAttackAir;
    public bool OnlyIfEmpty;
    public bool IncludeIncomplete;
    public string? OnlyWithTag;
}

public sealed class RuntimeTrigger
{
    public required MapObjectData Data { get; init; }
    public required string Id { get; init; }
    public required TriggerKind Kind { get; init; }
    public int TeamId { get; init; } = -1;

    // Timing in seconds matching Java n.a (r, p, o, q, s)
    public float DelaySec { get; init; }
    public float RepeatDelaySec { get; init; } = -1f;
    public int RepeatCount { get; init; } = -1;
    public float ResetActivationAfterSec { get; init; } = -1f;
    public float WarmupSec { get; init; }

    public bool AllToActivate { get; init; }
    public List<string> ActivatedByIds { get; } = new();
    public List<string> AlsoActivateIds { get; } = new();
    public List<string> DeactivatedByIds { get; } = new();

    public string? GlobalMessage { get; init; }
    public string? GlobalMessageColor { get; init; }
    public bool GlobalMessageSlow { get; init; }
    public bool ShowOnMap { get; init; }
    public string? DebugMessage { get; init; }

    // Sub-condition configs
    public UnitDetectFilter? UnitFilter { get; init; }
    public List<string> RequiredTeamTags { get; } = new();

    // Runtime state matching Java n.a (i, j, k, l, m, n, d, e)
    public bool CurrentlyActive;
    public bool EverActivated;
    public bool DelayStarted;
    public float DelayTimerSec;
    public float WarmupTimerSec;
    public float TimeSinceLastFireSec;
    public float TimeSinceFirstActivateSec;
    public int RemainingRepeats = -1;
    public int LinkedFireCount;
    public readonly HashSet<string> FiredSourceIds = new(StringComparer.OrdinalIgnoreCase);

    public float CenterX => Data.X + Data.Width * 0.5f;
    public float CenterY => Data.Y + Data.Height * 0.5f;
}

public sealed class SurvivalWaveUnitSpec
{
    public string UnitName { get; init; } = "";
    public int Count { get; init; } = 1;
}

public sealed class SurvivalWaveDefinition
{
    public string? DisplayName { get; init; }
    public float DelaySec { get; init; } = 50f;
    public bool NoTimer { get; init; }
    public bool Paused { get; init; }
    public bool TriggerWin { get; init; }
    public bool ClearSpawnPoints { get; init; }
    public bool LockSpawn { get; init; }
    public bool UnlockSpawn { get; init; }
    public List<SurvivalWaveUnitSpec> Units { get; } = new();
}
