using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class TriggerEngine
{
    public void Initialize(RwTmxMap map, SimWorld world)
    {
        Outcome = MatchOutcome.Ongoing;
        MapType = "skirmish";
        WinCondition = WinConditionMode.AllUnitsAndBuildings;
        LoseCondition = WinConditionMode.AllUnitsAndBuildings;
        ShareFogWithAllies = true;
        HasExplicitFogMode = false;
        IntroText = "";
        HasCameraStart = false;
        CameraStartX = 0f;
        CameraStartY = 0f;
        CameraStartZoom = null;
        PendingCameraPan = null;
        TriggeredCount = 0;

        SurvivalAiTeam = 1;
        ResetSurvivalState();

        Objectives.Clear();
        MessageLog.Clear();
        GlobalBanners.Clear();
        RecentPings.Clear();
        ActiveMapTexts.Clear();
        _triggers.Clear();
        _triggerById.Clear();
        _points.Clear();
        _survivalAttackPoints.Clear();
        _pendingUnitSetupObjects.Clear();
        Array.Clear(_hasTeamInfo);

        _triggerPollAccumSec = 0f;
        _winCheckAccumSec = 0f;
        _firstTickPending = true;
        _postSpawnApplied = false;

        ParseMapObjects(map, world);
    }

    private void ParseMapObjects(RwTmxMap map, SimWorld world)
    {
        var rawTriggerObjects = new List<MapObjectData>();
        string? survivalScript = null;
        bool classicWaves = false;
        bool explicitLose = false;

        foreach (MapObjectData obj in map.Objects)
        {
            if (!obj.GroupName.Equals("Triggers", StringComparison.OrdinalIgnoreCase) &&
                !obj.GroupName.Equals("Trigger", StringComparison.OrdinalIgnoreCase))
                continue;

            string objName = obj.Name.Trim();
            string objType = obj.Type.Trim();
            float cx = obj.X + obj.Width * 0.5f;
            float cy = obj.Y + obj.Height * 0.5f;

            if (objName.Equals("map_info", StringComparison.OrdinalIgnoreCase) ||
                objType.Equals("map_info", StringComparison.OrdinalIgnoreCase))
            {
                if (obj.Properties.TryGetValue("type", out var t))
                    MapType = t.Trim().ToLowerInvariant();
                if (obj.Properties.TryGetValue("fog", out var fg))
                {
                    string fgl = fg.Trim().ToLowerInvariant();
                    if (fgl == "none") { world.Fog.Mode = FogMode.NoFog; HasExplicitFogMode = true; }
                    else if (fgl == "basic") { world.Fog.Mode = FogMode.BasicFog; HasExplicitFogMode = true; }
                    else if (fgl is "los" or "map") { world.Fog.Mode = FogMode.LosFog; HasExplicitFogMode = true; }
                }
                if (obj.Properties.TryGetValue("shareFogWithAllies", out var sfa))
                    ShareFogWithAllies = ParseBool(sfa, true);
                if (obj.Properties.TryGetValue("introText", out var intro))
                {
                    IntroText = intro.Replace("\\n", "\n");
                    MessageLog.Add(IntroText);
                    GlobalBanners.Add(new GlobalBannerMessage(IntroText, null, true));
                }
                if (obj.Properties.TryGetValue("winCondition", out var wc))
                    WinCondition = ParseWinCondition(wc);
                if (obj.Properties.TryGetValue("loseCondition", out var lc))
                {
                    LoseCondition = ParseWinCondition(lc);
                    explicitLose = true;
                }
                if (obj.Properties.TryGetValue("survivalWavesClassic", out var swc))
                    classicWaves = ParseBool(swc, false);
                if (obj.Properties.TryGetValue("survivalWaves", out var sw))
                    survivalScript = sw;
                continue;
            }

            if (objName.Equals("camera_start", StringComparison.OrdinalIgnoreCase) ||
                objType.Equals("camera_start", StringComparison.OrdinalIgnoreCase))
            {
                HasCameraStart = true;
                CameraStartX = cx;
                CameraStartY = cy;
                if (obj.Properties.TryGetValue("zoomTo", out var zStr) &&
                    float.TryParse(zStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float zVal))
                    CameraStartZoom = zVal;
                continue;
            }

            if (objType.Equals("point", StringComparison.OrdinalIgnoreCase) ||
                objName.Equals("attack_point", StringComparison.OrdinalIgnoreCase) ||
                objType.Equals("attack_point", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(objName)) _points[objName] = (cx, cy);
                if (objName.Equals("attack_point", StringComparison.OrdinalIgnoreCase) ||
                    objType.Equals("attack_point", StringComparison.OrdinalIgnoreCase))
                    _survivalAttackPoints.Add((cx, cy));
                continue;
            }

            if (objName.StartsWith("team_", StringComparison.OrdinalIgnoreCase) ||
                objType.Equals("team_info", StringComparison.OrdinalIgnoreCase))
            {
                int teamId = TryGetInt(obj.Properties, "team", -1);
                if (teamId >= 0)
                {
                    if ((uint)teamId < EconomyAndBuildSystem.MaxTeams) _hasTeamInfo[teamId] = true;
                    TeamState ts = world.Economy.GetTeam(teamId);
                    if (obj.Properties.TryGetValue("credits", out var crStr) &&
                        double.TryParse(crStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double cr))
                        ts.Credits = cr;
                    if (obj.Properties.TryGetValue("allyGroup", out var agStr) &&
                        int.TryParse(agStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ag))
                        ts.Alliance = ag;
                    if (obj.Properties.ContainsKey("disabledAI") &&
                        ParseBool(obj.Properties["disabledAI"], true))
                        ts.AiDisabled = true;
                    if (obj.Properties.TryGetValue("ai", out var aiVal) &&
                        aiVal.Trim().Equals("survival", StringComparison.OrdinalIgnoreCase))
                        SurvivalAiTeam = teamId;
                }
                continue;
            }

            if (objType.Equals("rotate", StringComparison.OrdinalIgnoreCase) ||
                objType.Equals("fall", StringComparison.OrdinalIgnoreCase) ||
                objType.Equals("set_team", StringComparison.OrdinalIgnoreCase) ||
                objType.Equals("disable_unit_ai", StringComparison.OrdinalIgnoreCase) ||
                objType.Equals("ai_allow_full_use", StringComparison.OrdinalIgnoreCase))
            {
                _pendingUnitSetupObjects.Add(obj);
                continue;
            }

            rawTriggerObjects.Add(obj);
        }

        if (!explicitLose && MapType == "skirmish")
            LoseCondition = WinCondition;

        BuildRuntimeTriggers(rawTriggerObjects);
        InitializeSurvivalSchedule(survivalScript, classicWaves);
    }

    private void BuildRuntimeTriggers(List<MapObjectData> raw)
    {
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (MapObjectData obj in raw)
        {
            string baseId = obj.Properties.TryGetValue("id", out var pid) && !string.IsNullOrWhiteSpace(pid)
                ? pid.Trim()
                : (!string.IsNullOrWhiteSpace(obj.Name) ? obj.Name.Trim() : $"trig_{obj.Id}");

            string uniqueId = baseId;
            int suffix = 1;
            while (!usedIds.Add(uniqueId))
                uniqueId = $"{baseId}_{suffix++}";

            TriggerKind kind = ParseTriggerKind(obj.Type);
            if (kind == TriggerKind.Unknown)
                kind = ParseTriggerKind(obj.Name);
            if (kind == TriggerKind.Unknown)
                continue;

            int teamId = TryGetInt(obj.Properties, "team", -999);
            float delaySec = ParseTimeSeconds(obj.Properties, "delay", 0f);
            float repeatDelaySec = ParseTimeSeconds(obj.Properties, "repeatDelay", -1f);
            int repeatCount = TryGetInt(obj.Properties, "repeatCount", -1);
            float resetAfterSec = ParseTimeSeconds(obj.Properties, "resetActivationAfter", -1f);
            float warmupSec = ParseTimeSeconds(obj.Properties, "warmup", 0f);
            bool allToActivate = TryGetBool(obj.Properties, "allToActivate", false);
            bool showOnMap = TryGetBool(obj.Properties, "showOnMap", false);

            obj.Properties.TryGetValue("globalMessage", out string? gMsg);
            obj.Properties.TryGetValue("globalMessage_textColor", out string? gCol);
            bool gSlow = obj.Properties.TryGetValue("globalMessage_delayPerChar", out string? dpc) &&
                         dpc.Trim().Equals("slow", StringComparison.OrdinalIgnoreCase);
            obj.Properties.TryGetValue("debugMessage", out string? dbgMsg);

            var rt = new RuntimeTrigger
            {
                Data = obj,
                Id = uniqueId,
                Kind = kind,
                TeamId = teamId,
                DelaySec = delaySec,
                RepeatDelaySec = repeatDelaySec,
                RepeatCount = repeatCount,
                RemainingRepeats = repeatCount,
                ResetActivationAfterSec = resetAfterSec,
                WarmupSec = warmupSec,
                AllToActivate = allToActivate,
                GlobalMessage = string.IsNullOrWhiteSpace(gMsg) ? null : gMsg,
                GlobalMessageColor = gCol,
                GlobalMessageSlow = gSlow,
                ShowOnMap = showOnMap,
                DebugMessage = dbgMsg,
                UnitFilter = kind == TriggerKind.TriggerUnitDetect ? ParseUnitFilter(obj, teamId) : null
            };

            AddIdList(obj.Properties, "activatedBy", rt.ActivatedByIds);
            AddIdList(obj.Properties, "whenActivatedIds", rt.ActivatedByIds);
            AddIdList(obj.Properties, "alsoActivate", rt.AlsoActivateIds);
            AddIdList(obj.Properties, "activateIds", rt.AlsoActivateIds);
            AddIdList(obj.Properties, "deactivatedBy", rt.DeactivatedByIds);
            AddIdList(obj.Properties, "teamTag", rt.RequiredTeamTags);

            if (kind == TriggerKind.Objective)
            {
                Objectives.Add(new MissionObjective
                {
                    Id = uniqueId,
                    Text = obj.Properties.TryGetValue("text", out var ot) ? ot : obj.Name,
                    TeamId = teamId >= 0 ? teamId : 0
                });
            }
            else if (kind == TriggerKind.MapText)
            {
                ActiveMapTexts.Add(new ActiveMapTextItem
                {
                    Id = uniqueId,
                    WorldX = obj.X + obj.Width * 0.5f,
                    WorldY = obj.Y + obj.Height * 0.5f,
                    OffsetX = TryGetFloat(obj.Properties, "textOffsetX", 0f),
                    OffsetY = TryGetFloat(obj.Properties, "textOffsetY", 0f),
                    Text = obj.Properties.TryGetValue("text", out var mt) ? mt : obj.Name,
                    TextColorHex = obj.Properties.TryGetValue("textColor", out var mc) ? mc : null,
                    TextSize = TryGetInt(obj.Properties, "textSize", 16),
                    IsArrowStyle = obj.Properties.TryGetValue("style", out var st) && st.Trim().Equals("arrow", StringComparison.OrdinalIgnoreCase),
                    Visible = false
                });
            }

            _triggers.Add(rt);
            _triggerById[uniqueId] = rt;
        }
    }

    private static UnitDetectFilter ParseUnitFilter(MapObjectData obj, int teamId)
    {
        var p = obj.Properties;
        int? maxU = p.ContainsKey("maxUnits") ? TryGetInt(p, "maxUnits", 0) : null;
        int? minU = p.ContainsKey("minUnits") ? TryGetInt(p, "minUnits", maxU.HasValue ? 0 : 1) : (maxU.HasValue ? 0 : 1);
        int filterTeam = TryGetInt(p, "onlyTeam", teamId);

        return new UnitDetectFilter
        {
            MinUnits = minU,
            MaxUnits = maxU,
            TeamId = filterTeam,
            UnitType = p.TryGetValue("unitType", out var ut) ? ut.Trim() : null,
            OnlyBuildings = TryGetBool(p, "onlyBuildings", false) || TryGetBool(p, "onlybuildings", false),
            OnlyMainBuildings = TryGetBool(p, "onlyMainBuildings", false),
            OnlyOnResourcePool = TryGetBool(p, "onlyOnResourcePool", false),
            OnlyIdle = TryGetBool(p, "onlyIdle", false) || TryGetBool(p, "onlyidle", false),
            OnlyTechLevel = TryGetInt(p, "onlyTechLevel", -1),
            OnlyBuilders = TryGetBool(p, "onlyBuilders", false),
            OnlyEmptyQueue = TryGetBool(p, "onlyEmptyQueue", false),
            OnlyAttack = TryGetBool(p, "onlyAttack", false),
            OnlyAttackAir = TryGetBool(p, "onlyAttackAir", false),
            OnlyIfEmpty = TryGetBool(p, "onlyIfEmpty", false),
            IncludeIncomplete = TryGetBool(p, "includeIncomplete", false),
            OnlyWithTag = p.TryGetValue("onlyWithTag", out var owt) ? owt.Trim() : null
        };
    }

    private static TriggerKind ParseTriggerKind(string rawType)
    {
        return rawType.Trim().ToLowerInvariant() switch
        {
            "objective" => TriggerKind.Objective,
            "event_move" or "move" or "attackmove" => TriggerKind.EventMove,
            "event_changecredits" or "changecredits" => TriggerKind.EventChangeCredits,
            "event_teamtags" or "teamtags" => TriggerKind.EventTeamTags,
            "event_unitadd" or "unitadd" => TriggerKind.EventUnitAdd,
            "event_unitremove" or "unitremove" => TriggerKind.EventUnitRemove,
            "maptext" => TriggerKind.MapText,
            "movecamera" or "camera_pan" => TriggerKind.MoveCamera,
            "trigger_unitdetect" or "unitdetect" => TriggerKind.TriggerUnitDetect,
            "trigger_teamtagdetect" or "teamtagdetect" => TriggerKind.TriggerTeamTagDetect,
            "trigger_basic" or "basic" => TriggerKind.TriggerBasic,
            "win" => TriggerKind.WinAlias,
            "lose" => TriggerKind.LoseAlias,
            _ => TriggerKind.Unknown
        };
    }

    private static WinConditionMode ParseWinCondition(string raw)
    {
        return raw.Trim().ToLowerInvariant() switch
        {
            "none" => WinConditionMode.None,
            "allbuildings" => WinConditionMode.AllBuildings,
            "mainbuildings" or "mainbuilings" => WinConditionMode.MainBuildings,
            "commandcenter" => WinConditionMode.CommandCenter,
            "noconstructionortech" => WinConditionMode.NoConstructionOrTech,
            "requiredobjectives" => WinConditionMode.RequiredObjectives,
            _ => WinConditionMode.AllUnitsAndBuildings
        };
    }

    private static float ParseTimeSeconds(Dictionary<string, string> props, string key, float fallbackSec)
    {
        if (!props.TryGetValue(key, out string? v) || string.IsNullOrWhiteSpace(v))
            return fallbackSec;

        string s = v.Trim().ToLowerInvariant();
        double mult = 0.001; // Java n.a.b parses plain integers as ms!
        if (s.EndsWith("ms")) s = s[..^2].Trim();
        else if (s.EndsWith('s')) { s = s[..^1].Trim(); mult = 1.0; }

        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
            return (float)(val * mult);
        return fallbackSec;
    }

    private static void AddIdList(Dictionary<string, string> props, string key, List<string> target)
    {
        if (!props.TryGetValue(key, out string? raw) || string.IsNullOrWhiteSpace(raw)) return;
        foreach (string item in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            target.Add(item);
    }

    private static int TryGetInt(Dictionary<string, string> props, string key, int fallback)
    {
        if (props.TryGetValue(key, out string? v) && int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r))
            return r;
        return fallback;
    }

    private static float TryGetFloat(Dictionary<string, string> props, string key, float fallback)
    {
        if (props.TryGetValue(key, out string? v) && float.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float r))
            return r;
        return fallback;
    }

    private static bool TryGetBool(Dictionary<string, string> props, string key, bool fallback)
        => props.TryGetValue(key, out string? v) ? ParseBool(v, fallback) : fallback;

    private static bool ParseBool(string raw, bool fallback)
    {
        string s = raw.Trim().ToLowerInvariant();
        if (s is "true" or "1" or "") return true;
        if (s is "false" or "0") return false;
        return fallback;
    }
}
