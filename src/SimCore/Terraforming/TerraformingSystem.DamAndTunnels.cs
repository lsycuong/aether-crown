using System;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Terraforming;

public sealed partial class TerraformingSystem
{
    public bool TryTriggerDamSluice(SimWorld world, int teamId, int structureSlot, bool bypassCdForTest = false)
    {
        if ((uint)structureSlot >= (uint)StructureCount) return false;
        ref var st = ref Structures[structureSlot];
        if (st.Active == 0 || st.Ruined != 0 || st.Kind != TerraformKind.TER_09_HydroAetherDam) return false;
        if (st.TeamId != teamId) return false;
        if (!bypassCdForTest && (st.CooldownTicks > 0 || st.WaterLevel < 50)) return false;

        st.PendingActionKind = 1; // DamSluice
        st.FuseTicksLeft = 120;   // 4s warning horn (PHASE_17 §4.1)
        PushDispatch(PendingTerraDispatchKind.DamFloodWarn, (byte)teamId, (short)structureSlot, 0, st.WorldX, st.WorldY);
        world.Combat.RecentSounds.Add(new SoundEvent("env_dam_flood_roar", st.WorldX, st.WorldY, AlwaysPlay: true));
        return true;
    }

    public bool TryBlowBridge(SimWorld world, int teamId, int structureSlot)
    {
        if ((uint)structureSlot >= (uint)StructureCount) return false;
        ref var st = ref Structures[structureSlot];
        if (st.Active == 0 || st.Ruined != 0 || st.Kind != TerraformKind.TER_05_StoneArchBridge) return false;
        if (st.TeamId != teamId) return false;
        st.PendingActionKind = 2; // BlowBridge
        st.FuseTicksLeft = 90;    // 3s fuse
        return true;
    }

    public bool TryActivateSmokescreen(SimWorld world, int teamId, int structureSlot)
    {
        if ((uint)structureSlot >= (uint)StructureCount) return false;
        ref var st = ref Structures[structureSlot];
        if (st.Active == 0 || st.Ruined != 0 || st.Kind != TerraformKind.TER_11_SmokescreenVent) return false;
        if (st.TeamId != teamId || st.CooldownTicks > 0) return false;
        st.ActiveTicksLeft = 900;  // 30s
        st.CooldownTicks = 2700;   // 90s
        return true;
    }

