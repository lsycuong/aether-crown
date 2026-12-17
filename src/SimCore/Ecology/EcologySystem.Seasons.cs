using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class EcologySystem
{
    public const int MaxIceSectors = 256;

    // Sparse river/lake sector ice integrity (4x4 tile clusters per 64x64 sector = 16x16 = 256 bytes/sector)
    private readonly ushort[] _iceSectorMap = new ushort[MaxIceSectors];
    private readonly byte[] _iceIntegrity = new byte[MaxIceSectors * 256];
    private int _iceSectorCount;

    public int BrokenIceCount { get; private set; }
    public int MiracleCastCount { get; private set; }

    public void SetSeason(SimWorld world, SeasonKind season, bool immediateVisual = false)
    {
        Season.CurrentSeason = season;
        Season.TransitionRowCursor = 0;
        Season.SeasonTicksLeft = Season.SeasonDurationTicks;
        world.Colony.SeasonOverride = season;
        if (immediateVisual)
            Season.WinterSnowFactor = season == SeasonKind.Winter ? 1.0f : 0.0f;

        if (world.CurrentMap != null && immediateVisual)
        {
            int sectorsY = (world.CurrentMap.Height + 63) / 64;
            for (int row = 0; row < sectorsY; row++)
                ApplySeasonTransitionToSectorRow(world, row);
            Season.TransitionRowCursor = (ushort)sectorsY;
        }
    }

    public bool TryCastWinterMiracle(SimWorld world, int settlementId)
    {
        var ss = world.Colony.Settlements;
        if ((uint)settlementId >= SettlementStore.MaxSettlements || !ss.Active[settlementId]) return false;
        if (ss.StockFuel[settlementId] < 35f && !world.InstantBuildEnabled) return false;

        if (!world.InstantBuildEnabled)
            ss.StockFuel[settlementId] -= 35f;

        Season.MiracleWarmthTicks = 5400; // 180s Sanctuary Warmth Miracle
        ss.StockRations[settlementId] = MathF.Min(5000f, ss.StockRations[settlementId] + 60f);
        ss.StatusFlags[settlementId] &= ~SettlementStatusFlags.Famine;

        for (int i = 0; i < world.Colony.VisualCitizenCount; i++)
        {
            ref var c = ref world.Colony.Citizens[i];
            if (c.Alive != 0 && c.HomeSettlementId == settlementId)
            {
                c.Mood = MathF.Min(100f, c.Mood + 18f);
                if (c.DiseaseId == CitizenDisease.WinterCold) c.DiseaseId = CitizenDisease.None;
            }
        }
        MiracleCastCount++;
        return true;
    }

    private void StepSeasons(SimWorld world, float dt)
    {
        if (Season.MiracleWarmthTicks > 0) Season.MiracleWarmthTicks--;
        if (Season.CataclysmCdTicks > 0) Season.CataclysmCdTicks--;

        // Smooth visual snow blend
        SeasonKind effSeason = world.Colony.SeasonOverride ?? Season.CurrentSeason;
        float targetSnow = effSeason == SeasonKind.Winter ? 1.0f : 0.0f;
        if (Season.MiracleWarmthTicks > 0 && targetSnow > 0.5f) targetSnow = 0.35f;
        float diff = targetSnow - Season.WinterSnowFactor;
        if (MathF.Abs(diff) > 0.002f)
            Season.WinterSnowFactor += Math.Clamp(diff, -dt * 0.25f, dt * 0.25f);
        else
            Season.WinterSnowFactor = targetSnow;

        // Auto-advance season when SeasonOverride is null
        if (world.Colony.SeasonOverride == null)
        {
            if (Season.SeasonTicksLeft > 0) Season.SeasonTicksLeft--;
            if (Season.SeasonTicksLeft <= 0)
            {
                SeasonKind next = (SeasonKind)(((int)Season.CurrentSeason + 1) % 4);
                Season.CurrentSeason = next;
                Season.SeasonTicksLeft = Season.SeasonDurationTicks;
                Season.TransitionRowCursor = 0;
            }
        }

        // Staggered Season Transition: max 2 sector rows per tick (PHASE_17 §5.2)
        if (world.CurrentMap != null)
        {
            int sectorsY = (world.CurrentMap.Height + 63) / 64;
            int rowsDone = 0;
            while (Season.TransitionRowCursor < sectorsY && rowsDone < 2)
            {
                ApplySeasonTransitionToSectorRow(world, Season.TransitionRowCursor);
                Season.TransitionRowCursor++;
                rowsDone++;
            }

            // Brittle Ice weight decay on frozen river/lake clusters during Winter
            if (Season.CurrentSeason == SeasonKind.Winter && (world.TickNumber % 15L) == 0L)
                StepBrittleIceUnitLoads(world);
        }
    }

    private void ApplySeasonTransitionToSectorRow(SimWorld world, int sectorRow)
    {
        RwTmxMap map = world.CurrentMap!;
        int mw = map.Width;
        int mh = map.Height;
        if (map.TerrainDynamicGrid.Length < mw * mh || map.TerrainGrid.Length < mw * mh) return;
        int y0 = sectorRow * 64;
        int y1 = Math.Min(mh, y0 + 64);
        bool isWinter = Season.CurrentSeason == SeasonKind.Winter;
        bool isSummer = Season.CurrentSeason == SeasonKind.Summer;
        bool isAutumn = Season.CurrentSeason == SeasonKind.Autumn;
        var landLayer = world.Pathing.GetLayer(MovementType.Land);
        var hoverLayer = world.Pathing.GetLayer(MovementType.Hover);
        bool anyDirty = false;

        for (int y = y0; y < y1; y++)
        {
            int rowOff = y * mw;
            for (int x = 0; x < mw; x++)
            {
                int idx = rowOff + x;
                TileTerrainFlags tf = map.TerrainGrid[idx];
                byte dyn = map.TerrainDynamicGrid[idx];
                int hTier = TileDynamicFlagsHelper.GetHeightTier(dyn);
                TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(dyn);

                // Summer Monsoon Flood on HeightTier == 0 land unless Flood Levee (TER_04) protects it
                bool isLandTile = (tf & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater | TileTerrainFlags.Lava | TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff)) == 0;
                if (isSummer && isLandTile && hTier == 0 && surf == TileSurfaceState.Dry)
                {
                    if (((x * 73856093 ^ y * 19349663) & 15) == 0 &&
                        !world.Terraforming.HasStructureInRadius(Terraforming.TerraformKind.TER_04_FloodLevee, x * map.TileWidth, y * map.TileHeight, 8f * map.TileWidth))
                    {
                        map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(hTier, TileSurfaceState.Flooded);
                    }
                    continue;
                }
                if (!isSummer && isLandTile && surf == TileSurfaceState.Flooded)
                {
                    map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(hTier, TileSurfaceState.Dry);
                }

                if ((tf & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater)) == 0) continue;
                if ((tf & (TileTerrainFlags.DeepWater | TileTerrainFlags.WaterBridge | TileTerrainFlags.Lava)) != 0) continue;

                if (isWinter && surf != TileSurfaceState.Frozen && surf != TileSurfaceState.CrackedIce)
                {
                    if (world.Terraforming.HasStructureInRadius(Terraforming.TerraformKind.TER_07_IcebreakerPylon, x * map.TileWidth, y * map.TileHeight, 8f * map.TileWidth))
                        continue;
                    map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(hTier, TileSurfaceState.Frozen);
                    landLayer.SetBuildingRect(x, y, 1, 1, blocked: false);
                    hoverLayer.SetBuildingRect(x, y, 1, 1, blocked: false);
                    SetIceClusterIntegrity(map, x, y, 100);
                    anyDirty = true;
                }
                else if (isAutumn && (tf & TileTerrainFlags.ShallowWater) != 0)
                {
                    // Autumn dries shallow rivers into walkable dry bed
                    landLayer.SetBuildingRect(x, y, 1, 1, blocked: false);
                    anyDirty = true;
                }
                else if (!isWinter && (surf == TileSurfaceState.Frozen || surf == TileSurfaceState.CrackedIce))
                {
                    // Keep permanent tundra ice frozen
                    if (map.BiomeGrid.Length > idx && map.BiomeGrid[idx] == (byte)BiomeId.PrismfrostTundra) continue;
                    map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(hTier, TileSurfaceState.Dry);
                    landLayer.SetBuildingRect(x, y, 1, 1, blocked: true);
                    anyDirty = true;
                }
            }
        }
        if (anyDirty)
        {
            map.HasRuntimeTerrainEdits = true;
            Terraforming.TerraformingSystem.MarkDirtyTiles(world, 0, y0, mw - 1, y1 - 1);
        }
    }

    private void StepBrittleIceUnitLoads(SimWorld world)
    {
        RwTmxMap map = world.CurrentMap!;
        if (map.TerrainDynamicGrid.Length < map.Width * map.Height) return;
        UnitStore store = world.Store;
        int active = store.ActiveCount;

        for (int i = 0; i < active; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & (UnitFlags.Air | UnitFlags.Building)) != 0) continue;
            MovementType mt = store.MoveType[s];
            if (mt is MovementType.Hover or MovementType.Water or MovementType.Air) continue;

            ArmorClass ac = (ArmorClass)(store.ArmorAndDmgClass[s] >> 4);
            if (ac is not (ArmorClass.Heavy or ArmorClass.Fortified) && (store.Flags[s] & UnitFlags.Experimental) == 0)
                continue;

            int tx = Math.Clamp((int)(store.PosX[s] / map.TileWidth), 0, map.Width - 1);
            int ty = Math.Clamp((int)(store.PosY[s] / map.TileHeight), 0, map.Height - 1);
            int idx = ty * map.Width + tx;
            TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(map.TerrainDynamicGrid[idx]);
            if (surf is not (TileSurfaceState.Frozen or TileSurfaceState.CrackedIce)) continue;

            float dmg = (store.Flags[s] & UnitFlags.Experimental) != 0 ? 10f : 3f;
            DamageIceCluster(world, tx, ty, dmg);
        }
    }

    public void DamageBrittleIceInRadius(SimWorld world, float wx, float wy, float radiusPx, float iceDamage)
    {
        if (world.CurrentMap == null) return;
        RwTmxMap map = world.CurrentMap;
        int cx = (int)(wx / map.TileWidth);
        int cy = (int)(wy / map.TileHeight);
        int rTiles = Math.Max(1, (int)(radiusPx / map.TileWidth));

        for (int dy = -rTiles; dy <= rTiles; dy += 4)
        {
            for (int dx = -rTiles; dx <= rTiles; dx += 4)
            {
                if (dx * dx + dy * dy > rTiles * rTiles) continue;
                int tx = Math.Clamp(cx + dx, 0, map.Width - 1);
                int ty = Math.Clamp(cy + dy, 0, map.Height - 1);
                DamageIceCluster(world, tx, ty, iceDamage);
            }
        }
    }

    public void DamageIceCluster(SimWorld world, int tx, int ty, float amount)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null || map.TerrainDynamicGrid.Length < map.Width * map.Height) return;

        int cur = GetOrInitIceClusterIntegrity(map, tx, ty);
        if (cur <= 0) return;

        int next = Math.Max(0, cur - (int)MathF.Ceiling(amount));
        SetIceClusterIntegrity(map, tx, ty, (byte)next);

        int bx = (tx / 4) * 4;
        int by = (ty / 4) * 4;
        int bxEnd = Math.Min(map.Width, bx + 4);
        int byEnd = Math.Min(map.Height, by + 4);

        if (next <= 40 && next > 0)
        {
            bool newlyCracked = false;
            for (int y = by; y < byEnd; y++)
            {
                for (int x = bx; x < bxEnd; x++)
                {
                    int idx = y * map.Width + x;
                    if (TileDynamicFlagsHelper.GetSurfaceState(map.TerrainDynamicGrid[idx]) == TileSurfaceState.Frozen)
                    {
                        int hTier = TileDynamicFlagsHelper.GetHeightTier(map.TerrainDynamicGrid[idx]);
                        map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(hTier, TileSurfaceState.CrackedIce);
                        newlyCracked = true;
                    }
                }
            }
            if (newlyCracked)
            {
                float cwx = (bx + 2f) * map.TileWidth;
                float cwy = (by + 2f) * map.TileHeight;
                world.Combat.RecentSounds.Add(new SoundEvent("env_ice_crack_warn", cwx, cwy, AlwaysPlay: true));
                world.Terraforming.PushDispatch(Terraforming.PendingTerraDispatchKind.BrittleIceCrack, 0, (short)(bx + by * 128), 0, cwx, cwy);
            }
        }
        else if (next == 0)
        {
            ShatterIceCluster(world, map, bx, by, bxEnd, byEnd);
        }
    }

    private void ShatterIceCluster(SimWorld world, RwTmxMap map, int bx, int by, int bxEnd, int byEnd)
    {
        var landLayer = world.Pathing.GetLayer(MovementType.Land);
        for (int y = by; y < byEnd; y++)
        {
            for (int x = bx; x < bxEnd; x++)
            {
                int idx = y * map.Width + x;
                TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(map.TerrainDynamicGrid[idx]);
                if (surf is TileSurfaceState.Frozen or TileSurfaceState.CrackedIce)
                {
                    int hTier = TileDynamicFlagsHelper.GetHeightTier(map.TerrainDynamicGrid[idx]);
                    map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(hTier, TileSurfaceState.Dry);
                    map.TerrainGrid[idx] |= TileTerrainFlags.Water | TileTerrainFlags.DeepWater;
                    landLayer.SetBuildingRect(x, y, 1, 1, blocked: true);
                }
            }
        }
        BrokenIceCount++;

        float cx = (bx + 2f) * map.TileWidth;
        float cy = (by + 2f) * map.TileHeight;
        Span<int> victims = stackalloc int[32];
        int n = world.SpatialGrid.QueryRadius(world.Store, cx, cy, 48f, SpatialHashGrid.PlaneGround, victims);
        for (int i = 0; i < n; i++)
        {
            int v = victims[i];
            if ((world.Store.Flags[v] & (UnitFlags.Active | UnitFlags.Building | UnitFlags.Air)) != UnitFlags.Active) continue;
            MovementType mt = world.Store.MoveType[v];
            if (mt is MovementType.Hover or MovementType.Water or MovementType.Air) continue;
            world.Combat.ApplySingleHitForTest(world, world.Registry!, v, 99999f, 1f, 1f, -1, -1);
        }
        map.HasRuntimeTerrainEdits = true;
        Terraforming.TerraformingSystem.MarkDirtyTiles(world, bx, by, bxEnd - 1, byEnd - 1);
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, cx, cy, cx, cy, 46f, 0, 0.5f, 0x77EEFFFFu));
        world.Combat.RecentSounds.Add(new SoundEvent("env_ice_break_splash", cx, cy, AlwaysPlay: true));
    }

    private int GetOrInitIceClusterIntegrity(RwTmxMap map, int tx, int ty)
    {
        int sx = tx / 64;
        int sy = ty / 64;
        ushort secKey = (ushort)((sy << 8) | (sx & 0xFF));
        int secIdx = FindOrAllocIceSector(secKey);
        if (secIdx < 0) return 100;

        int lx = (tx % 64) / 4;
        int ly = (ty % 64) / 4;
        return _iceIntegrity[secIdx * 256 + ly * 16 + lx];
    }

    private void SetIceClusterIntegrity(RwTmxMap map, int tx, int ty, byte val)
    {
        int sx = tx / 64;
        int sy = ty / 64;
        ushort secKey = (ushort)((sy << 8) | (sx & 0xFF));
        int secIdx = FindOrAllocIceSector(secKey);
        if (secIdx < 0) return;

        int lx = (tx % 64) / 4;
        int ly = (ty % 64) / 4;
        _iceIntegrity[secIdx * 256 + ly * 16 + lx] = val;
    }

    private int FindOrAllocIceSector(ushort key)
    {
        for (int i = 0; i < _iceSectorCount; i++)
            if (_iceSectorMap[i] == key) return i;
        if (_iceSectorCount >= MaxIceSectors) return -1;
        int idx = _iceSectorCount++;
        _iceSectorMap[idx] = key;
        Array.Fill(_iceIntegrity, (byte)100, idx * 256, 256);
        return idx;
    }
}
