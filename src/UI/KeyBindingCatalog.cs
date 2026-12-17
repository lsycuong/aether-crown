using System;
using System.Collections.Generic;

namespace AetherCrown.UI;

public readonly record struct KeyBindDefinition(
    string IniKey,
    string Category,
    string DisplayName,
    string DefaultPrimary,
    string DefaultAlt);

/// <summary>
/// Full 1:1 port of AetherCrown simulation architecture + aether_settings.ini [keys] table.
/// Handles DEFAULT token resolution, primary/alt comma-pair serialization, and conflict detection.
/// </summary>
public static class KeyBindingCatalog
{
    public static readonly KeyBindDefinition[] All =
    {
        new("camera_up", "Camera", "Camera Up", "W,UP", "NUMPAD8"),
        new("camera_down", "Camera", "Camera Down", "S,DOWN", "NUMPAD2"),
        new("camera_left", "Camera", "Camera Left", "A,LEFT", "NUMPAD4"),
        new("camera_right", "Camera", "Camera Right", "D,RIGHT", "NUMPAD6"),
        new("zoom_in", "Camera", "Zoom In", "PAGEUP", ""),
        new("zoom_out", "Camera", "Zoom Out", "PAGEDOWN", ""),

        new("send_chat", "General", "Send Chat", "ENTER,T", ""),
        new("send_team_chat", "General", "Send Team Chat", "SHIFT+ENTER,Y", ""),
        new("ping_map", "General", "Ping Map", "CTRL+M,CTRL+P", ""),
        new("show_menu", "General", "Show Menu", "ESCAPE,F10", ""),
        new("save_game", "General", "Quick Save", "F5", "CTRL+S"),
        new("quick_load", "General", "Quick Load", "F9", ""),
        new("deselect_units", "General", "Deselect Units", "SPACE", ""),
        new("go_to_notification", "General", "Go To Notification", "CTRL+SPACE", ""),
        new("select_whole_army", "Selection", "Select Whole Army", "CTRL+A", ""),
        new("select_command_center", "Selection", "Select Command Center", "CTRL+C", ""),
        new("cycle_builders", "Selection", "Cycle Builders", "CTRL+B", ""),
        new("cycle_extractors", "Selection", "Cycle Extractors", "CTRL+E", ""),
        new("cycle_upgradable_fabricators", "Selection", "Cycle Upgradable Fabricators", "CTRL+F", ""),
        new("cycle_land_factories", "Selection", "Cycle Land Factories", "CTRL+L", ""),
        new("cycle_air_factories", "Selection", "Cycle Air Factories", "CTRL+K", ""),
        new("next_music_track", "General", "Next Music Track", "CTRL+N", ""),
        new("slower", "Game Speed", "Slower", "MINUS,NUMPADSUBTRACT", ""),
        new("faster", "Game Speed", "Faster", "EQUALS,NUMPADADD", ""),
        new("pause_game", "Game Speed", "Pause Game", "PAUSE,BREAK", ""),

        new("attack_move", "Unit Actions", "Attack Move", "A", ""),
        new("stop", "Unit Actions", "Stop", "S", ""),
        new("guard_unit", "Unit Actions", "Guard Unit", "G", ""),
        new("patrol", "Unit Actions", "Patrol", "P", ""),
        new("reclaim", "Unit Actions", "Reclaim", "R", ""),
        new("action_upgrade", "Unit Actions", "Action - Upgrade", "U", ""),
        new("action_set_rally", "Unit Actions", "Action - Set Rally", "R", ""),

        new("unit_action_1", "Action Slots", "Unit Action 1", "Z", ""),
        new("unit_action_2", "Action Slots", "Unit Action 2", "X", ""),
        new("unit_action_3", "Action Slots", "Unit Action 3", "C", ""),
        new("unit_action_4", "Action Slots", "Unit Action 4", "V", ""),
        new("unit_action_5", "Action Slots", "Unit Action 5", "B", ""),
        new("unit_action_6", "Action Slots", "Unit Action 6", "N", ""),
        new("unit_action_7", "Action Slots", "Unit Action 7", "M", ""),
        new("unit_action_8", "Action Slots", "Unit Action 8", "J", ""),
        new("unit_action_9", "Action Slots", "Unit Action 9", "K", ""),
        new("unit_action_10", "Action Slots", "Unit Action 10", "L", ""),

        new("create_group_1", "Control Groups", "Create Group 1", "CTRL+1", ""),
        new("create_group_2", "Control Groups", "Create Group 2", "CTRL+2", ""),
        new("create_group_3", "Control Groups", "Create Group 3", "CTRL+3", ""),
        new("create_group_4", "Control Groups", "Create Group 4", "CTRL+4", ""),
        new("create_group_5", "Control Groups", "Create Group 5", "CTRL+5", ""),
        new("create_group_6", "Control Groups", "Create Group 6", "CTRL+6", ""),
        new("create_group_7", "Control Groups", "Create Group 7", "CTRL+7", ""),
        new("create_group_8", "Control Groups", "Create Group 8", "CTRL+8", ""),
        new("create_group_9", "Control Groups", "Create Group 9", "CTRL+9", ""),
        new("create_group_10", "Control Groups", "Create Group 10", "CTRL+0", ""),

        new("select_group_1", "Control Groups", "Select Group 1", "1", ""),
        new("select_group_2", "Control Groups", "Select Group 2", "2", ""),
        new("select_group_3", "Control Groups", "Select Group 3", "3", ""),
        new("select_group_4", "Control Groups", "Select Group 4", "4", ""),
        new("select_group_5", "Control Groups", "Select Group 5", "5", ""),
        new("select_group_6", "Control Groups", "Select Group 6", "6", ""),
        new("select_group_7", "Control Groups", "Select Group 7", "7", ""),
        new("select_group_8", "Control Groups", "Select Group 8", "8", ""),
        new("select_group_9", "Control Groups", "Select Group 9", "9", ""),
        new("select_group_10", "Control Groups", "Select Group 10", "0", ""),

        new("add_group_to_selection_1", "Control Groups", "Add Group 1", "SHIFT+1", ""),
        new("add_group_to_selection_2", "Control Groups", "Add Group 2", "SHIFT+2", ""),
        new("add_group_to_selection_3", "Control Groups", "Add Group 3", "SHIFT+3", ""),
        new("add_group_to_selection_4", "Control Groups", "Add Group 4", "SHIFT+4", ""),
        new("add_group_to_selection_5", "Control Groups", "Add Group 5", "SHIFT+5", ""),
        new("add_group_to_selection_6", "Control Groups", "Add Group 6", "SHIFT+6", ""),
        new("add_group_to_selection_7", "Control Groups", "Add Group 7", "SHIFT+7", ""),
        new("add_group_to_selection_8", "Control Groups", "Add Group 8", "SHIFT+8", ""),
        new("add_group_to_selection_9", "Control Groups", "Add Group 9", "SHIFT+9", ""),
        new("add_group_to_selection_10", "Control Groups", "Add Group 10", "SHIFT+0", "")
    };

