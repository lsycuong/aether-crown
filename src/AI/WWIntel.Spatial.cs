using System;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public sealed partial class WWIntel
{
    private void AccumulateGridCellStats(
        SimWorld world,
        UnitStore store,
        int s,
        int tid,
        float x,
        float y,
        bool isBuilding,
        WWUnitProfile prof,
        GridCell cell)
    {
        cell.TeamUnitCount[tid]++;
        float cellScore = prof.PowerScore;

        if (isBuilding)
        {
            float bVal = prof.Price + (prof.IsCommandCenter ? 15000f : 0f);
            if (prof.IsNukeSilo) bVal += 25000f;
            if (prof.Role == WWRole.FACTORY_EXP) bVal += 16000f;
            cell.TeamBuildingValue[tid] += bVal;
            cellScore = bVal;

            if (prof.CanAttack || prof.IsLaserDef)
            {
                cell.TeamDefensePower[tid] += prof.PowerScore;
                SplashTurretCoverage(tid, x, y, prof);
            }
        }
        else
        {
            cell.TeamPower[tid] += prof.PowerScore;
            if (prof.IsFlying) cell.TeamAirPower[tid] += prof.PowerScore;
            else if (prof.IsNaval) cell.TeamNavalPower[tid] += prof.PowerScore;
            else cell.TeamGroundPower[tid] += prof.PowerScore;

            bool isCloakedOrSub = (store.Flags[s] & UnitFlags.Submerged) != 0 || store.Height[s] <= -1.0f;
            if (isCloakedOrSub) cell.TeamCloakedCount[tid]++;
            if (prof.CanHitAir) cell.TeamAA[tid]++;
        }

        if (prof.Role == WWRole.TURRET_AA || prof.IsAntiNuke)
            cell.TeamAA[tid] += 2;

        if (cellScore > cell.TeamAnchorScore[tid])
        {
            cell.TeamAnchorScore[tid] = cellScore;
            cell.TeamAnchorSlot[tid] = s;
        }
        if (!prof.IsFlying && !prof.IsNaval && cellScore > cell.TeamLandAnchorScore[tid])
        {
            cell.TeamLandAnchorScore[tid] = cellScore;
            cell.TeamLandAnchorSlot[tid] = s;
        }
    }

    private void SplashTurretCoverage(int tid, float wx, float wy, WWUnitProfile prof)
    {
        float rad = MathF.Max(140f, prof.Range > 0f ? prof.Range : prof.Def.Core.NanoRange);
        float weight = prof.Role == WWRole.TURRET_AA ? 0.85f : 1.0f + prof.TechTier * 0.25f;
        int gx0 = ClampGrid((int)((wx - rad) / CellW));
        int gx1 = ClampGrid((int)((wx + rad) / CellW));
        int gy0 = ClampGrid((int)((wy - rad) / CellH));
        int gy1 = ClampGrid((int)((wy + rad) / CellH));
        float r2 = rad * rad;

        for (int gy = gy0; gy <= gy1; gy++)
        {
            float nearY = Math.Clamp(wy, gy * CellH, (gy + 1) * CellH);
            float dy = nearY - wy;
            for (int gx = gx0; gx <= gx1; gx++)
            {
                float nearX = Math.Clamp(wx, gx * CellW, (gx + 1) * CellW);
                float dx = nearX - wx;
                float d2 = dx * dx + dy * dy;
                if (d2 <= r2)
                {
                    float falloff = 1.0f - 0.45f * MathF.Sqrt(d2) / rad;
                    Grid[gy * GridN + gx].TeamTurretDensity[tid] += weight * falloff;
                }
            }
        }
    }

    private void SplashAntiNukeCoverage(int tid, float wx, float wy, int ammo, float radius)
    {
        if (ammo <= 0) return;
        float rad = MathF.Max(550f, radius);
        int gx0 = ClampGrid((int)((wx - rad) / CellW));
        int gx1 = ClampGrid((int)((wx + rad) / CellW));
        int gy0 = ClampGrid((int)((wy - rad) / CellH));
        int gy1 = ClampGrid((int)((wy + rad) / CellH));
        float r2 = rad * rad;

        for (int gy = gy0; gy <= gy1; gy++)
        {
            float nearY = Math.Clamp(wy, gy * CellH, (gy + 1) * CellH);
            float dy = nearY - wy;
            for (int gx = gx0; gx <= gx1; gx++)
            {
                float nearX = Math.Clamp(wx, gx * CellW, (gx + 1) * CellW);
                float dx = nearX - wx;
                if (dx * dx + dy * dy <= r2)
                    Grid[gy * GridN + gx].TeamAntiNukeAmmoCover[tid] += ammo;
            }
        }
    }

    private void ClassifyUnitIntoSnapshot(
        SimWorld world,
        UnitStore store,
        int s,
        int tid,
        float x,
        float y,
        bool isBuilding,
        bool isUnderConstruct,
        bool inTransport,
        WWUnitProfile prof,
        TeamSnapshot ts)
    {
        var handle = new UnitHandle(s, store.Gen[s]);
        bool built = !isUnderConstruct;
        if (prof.IsBug) ts.BugUnitCount++;
        else if (!prof.IsSkirmishExcluded) ts.NonBugUnitCount++;

        if (isBuilding)
        {
            if (built)
                ts.EstimatedIncome += (int)(prof.Def.Core.GenerationCredits / MathF.Max(0.3f, prof.Def.Core.GenerationDelay));

            if (prof.IsCommandCenter)
            {
                ts.CommandCenters.Add(handle);
                ts.BaseCount++;
            }

            if (built && world.Registry != null && WWUnitBridge.HasUpgradeAction(prof.Def, world.Registry))
                ts.UpgradableBuildings.Add(handle);

            if (built && WWUnitBridge.IsFactory(prof))
                ts.Factories.Add(handle);

            switch (prof.Role)
            {
                case WWRole.FACTORY_LAND: ts.FactoriesLand++; break;
                case WWRole.FACTORY_AIR: ts.FactoriesAir++; break;
                case WWRole.FACTORY_SEA: ts.FactoriesSea++; break;
                case WWRole.FACTORY_MECH: ts.FactoriesMech++; break;
                case WWRole.FACTORY_EXP: ts.FactoriesExp++; break;
                case WWRole.ECON_EXTRACTOR:
                    ts.Extractors++;
                    MarkPoolOwner(x, y, tid);
                    break;
                case WWRole.ECON_FABRICATOR: ts.Fabricators++; break;
                case WWRole.TURRET_GROUND: ts.TurretsGround++; break;
                case WWRole.TURRET_AA: ts.TurretsAA++; break;
                case WWRole.DEFENSE_LASER: ts.LaserDefs++; break;
                case WWRole.DEFENSE_REPAIR:
                    ts.RepairBays++;
                    if (built) ts.RepairBayList.Add(handle);
                    break;
                case WWRole.OUTPOST: ts.Outposts++; break;
                case WWRole.SUPER_NUKE:
                    ts.NukeSilos++;
                    ts.NukeSiloList.Add(handle);
                    break;
                case WWRole.SUPER_ANTINUKE:
                    ts.AntiNukes++;
                    ts.AntiNukeList.Add(handle);
                    float coverRad = prof.Def.Core.NanoRange > 0f ? MathF.Max(prof.Def.Core.NanoRange, DefaultAntiNukeCoverRadius) : DefaultAntiNukeCoverRadius;
                    ts.AntiNukeBubbles.Add(new AntiNukeBubble(x, y, store.Ammo[s], coverRad));
                    SplashAntiNukeCoverage(tid, x, y, store.Ammo[s], coverRad);
                    break;
            }
            return;
        }

        if (built && prof.IsModularSpider && world.Registry != null && WWUnitBridge.HasUpgradeAction(prof.Def, world.Registry))
            ts.UpgradableBuildings.Add(handle);

        if (prof.Role == WWRole.BUILDER_BASIC || prof.Role == WWRole.COMBAT_ENGINEER)
        {
            if (prof.Role == WWRole.BUILDER_BASIC) ts.Builders++;
            else ts.CombatEngineers++;
            if (!inTransport && built) ts.BuildersList.Add(handle);
            if (prof.Role == WWRole.COMBAT_ENGINEER)
            {
                ts.TotalCombatPower += prof.PowerScore * 0.5f;
                if (!inTransport && built && store.Order[s] == OrderType.None)
                    ts.EscortCandidates.Add(handle);
            }
            return;
        }

        if (prof.Role == WWRole.TRANSPORT)
        {
            ts.Transports++;
            ts.TransportsList.Add(handle);
            if (world.Economy.GetCargoCount(s) > 0)
                ts.LoadedTransports.Add(handle);
            return;
        }
        if (prof.IsTransport && world.Economy.GetCargoCount(s) > 0)
        {
            ts.LoadedTransports.Add(handle);
        }

        if (prof.IsSkirmishExcluded || !prof.CanAttack) return;

        ts.TotalCombatUnits++;
        ts.TotalCombatPower += prof.PowerScore;
        if (built && !inTransport)
        {
            ts.CombatUnits.Add(handle);
            bool seaCross = prof.IsHover || prof.LowerName.Contains("amphibious");
            if (seaCross) ts.HoverCombat++;
            else if (!prof.IsFlying && !prof.IsNaval) ts.LandLockedCombat++;

            OrderType ord = store.Order[s];
            if (ord == OrderType.None || ord == OrderType.Patrol)
                ts.AvailableCombatUnits.Add(handle);

            if (ord == OrderType.None)
            {
                ts.IdleCombatUnits.Add(handle);
                if (prof.Role is WWRole.ANTI_AIR_GROUND or WWRole.AIR_INTERCEPTOR or WWRole.NAVAL_AA)
                    ts.EscortCandidates.Add(handle);
                if (!prof.IsExperimental && (prof.IsFlying || prof.IsHover || prof.Role == WWRole.NAVAL_SUB || (prof.Speed >= 54f && prof.Price <= 1600)))
                    ts.PatrolCandidates.Add(handle);
            }

            if (prof.IsExperimental || prof.Price >= 12000)
            {
                ts.VipUnits.Add(handle);
                if (store.Hp[s] < store.MaxHp[s] * 0.45f)
                    ts.DamagedTitans.Add(handle);
            }
            else if (prof.Role == WWRole.SIEGE_ARTILLERY && prof.Price >= 2500)
            {
                ts.VipUnits.Add(handle);
            }
        }

        switch (prof.Role)
        {
            case WWRole.FRONTLINE_ARMOR: ts.GroundArmor++; break;
            case WWRole.SIEGE_ARTILLERY: ts.Artillery++; break;
            case WWRole.ANTI_AIR_GROUND: ts.GroundAA++; break;
            case WWRole.AIR_INTERCEPTOR: ts.AirTotal++; ts.AirInterceptor++; break;
            case WWRole.AIR_GUNSHIP: ts.AirTotal++; ts.AirGunship++; break;
            case WWRole.AIR_BOMBER: ts.AirTotal++; ts.AirBomber++; break;
            case WWRole.NAVAL_SURFACE: ts.NavalSurface++; break;
            case WWRole.NAVAL_AA: ts.NavalAA++; break;
            case WWRole.NAVAL_SUB: ts.NavalSub++; break;
            case WWRole.NAVAL_SIEGE: ts.NavalSiege++; break;
            case WWRole.TITAN_EXP: ts.Experimentals++; break;
        }
    }

    private void FinalizeTeamSnapshots(
        SimWorld world,
        long nowTick,
        double[] sumX,
        double[] sumY,
        int[] posCount,
        AetherKingdomBrain.TeamState[]? states,
        float baseZoneRadius)
    {
        int aliveCount = 0;
        for (int t = 0; t < MaxTeams; t++)
        {
            TeamSnapshot ts = Teams[t];
            if (!ts.Alive) continue;
            aliveCount++;
            if (posCount[t] > 0)
            {
                ts.CenterX = (float)(sumX[t] / posCount[t]);
                ts.CenterY = (float)(sumY[t] / posCount[t]);
            }
            if (ts.BaseCount == 0 && ts.Factories.Count > 0)
                ts.BaseCount = 1;
            double incMult = world.Economy.GetTeam(t).GetEffectiveIncomeMultiplier(world.IncomeMultiplier);
            ts.EstimatedIncome = Math.Max(0, (int)(ts.EstimatedIncome * incMult + 0.5));
        }
        AliveTeamCount = aliveCount;

        UnitStore store = world.Store;
        for (int tid = 0; tid < MaxTeams; tid++)
        {
            TeamSnapshot ts = Teams[tid];
            if (!ts.Alive) continue;

            PopulateBaseZoneAndForceSplit(world, store, ts, tid, states, baseZoneRadius);

            float bestThreat = 0f;
            float bestDx = ts.CenterX;
            float bestDy = ts.CenterY;

            for (int c = 0; c < ts.CommandCenters.Count; c++)
            {
                UnitHandle cc = ts.CommandCenters[c];
                if (!store.IsAlive(cc)) continue;
                float cx = store.PosX[cc.Index];
                float cy = store.PosY[cc.Index];
                float ep = GetEnemyPowerAt(world, tid, cx, cy, 1);
                if (ep > bestThreat)
                {
                    bestThreat = ep;
                    bestDx = cx;
                    bestDy = cy;
                }
            }
            if (ts.CommandCenters.Count == 0 && ts.TotalUnits > 0)
                bestThreat = GetEnemyPowerAt(world, tid, ts.CenterX, ts.CenterY, 1);

            if (ts.AttackedBuilding.IsValid)
            {
                if (!ts.AttackedBuildingAttacker.IsValid)
                    ts.AttackedBuildingAttacker = FindNearestEnemyAnchor(world, tid, ts.AttackedBuildingX, ts.AttackedBuildingY);

                float bThreat = GetEnemyPowerAt(world, tid, ts.AttackedBuildingX, ts.AttackedBuildingY, 1);
                if (bThreat >= 8.0f && bThreat > bestThreat)
                {
                    bestThreat = bThreat;
                    bestDx = ts.AttackedBuildingX;
                    bestDy = ts.AttackedBuildingY;
                }
            }

            if (bestThreat >= 10.0f)
            {
                ts.UnderMajorAttack = true;
                ts.DistressX = bestDx;
                ts.DistressY = bestDy;
                ts.DistressThreat = bestThreat;
            }

            if (PoolCount > 0)
            {
                float maxPoolD2 = 1500f * 1500f;
                for (int pIdx = 0; pIdx < PoolCount; pIdx++)
                {
                    if (PoolOwnerTeam[pIdx] != -1) continue;
                    float px = PoolX[pIdx];
                    float py = PoolY[pIdx];
                    bool nearBase = false;
                    for (int b = 0; b < ts.BaseZonesIntel.Count; b++)
                    {
                        float dx = px - ts.BaseZonesIntel[b].X;
                        float dy = py - ts.BaseZonesIntel[b].Y;
                        if (dx * dx + dy * dy <= maxPoolD2) { nearBase = true; break; }
                    }
                    if (!nearBase) continue;
                    if (GetEnemyPowerAt(world, tid, px, py, 1) > 1.0f) continue;
                    ts.HasSafeNearbyPool = true;
                    break;
                }
            }
        }

        for (int tid = 0; tid < MaxTeams; tid++)
        {
            TeamSnapshot ts = Teams[tid];
            if (!ts.Alive) continue;
            float worstAllyThreat = 0f;
            for (int other = 0; other < MaxTeams; other++)
            {
                if (other == tid || !Teams[other].Alive || !Teams[other].UnderMajorAttack) continue;
                if (!world.AreTeamsAllied(tid, other)) continue;
                if (Teams[other].DistressThreat > worstAllyThreat)
                {
                    worstAllyThreat = Teams[other].DistressThreat;
                    ts.AllyUnderAttack = true;
                    ts.AllyDistressTeamId = other;
                    ts.AllyDistressX = Teams[other].DistressX;
                    ts.AllyDistressY = Teams[other].DistressY;
                    ts.AllyDistressThreat = worstAllyThreat;
                }
            }
        }
    }

    private void PopulateBaseZoneAndForceSplit(
        SimWorld world,
        UnitStore store,
        TeamSnapshot ts,
        int tid,
        AetherKingdomBrain.TeamState[]? states,
        float baseZoneRadius)
    {
        if (states != null && states[tid].BaseZones.Count > 0)
        {
            var bzList = states[tid].BaseZones;
            for (int i = 0; i < bzList.Count; i++)
            {
                var bz = bzList[i];
                float r = bz.Kind == AetherKingdomBrain.BaseZoneKind.Main ? baseZoneRadius : baseZoneRadius * 0.85f;
                var tb = GetEnemyThreatBreakdownAt(world, tid, bz.X, bz.Y, 1);
                ts.BaseZonesIntel.Add(new BaseZoneIntel
                {
                    BaseIndex = i, X = bz.X, Y = bz.Y, Radius = r,
                    NearEnemyGroundPower = tb.GroundPower, NearEnemyAirPower = tb.AirPower,
                    NearEnemyNavalPower = tb.NavalPower, NearEnemyDefensePower = tb.DefensePower,
                    NearEnemyCloakedCount = tb.CloakedCount
                });
            }
        }
        else if (ts.CommandCenters.Count > 0)
        {
            for (int i = 0; i < ts.CommandCenters.Count; i++)
            {
                UnitHandle cc = ts.CommandCenters[i];
                if (!store.IsAlive(cc)) continue;
                float cx = store.PosX[cc.Index];
                float cy = store.PosY[cc.Index];
                var tb = GetEnemyThreatBreakdownAt(world, tid, cx, cy, 1);
                ts.BaseZonesIntel.Add(new BaseZoneIntel
                {
                    BaseIndex = i, X = cx, Y = cy, Radius = baseZoneRadius,
                    NearEnemyGroundPower = tb.GroundPower, NearEnemyAirPower = tb.AirPower,
                    NearEnemyNavalPower = tb.NavalPower, NearEnemyDefensePower = tb.DefensePower,
                    NearEnemyCloakedCount = tb.CloakedCount
                });
            }
        }
        else
        {
            var tb = GetEnemyThreatBreakdownAt(world, tid, ts.CenterX, ts.CenterY, 1);
            ts.BaseZonesIntel.Add(new BaseZoneIntel
            {
                BaseIndex = 0, X = ts.CenterX, Y = ts.CenterY, Radius = baseZoneRadius,
                NearEnemyGroundPower = tb.GroundPower, NearEnemyAirPower = tb.AirPower,
                NearEnemyNavalPower = tb.NavalPower, NearEnemyDefensePower = tb.DefensePower,
                NearEnemyCloakedCount = tb.CloakedCount
            });
        }

        for (int i = 0; i < ts.CombatUnits.Count; i++)
        {
            int s = ts.CombatUnits[i].Index;
            float ux = store.PosX[s];
            float uy = store.PosY[s];
            float unitPower = 1f + store.MaxHp[s] / 450f;
            int nearestBase = -1;
            for (int b = 0; b < ts.BaseZonesIntel.Count; b++)
            {
                BaseZoneIntel bz = ts.BaseZonesIntel[b];
                float dx = ux - bz.X;
                float dy = uy - bz.Y;
                if (dx * dx + dy * dy <= bz.Radius * bz.Radius) { nearestBase = b; break; }
            }
            if (nearestBase >= 0)
            {
                ts.NearBaseCombatUnits++;
                ts.NearBaseCombatPower += unitPower;
                ts.BaseZonesIntel[nearestBase].NearFriendlyCombatCount++;
                ts.BaseZonesIntel[nearestBase].NearFriendlyCombatPower += unitPower;
            }
            else
            {
                ts.DistantCombatUnits++;
                ts.DistantCombatPower += unitPower;
            }
        }
    }
}