    public bool TryActivateGeoEngineSpire(
        SimWorld world,
        int teamId,
        int structureSlot,
        GeoEngineMode mode,
        int targetTileX,
        int targetTileY)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams || world.CurrentMap == null) return false;
        if ((uint)structureSlot >= (uint)StructureCount) return false;
        ref var st = ref Structures[structureSlot];
        if (st.Active == 0 || st.Ruined != 0 || st.Kind != TerraformKind.TER_12_GeoEngineSpire) return false;
        if (st.TeamId != teamId || GeoSpireCdTicks[teamId] > 0) return false;

        if (!world.InstantBuildEnabled)
        {
            var ss = world.Colony.Settlements;
            bool paid = false;
            for (int sid = 0; sid < ss.SettlementCount; sid++)
            {
                if (ss.Active[sid] && ss.OwnerTeam[sid] == teamId && ss.StockFuel[sid] >= 180f)
                {
                    ss.StockFuel[sid] -= 180f;
                    paid = true;
                    break;
                }
            }
            if (!paid)
            {
                if (world.Economy.GetTeam(teamId).Credits < 180) return false;
                world.Economy.GetTeam(teamId).Credits -= 180;
            }
        }

        RwTmxMap map = world.CurrentMap;
        int tx = Math.Clamp(targetTileX, 0, map.Width - 1);
        int ty = Math.Clamp(targetTileY, 0, map.Height - 1);
        float wx = (tx + 0.5f) * map.TileWidth;
        float wy = (ty + 0.5f) * map.TileHeight;

        GeoSpireCdTicks[teamId] = GeoSpireGlobalCdTicks;
        st.ActiveMode = (byte)mode;
        st.ActiveTicksLeft = mode == GeoEngineMode.EmpTempest ? (ushort)1800 : (ushort)5400;

        if (mode == GeoEngineMode.InstantThaw)
        {
            int r = 14;
            var landLayer = world.Pathing.GetLayer(MovementType.Land);
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy > r * r) continue;
                    int x = Math.Clamp(tx + dx, 0, map.Width - 1);
                    int y = Math.Clamp(ty + dy, 0, map.Height - 1);
                    int idx = y * map.Width + x;
                    TileSurfaceState s = TileDynamicFlagsHelper.GetSurfaceState(map.TerrainDynamicGrid[idx]);
                    if (s is TileSurfaceState.Frozen or TileSurfaceState.CrackedIce)
                    {
                        map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Dry);
                        map.TerrainGrid[idx] |= TileTerrainFlags.Water | TileTerrainFlags.DeepWater;
                        landLayer.SetBuildingRect(x, y, 1, 1, blocked: true);
                    }
                }
            }
            map.HasRuntimeTerrainEdits = true;
            MarkDirtyTiles(world, tx - r, ty - r, tx + r, ty + r);
            world.Ecology.DamageBrittleIceInRadius(world, wx, wy, r * map.TileWidth, 120f);
        }
        else if (mode == GeoEngineMode.RainExtinguish)
        {
            int r = 22;
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy > r * r) continue;
                    int x = Math.Clamp(tx + dx, 0, map.Width - 1);
                    int y = Math.Clamp(ty + dy, 0, map.Height - 1);
                    int idx = y * map.Width + x;
                    if (TileDynamicFlagsHelper.GetSurfaceState(map.TerrainDynamicGrid[idx]) == TileSurfaceState.Scorched)
                        map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(TileDynamicFlagsHelper.GetHeightTier(map.TerrainDynamicGrid[idx]), TileSurfaceState.Dry);
                }
            }
            map.HasRuntimeTerrainEdits = true;
        }
        else if (mode == GeoEngineMode.EmpTempest)
        {
            Span<int> buf = stackalloc int[64];
            int n = world.SpatialGrid.QueryRadius(world.Store, wx, wy, 22f * map.TileWidth, SpatialHashGrid.PlaneGround, buf);
            for (int i = 0; i < n; i++)
            {
                int u = buf[i];
                if (world.AreTeamsHostile(teamId, world.Store.TeamId[u]))
                    world.Store.Shield[u] = 0f;
            }
        }
        else if (mode == GeoEngineMode.WarmthDome)
        {
            world.Ecology.Season.MiracleWarmthTicks = Math.Max(world.Ecology.Season.MiracleWarmthTicks, (ushort)5400);
        }

        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.AetherOverload, wx, wy, wx, wy, 22f * 20f, teamId, 1.2f, 0x55EEFFFFu));
        return true;
    }

    public bool TryTransferThroughTunnel(SimWorld world, int structureSlot, int unitSlot)
    {
        if ((uint)structureSlot >= (uint)StructureCount || (uint)unitSlot >= UnitStore.Capacity) return false;
        ref var st = ref Structures[structureSlot];
        if (st.Active == 0 || st.Ruined != 0 || st.Kind != TerraformKind.TER_10_DwarfTunnel) return false;

        UnitStore store = world.Store;
        if ((store.Flags[unitSlot] & UnitFlags.Active) == 0 || (store.Flags[unitSlot] & (UnitFlags.Building | UnitFlags.Air)) != 0)
            return false;

        // Watchlist #5 & #11: Bans Titans & enforces 24 Supply/minute cap
        if (Titans.TitanAndRailSystem.IsTitanUnit(store, unitSlot)) return false;
        RwTmxMap? map = world.CurrentMap;
        if (map == null) return false;

        byte supply = (byte)Math.Clamp((int)(world.Registry?.GetUnitById(store.TypeId[unitSlot])?.Core.SupplyCost ?? 2), 1, 12);
        if (st.TunnelSupplyUsedMin + supply > 24) return false;

        st.TunnelSupplyUsedMin += supply;
        float ex = (st.ExitTileX + 0.5f) * map.TileWidth;
        float ey = (st.ExitTileY + 0.5f) * map.TileHeight;
        store.PosX[unitSlot] = ex;
        store.PosY[unitSlot] = ey;
        store.PrevPosX[unitSlot] = ex;
        store.PrevPosY[unitSlot] = ey;
        TotalTunnelTransfers++;
        return true;
    }

    private void StepStructures(SimWorld world, long tick)
    {
        for (int i = 0; i < StructureCount; i++)
        {
            ref var st = ref Structures[i];
            if (st.Active == 0 || st.Ruined != 0) continue;

            if (st.CooldownTicks > 0) st.CooldownTicks--;
            if (st.ActiveTicksLeft > 0) st.ActiveTicksLeft--;

            if (st.Kind == TerraformKind.TER_10_DwarfTunnel)
            {
                if (++st.TunnelResetTicks >= 1800) // 60s reset
                {
                    st.TunnelResetTicks = 0;
                    st.TunnelSupplyUsedMin = 0;
                }
            }

            if (st.Kind == TerraformKind.TER_09_HydroAetherDam && (tick % 30L) == 0L && st.WaterLevel < 100)
                st.WaterLevel++;

            if (st.FuseTicksLeft > 0)
            {
                st.FuseTicksLeft--;
                if (st.FuseTicksLeft == 0)
                {
                    if (st.PendingActionKind == 1)
                        LaunchDamFloodWavefront(world, ref st);
                    else if (st.PendingActionKind == 2)
                    {
                        st.Ruined = 1;
                        ApplyStructureTerrainFootprint(world, i, added: false);
                        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, st.WorldX, st.WorldY, st.WorldX, st.WorldY, 64f, st.TeamId, 0.8f, 0xFFAA44FFu));
                    }
                    st.PendingActionKind = 0;
                }
            }
        }
    }

    private void LaunchDamFloodWavefront(SimWorld world, ref TerraformStructure dam)
    {
        dam.WaterLevel = 0;
        dam.CooldownTicks = DamSluiceCdTicks;
        sbyte dx = dam.RiverDirX == 0 && dam.RiverDirY == 0 ? (sbyte)1 : dam.RiverDirX;
        sbyte dy = dam.RiverDirY;

        for (int i = 0; i < MaxWavefronts; i++)
        {
            if (Wavefronts[i].Active != 0) continue;
            Wavefronts[i] = new FloodWavefrontCell
            {
                Active = 1,
                SourceTeamId = dam.TeamId,
                TileX = dam.TileX,
                TileY = dam.TileY,
                DirX = dx,
                DirY = dy,
                StepsLeft = 48, // max 48 tiles downstream (PHASE_17 §4.1)
                AgeTicks = 0,
                StepAccumTicks = 0
            };
            break;
        }
        world.Combat.RecentSounds.Add(new SoundEvent("env_dam_flood_roar", dam.WorldX, dam.WorldY, AlwaysPlay: true));
    }

    private void StepWavefronts(SimWorld world)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null) return;
        Span<int> hits = stackalloc int[32];

        for (int i = 0; i < MaxWavefronts; i++)
        {
            ref var wf = ref Wavefronts[i];
            if (wf.Active == 0) continue;

            wf.AgeTicks++;
            wf.StepAccumTicks++;
            // Speed = 8 tiles/s -> ~1 tile every 4 ticks @ 30Hz
            if (wf.StepAccumTicks < 4) continue;
            wf.StepAccumTicks = 0;

            wf.TileX = (short)Math.Clamp(wf.TileX + wf.DirX, 1, map.Width - 2);
            wf.TileY = (short)Math.Clamp(wf.TileY + wf.DirY, 1, map.Height - 2);
            if (wf.StepsLeft > 0) wf.StepsLeft--;
            if (wf.StepsLeft == 0) { wf.Active = 0; continue; }

            // Mark 5 tiles perpendicular width Flooded + HPA* Dirty Sector
            int pxDir = wf.DirY == 0 ? 0 : 1;
            int pyDir = wf.DirX == 0 ? 0 : 1;
            for (int w = -5; w <= 5; w++)
            {
                int fx = Math.Clamp(wf.TileX + pxDir * w, 0, map.Width - 1);
                int fy = Math.Clamp(wf.TileY + pyDir * w, 0, map.Height - 1);
                int idx = fy * map.Width + fx;
                if (map.TerrainDynamicGrid.Length > idx)
                {
                    int ht = TileDynamicFlagsHelper.GetHeightTier(map.TerrainDynamicGrid[idx]);
                    map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(ht, TileSurfaceState.Flooded);
                }
            }
            map.HasRuntimeTerrainEdits = true;
            MarkDirtyTiles(world, wf.TileX - 5, wf.TileY - 5, wf.TileX + 5, wf.TileY + 5);

            float wx = (wf.TileX + 0.5f) * map.TileWidth;
            float wy = (wf.TileY + 0.5f) * map.TileHeight;
            SweepUnanchoredPontoons(world, wx, wy, 100f);

            int n = world.SpatialGrid.QueryRadius(world.Store, wx, wy, 100f, SpatialHashGrid.PlaneGround, hits);
            for (int h = 0; h < n; h++)
            {
                int u = hits[h];
                if ((world.Store.Flags[u] & (UnitFlags.Active | UnitFlags.Building | UnitFlags.Air)) != UnitFlags.Active) continue;
                float dmg = 260f;
                if (!world.AreTeamsHostile(wf.SourceTeamId, world.Store.TeamId[u])) dmg *= 0.35f; // 35% friendly
                if (HasStructureInRadius(TerraformKind.TER_04_FloodLevee, world.Store.PosX[u], world.Store.PosY[u], 4f * 20f))
                    dmg *= 0.30f; // -70% behind Flood Levee TER_04
                world.Combat.ApplySingleHitForTest(world, world.Registry!, u, dmg, 1f, 1f, wf.SourceTeamId, -1);
                world.Store.PosX[u] = Math.Clamp(world.Store.PosX[u] + wf.DirX * 80f, 20f, map.WorldWidth - 20f);
                world.Store.PosY[u] = Math.Clamp(world.Store.PosY[u] + wf.DirY * 80f, 20f, map.WorldHeight - 20f);
                TotalFloodHits++;
            }
            world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.WaterSplash, wx, wy, wx + wf.DirX * 40f, wy + wf.DirY * 40f, 96f, wf.SourceTeamId, 0.5f, 0x88DDFFFFu));
        }
    }

    private void SweepUnanchoredPontoons(SimWorld world, float wx, float wy, float radiusPx)
    {
        float rSq = radiusPx * radiusPx;
        for (int i = 0; i < StructureCount; i++)
        {
            ref var st = ref Structures[i];
            if (st.Active == 0 || st.Ruined != 0 || st.Kind != TerraformKind.TER_03_PontoonBridge) continue;
            float dx = st.WorldX - wx, dy = st.WorldY - wy;
            if (dx * dx + dy * dy <= rSq)
            {
                st.Ruined = 1;
                ApplyStructureTerrainFootprint(world, i, added: false);
            }
        }
    }
}
