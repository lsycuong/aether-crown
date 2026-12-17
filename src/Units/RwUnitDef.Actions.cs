using System;
using System.Collections.Generic;
using System.Globalization;

namespace AetherCrown.Units;

public sealed class ResourceBundle
{
    public float Credits { get; set; }
    public float Energy { get; set; }
    public float Hp { get; set; }
    public float Shield { get; set; }
    public int Ammo { get; set; }
    public uint SetFlags { get; set; }
    public uint UnsetFlags { get; set; }
    public uint HasFlags { get; set; }
    public uint HasMissingFlags { get; set; }
    public Dictionary<string, float>? Custom { get; set; }

    public bool IsEmpty =>
        Credits == 0f && Energy == 0f && Hp == 0f && Shield == 0f && Ammo == 0 &&
        SetFlags == 0u && UnsetFlags == 0u && HasFlags == 0u && HasMissingFlags == 0u &&
        (Custom == null || Custom.Count == 0);

    public static ResourceBundle Parse(string? raw)
    {
        var b = new ResourceBundle();
        if (string.IsNullOrWhiteSpace(raw)) return b;

        string[] parts = raw.Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string part in parts)
        {
            int sep = part.IndexOf('=');
            if (sep < 0) sep = part.IndexOf(':');
            if (sep < 0)
            {
                if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float bare))
                    b.Credits += bare;
                continue;
            }

            string key = part[..sep].Trim();
            string val = part[(sep + 1)..].Trim();

            if (key.Equals("credits", StringComparison.OrdinalIgnoreCase))
            {
                if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) b.Credits += v;
            }
            else if (key.Equals("energy", StringComparison.OrdinalIgnoreCase))
            {
                if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) b.Energy += v;
            }
            else if (key.Equals("hp", StringComparison.OrdinalIgnoreCase))
            {
                if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) b.Hp += v;
            }
            else if (key.Equals("shield", StringComparison.OrdinalIgnoreCase))
            {
                if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) b.Shield += v;
            }
            else if (key.Equals("ammo", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) b.Ammo += v;
            }
            else if (key.Equals("setFlag", StringComparison.OrdinalIgnoreCase))
            {
                b.SetFlags |= ParseFlagMask(val);
            }
            else if (key.Equals("unsetFlag", StringComparison.OrdinalIgnoreCase))
            {
                b.UnsetFlags |= ParseFlagMask(val);
            }
            else if (key.Equals("hasFlag", StringComparison.OrdinalIgnoreCase))
            {
                b.HasFlags |= ParseFlagMask(val);
            }
            else if (key.Equals("hasMissingFlag", StringComparison.OrdinalIgnoreCase))
            {
                b.HasMissingFlags |= ParseFlagMask(val);
            }
            else if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float cv))
            {
                b.Custom ??= new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
                b.Custom[key] = b.Custom.TryGetValue(key, out float prev) ? prev + cv : cv;
            }
        }
        return b;
    }

    public static uint ParseFlagMask(string raw)
    {
        uint mask = 0u;
        foreach (string seg in raw.Split(new[] { ',', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = seg.IndexOf('-');
            if (dash > 0 &&
                int.TryParse(seg[..dash], NumberStyles.Integer, CultureInfo.InvariantCulture, out int lo) &&
                int.TryParse(seg[(dash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hi))
            {
                lo = Math.Clamp(lo, 0, 31);
                hi = Math.Clamp(hi, 0, 31);
                for (int bit = lo; bit <= hi; bit++) mask |= 1u << bit;
            }
            else if (int.TryParse(seg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int single) && single >= 0 && single < 32)
            {
                mask |= 1u << single;
            }
        }
        return mask;
    }
}

public sealed class AttachmentDef
{
    public string Name { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float Height { get; set; }
    public float IdleDir { get; set; }
    public string OnCreateSpawnUnitOf { get; set; } = "";
    public ResourceBundle? OnCreateAddResources { get; set; }
    public bool CanBeAttackedAndDamaged { get; set; } = true;
    public bool IsUnselectable { get; set; } = true;
    public bool LockRotation { get; set; }
    public bool RedirectDamageToParent { get; set; }
    public bool RedirectDamageToParentShieldOnly { get; set; }
    public bool CreateIncompleteIfParentIs { get; set; }
    public bool SetDrawLayerOnTop { get; set; }
    public bool KeepWaypoints { get; set; }
    public bool PrioritizeParentsMainTarget { get; set; }
    public LogicBoolean? ShowAllActionsFrom { get; set; }

    public static AttachmentDef Parse(string name, Dictionary<string, string> d)
    {
        string spawnName = "";
        ResourceBundle? spawnRes = null;
        if (d.TryGetValue("onCreateSpawnUnitOf", out var su) && !string.IsNullOrWhiteSpace(su))
        {
            spawnName = su.Trim();
            int paren = spawnName.IndexOf('(');
            if (paren > 0 && spawnName.EndsWith(')'))
            {
                string inner = spawnName[(paren + 1)..^1];
                spawnName = spawnName[..paren].Trim();
                int idx = inner.IndexOf("addResources=", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    string sub = inner[(idx + 13)..].Trim().Trim('\'', '"');
                    spawnRes = ResourceBundle.Parse(sub);
                }
            }
        }

        return new AttachmentDef
        {
            Name = name,
            X = RwUnitDef.ParseFloat(d, "x"),
            Y = RwUnitDef.ParseFloat(d, "y"),
            Height = RwUnitDef.ParseFloat(d, "height"),
            IdleDir = RwUnitDef.ParseFloat(d, "idleDir"),
            OnCreateSpawnUnitOf = spawnName,
            OnCreateAddResources = spawnRes,
            CanBeAttackedAndDamaged = RwUnitDef.ParseBool(d, "canBeAttackedAndDamaged", true),
            IsUnselectable = RwUnitDef.ParseBool(d, "isUnselectable", true),
            LockRotation = RwUnitDef.ParseBool(d, "lockRotation", false),
            RedirectDamageToParent = RwUnitDef.ParseBool(d, "redirectDamageToParent", false),
            RedirectDamageToParentShieldOnly = RwUnitDef.ParseBool(d, "redirectDamageToParent_shieldOnly", false),
            CreateIncompleteIfParentIs = RwUnitDef.ParseBool(d, "createIncompleteIfParentIs", false),
            SetDrawLayerOnTop = RwUnitDef.ParseBool(d, "setDrawLayerOnTop", false),
            KeepWaypoints = RwUnitDef.ParseBool(d, "keepWaypoints", false),
            PrioritizeParentsMainTarget = RwUnitDef.ParseBool(d, "prioritizeParentsMainTarget", false),
            ShowAllActionsFrom = LogicBoolean.TryParse(d.TryGetValue("showAllActionsFrom", out var sa) ? sa : null)
        };
    }
}

public sealed class ActionDef
{
    public string Name { get; set; } = "";
    public bool IsHidden { get; set; }
    public string Text { get; set; } = "";
    public string TextPostFix { get; set; } = "";
    public string TextAddUnitName { get; set; } = "";
    public string Description { get; set; } = "";
    public string DisplayType { get; set; } = "action";
    public float Pos { get; set; } = -999f;
    public List<string> Tags { get; } = new();
    public string ConvertTo { get; set; } = "";
    public bool ConvertToKeepCurrentTags { get; set; }
    public float SetBuilt { get; set; } = -1f;
    public bool DeleteSelf { get; set; }
    public string SpawnUnits { get; set; } = "";
    public string ProduceUnits { get; set; } = "";
    public string FireTurretXAtGround { get; set; } = "";
    public string FireTurretXAtGroundWithProjectile { get; set; } = "";
    public string FireTurretXAtGroundOnlyOverPassableTileOf { get; set; } = "";
    public float FireTurretXAtGroundOffsetX { get; set; }
    public float FireTurretXAtGroundOffsetY { get; set; }
    public bool HasFireTurretOffset { get; set; }
    public bool HasExplicitPrice { get; set; }
    public float Price { get; set; }
    public ResourceBundle PriceResources { get; set; } = new();
    public ResourceBundle AddResources { get; set; } = new();
    public float AddEnergy { get; set; }
    public string ResourceAmount { get; set; } = "";
    public float? ResourceAmountSetValue { get; set; }
    public float? ResourceAmountMultiplyBy { get; set; }
    public ResourceBundle? TakeResources { get; set; }
    public bool TakeResourcesIncludeParent { get; set; }
    public bool TakeResourcesDiscardCollected { get; set; }
    public bool TakeResourcesDirectTransferStoppingAtZero { get; set; }
    public int TakeResourcesMaxUnits { get; set; } = 1;
    public float TakeResourcesIncludeUnitsWithinRange { get; set; }
    public float BuildSpeedSeconds { get; set; }
    public float BuildSpeedRatePerFrame { get; set; } = 0.01f;
    public bool AllowMultipleInQueue { get; set; } = true;
    public bool CanPlayerCancel { get; set; } = true;
    public bool OnlyOneUnitAtATime { get; set; }
    public bool HighPriorityQueue { get; set; }
    public bool AlwaysSinglePress { get; set; }
    public bool WhenBuildingCannotMove { get; set; }
    public string WhenBuildingTemporarilyConvertTo { get; set; } = "";
    public string WhenBuildingPlayAnimation { get; set; } = "";
    public float? WhenBuildingRotateTo { get; set; }
    public string WhenBuildingTriggerAction { get; set; } = "";
    public float AddActionCooldownTimeSeconds { get; set; }
    public float AddAllActionCooldownsTimeSeconds { get; set; }
    public List<string> AddActionCooldownApplyToActions { get; } = new();
    public string AddActionCooldownApplyToTag { get; set; } = "";
    public bool ClearAllActionCooldowns { get; set; }
    public float TemporarilyAddTagsDurationSeconds { get; set; }
    public string SetUnitMemory { get; set; } = "";
    public string IconImage { get; set; } = "";
    public string? ResolvedIconPath { get; set; }
    public string IconExtraImage { get; set; } = "";
    public string UnitShownInUI { get; set; } = "";
    public LogicBoolean? AutoTrigger { get; set; }
    public List<ActionEventTrigger> AutoTriggerOnEvent { get; } = new();
    public int AutoTriggerOnEventRecursionLimit { get; set; } = 10;
    public LogicBoolean? IsVisible { get; set; }
    public LogicBoolean? IsActive { get; set; }
    public LogicBoolean? IsLocked { get; set; }
    public LogicBoolean? RequireConditional { get; set; }
    public bool ClearAllWaypoints { get; set; }
    public bool ClearActiveWaypoint { get; set; }
    public string AddWaypointType { get; set; } = "";
    public string AddWaypointUnitType { get; set; } = "";
    public string PlaySoundAtUnit { get; set; } = "";
    public string PlaySoundToPlayer { get; set; } = "";
    public string SpawnEffects { get; set; } = "";
    public string SpawnEffectsOnQueue { get; set; } = "";
    public bool ResetToDefaultTags { get; set; }
    public List<string> TemporarilyAddTags { get; } = new();
    public List<string> TemporarilyRemoveTags { get; } = new();
    public string SendMessageTo { get; set; } = "";
    public List<string> SendMessageWithTags { get; } = new();
    public string SendMessageWithData { get; set; } = "";
    public List<string> AlsoTriggerAction { get; } = new();
    public List<string> AlsoQueueAction { get; } = new();
    public List<string> AlsoTriggerOrQueueActionWithTarget { get; } = new();
    public Dictionary<string, string>? SetUnitStats { get; set; }
    public string AttachmentsAddNewUnits { get; set; } = "";
    public int AttachmentsDeleteNumUnits { get; set; }
    public List<string> AttachmentsOnlyOnSlots { get; } = new();
    public bool DisconnectFromParent { get; set; }
    public string AiUse { get; set; } = "";
    public LogicBoolean? AiIsDisabled { get; set; }

    public static ActionDef Parse(string name, bool hidden, Dictionary<string, string> d)
    {
        bool hasPrice = d.TryGetValue("price", out string? rawPrice);
        ResourceBundle priceRes = ResourceBundle.Parse(rawPrice);
        var (rate, secs) = RwUnitDef.ParseBuildSpeed(d, "buildSpeed", hidden ? 50f : 0.01f);

        var act = new ActionDef
        {
            Name = name, IsHidden = hidden,
            Text = d.TryGetValue("text", out var txt) ? txt : name,
            TextPostFix = d.TryGetValue("textPostFix", out var tpf) ? tpf : "",
            TextAddUnitName = d.TryGetValue("textAddUnitName", out var taun) ? taun : "",
            Description = d.TryGetValue("description", out var desc) ? desc : "",
            DisplayType = d.TryGetValue("displayType", out var dt) ? dt.Trim() : "action",
            Pos = RwUnitDef.ParseFloat(d, "pos", -999f),
            ConvertTo = d.TryGetValue("convertTo", out var ct) ? ct.Trim() : "",
            ConvertToKeepCurrentTags = RwUnitDef.ParseBool(d, "convertTo_keepCurrentTags", false),
            SetBuilt = RwUnitDef.ParseFloat(d, "setBuilt", -1f),
            DeleteSelf = RwUnitDef.ParseBool(d, "deleteSelf", false),
            SpawnUnits = d.TryGetValue("spawnUnits", out var su) ? su.Trim() : "",
            ProduceUnits = d.TryGetValue("produceUnits", out var pu) ? pu.Trim() : "",
            FireTurretXAtGround = d.TryGetValue("fireTurretXAtGround", out var ft) ? ft.Trim() : "",
            FireTurretXAtGroundWithProjectile = d.TryGetValue("fireTurretXAtGround_withProjectile", out var ftp) ? ftp.Trim() : "",
            FireTurretXAtGroundOnlyOverPassableTileOf = d.TryGetValue("fireTurretXAtGround_onlyOverPassableTileOf", out var fto) ? fto.Trim() : "",
            HasExplicitPrice = hasPrice, Price = priceRes.Credits, PriceResources = priceRes,
            AddResources = ResourceBundle.Parse(d.TryGetValue("addResources", out var ar) ? ar : null),
            AddEnergy = RwUnitDef.ParseFloat(d, "addEnergy", 0f),
            ResourceAmount = d.TryGetValue("resourceAmount", out var ra) ? ra.Trim() : "",
            ResourceAmountSetValue = d.TryGetValue("resourceAmount_setValue", out var rasv) && float.TryParse(rasv, NumberStyles.Float, CultureInfo.InvariantCulture, out float rsv) ? rsv : null,
            ResourceAmountMultiplyBy = d.TryGetValue("resourceAmount_multiplyBy", out var ramb) && float.TryParse(ramb, NumberStyles.Float, CultureInfo.InvariantCulture, out float rmb) ? rmb : null,
            TakeResources = d.TryGetValue("takeResources", out var tr) ? ResourceBundle.Parse(tr) : null,
            TakeResourcesIncludeParent = RwUnitDef.ParseBool(d, "takeResources_includeParent", false),
            TakeResourcesDiscardCollected = RwUnitDef.ParseBool(d, "takeResources_discardCollected", false),
            TakeResourcesDirectTransferStoppingAtZero = RwUnitDef.ParseBool(d, "takeResources_directTransferStoppingAtZero", false),
            TakeResourcesMaxUnits = RwUnitDef.ParseInt(d, "takeResources_maxUnits", 1),
            TakeResourcesIncludeUnitsWithinRange = RwUnitDef.ParseFloat(d, "takeResources_includeUnitsWithinRange", 0f),
            BuildSpeedRatePerFrame = rate, BuildSpeedSeconds = secs,
            AllowMultipleInQueue = RwUnitDef.ParseBool(d, "allowMultipleInQueue", true),
            CanPlayerCancel = RwUnitDef.ParseBool(d, "canPlayerCancel", true),
            OnlyOneUnitAtATime = RwUnitDef.ParseBool(d, "onlyOneUnitAtATime", false),
            HighPriorityQueue = RwUnitDef.ParseBool(d, "highPriorityQueue", false),
            AlwaysSinglePress = RwUnitDef.ParseBool(d, "alwaysSinglePress", false),
            WhenBuildingCannotMove = RwUnitDef.ParseBool(d, "whenBuilding_cannotMove", false),
            WhenBuildingTemporarilyConvertTo = d.TryGetValue("whenBuilding_temporarilyConvertTo", out var wbt) ? wbt.Trim() : "",
            WhenBuildingPlayAnimation = d.TryGetValue("whenBuilding_playAnimation", out var wbpa) ? wbpa.Trim() : "",
            WhenBuildingRotateTo = d.TryGetValue("whenBuilding_rotateTo", out var wbr) && float.TryParse(wbr, NumberStyles.Float, CultureInfo.InvariantCulture, out float wr) ? wr : null,
            WhenBuildingTriggerAction = d.TryGetValue("whenBuilding_triggerAction", out var wbta) ? wbta.Trim() : "",
            AddActionCooldownTimeSeconds = RwUnitDef.ParseTimeSeconds(d, "addActionCooldownTime", 0f),
            AddAllActionCooldownsTimeSeconds = RwUnitDef.ParseTimeSeconds(d, "addAllActionCooldownsTime", 0f),
            AddActionCooldownApplyToTag = d.TryGetValue("addActionCooldownApplyToTag", out var acat) ? acat.Trim() : "",
            ClearAllActionCooldowns = RwUnitDef.ParseBool(d, "clearAllActionCooldowns", false),
            TemporarilyAddTagsDurationSeconds = RwUnitDef.ParseTimeSeconds(d, "temporarilyAddTags_duration", 0f),
            SetUnitMemory = d.TryGetValue("setUnitMemory", out var sum) ? sum.Trim() : "",
            IconImage = d.TryGetValue("iconImage", out var ii) ? ii.Trim() : "",
            IconExtraImage = d.TryGetValue("iconExtraImage", out var iei) ? iei.Trim() : "",
            UnitShownInUI = d.TryGetValue("unitShownInUI", out var usui) ? usui.Trim() : "",
            AutoTrigger = LogicBoolean.TryParse(d.TryGetValue("autoTrigger", out var at) ? at : null),
            AutoTriggerOnEventRecursionLimit = RwUnitDef.ParseInt(d, "autoTriggerOnEventRecursionLimit", 10),
            IsVisible = LogicBoolean.TryParse(d.TryGetValue("isVisible", out var iv) ? iv : null),
            IsActive = LogicBoolean.TryParse(d.TryGetValue("isActive", out var ia) ? ia : null),
            IsLocked = LogicBoolean.TryParse(d.TryGetValue("isLocked", out var il) ? il : null),
            RequireConditional = LogicBoolean.TryParse(d.TryGetValue("requireConditional", out var rc) ? rc : null),
            ClearAllWaypoints = RwUnitDef.ParseBool(d, "clearAllWaypoints", false),
            ClearActiveWaypoint = RwUnitDef.ParseBool(d, "clearActiveWaypoint", false),
            AddWaypointType = d.TryGetValue("addWaypoint_type", out var awt) ? awt.Trim() : "",
            AddWaypointUnitType = d.TryGetValue("addWaypoint_unitType", out var awut) ? awut.Trim() : "",
            PlaySoundAtUnit = d.TryGetValue("playSoundAtUnit", out var psau) ? psau.Trim() : "",
            PlaySoundToPlayer = d.TryGetValue("playSoundToPlayer", out var pstp) ? pstp.Trim() : "",
            SpawnEffects = d.TryGetValue("spawnEffects", out var se) ? se.Trim() : "",
            SpawnEffectsOnQueue = d.TryGetValue("spawnEffectsOnQueue", out var seq) ? seq.Trim() : "",
            ResetToDefaultTags = RwUnitDef.ParseBool(d, "resetToDefaultTags", false),
            SendMessageTo = d.TryGetValue("sendMessageTo", out var smt) ? smt.Trim() : "",
            SendMessageWithData = d.TryGetValue("sendMessageWithData", out var smwd) ? smwd.Trim() : "",
            AttachmentsAddNewUnits = d.TryGetValue("attachments_addNewUnits", out var aanu) ? aanu.Trim() : "",
            AttachmentsDeleteNumUnits = RwUnitDef.ParseInt(d, "attachments_deleteNumUnits", 0),
            DisconnectFromParent = RwUnitDef.ParseBool(d, "disconnectFromParent", false),
            AiUse = d.TryGetValue("aiUse", out var aiu) ? aiu.Trim() : "",
            AiIsDisabled = LogicBoolean.TryParse(d.TryGetValue("ai_isDisabled", out var aid) ? aid : null)
        };

        if (d.TryGetValue("fireTurretXAtGround_withOffset", out string? rawOff))
        {
            string[] parts = RwIniDocument.SplitCommaList(rawOff);
            if (parts.Length >= 2 &&
                float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float ox) &&
                float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float oy))
            {
                act.FireTurretXAtGroundOffsetX = ox;
                act.FireTurretXAtGroundOffsetY = oy;
                act.HasFireTurretOffset = true;
            }
        }

        if (d.TryGetValue("tags", out var tg)) act.Tags.AddRange(RwIniDocument.SplitCommaList(tg));
        if (d.TryGetValue("addActionCooldownApplyToActions", out var acaa)) act.AddActionCooldownApplyToActions.AddRange(RwIniDocument.SplitCommaList(acaa));
        if (d.TryGetValue("temporarilyAddTags", out var tat)) act.TemporarilyAddTags.AddRange(RwIniDocument.SplitCommaList(tat));
        if (d.TryGetValue("temporarilyRemoveTags", out var trt)) act.TemporarilyRemoveTags.AddRange(RwIniDocument.SplitCommaList(trt));
        if (d.TryGetValue("sendMessageWithTags", out var smwt)) act.SendMessageWithTags.AddRange(RwIniDocument.SplitCommaList(smwt));
        if (d.TryGetValue("alsoTriggerAction", out var ata)) act.AlsoTriggerAction.AddRange(RwIniDocument.SplitCommaList(ata));
        if (d.TryGetValue("alsoQueueAction", out var aqa)) act.AlsoQueueAction.AddRange(RwIniDocument.SplitCommaList(aqa));
        if (d.TryGetValue("alsoTriggerOrQueueActionWithTarget", out var atqt)) act.AlsoTriggerOrQueueActionWithTarget.AddRange(RwIniDocument.SplitCommaList(atqt));
        if (d.TryGetValue("attachments_onlyOnSlots", out var aoos)) act.AttachmentsOnlyOnSlots.AddRange(RwIniDocument.SplitCommaList(aoos));

        if (d.TryGetValue("autoTriggerOnEvent", out var atoe) && !string.IsNullOrWhiteSpace(atoe))
        {
            foreach (string entry in RwIniDocument.SplitCommaList(atoe))
            {
                if (TryParseEventTrigger(entry, out ActionEventTrigger trig))
                    act.AutoTriggerOnEvent.Add(trig);
            }
        }

        if (d.TryGetValue("setUnitStats", out var sus) && !string.IsNullOrWhiteSpace(sus))
        {
            act.SetUnitStats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in SplitTopLevel(sus, ','))
            {
                int eq = entry.IndexOf('=');
                if (eq > 0) act.SetUnitStats[entry[..eq].Trim()] = entry[(eq + 1)..].Trim();
            }
        }
        return act;
    }

    private static List<string> SplitTopLevel(string input, char sep)
    {
        var list = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (c == sep && depth == 0) { list.Add(input[start..i].Trim()); start = i + 1; }
        }
        if (start <= input.Length) list.Add(input[start..].Trim());
        return list;
    }

    private static bool TryParseEventTrigger(string raw, out ActionEventTrigger trigger)
    {
        trigger = default;
        string clean = raw.Trim();
        string? withTag = null;
        int paren = clean.IndexOf('(');
        if (paren > 0 && clean.EndsWith(')'))
        {
            string inner = clean[(paren + 1)..^1];
            clean = clean[..paren].Trim();
            int idx = inner.IndexOf("withTag=", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) withTag = inner[(idx + 8)..].Trim().Trim('\'', '"');
        }
        ActionEventType ev = clean.ToLowerInvariant() switch
        {
            "created" => ActionEventType.Created,
            "destroyed" or "killed" => ActionEventType.Destroyed,
            "killedanyunit" => ActionEventType.KilledAnyUnit,
            "queueditemadded" or "queueitemadded" => ActionEventType.QueueItemAdded,
            "queueditemcancelled" or "queueitemcancelled" => ActionEventType.QueueItemCancelled,
            "queuedunitfinished" => ActionEventType.QueuedUnitFinished,
            "tookdamage" or "takingdamage" => ActionEventType.TookDamage,
            "completeandactive" => ActionEventType.CompleteAndActive,
            "newmessage" => ActionEventType.NewMessage,
            "touchtargetsuccess" => ActionEventType.TouchTargetSuccess,
            "transportingnewunit" => ActionEventType.TransportingNewUnit,
            "transportunloadedorremovedunit" => ActionEventType.TransportUnloadedOrRemovedUnit,
            "enteredtransport" => ActionEventType.EnteredTransport,
            "lefttransport" => ActionEventType.LeftTransport,
            "deleted" => ActionEventType.Deleted,
            "teleported" => ActionEventType.Teleported,
            "newwaypointgivenbyplayer" => ActionEventType.NewWaypointGivenByPlayer,
            "teamchanged" => ActionEventType.TeamChanged,
            "attachmentremoved" => ActionEventType.AttachmentRemoved,
            _ => ActionEventType.None
        };
        if (ev == ActionEventType.None) return false;
        trigger = new ActionEventTrigger(ev, withTag);
        return true;
    }
}
