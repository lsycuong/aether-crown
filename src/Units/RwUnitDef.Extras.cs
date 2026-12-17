using System;
using System.Collections.Generic;

namespace AetherCrown.Units;

public enum ActionEventType : byte
{
    None = 0,
    Created = 1,
    Destroyed = 2,
    KilledAnyUnit = 3,
    QueuedItemAdded = 4,
    QueueItemAdded = 4,
    QueuedItemCancelled = 5,
    QueueItemCancelled = 5,
    TookDamage = 6,
    CompleteAndActive = 7,
    NewMessage = 8,
    TouchTargetSuccess = 9,
    TransportingNewUnit = 10,
    TransportUnloadedOrRemovedUnit = 11,
    EnteredTransport = 12,
    LeftTransport = 13,
    Deleted = 14,
    QueuedUnitFinished = 15,
    Teleported = 16,
    NewWaypointGivenByPlayer = 17,
    TeamChanged = 18,
    AttachmentRemoved = 19
}

public readonly record struct ActionEventTrigger(ActionEventType EventType, string? WithTag);

public sealed class CanBuildDef
{
    public string Name { get; set; } = "";
    public string TargetUnits { get; set; } = "";
    public float Pos { get; set; }
    public static CanBuildDef Parse(string name, Dictionary<string, string> d) => new()
    {
        Name = name,
        TargetUnits = d.TryGetValue("name", out var n) ? n : "",
        Pos = RwUnitDef.ParseFloat(d, "pos", 0f)
    };
}

public sealed class ResourceDef
{
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string DisplayNameShort { get; set; } = "";
    public bool Hidden { get; set; }
    public bool IsGlobal { get; set; }
    public float Priority { get; set; }
    public string IconImage { get; set; } = "";
    public string EquivalentGlobalResourceForAI { get; set; } = "";

    public static ResourceDef Parse(string name, bool isGlobal, Dictionary<string, string> d) => new()
    {
        Name = name,
        IsGlobal = isGlobal,
        DisplayName = d.TryGetValue("displayName", out var dn) ? dn : name,
        DisplayNameShort = d.TryGetValue("displayNameShort", out var dns) ? dns : (d.TryGetValue("displayName", out var dn2) ? dn2 : name),
        Hidden = RwUnitDef.ParseBool(d, "hidden", false),
        Priority = RwUnitDef.ParseFloat(d, "priority", 0f),
        IconImage = d.TryGetValue("iconImage", out var ii) ? ii : "",
        EquivalentGlobalResourceForAI = d.TryGetValue("equivalentGlobalResourceForAI", out var eq) ? eq : ""
    };
}
