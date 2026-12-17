using System;
using System.Collections.Generic;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.UI;

public readonly record struct SelectedUnitGroupSummary(
    ushort TypeId,
    string DisplayName,
    int Count,
    int FirstSlot,
    float AvgHpRatio,
    float AvgShieldRatio,
    float AvgEnergyRatio,
    bool HasShield,
    bool HasEnergy);

public readonly record struct UnitTooltipInfo(
    string Title,
    string CostLine,
    string StatsLine,
    string Description,
    string LockReason,
    bool CanAfford,
    bool IsLocked);

public readonly record struct TeamStatsRow(
    int Id,
    string Name,
    int Alliance,
    double Credits,
    float IncomePerSec,
    double ArmyValue,
    double BuildingValue,
    double TotalValue,
    int UnitCount,
    int BuildingCount,
    int Kills,
    int Losses,
    float ShareRatio);

public readonly record struct RwHotkeySpec(string KeyName, bool Ctrl, bool Shift, bool Alt);

public enum RwContextCursorKind : byte
{
    Normal = 0,
    Attack = 1,
    RepairOrBuild = 2,
    LoadTransport = 3,
    Invalid = 4
}

/// <summary>
/// Pure C# HUD helpers matching InterfaceEngine (f.a / f.g / g.a / ac):
/// mouseOrders/mousePlacement, Shift/Ctrl batch queue counts, rich tooltips,
/// grouped selection cards, team stats/income scoreboard, and preferences [keys] matching.
/// </summary>
public static partial class InGameHudLogic
{
    public static int GetEffectiveMouseOrders(int setting) => setting == 2 ? 2 : 1;

    public static int GetEffectiveMousePlacement(int setting) => setting == 2 ? 2 : 1;

    public static int ResolveBatchQueueCount(bool shiftHeld, bool ctrlHeld)
    {
        if (ctrlHeld) return 10;
        if (shiftHeld) return 5;
        return 1;
    }

