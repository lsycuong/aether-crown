using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class TriggerEngine
{
    private bool IsDeactivated(RuntimeTrigger tr)
    {
        for (int i = 0; i < tr.DeactivatedByIds.Count; i++)
        {
            if (_triggerById.TryGetValue(tr.DeactivatedByIds[i], out var src) && src.EverActivated)
            {
                HideMapText(tr.Id);
                return true;
            }
        }
        return false;
    }

    private bool CheckActivationPrerequisites(RuntimeTrigger tr, SimWorld world, RwUnitRegistry? registry)
    {
        if (tr.ActivatedByIds.Count > 0)
        {
            if (tr.AllToActivate)
            {
                for (int i = 0; i < tr.ActivatedByIds.Count; i++)
                    if (!tr.FiredSourceIds.Contains(tr.ActivatedByIds[i]))
                        return false;
            }
            else if (tr.FiredSourceIds.Count == 0)
            {
                return false;
            }
        }

        if (tr.Kind == TriggerKind.TriggerUnitDetect && tr.UnitFilter != null)
            return EvaluateUnitDetectCondition(tr, tr.UnitFilter, world, registry);

        if (tr.Kind == TriggerKind.TriggerTeamTagDetect)
        {
            int teamId = tr.TeamId >= 0 ? tr.TeamId : 0;
            TeamState ts = world.Economy.GetTeam(teamId);
            if (tr.RequiredTeamTags.Count == 0) return false;
            for (int i = 0; i < tr.RequiredTeamTags.Count; i++)
                if (ts.Tags.Contains(tr.RequiredTeamTags[i]))
                    return true;
            return false;
        }

        return true;
    }

    private static bool EvaluateUnitDetectCondition(
        RuntimeTrigger tr, UnitDetectFilter f, SimWorld world, RwUnitRegistry? registry)
    {
        float minX = tr.Data.X, minY = tr.Data.Y;
        float maxX = tr.Data.X + tr.Data.Width, maxY = tr.Data.Y + tr.Data.Height;
        bool checkBounds = tr.Data.Width > 0f && tr.Data.Height > 0f;

        ushort? matchTypeId = !string.IsNullOrEmpty(f.UnitType) && registry != null
            ? registry.GetUnit(f.UnitType)?.RuntimeTypeId
            : null;
        if (!string.IsNullOrEmpty(f.UnitType) && !matchTypeId.HasValue)
            return false;

        int count = 0;
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            UnitFlags uf = store.Flags[s];
            if ((uf & UnitFlags.Dead) != 0) continue;
            if (!f.IncludeIncomplete && (uf & UnitFlags.UnderConstruction) != 0) continue;
            if (f.TeamId != -999 && store.TeamId[s] != f.TeamId) continue;

            if (checkBounds)
            {
                float x = store.PosX[s], y = store.PosY[s];
                if (x < minX || x > maxX || y < minY || y > maxY) continue;
            }

            if (matchTypeId.HasValue && store.TypeId[s] != matchTypeId.Value) continue;
            if (f.OnlyBuildings && (uf & UnitFlags.Building) == 0) continue;
            if (f.OnlyBuilders && (uf & UnitFlags.Builder) == 0) continue;
            if (f.OnlyIdle && store.Order[s] != OrderType.None) continue;
            if (f.OnlyIfEmpty && world.Economy.HasCargo(new UnitHandle(s, store.Gen[s]))) continue;
            if (f.OnlyEmptyQueue && world.Economy.TryGetHeadQueueItem(s, out _, out _)) continue;

            RwUnitDef? def = registry?.GetUnitById(store.TypeId[s]);
            if (f.OnlyTechLevel >= 0 && (def == null || def.Core.TechLevel != f.OnlyTechLevel)) continue;
            if (f.OnlyAttack && (def == null || !def.Attack.CanAttack)) continue;
            if (f.OnlyAttackAir && (def == null || !def.Attack.CanAttackFlyingUnits)) continue;
            if (f.OnlyMainBuildings && !IsMainBuilding(def, uf)) continue;
            if (!string.IsNullOrEmpty(f.OnlyWithTag) && !world.Economy.UnitHasTag(s, def, f.OnlyWithTag)) continue;

            if (f.OnlyOnResourcePool && world.CurrentMap != null)
            {
                int tx = world.Pathing.WorldToTileX(store.PosX[s]);
                int ty = world.Pathing.WorldToTileY(store.PosY[s]);
                if ((world.CurrentMap.GetTerrainFlags(tx, ty) & TileTerrainFlags.ResPool) == 0)
                    continue;
            }

            count++;
        }

        int minReq = f.MinUnits ?? 0;
        int maxAllowed = f.MaxUnits ?? int.MaxValue;
        return count >= minReq && count <= maxAllowed;
    }

    private void ExecuteMoveTrigger(RuntimeTrigger tr, SimWorld world, RwUnitRegistry? registry)
    {
        if (!tr.Data.Properties.TryGetValue("target", out string? targetPoint) ||
            !_points.TryGetValue(targetPoint.Trim(), out var dest))
            return;

        bool unload = tr.Data.Properties.ContainsKey("unload") &&
                      ParseBool(tr.Data.Properties["unload"], true);
        bool isAttackMove = tr.Data.Type.Trim().Equals("attackmove", StringComparison.OrdinalIgnoreCase);

        float minX = tr.Data.X, minY = tr.Data.Y;
        float maxX = tr.Data.X + tr.Data.Width, maxY = tr.Data.Y + tr.Data.Height;

        var matched = new List<int>();
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & (UnitFlags.Dead | UnitFlags.Building)) != 0) continue;
            if (tr.TeamId != -999 && store.TeamId[s] != tr.TeamId) continue;

            float x = store.PosX[s], y = store.PosY[s];
            if (x >= minX && x <= maxX && y >= minY && y <= maxY)
                matched.Add(s);
        }

        if (matched.Count == 0) return;

        if (unload)
        {
            for (int i = 0; i < matched.Count; i++)
            {
                int s = matched[i];
                var h = new UnitHandle(s, store.Gen[s]);
                if (!world.Economy.OrderTransportUnloadAt(world, h, dest.X, dest.Y))
                    world.IssueMoveOrder(new[] { s }, dest.X, dest.Y);
            }
        }
        else if (isAttackMove)
        {
            world.IssueAttackMoveOrder(matched.ToArray(), dest.X, dest.Y);
        }
        else
        {
            world.IssueMoveOrder(matched.ToArray(), dest.X, dest.Y);
        }
    }

    private void ExecuteChangeCreditsTrigger(RuntimeTrigger tr, SimWorld world)
    {
        int teamId = tr.TeamId >= 0 ? tr.TeamId : 0;
        TeamState ts = world.Economy.GetTeam(teamId);
        if (tr.Data.Properties.TryGetValue("set", out string? setStr) &&
            double.TryParse(setStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double setVal))
            ts.Credits = setVal;
        if (tr.Data.Properties.TryGetValue("add", out string? addStr) &&
            double.TryParse(addStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double addVal))
            ts.Credits = Math.Max(0.0, ts.Credits + addVal);
    }

    private static void ExecuteTeamTagsTrigger(RuntimeTrigger tr, SimWorld world)
    {
        int teamId = tr.TeamId >= 0 ? tr.TeamId : 0;
        TeamState ts = world.Economy.GetTeam(teamId);
        if (tr.Data.Properties.TryGetValue("addTeamTags", out string? addRaw))
            foreach (string t in addRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                ts.Tags.Add(t);
        if (tr.Data.Properties.TryGetValue("removeTeamTags", out string? remRaw))
            foreach (string t in remRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                ts.Tags.Remove(t);
    }

    private void ExecuteUnitAddTrigger(RuntimeTrigger tr, SimWorld world, RwUnitRegistry? registry)
    {
        if (registry == null) return;
        int team = tr.TeamId >= -2 && tr.TeamId != -999 ? tr.TeamId : 1;
        float cx = tr.CenterX, cy = tr.CenterY;

        if (!tr.Data.Properties.TryGetValue("spawnUnits", out string? list)) return;
        foreach (string rawItem in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            ParseSpawnUnitSpec(rawItem, out string unitName, out int count, out float dirDeg);
            if (unitName.StartsWith("flare", StringComparison.OrdinalIgnoreCase))
            {
                RecentPings.Add(new MinimapPingEvent(cx, cy, "flare"));
                if (world.CurrentMap != null)
                {
                    int tx = world.Pathing.WorldToTileX(cx);
                    int ty = world.Pathing.WorldToTileY(cy);
                    world.Fog.RevealCircle(world.Economy.GetTeam(team >= 0 ? team : 0).Alliance, tx, ty, 6);
                }
                continue;
            }

            RwUnitDef? def = registry.GetUnit(unitName);
            if (def == null) continue;
            for (int k = 0; k < count; k++)
            {
                UnitHandle h = world.Economy.SpawnFromDef(world, def, cx + (k % 4) * 22f, cy + (k / 4) * 22f, team);
                if (h.IsValid && !float.IsNaN(dirDeg))
                {
                    world.Store.Heading[h.Index] = dirDeg * (MathF.PI / 180f);
                    world.Store.TurretHeading[h.Index] = world.Store.Heading[h.Index];
                }
            }
        }
    }

    private void ExecuteUnitRemoveTrigger(RuntimeTrigger tr, SimWorld world, RwUnitRegistry? registry)
    {
        bool onlyIfEmpty = TryGetBool(tr.Data.Properties, "onlyIfEmpty", false);
        float minX = tr.Data.X, minY = tr.Data.Y;
        float maxX = tr.Data.X + tr.Data.Width, maxY = tr.Data.Y + tr.Data.Height;

        var toRemove = new List<UnitHandle>();
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (tr.TeamId != -999 && store.TeamId[s] != tr.TeamId) continue;
            float x = store.PosX[s], y = store.PosY[s];
            if (x < minX || x > maxX || y < minY || y > maxY) continue;
            var h = new UnitHandle(s, store.Gen[s]);
            if (onlyIfEmpty && world.Economy.HasCargo(h)) continue;
            toRemove.Add(h);
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            UnitHandle h = toRemove[i];
            RwUnitDef? def = registry?.GetUnitById(store.TypeId[h.Index]);
            world.Economy.OnUnitRemoved(world, h, def);
            store.Despawn(h);
        }
    }

    private void ActivateMapText(RuntimeTrigger tr)
    {
        for (int i = 0; i < ActiveMapTexts.Count; i++)
            if (string.Equals(ActiveMapTexts[i].Id, tr.Id, StringComparison.OrdinalIgnoreCase))
                ActiveMapTexts[i].Visible = true;
    }

    private void HideMapText(string id)
    {
        for (int i = 0; i < ActiveMapTexts.Count; i++)
            if (string.Equals(ActiveMapTexts[i].Id, id, StringComparison.OrdinalIgnoreCase))
                ActiveMapTexts[i].Visible = false;
    }

    private void ApplyPendingUnitObjectModifiers(SimWorld world)
    {
        UnitStore store = world.Store;
        foreach (MapObjectData obj in _pendingUnitSetupObjects)
        {
            float minX = obj.X, minY = obj.Y, maxX = obj.X + obj.Width, maxY = obj.Y + obj.Height;
            string type = obj.Type.Trim().ToLowerInvariant();
            for (int i = 0; i < store.ActiveCount; i++)
            {
                int s = store.ActiveIndices[i];
                float x = store.PosX[s], y = store.PosY[s];
                if (x < minX || x > maxX || y < minY || y > maxY) continue;
                if (type == "rotate" && obj.Properties.TryGetValue("dir", out var dStr) &&
                    float.TryParse(dStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float deg))
                {
                    float rad = deg * (MathF.PI / 180f);
                    store.Heading[s] = rad;
                    store.TurretHeading[s] = rad;
                }
                else if (type == "set_team")
                {
                    int newTeam = TryGetInt(obj.Properties, "team", store.TeamId[s]);
                    store.TeamId[s] = newTeam;
                }
            }
        }
        _pendingUnitSetupObjects.Clear();
    }

    private void CaptureNeutralUnitsNearPlayer(SimWorld world)
    {
        if (MapType == "skirmish" || world.Store.ActiveCount > 4000) return;
        UnitStore store = world.Store;
        Span<int> nearby = stackalloc int[16];
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int n = store.ActiveIndices[i];
            if (store.TeamId[n] != -1 || (store.Flags[n] & UnitFlags.Dead) != 0) continue;
            float nx = store.PosX[n], ny = store.PosY[n];
            int hit = world.SpatialGrid.QueryRadius(store, nx, ny, 220f, SpatialHashGrid.PlaneGround, nearby);
            for (int j = 0; j < hit; j++)
            {
                int p = nearby[j];
                int pTeam = store.TeamId[p];
                if (pTeam >= 0 && (store.Flags[p] & UnitFlags.Dead) == 0)
                {
                    store.TeamId[n] = pTeam;
                    break;
                }
            }
        }
    }

    public void NotifyTeamDefeated(SimWorld world, int teamId)
    {
        TeamState ts = world.Economy.GetTeam(teamId);
        ts.Defeated = true;
        ts.IsSpectator = true;
        if (teamId == LocalPlayerTeamId && !SuspendWinLose && Outcome == MatchOutcome.Ongoing)
            Outcome = MatchOutcome.Defeat;
    }

    private void EvaluateWinLoseConditions(SimWorld world)
    {
        if (SuspendWinLose || Outcome != MatchOutcome.Ongoing) return;
        int playerTeam = Math.Clamp(LocalPlayerTeamId, 0, EconomyAndBuildSystem.MaxTeams - 1);
        int playerAlliance = world.Economy.GetTeam(playerTeam).Alliance;

        if (WinCondition == WinConditionMode.None && LoseCondition == WinConditionMode.None) return;

        // Track defeated state for all active teams every 1000ms (30 ticks)
        if (world.TickNumber > 30 && LoseCondition != WinConditionMode.None)
        {
            for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
            {
                TeamState ts = world.Economy.GetTeam(t);
                if (ts.Defeated || ts.IsSpectator) continue;
                bool hadActivity = ts.UnitCount > 0 || ts.UnitsCreated > 0 || ts.BuildingsBuilt > 0 || ts.UnitsLost > 0 || ts.BuildingsLost > 0;
                if (!hadActivity) continue;
                if (!TeamSatisfiesCondition(world, t, LoseCondition))
                {
                    ts.Defeated = true;
                    ts.IsSpectator = true;
                    MessageLog.Add($"Team {t + 1} has been defeated!");
                }
            }
        }

        if (MapType == "skirmish" && _triggers.Count == 0 && world.Store.ActiveCount > 2000 &&
            WinCondition == WinConditionMode.AllUnitsAndBuildings)
        {
            // Fast O(20 teams) check for 50K benchmark skirmish maps
            if (world.Economy.GetTeam(playerTeam).UnitCount <= 0)
            {
                world.Economy.GetTeam(playerTeam).Defeated = true;
                world.Economy.GetTeam(playerTeam).IsSpectator = true;
                Outcome = MatchOutcome.Defeat;
            }
            else
            {
                bool anyOpp = false;
                for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
                {
                    TeamState ts = world.Economy.GetTeam(t);
                    if (ts.Alliance != playerAlliance && ts.UnitCount > 0) { anyOpp = true; break; }
                }
                if (!anyOpp && world.TickNumber > 30) Outcome = MatchOutcome.Victory;
            }
            return;
        }

        if (LoseCondition != WinConditionMode.None &&
            !TeamSatisfiesCondition(world, playerTeam, LoseCondition))
        {
            world.Economy.GetTeam(playerTeam).Defeated = true;
            world.Economy.GetTeam(playerTeam).IsSpectator = true;
            Outcome = MatchOutcome.Defeat;
            return;
        }

        if (WinCondition == WinConditionMode.None) return;

        if (WinCondition == WinConditionMode.RequiredObjectives)
        {
            if (Objectives.Count > 0)
            {
                bool allDone = true;
                for (int i = 0; i < Objectives.Count; i++)
                    if (!Objectives[i].Optional && !Objectives[i].Completed) { allDone = false; break; }
                if (allDone) Outcome = MatchOutcome.Victory;
            }
            return;
        }

        // Non-objective conditions win when NO opposing active team remains alive per WinCondition
        bool playerHasForces = TeamSatisfiesCondition(world, playerTeam, WinCondition);
        if (!playerHasForces) return;

        bool anyEnemyAlive = false;
        UnitStore store = world.Store;
        var seenEnemyTeams = new HashSet<int>();
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            int t = store.TeamId[s];
            if (t < 0 || world.Economy.GetTeam(t).Alliance == playerAlliance) continue;
            if (!seenEnemyTeams.Add(t)) continue;
            if (TeamSatisfiesCondition(world, t, WinCondition)) { anyEnemyAlive = true; break; }
        }

        if (!anyEnemyAlive && world.TickNumber > 30)
            Outcome = MatchOutcome.Victory;
    }

    private static bool TeamSatisfiesCondition(SimWorld world, int teamId, WinConditionMode mode)
    {
        if (mode == WinConditionMode.None) return true;
        UnitStore store = world.Store;
        RwUnitRegistry? reg = world.Registry;

        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId) continue;
            UnitFlags uf = store.Flags[s];
            if ((uf & UnitFlags.Dead) != 0) continue;
            RwUnitDef? def = reg?.GetUnitById(store.TypeId[s]);

            switch (mode)
            {
                case WinConditionMode.AllUnitsAndBuildings:
                    return true;
                case WinConditionMode.AllBuildings:
                    if ((uf & UnitFlags.Building) != 0) return true;
                    break;
                case WinConditionMode.MainBuildings:
                    if (IsMainBuilding(def, uf)) return true;
                    break;
                case WinConditionMode.CommandCenter:
                    if (IsCommandCenter(def)) return true;
                    break;
                case WinConditionMode.NoConstructionOrTech:
                    if ((uf & (UnitFlags.Builder | UnitFlags.Building)) != 0) return true;
                    break;
            }
        }
        return false;
    }

    private static bool IsCommandCenter(RwUnitDef? def)
        => def != null && (def.Core.Name.Equals("bld_command_citadel", StringComparison.OrdinalIgnoreCase) ||
                           def.Core.Name.Equals("commandCenter", StringComparison.OrdinalIgnoreCase) ||
                           def.Core.DisplayText.Contains("Command Citadel", StringComparison.OrdinalIgnoreCase) ||
                           def.Core.DisplayText.Contains("Command Center", StringComparison.OrdinalIgnoreCase));

    private static bool IsMainBuilding(RwUnitDef? def, UnitFlags uf)
        => (uf & UnitFlags.Building) != 0 && (uf & UnitFlags.Extractor) == 0 &&
           (def == null || !def.Core.Name.Contains("wall", StringComparison.OrdinalIgnoreCase));

    private static void ParseSpawnUnitSpec(string raw, out string unitName, out int count, out float dirDeg)
    {
        count = 1;
        dirDeg = float.NaN;
        string main = raw;
        int paren = raw.IndexOf('(');
        if (paren > 0)
        {
            string opts = raw[(paren + 1)..].TrimEnd(')', ' ');
            main = raw[..paren].Trim();
            foreach (string kv in opts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (kv.StartsWith("dir=", StringComparison.OrdinalIgnoreCase))
                    float.TryParse(kv[4..], NumberStyles.Float, CultureInfo.InvariantCulture, out dirDeg);
            }
        }

        int star = main.IndexOf('*');
        if (star > 0)
        {
            unitName = main[..star].Trim();
            int.TryParse(main[(star + 1)..], out count);
            count = Math.Clamp(count, 1, 50);
        }
        else
        {
            unitName = main.Trim();
        }
    }
}