    private static readonly Dictionary<string, KeyBindDefinition> ByIniKey = BuildIndex();

    private static Dictionary<string, KeyBindDefinition> BuildIndex()
    {
        var d = new Dictionary<string, KeyBindDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in All) d[def.IniKey] = def;
        return d;
    }

    public static (string Primary, string Alt) GetSlotValues(RwGameSettings settings, string iniKey)
    {
        if (!ByIniKey.TryGetValue(iniKey, out var def)) return ("", "");
        if (!settings.KeyBindings.TryGetValue(iniKey, out string? raw) || raw == null)
            return (def.DefaultPrimary, def.DefaultAlt);

        string[] parts = raw.Split(',');
        string p = parts.Length > 0 ? parts[0].Trim() : "";
        string a = parts.Length > 1 ? parts[1].Trim() : "";
        if (p.Equals("DEFAULT", StringComparison.OrdinalIgnoreCase)) p = def.DefaultPrimary;
        if (a.Equals("DEFAULT", StringComparison.OrdinalIgnoreCase)) a = def.DefaultAlt;
        return (p, a);
    }

    public static void SetSlotValue(RwGameSettings settings, string iniKey, bool isAltSlot, string value)
    {
        var (p, a) = GetSlotValues(settings, iniKey);
        if (isAltSlot) a = value.Trim();
        else p = value.Trim();
        settings.KeyBindings[iniKey] = string.IsNullOrEmpty(a) ? p : $"{p},{a}";
    }

    public static string GetEffectiveBindingList(RwGameSettings settings, string iniKey, string? fallbackOverride = null)
    {
        var (p, a) = GetSlotValues(settings, iniKey);
        string combined = string.IsNullOrEmpty(a) ? p : (string.IsNullOrEmpty(p) ? a : $"{p},{a}");
        if (string.IsNullOrWhiteSpace(combined) && !string.IsNullOrWhiteSpace(fallbackOverride))
            return fallbackOverride;
        return combined;
    }

    public static bool Matches(RwGameSettings settings, string iniKey, string pressedKeyToken, bool ctrl, bool shift, bool alt, string? fallbackOverride = null)
    {
        string list = GetEffectiveBindingList(settings, iniKey, fallbackOverride);
        if (string.IsNullOrWhiteSpace(list)) return false;
        return InGameHudLogic.MatchesAnyBinding(list, list, pressedKeyToken, ctrl, shift, alt);
    }

    public static List<string> FindOverlappingKeys(RwGameSettings settings)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var conflicts = new List<string>();
        foreach (var def in All)
        {
            if (def.Category is "Camera" or "Unit Actions") continue;
            var (p, a) = GetSlotValues(settings, def.IniKey);
            foreach (string token in new[] { p, a })
            {
                if (string.IsNullOrWhiteSpace(token)) continue;
                foreach (string part in token.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!InGameHudLogic.TryParseHotkeySpec(part, out var spec)) continue;
                    string norm = $"{(spec.Ctrl ? "CTRL+" : "")}{(spec.Shift ? "SHIFT+" : "")}{(spec.Alt ? "ALT+" : "")}{spec.KeyName}";
                    if (seen.TryGetValue(norm, out string? existing) && !existing.Equals(def.DisplayName, StringComparison.OrdinalIgnoreCase))
                        conflicts.Add($"{norm}: '{existing}' & '{def.DisplayName}'");
                    else
                        seen[norm] = def.DisplayName;
                }
            }
        }
        return conflicts;
    }
}