    public static List<SelectedUnitGroupSummary> BuildSelectedSelectionSummary(
        SimWorld world,
        RwUnitRegistry registry,
        int maxIndividualCards = 24,
        bool forceGroupByType = false)
    {
        UnitStore store = world.Store;
        var selectedSlots = new List<int>(64);
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.Selected) != 0 && (store.Flags[s] & UnitFlags.Dead) == 0)
                selectedSlots.Add(s);
        }

        var result = new List<SelectedUnitGroupSummary>();
        if (selectedSlots.Count == 0) return result;

        bool grouped = forceGroupByType || selectedSlots.Count > maxIndividualCards;
        if (!grouped)
        {
            foreach (int s in selectedSlots)
            {
                ushort tid = store.TypeId[s];
                RwUnitDef? def = registry.GetUnitById(tid);
                float hpR = store.MaxHp[s] > 0.01f ? Math.Clamp(store.Hp[s] / store.MaxHp[s], 0f, 1f) : 1f;
                bool hasSh = store.MaxShield[s] > 0.01f;
                float shR = hasSh ? Math.Clamp(store.Shield[s] / store.MaxShield[s], 0f, 1f) : 0f;
                bool hasEn = store.MaxEnergy[s] > 0.01f;
                float enR = hasEn ? Math.Clamp(store.Energy[s] / store.MaxEnergy[s], 0f, 1f) : 0f;
                result.Add(new SelectedUnitGroupSummary(
                    tid,
                    def?.Core.DisplayText ?? $"Unit #{tid}",
                    1,
                    s,
                    hpR,
                    shR,
                    enR,
                    hasSh,
                    hasEn));
            }
            return result;
        }

        var byType = new Dictionary<ushort, int>();
        var groups = new List<(ushort Tid, int Count, int FirstSlot, float HpSum, float ShSum, float EnSum, bool HasSh, bool HasEn)>();
        foreach (int s in selectedSlots)
        {
            ushort tid = store.TypeId[s];
            float hpR = store.MaxHp[s] > 0.01f ? Math.Clamp(store.Hp[s] / store.MaxHp[s], 0f, 1f) : 1f;
            bool hasSh = store.MaxShield[s] > 0.01f;
            float shR = hasSh ? Math.Clamp(store.Shield[s] / store.MaxShield[s], 0f, 1f) : 0f;
            bool hasEn = store.MaxEnergy[s] > 0.01f;
            float enR = hasEn ? Math.Clamp(store.Energy[s] / store.MaxEnergy[s], 0f, 1f) : 0f;

            if (byType.TryGetValue(tid, out int idx))
            {
                var g = groups[idx];
                g.Count++;
                g.HpSum += hpR;
                g.ShSum += shR;
                g.EnSum += enR;
                g.HasSh |= hasSh;
                g.HasEn |= hasEn;
                groups[idx] = g;
            }
            else
            {
                byType[tid] = groups.Count;
                groups.Add((tid, 1, s, hpR, shR, enR, hasSh, hasEn));
            }
        }

        foreach (var g in groups)
        {
            RwUnitDef? def = registry.GetUnitById(g.Tid);
            float inv = 1f / g.Count;
            result.Add(new SelectedUnitGroupSummary(
                g.Tid,
                def?.Core.DisplayText ?? $"Unit #{g.Tid}",
                g.Count,
                g.FirstSlot,
                g.HpSum * inv,
                g.ShSum * inv,
                g.EnSum * inv,
                g.HasSh,
                g.HasEn));
        }
        return result;
    }

    public static UnitTooltipInfo BuildUnitTooltip(
        RwUnitDef def,
        RwUnitDef? sourceDef,
        double teamCredits,
        int sourceTechLevel,
        bool unlockAllTech,
        int queuedCount,
        int factoryCount,
        bool isUpgrade)
    {
        float price = isUpgrade && sourceDef != null ? MathF.Max(0f, def.Core.Price - sourceDef.Core.Price) : def.Core.Price;
        if (isUpgrade && price <= 0f) price = def.Core.Price;
        bool canAfford = teamCredits >= price;
        int reqTech = def.Core.TechLevel;
        bool isLocked = !unlockAllTech && reqTech > Math.Max(1, sourceTechLevel) && !isUpgrade && def.Core.IsBuilding == false && sourceDef != null && reqTech > sourceDef.Core.TechLevel;
        if (!unlockAllTech && isUpgrade && def.Core.TechLevel > sourceTechLevel + 1)
            isLocked = false;

        string lockReason = "";
        if (isLocked)
            lockReason = $"Need Tech Level {reqTech}";
        else if (!canAfford)
            lockReason = $"Need ${price:0} (have ${teamCredits:0})";

        float buildSec = def.Core.IsBuilding
            ? (def.Core.BuildSpeed > 0f ? Math.Clamp(1.0f / (def.Core.BuildSpeed * 60f), 1.5f, 45f) : 4f)
            : Math.Clamp(1.0f / Math.Max(0.0001f, def.Core.BuildSpeed * 60f), 1.5f, 60f);
        float factorySpeed = sourceDef != null ? MathF.Max(0.2f, sourceDef.Core.NanoFactorySpeed) : 1f;
        float effectiveSec = buildSec / (def.Core.IsBuilding ? 1f : factorySpeed);

        float dps = EstimateUnitDps(def);
        var parts = new List<string>(8)
        {
            $"HP {def.Core.MaxHp:0}"
        };
        if (def.Core.MaxShield > 0f) parts.Add($"Shield {def.Core.MaxShield:0}");
        if (def.Core.GenerationCredits > 0)
        {
            float perSec = def.Core.GenerationCredits / MathF.Max(0.25f, def.Core.GenerationDelay);
            parts.Add($"Income +${perSec:0.#}/s");
        }
        if (!def.Core.IsBuilding && def.Movement.MoveSpeed > 0f)
            parts.Add($"Speed {def.Movement.MoveSpeed:0.#}");
        if (def.Attack.MaxAttackRange > 0f)
            parts.Add($"Range {def.Attack.MaxAttackRange:0}");
        if (dps > 0f)
            parts.Add($"DPS {dps:0.#}");
        if (def.Core.TechLevel > 1)
            parts.Add($"T{def.Core.TechLevel}");

        string qNote = queuedCount > 0 ? $"  |  Queued: x{queuedCount} (RMB: Cancel)" : (factoryCount > 1 && !isUpgrade && !def.Core.IsBuilding ? $"  |  {factoryCount} factories (Shift x5 / Ctrl x10)" : (!def.Core.IsBuilding ? "  |  Shift: x5, Ctrl: x10" : ""));
        string title = isUpgrade ? $"Upgrade: {def.Core.DisplayText}" : def.Core.DisplayText;
        string costLine = $"${price:0}  •  Build ~{effectiveSec:0.#}s{qNote}";
        string statsLine = string.Join("  |  ", parts);
        string desc = !string.IsNullOrWhiteSpace(def.Core.DisplayDescription)
            ? def.Core.DisplayDescription.Replace("\\n", "\n").Trim()
            : $"{def.Movement.MovementType} unit";

        return new UnitTooltipInfo(title, costLine, statsLine, desc, lockReason, canAfford, isLocked);
    }

    public static float EstimateUnitDps(RwUnitDef def)
    {
        float dps = 0f;
        if (def.Turrets != null && def.Turrets.Count > 0)
        {
            foreach (TurretDef t in def.Turrets)
            {
                if (!t.CanShoot) continue;
                ProjectileDef? p = null;
                if (!string.IsNullOrEmpty(t.ProjectileName))
                    def.ProjectilesByName.TryGetValue(t.ProjectileName, out p);
                if (p == null && def.Projectiles.Count > 0)
                    p = def.Projectiles[0];
                float dmg = p != null ? MathF.Max(p.DirectDamage, p.AreaDamage) : (def.Attack.CanAttack ? 20f : 0f);
                float delaySec = t.DelaySeconds > 0f ? t.DelaySeconds : MathF.Max(0.15f, def.Attack.ShootDelaySeconds);
                dps += dmg / delaySec;
            }
            return dps;
        }

        if (def.Attack.CanAttack && def.Projectiles.Count > 0)
        {
            ProjectileDef p = def.Projectiles[0];
            float dmg = MathF.Max(p.DirectDamage, p.AreaDamage);
            float delaySec = MathF.Max(0.25f, def.Attack.ShootDelaySeconds);
            return dmg / delaySec;
        }
        return 0f;
    }

    public static List<TeamStatsRow> ComputeTeamStats(
        SimWorld world,
        RwUnitRegistry registry,
        double incomeMultiplier,
        bool combineByTeams)
    {
        Span<double> armyVal = stackalloc double[EconomyAndBuildSystem.MaxTeams];
        Span<double> bldVal = stackalloc double[EconomyAndBuildSystem.MaxTeams];
        Span<int> uCount = stackalloc int[EconomyAndBuildSystem.MaxTeams];
        Span<int> bCount = stackalloc int[EconomyAndBuildSystem.MaxTeams];
        Span<float> income = stackalloc float[EconomyAndBuildSystem.MaxTeams];

        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            int t = store.TeamId[s];
            if ((uint)t >= EconomyAndBuildSystem.MaxTeams) continue;

            RwUnitDef? def = registry.GetUnitById(store.TypeId[s]);
            float price = def?.Core.Price ?? 0f;
            if ((store.Flags[s] & UnitFlags.Building) != 0)
            {
                bCount[t]++;
                bldVal[t] += price;
                if ((store.Flags[s] & UnitFlags.UnderConstruction) == 0 && def != null && def.Core.GenerationCredits > 0f)
                {
                    float delay = MathF.Max(0.25f, def.Core.GenerationDelay);
                    income[t] += (float)(def.Core.GenerationCredits * incomeMultiplier) / delay;
                }
            }
            else
            {
                uCount[t]++;
                armyVal[t] += price;
            }
        }

        var rows = new List<TeamStatsRow>(8);
        if (!combineByTeams)
        {
            double grandTotal = 0.0;
            for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
            {
                TeamState ts = world.Economy.GetTeam(t);
                double tot = armyVal[t] + bldVal[t];
                if (uCount[t] == 0 && bCount[t] == 0 && ts.UnitsKilled == 0 && ts.BuildingsKilled == 0 && ts.UnitsLost == 0 && ts.BuildingsLost == 0)
                    continue;
                grandTotal += Math.Max(1.0, tot);
                rows.Add(new TeamStatsRow(
                    t, $"Team {t + 1}", ts.Alliance, ts.Credits, income[t],
                    armyVal[t], bldVal[t], tot, uCount[t], bCount[t],
                    ts.UnitsKilled + ts.BuildingsKilled, ts.UnitsLost + ts.BuildingsLost, 0f));
            }
            for (int i = 0; i < rows.Count; i++)
            {
                TeamStatsRow r = rows[i];
                rows[i] = r with { ShareRatio = grandTotal > 0 ? (float)(r.TotalValue / grandTotal) : 0f };
            }
        }
        else
        {
            var byAlliance = new Dictionary<int, TeamStatsRow>();
            double grandTotal = 0.0;
            for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
            {
                TeamState ts = world.Economy.GetTeam(t);
                double tot = armyVal[t] + bldVal[t];
                if (uCount[t] == 0 && bCount[t] == 0 && ts.UnitsKilled == 0 && ts.BuildingsKilled == 0) continue;
                grandTotal += Math.Max(1.0, tot);
                if (!byAlliance.TryGetValue(ts.Alliance, out TeamStatsRow cur))
                    cur = new TeamStatsRow(ts.Alliance, $"Alliance {ts.Alliance + 1}", ts.Alliance, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
                byAlliance[ts.Alliance] = cur with
                {
                    Credits = cur.Credits + ts.Credits,
                    IncomePerSec = cur.IncomePerSec + income[t],
                    ArmyValue = cur.ArmyValue + armyVal[t],
                    BuildingValue = cur.BuildingValue + bldVal[t],
                    TotalValue = cur.TotalValue + tot,
                    UnitCount = cur.UnitCount + uCount[t],
                    BuildingCount = cur.BuildingCount + bCount[t],
                    Kills = cur.Kills + ts.UnitsKilled + ts.BuildingsKilled,
                    Losses = cur.Losses + ts.UnitsLost + ts.BuildingsLost
                };
            }
            foreach (TeamStatsRow r in byAlliance.Values)
                rows.Add(r with { ShareRatio = grandTotal > 0 ? (float)(r.TotalValue / grandTotal) : 0f });
        }

        rows.Sort((a, b) => b.TotalValue.CompareTo(a.TotalValue));
        return rows;
    }

    public static bool TryParseHotkeySpec(string spec, out RwHotkeySpec parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(spec)) return false;
        string[] tokens = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return false;

        bool ctrl = false, shift = false, alt = false;
        string key = "";
        foreach (string raw in tokens)
        {
            string tok = raw.ToUpperInvariant();
            if (tok is "CTRL" or "CONTROL") ctrl = true;
            else if (tok == "SHIFT") shift = true;
            else if (tok == "ALT") alt = true;
            else key = NormalizeKeyToken(tok);
        }
        if (string.IsNullOrEmpty(key)) return false;
        parsed = new RwHotkeySpec(key, ctrl, shift, alt);
        return true;
    }

    public static bool MatchesAnyBinding(string? rawBindingList, string fallbackList, string pressedKeyToken, bool ctrl, bool shift, bool alt)
    {
        string list = string.IsNullOrWhiteSpace(rawBindingList) ? fallbackList : rawBindingList;
        string normPressed = NormalizeKeyToken(pressedKeyToken);
        foreach (string part in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryParseHotkeySpec(part, out var spec) &&
                spec.Ctrl == ctrl &&
                spec.Shift == shift &&
                spec.Alt == alt &&
                string.Equals(spec.KeyName, normPressed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static string NormalizeKeyToken(string tok) => tok.Trim().ToUpperInvariant() switch
    {
        "MINUS" or "KP_SUBTRACT" or "NUMPADSUBTRACT" or "SUBTRACT" => "MINUS",
        "EQUALS" or "EQUAL" or "PLUS" or "KP_ADD" or "NUMPADADD" or "ADD" => "EQUALS",
        "BREAK" or "PAUSE" => "PAUSE",
        "ESC" or "ESCAPE" => "ESCAPE",
        "RETURN" or "ENTER" or "KP_ENTER" => "ENTER",
        "NUMPAD0" or "KP_0" => "0",
        "NUMPAD1" or "KP_1" => "1",
        "NUMPAD2" or "KP_2" => "2",
        "NUMPAD3" or "KP_3" => "3",
        "NUMPAD4" or "KP_4" => "4",
        "NUMPAD5" or "KP_5" => "5",
        "NUMPAD6" or "KP_6" => "6",
        "NUMPAD7" or "KP_7" => "7",
        "NUMPAD8" or "KP_8" => "8",
        "NUMPAD9" or "KP_9" => "9",
        "KEY0" => "0",
        "KEY1" => "1",
        "KEY2" => "2",
        "KEY3" => "3",
        "KEY4" => "4",
        "KEY5" => "5",
        "KEY6" => "6",
        "KEY7" => "7",
        "KEY8" => "8",
        "KEY9" => "9",
        "ARROWUP" or "KEY_UP" => "UP",
        "ARROWDOWN" or "KEY_DOWN" => "DOWN",
        "ARROWLEFT" or "KEY_LEFT" => "LEFT",
        "ARROWRIGHT" or "KEY_RIGHT" => "RIGHT",
        "PAGE_UP" or "PGUP" => "PAGEUP",
        "PAGE_DOWN" or "PGDN" => "PAGEDOWN",
        _ => tok.Trim().ToUpperInvariant()
    };

    public static RwContextCursorKind ResolveContextCursorKind(
        bool hasInvalidPlacement,
        bool hasActivePlacement,
        bool isAttackMode,
        bool isSupportMode,
        bool hoverEnemy,
        bool hoverRepairOrBuildTarget,
        bool hoverFriendlyTransport,
        bool hasSelectedMobileUnits,
        bool hasSelectedBuilders)
    {
        if (hasInvalidPlacement) return RwContextCursorKind.Invalid;
        if (isAttackMode) return RwContextCursorKind.Attack;
        if (isSupportMode) return RwContextCursorKind.RepairOrBuild;
        if (hasActivePlacement) return RwContextCursorKind.RepairOrBuild;
        if (hoverEnemy && hasSelectedMobileUnits) return RwContextCursorKind.Attack;
        if (hoverRepairOrBuildTarget && hasSelectedBuilders) return RwContextCursorKind.RepairOrBuild;
        if (hoverFriendlyTransport && hasSelectedMobileUnits) return RwContextCursorKind.LoadTransport;
        return RwContextCursorKind.Normal;
    }
}
