using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    public int SpawnFromMapSpawns(RwUnitRegistry registry)
    {
        if (CurrentMap == null) return 0;
        Registry = registry;
        int count = 0;

        foreach (UnitSpawnPoint sp in CurrentMap.UnitSpawns)
        {
            if (sp.TeamId < 0) continue;
            float wx = (sp.TileX + 0.5f) * CurrentMap.TileWidth;
            float wy = (sp.TileY + 0.5f) * CurrentMap.TileHeight;

            RwUnitDef? def = registry.GetUnit(sp.UnitName);
            if (def != null)
            {
                UnitHandle h = Economy.SpawnFromDef(this, def, wx, wy, sp.TeamId, builtInstant: true);
                if (h.IsValid) count++;
            }
        }
        return count;
    }

    public (float X, float Y) FindMapSpawnAnchor(int spawnPointIndex)
    {
        if (CurrentMap == null) return (0f, 0f);
        foreach (UnitSpawnPoint sp in CurrentMap.UnitSpawns)
        {
            if (sp.TeamId == spawnPointIndex)
                return ((sp.TileX + 0.5f) * CurrentMap.TileWidth, (sp.TileY + 0.5f) * CurrentMap.TileHeight);
        }
        float angle = (Math.Clamp(spawnPointIndex, 0, 19) / 20f) * MathF.Tau;
        return (CurrentMap.WorldWidth * (0.5f + 0.32f * MathF.Cos(angle)),
                CurrentMap.WorldHeight * (0.5f + 0.32f * MathF.Sin(angle)));
    }

    public int ClearTeamUnits(int teamId, bool keepCommandCenter)
    {
        ushort? ccId = Registry?.GetUnit("bld_command_citadel")?.RuntimeTypeId ?? Registry?.GetUnit("commandCenter")?.RuntimeTypeId;
        var toRemove = new List<UnitHandle>();
        for (int i = 0; i < Store.ActiveCount; i++)
        {
            int s = Store.ActiveIndices[i];
            if (Store.TeamId[s] != teamId) continue;
            if (keepCommandCenter)
            {
                string? nm = Registry?.GetUnitById(Store.TypeId[s])?.Core.Name;
                bool isCc = (ccId.HasValue && Store.TypeId[s] == ccId.Value) ||
                            (nm != null && (nm.Contains("command_citadel", StringComparison.OrdinalIgnoreCase) ||
                                            nm.Contains("commandCenter", StringComparison.OrdinalIgnoreCase)));
                if (isCc) continue;
            }
            toRemove.Add(new UnitHandle(s, Store.Gen[s]));
        }
        foreach (UnitHandle h in toRemove) DespawnUnit(h);
        return toRemove.Count;
    }

    /// <summary>
    /// 1:1 port of game.i StartingUnits presets (1=Normal, 2=Small Army, 3=3 Engineers, 4=3 Engineers No CC, 5=Experimental Spider, 9=Custom).
    /// </summary>
    public void ApplyStartingUnitsPreset(int teamId, int preset, RwUnitRegistry registry, float anchorX, float anchorY)
    {
        if (CurrentMap == null || preset == 1 || preset == 9) return;

        bool keepCc = preset is 2 or 3;
        bool keepNonCc = preset is 2;
        if (!keepCc && !keepNonCc)
            ClearTeamUnits(teamId, keepCommandCenter: false);
        else if (!keepNonCc)
            ClearTeamUnits(teamId, keepCommandCenter: true);

        if (preset == 2)
        {
            RwUnitDef? bDef = registry.GetUnit("t1_gatherer");
            RwUnitDef? tDef = registry.GetUnit("hum_knight");
            if (bDef != null)
            {
                Economy.SpawnFromDef(this, bDef, anchorX - 50f, anchorY, teamId, builtInstant: true);
                Economy.SpawnFromDef(this, bDef, anchorX + 50f, anchorY, teamId, builtInstant: true);
            }
            if (tDef != null)
            {
                for (int k = 0; k < 3; k++)
                    Economy.SpawnFromDef(this, tDef, anchorX - 50f + k * 50f, anchorY + 50f, teamId, builtInstant: true);
            }
        }
        else if (preset is 3 or 4)
        {
            RwUnitDef? engDef = registry.GetUnit("t1_gatherer");
            if (engDef != null)
            {
                for (int k = 0; k < 3; k++)
                    Economy.SpawnFromDef(this, engDef, anchorX - 50f + k * 50f, anchorY + 50f, teamId, builtInstant: true);
            }
        }
        else if (preset == 5)
        {
            RwUnitDef? spDef = registry.GetUnit("hum_paladin_mech");
            if (spDef != null)
            {
                UnitHandle h = Economy.SpawnFromDef(this, spDef, anchorX, anchorY, teamId, builtInstant: true);
                if (h.IsValid) Store.Heading[h.Index] = MathF.PI * 0.5f;
            }
        }
    }

    /// <summary>
    /// Spawns a mixed army (Land, Hover, Water, OverCliff, Air) distributed cleanly across
    /// passable tiles around team spawns or random valid map coordinates for stress testing.
    /// </summary>
    public int SpawnDemoArmy(int totalUnits, int seed = 1337)
    {
        if (CurrentMap == null) return 0;

        var rng = new Random(seed);
        int spawnBudget = Math.Min(totalUnits, UnitStore.Capacity - Store.ActiveCount);
        if (spawnBudget <= 0) return 0;

        var teamAnchors = new List<(int Team, float X, float Y)>();
        foreach (UnitSpawnPoint sp in CurrentMap.UnitSpawns)
        {
            int t = sp.TeamId >= 0 ? sp.TeamId : 0;
            teamAnchors.Add((t, (sp.TileX + 0.5f) * CurrentMap.TileWidth, (sp.TileY + 0.5f) * CurrentMap.TileHeight));
        }

        if (teamAnchors.Count == 0)
        {
            for (int t = 0; t < 20; t++)
            {
                float angle = (t / 20f) * MathF.Tau;
                float cx = CurrentMap.WorldWidth * (0.5f + 0.35f * MathF.Cos(angle));
                float cy = CurrentMap.WorldHeight * (0.5f + 0.35f * MathF.Sin(angle));
                teamAnchors.Add((t, cx, cy));
            }
        }

        PathLayerGrid landLayer = Pathing.GetLayer(MovementType.Land);
        PathLayerGrid hoverLayer = Pathing.GetLayer(MovementType.Hover);
        PathLayerGrid waterLayer = Pathing.GetLayer(MovementType.Water);
        PathLayerGrid cliffLayer = Pathing.GetLayer(MovementType.OverCliff);

        int spawned = 0;
        int w = CurrentMap.Width;
        int h = CurrentMap.Height;
        int tw = CurrentMap.TileWidth;
        int th = CurrentMap.TileHeight;

        for (int i = 0; i < spawnBudget; i++)
        {
            var anchor = teamAnchors[i % teamAnchors.Count];
            int team = anchor.Team;

            int roll = i % 20;
            MovementType move = roll switch
            {
                < 11 => MovementType.Land,
                < 14 => MovementType.Hover,
                < 16 => MovementType.OverCliff,
                16 => MovementType.Water,
                _ => MovementType.Air
            };

            float speed = move switch
            {
                MovementType.Air => 125f,
                MovementType.Hover => 85f,
                MovementType.Water => 62f,
                MovementType.OverCliff => 58f,
                _ => 68f
            };
            float radius = move switch
            {
                MovementType.Air => 10f,
                MovementType.Water => 13f,
                _ => 10f
            };
            float turnRate = move == MovementType.Air ? 6.5f : 5.2f;

            float spawnX = anchor.X;
            float spawnY = anchor.Y;
            bool foundSpot = false;

            if (move == MovementType.Air)
            {
                spawnX = Math.Clamp(anchor.X + (float)(rng.NextDouble() * 600 - 300), 40f, CurrentMap.WorldWidth - 40f);
                spawnY = Math.Clamp(anchor.Y + (float)(rng.NextDouble() * 600 - 300), 40f, CurrentMap.WorldHeight - 40f);
                foundSpot = true;
            }
            else
            {
                PathLayerGrid layer = move switch
                {
                    MovementType.Hover => hoverLayer,
                    MovementType.Water => waterLayer,
                    MovementType.OverCliff => cliffLayer,
                    _ => landLayer
                };

                int baseTx = Math.Clamp((int)(anchor.X / tw), 2, w - 3);
                int baseTy = Math.Clamp((int)(anchor.Y / th), 2, h - 3);

                for (int tries = 0; tries < 24; tries++)
                {
                    int tx = tries < 16
                        ? Math.Clamp(baseTx + rng.Next(-32, 33), 1, w - 2)
                        : rng.Next(1, w - 2);
                    int ty = tries < 16
                        ? Math.Clamp(baseTy + rng.Next(-32, 33), 1, h - 2)
                        : rng.Next(1, h - 2);

                    if (layer.IsPassable(tx, ty))
                    {
                        spawnX = (tx + 0.25f + (float)rng.NextDouble() * 0.5f) * tw;
                        spawnY = (ty + 0.25f + (float)rng.NextDouble() * 0.5f) * th;
                        foundSpot = true;
                        break;
                    }
                }

                if (!foundSpot && move == MovementType.Water)
                {
                    move = MovementType.Land;
                    speed = 68f;
                    if (PathingWorld.TryFindNearestPassableTile(landLayer, baseTx, baseTy, 40, out int fx, out int fy))
                    {
                        spawnX = (fx + 0.5f) * tw;
                        spawnY = (fy + 0.5f) * th;
                        foundSpot = true;
                    }
                }
            }

            if (!foundSpot) continue;

            UnitHandle handle = Store.Spawn(
                spawnX,
                spawnY,
                team,
                move,
                maxSpeed: speed,
                turnRate: turnRate,
                radius: radius,
                maxHp: 220f,
                typeId: (ushort)move);

            if (handle.IsValid)
            {
                Store.Heading[handle.Index] = (float)(rng.NextDouble() * MathF.Tau);
                spawned++;
            }
        }

        return spawned;
    }

    public int SelectUnitsInWorldRect(float minX, float minY, float maxX, float maxY, bool additive = false, int restrictTeamId = -99, int restrictAllianceId = -99)
    {
        if (minX > maxX) (minX, maxX) = (maxX, minX);
        if (minY > maxY) (minY, maxY) = (maxY, minY);

        int count = Store.ActiveCount;
        int selected = 0;

        bool AllowsTeam(int tId)
        {
            if (restrictAllianceId != -99) return Economy.GetTeam(tId).Alliance == restrictAllianceId;
            if (restrictTeamId != -99) return tId == restrictTeamId;
            return true;
        }

        for (int i = 0; i < count; i++)
        {
            int s = Store.ActiveIndices[i];
            if (!additive)
                Store.Flags[s] &= ~UnitFlags.Selected;

            if (!AllowsTeam(Store.TeamId[s]))
                continue;

            float x = Store.PosX[s];
            float y = Store.PosY[s];
            if (x >= minX && x <= maxX && y >= minY && y <= maxY && (Store.Flags[s] & UnitFlags.Building) == 0)
            {
                Store.Flags[s] |= UnitFlags.Selected;
                selected++;
            }
        }

        if (selected == 0 && (maxX - minX) <= 44f && (maxY - minY) <= 44f)
        {
            float cx = (minX + maxX) * 0.5f;
            float cy = (minY + maxY) * 0.5f;
            for (int i = 0; i < count; i++)
            {
                int s = Store.ActiveIndices[i];
                if (!AllowsTeam(Store.TeamId[s]))
                    continue;
                if ((Store.Flags[s] & UnitFlags.Building) == 0) continue;
                float dx = Store.PosX[s] - cx;
                float dy = Store.PosY[s] - cy;
                float r = Store.Radius[s] + 8f;
                if (dx * dx + dy * dy <= r * r)
                {
                    Store.Flags[s] |= UnitFlags.Selected;
                    return 1;
                }
            }
        }

        return selected;
    }

    public UnitHandle SpawnUnitByDef(RwUnitDef def, float x, float y, int teamId, bool builtInstant = true)
    {
        if (CurrentMap == null) return UnitHandle.Invalid;
        x = Math.Clamp(x, 16f, CurrentMap.WorldWidth - 16f);
        y = Math.Clamp(y, 16f, CurrentMap.WorldHeight - 16f);
        return Economy.SpawnFromDef(this, def, x, y, teamId, builtInstant: builtInstant);
    }

    public bool DespawnUnit(UnitHandle h)
    {
        if (!Store.IsAlive(h)) return false;
        RwUnitDef? def = Registry?.GetUnitById(Store.TypeId[h.Index]);
        Economy.OnUnitRemoved(this, h, def);
        Actors.ClearUnitSlot(h.Index);
        ActorMotions.ClearUnitSlot(h.Index);
        Store.Despawn(h);
        return true;
    }

    public int DespawnUnitsInRadius(float cx, float cy, float radius)
    {
        float rSq = radius * radius;
        var toRemove = new List<UnitHandle>();
        for (int i = 0; i < Store.ActiveCount; i++)
        {
            int s = Store.ActiveIndices[i];
            float dx = Store.PosX[s] - cx;
            float dy = Store.PosY[s] - cy;
            if (dx * dx + dy * dy <= rSq)
                toRemove.Add(new UnitHandle(s, Store.Gen[s]));
        }

        foreach (UnitHandle h in toRemove)
            DespawnUnit(h);
        return toRemove.Count;
    }

    public int DespawnSelectedUnits()
    {
        var toRemove = new List<UnitHandle>();
        for (int i = 0; i < Store.ActiveCount; i++)
        {
            int s = Store.ActiveIndices[i];
            if ((Store.Flags[s] & UnitFlags.Selected) != 0)
                toRemove.Add(new UnitHandle(s, Store.Gen[s]));
        }
        foreach (UnitHandle h in toRemove)
            DespawnUnit(h);
        return toRemove.Count;
    }

    public int DespawnTeamUnits(int teamId)
    {
        var toRemove = new List<UnitHandle>();
        for (int i = 0; i < Store.ActiveCount; i++)
        {
            int s = Store.ActiveIndices[i];
            if (Store.TeamId[s] == teamId)
                toRemove.Add(new UnitHandle(s, Store.Gen[s]));
        }
        foreach (UnitHandle h in toRemove)
            DespawnUnit(h);
        return toRemove.Count;
    }

    public void TriggerSandboxNuke(float x, float y, int sourceTeamId)
    {
        if (Registry == null) return;
        Span<int> victims = stackalloc int[1024];
        Combat.RecentVfx.Add(new VfxEvent(VfxKind.NukeExplosion, x, y, x, y, 320f, sourceTeamId, 1.4f));
        Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, x, y, x, y, 280f, sourceTeamId, 1.0f));
        Combat.ScorchMarks.Add(new VfxEvent(VfxKind.ScorchMark, x, y, x, y, 110f, sourceTeamId, 999f));
        int hit = SpatialGrid.QueryRadius(Store, x, y, 320f, SpatialHashGrid.PlaneGround, victims);
        for (int i = 0; i < hit; i++)
        {
            int v = victims[i];
            if ((Store.Flags[v] & UnitFlags.Active) == 0) continue;
            float dx = Store.PosX[v] - x;
            float dy = Store.PosY[v] - y;
            float dist = MathF.Sqrt(dx * dx + dy * dy);
            float dmg = 5400f * MathF.Max(0.15f, 1f - dist / 320f);
            Store.Shield[v] = MathF.Max(0f, Store.Shield[v] - dmg);
            Store.Hp[v] -= dmg;
        }
    }
}
