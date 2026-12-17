using System;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public sealed partial class WWIntel
{
    private void MarkPoolOwner(float x, float y, int tid)
    {
        int best = -1;
        float bestD2 = 160f * 160f;
        for (int i = 0; i < PoolCount; i++)
        {
            float dx = PoolX[i] - x;
            float dy = PoolY[i] - y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = i;
            }
        }
        if (best >= 0) PoolOwnerTeam[best] = tid;
    }

    private UnitHandle FindNearestEnemyAnchor(SimWorld world, int myTeamId, float wx, float wy)
    {
        int bcx = ClampGrid((int)(wx / CellW));
        int bcy = ClampGrid((int)(wy / CellH));
        int minX = Math.Max(0, bcx - 1), maxX = Math.Min(GridN - 1, bcx + 1);
        int minY = Math.Max(0, bcy - 1), maxY = Math.Min(GridN - 1, bcy + 1);
        float bestScore = -1f;
        UnitHandle best = UnitHandle.Invalid;

        for (int gy = minY; gy <= maxY; gy++)
        {
            for (int gx = minX; gx <= maxX; gx++)
            {
                GridCell cell = Grid[gy * GridN + gx];
                for (int tid = 0; tid < MaxTeams; tid++)
                {
                    if (!Teams[tid].Alive || !world.AreTeamsHostile(myTeamId, tid)) continue;
                    int slot = cell.TeamAnchorSlot[tid];
                    if (slot >= 0 && (world.Store.Flags[slot] & UnitFlags.Active) != 0 && cell.TeamAnchorScore[tid] > bestScore)
                    {
                        bestScore = cell.TeamAnchorScore[tid];
                        best = new UnitHandle(slot, world.Store.Gen[slot]);
                    }
                }
            }
        }
        return best;
    }

    public int GetCoveringEnemyAntiNukeAmmo(SimWorld world, int targetTeamId, float wx, float wy)
    {
        int gx = ClampGrid((int)(wx / CellW));
        int gy = ClampGrid((int)(wy / CellH));
        GridCell cell = Grid[gy * GridN + gx];
        int cellCover = 0;
        for (int t = 0; t < MaxTeams; t++)
        {
            if (Teams[t].Alive && world.AreTeamsAllied(t, targetTeamId))
                cellCover += cell.TeamAntiNukeAmmoCover[t];
        }

        int exactCover = 0;
        for (int t = 0; t < MaxTeams; t++)
        {
            if (!Teams[t].Alive || !world.AreTeamsAllied(t, targetTeamId)) continue;
            for (int i = 0; i < Teams[t].AntiNukeBubbles.Count; i++)
            {
                AntiNukeBubble b = Teams[t].AntiNukeBubbles[i];
                if (b.Ammo <= 0) continue;
                float dx = b.X - wx;
                float dy = b.Y - wy;
                if (dx * dx + dy * dy <= b.Radius * b.Radius)
                    exactCover += b.Ammo;
            }
        }
        return Math.Max(exactCover, cellCover);
    }

    public float GetEnemyTurretDensityAt(SimWorld world, int myTeamId, float wx, float wy)
    {
        int gx = ClampGrid((int)(wx / CellW));
        int gy = ClampGrid((int)(wy / CellH));
        GridCell cell = Grid[gy * GridN + gx];
        float total = 0f;
        for (int tid = 0; tid < MaxTeams; tid++)
        {
            if (Teams[tid].Alive && world.AreTeamsHostile(myTeamId, tid))
                total += cell.TeamTurretDensity[tid];
        }
        return total;
    }

    public ThreatBreakdown GetEnemyThreatBreakdownAt(SimWorld world, int myTeamId, float wx, float wy, int cellRadius = 1)
    {
        int cx = ClampGrid((int)(wx / CellW));
        int cy = ClampGrid((int)(wy / CellH));
        int minX = Math.Max(0, cx - cellRadius), maxX = Math.Min(GridN - 1, cx + cellRadius);
        int minY = Math.Max(0, cy - cellRadius), maxY = Math.Min(GridN - 1, cy + cellRadius);

        float ground = 0f, air = 0f, naval = 0f, def = 0f;
        int cloaked = 0;
        for (int gy = minY; gy <= maxY; gy++)
        {
            for (int gx = minX; gx <= maxX; gx++)
            {
                GridCell cell = Grid[gy * GridN + gx];
                for (int tid = 0; tid < MaxTeams; tid++)
                {
                    if (!Teams[tid].Alive || !world.AreTeamsHostile(myTeamId, tid)) continue;
                    ground += cell.TeamGroundPower[tid];
                    air += cell.TeamAirPower[tid];
                    naval += cell.TeamNavalPower[tid];
                    def += cell.TeamDefensePower[tid];
                    cloaked += cell.TeamCloakedCount[tid];
                }
            }
        }
        return new ThreatBreakdown(ground, air, naval, def, cloaked);
    }

    public float GetEnemyPowerAt(SimWorld world, int myTeamId, float wx, float wy, int cellRadius = 1)
    {
        int cx = ClampGrid((int)(wx / CellW));
        int cy = ClampGrid((int)(wy / CellH));
        int minX = Math.Max(0, cx - cellRadius), maxX = Math.Min(GridN - 1, cx + cellRadius);
        int minY = Math.Max(0, cy - cellRadius), maxY = Math.Min(GridN - 1, cy + cellRadius);

        float total = 0f;
        for (int gy = minY; gy <= maxY; gy++)
        {
            for (int gx = minX; gx <= maxX; gx++)
            {
                GridCell cell = Grid[gy * GridN + gx];
                for (int tid = 0; tid < MaxTeams; tid++)
                {
                    if (Teams[tid].Alive && world.AreTeamsHostile(myTeamId, tid))
                        total += cell.TeamPower[tid];
                }
            }
        }
        return total;
    }

    public bool HasFriendlyNear(SimWorld world, int myTeamId, float wx, float wy, int cellRadius = 1)
    {
        if (world.CurrentMap == null) return false;
        int cx = ClampGrid((int)(wx / CellW));
        int cy = ClampGrid((int)(wy / CellH));
        int minX = Math.Max(0, cx - cellRadius), maxX = Math.Min(GridN - 1, cx + cellRadius);
        int minY = Math.Max(0, cy - cellRadius), maxY = Math.Min(GridN - 1, cy + cellRadius);

        for (int gy = minY; gy <= maxY; gy++)
        {
            for (int gx = minX; gx <= maxX; gx++)
            {
                GridCell c = Grid[gy * GridN + gx];
                for (int t = 0; t < MaxTeams; t++)
                {
                    if (Teams[t].Alive && world.AreTeamsAllied(myTeamId, t) &&
                        (c.TeamUnitCount[t] > 0 || c.TeamBuildingValue[t] > 0f))
                        return true;
                }
            }
        }
        return false;
    }

    public float GetNearestEnemyDistance(SimWorld world, int myTeamId, float wx, float wy)
    {
        float best = float.MaxValue;
        for (int tid = 0; tid < MaxTeams; tid++)
        {
            TeamSnapshot ts = Teams[tid];
            if (!ts.Alive || !world.AreTeamsHostile(myTeamId, tid)) continue;
            float dx = ts.CenterX - wx;
            float dy = ts.CenterY - wy;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < best) best = d;
        }
        return best;
    }

    public WWConnectivityReport AnalyzeConnectivity(SimWorld world, float x1, float y1, float x2, float y2)
        => WWMapBridge.AnalyzeConnectivity(world, x1, y1, x2, y2);

    public bool TryFindLandingShore(
        SimWorld world,
        float fromX,
        float fromY,
        float targetX,
        float targetY,
        bool requireWaterFromOrigin,
        out float shoreX,
        out float shoreY,
        int teamId = -1)
        => WWMapBridge.TryFindLandingShore(world, fromX, fromY, targetX, targetY, requireWaterFromOrigin, out shoreX, out shoreY, this, teamId);

    public bool HasFreePoolInBase(SimWorld world, AetherKingdomBrain.BaseZone baseZone)
        => FindFreePoolIndexInBase(world, baseZone, null, pickRandom: false) >= 0;

    public bool FindFreePoolInBase(SimWorld world, AetherKingdomBrain.BaseZone baseZone, AetherKingdomBrain.TeamState? state, out float poolX, out float poolY)
    {
        int idx = FindFreePoolIndexInBase(world, baseZone, state, pickRandom: true);
        if (idx >= 0)
        {
            poolX = PoolX[idx];
            poolY = PoolY[idx];
            return true;
        }
        poolX = 0f;
        poolY = 0f;
        return false;
    }

    private int FindFreePoolIndexInBase(SimWorld world, AetherKingdomBrain.BaseZone baseZone, AetherKingdomBrain.TeamState? state, bool pickRandom)
    {
        float r = baseZone.Radius;
        int chosen = -1;
        for (int i = 0; i < PoolCount; i++)
        {
            float px = PoolX[i];
            float py = PoolY[i];
            if (MathF.Abs(px - baseZone.X) > r || MathF.Abs(py - baseZone.Y) > r) continue;
            if (!WWMapBridge.IsPoolFreeAtWorld(world, px, py)) continue;
            if (!pickRandom) return i;
            if (chosen < 0 || (state != null && state.NextInt(0, 100) < 50))
                chosen = i;
        }
        return chosen;
    }

    public bool HasEnemyNearBase(SimWorld world, int myTeamId, AetherKingdomBrain.BaseZone baseZone, float extraRadius)
    {
        if (world.CurrentMap == null) return false;
        float rad = baseZone.Radius + extraRadius + 80f;
        float r2 = (baseZone.Radius + extraRadius) * (baseZone.Radius + extraRadius);
        int gx0 = ClampGrid((int)((baseZone.X - rad) / CellW));
        int gx1 = ClampGrid((int)((baseZone.X + rad) / CellW));
        int gy0 = ClampGrid((int)((baseZone.Y - rad) / CellH));
        int gy1 = ClampGrid((int)((baseZone.Y + rad) / CellH));
        UnitStore store = world.Store;

        for (int gy = gy0; gy <= gy1; gy++)
        {
            int rowOff = gy * GridN;
            for (int gx = gx0; gx <= gx1; gx++)
            {
                var list = Grid[rowOff + gx].Units;
                for (int k = 0; k < list.Count; k++)
                {
                    int s = list[k];
                    UnitFlags f = store.Flags[s];
                    if ((f & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active)
                        continue;
                    int utid = store.TeamId[s];
                    if ((uint)utid >= MaxTeams || utid == myTeamId) continue;
                    if (!world.AreTeamsHostile(myTeamId, utid)) continue;
                    float dx = store.PosX[s] - baseZone.X;
                    float dy = store.PosY[s] - baseZone.Y;
                    if (dx * dx + dy * dy <= r2)
                        return true;
                }
            }
        }
        return false;
    }

    public void RefreshBaseUnitsFromIntel(SimWorld world, AetherKingdomBrain.BaseZone baseZone, int teamId)
    {
        baseZone.BuildingsInBase.Clear();
        baseZone.DamagedOrIncompleteBuildings.Clear();
        baseZone.BuildersInBase.Clear();
        baseZone.BuildingCount = 0;
        baseZone.BuilderCount = 0;
        baseZone.IdleBuilderCount = 0;
        baseZone.EnemiesInBaseCount = 0;

        if (world.CurrentMap == null) return;
        float rad = baseZone.Radius + 80f;
        float r2 = baseZone.Radius * baseZone.Radius;
        int gx0 = ClampGrid((int)((baseZone.X - rad) / CellW));
        int gx1 = ClampGrid((int)((baseZone.X + rad) / CellW));
        int gy0 = ClampGrid((int)((baseZone.Y - rad) / CellH));
        int gy1 = ClampGrid((int)((baseZone.Y + rad) / CellH));
        UnitStore store = world.Store;

        for (int gy = gy0; gy <= gy1; gy++)
        {
            int rowOff = gy * GridN;
            for (int gx = gx0; gx <= gx1; gx++)
            {
                var list = Grid[rowOff + gx].Units;
                for (int k = 0; k < list.Count; k++)
                {
                    int s = list[k];
                    UnitFlags f = store.Flags[s];
                    if ((f & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active)
                        continue;
                    float dx = store.PosX[s] - baseZone.X;
                    float dy = store.PosY[s] - baseZone.Y;
                    if (dx * dx + dy * dy > r2) continue;

                    int utid = store.TeamId[s];
                    if (utid == teamId)
                    {
                        var uh = new UnitHandle(s, store.Gen[s]);
                        if ((f & UnitFlags.Building) != 0)
                        {
                            baseZone.BuildingsInBase.Add(uh);
                            baseZone.BuildingCount++;
                            if ((f & UnitFlags.UnderConstruction) != 0 || store.Hp[s] < store.MaxHp[s] - 1.0f)
                                baseZone.DamagedOrIncompleteBuildings.Add(uh);
                        }
                        else if ((f & UnitFlags.Builder) != 0)
                        {
                            baseZone.BuildersInBase.Add(uh);
                            baseZone.BuilderCount++;
                            OrderType ord = store.Order[s];
                            if (ord == OrderType.None || ord == OrderType.HoldPosition)
                                baseZone.IdleBuilderCount++;
                        }
                    }
                    else if ((uint)utid < MaxTeams && world.AreTeamsHostile(teamId, utid))
                    {
                        baseZone.EnemiesInBaseCount++;
                    }
                }
            }
        }
    }

    public static int ClampGrid(int g) => g < 0 ? 0 : (g >= GridN ? GridN - 1 : g);
}
