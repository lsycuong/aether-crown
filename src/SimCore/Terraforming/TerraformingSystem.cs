using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Terraforming;

/// <summary>
/// Deterministic 30Hz zero-allocation controller for Phase 17:
/// 6 Dynamic Cataclysms, 12 Tactical Terraforming Structures, Dam Flood Wavefront,
/// Dwarf Tunnels, Arcane Geo-Engine Spire, SeasonHazardFlags (64 KB), and RLE Delta-Mask sync.
/// </summary>
public sealed partial class TerraformingSystem
{
    public const int MaxCataclysms = 4;
    public const int MaxStructures = 256;
    public const int MaxWavefronts = 64;
    public const int MaxRewardNodes = 32;
    public const int MaxPendingDispatches = 16;
    public const int HazardGridDim = 256; // 256x256 coarse 16x16 cells (covers 4096x4096 map in 64 KB)
    public const int GeoSpireGlobalCdTicks = 7200; // 240s @ 30Hz
    public const int DamSluiceCdTicks = 10800;     // 360s @ 30Hz

    public readonly ActiveCataclysmState[] Cataclysms = new ActiveCataclysmState[MaxCataclysms];
    public readonly TerraformStructure[] Structures = new TerraformStructure[MaxStructures];
    public readonly FloodWavefrontCell[] Wavefronts = new FloodWavefrontCell[MaxWavefronts];
    public readonly CataclysmRewardNode[] Rewards = new CataclysmRewardNode[MaxRewardNodes];
    public readonly ushort[] GeoSpireCdTicks = new ushort[EconomyAndBuildSystem.MaxTeams];
    public readonly byte[] SeasonHazardFlags = new byte[HazardGridDim * HazardGridDim];
    public readonly PendingTerraDispatch[] PendingDispatches = new PendingTerraDispatch[MaxPendingDispatches];

    public byte[]? BaselineDynamicGrid { get; private set; }
    public TileTerrainFlags[]? BaselineTerrainGrid { get; private set; }

    public int StructureCount { get; private set; }
    public int RewardCount { get; private set; }
    public int PendingDispatchCount { get; private set; }
    public int MatchSeed { get; private set; } = 4242;
    public ulong RngState { get; private set; } = 0x517CC1B727220A95UL;
    public ushort CataclysmSpacingCdTicks { get; set; }
    public int TotalFloodHits { get; private set; }
    public int TotalTunnelTransfers { get; private set; }
    public int TilePx { get; private set; } = OpenWorldGenerator.TilePx;

    public TerraformingSystem()
    {
        Reset(4242);
    }

    public void Reset(int matchSeed, RwTmxMap? map = null)
    {
        MatchSeed = matchSeed;
        TilePx = map != null && map.TileWidth > 0 ? map.TileWidth : OpenWorldGenerator.TilePx;
        RngState = SplitMix64((ulong)(uint)matchSeed ^ 0xA24BAED4963EE407UL);
        StructureCount = 0;
        RewardCount = 0;
        PendingDispatchCount = 0;
        CataclysmSpacingCdTicks = 0;
        TotalFloodHits = 0;
        TotalTunnelTransfers = 0;

        Array.Clear(Cataclysms);
        Array.Clear(Structures);
        Array.Clear(Wavefronts);
        Array.Clear(Rewards);
        Array.Clear(GeoSpireCdTicks);
        Array.Clear(SeasonHazardFlags);
        Array.Clear(PendingDispatches);

        if (map != null && map.TerrainDynamicGrid.Length > 0)
        {
            BaselineDynamicGrid = (byte[])map.TerrainDynamicGrid.Clone();
            BaselineTerrainGrid = (TileTerrainFlags[])map.TerrainGrid.Clone();
        }
        else
        {
            BaselineDynamicGrid = null;
            BaselineTerrainGrid = null;
        }
    }

    public void CaptureBaselineIfUnset(RwTmxMap? map)
    {
        if (BaselineDynamicGrid == null && map != null && map.TerrainDynamicGrid.Length > 0)
        {
            BaselineDynamicGrid = (byte[])map.TerrainDynamicGrid.Clone();
            BaselineTerrainGrid = (TileTerrainFlags[])map.TerrainGrid.Clone();
        }
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f || world.CurrentMap == null) return;
        if (world.Dungeons.IsOverworldStasisActive) return; // Watchlist #2

        CaptureBaselineIfUnset(world.CurrentMap);
        long tick = world.TickNumber;

        for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
        {
            if (GeoSpireCdTicks[t] > 0) GeoSpireCdTicks[t]--;
        }

        StepCataclysms(world, tick);
        StepStructures(world, tick);
        StepWavefronts(world);
        StepRewards(world, tick);

        if ((tick % 30L) == 0L)
            UpdateSeasonHazardFlags1Hz(world);
    }

    public int FindStructureAtWorldPoint(float wx, float wy, int restrictTeamId = -1, float radiusPx = 48f)
    {
        int best = -1;
        float bestD2 = radiusPx * radiusPx;
        for (int i = 0; i < StructureCount; i++)
        {
            ref readonly var st = ref Structures[i];
            if (st.Active == 0 || st.Ruined != 0) continue;
            if (restrictTeamId >= 0 && st.TeamId != restrictTeamId) continue;
            float dx = wx - st.WorldX, dy = wy - st.WorldY;
            float d2 = dx * dx + dy * dy;
            if (d2 <= bestD2)
            {
                bestD2 = d2;
                best = i;
            }
        }
        return best;
    }

    public int TryBuildStructure(
        SimWorld world,
        int teamId,
        TerraformKind kind,
        int tileX,
        int tileY,
        int exitTileX = -1,
        int exitTileY = -1)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams || world.CurrentMap == null || kind == TerraformKind.None)
            return -1;

        RwTmxMap map = world.CurrentMap;
        int tx = Math.Clamp(tileX, 1, map.Width - 2);
        int ty = Math.Clamp(tileY, 1, map.Height - 2);

        ref readonly var spec = ref TerraformingCatalogs.GetStructure(kind);
        if (world.Empire.GetTeamEra(teamId) < spec.MinEra && !world.InstantBuildEnabled)
            return -1;

        // TER_12 Geo-Engine Spire hard cap = 1 per team
        if (kind == TerraformKind.TER_12_GeoEngineSpire)
        {
            for (int i = 0; i < StructureCount; i++)
            {
                if (Structures[i].Active != 0 && Structures[i].Kind == TerraformKind.TER_12_GeoEngineSpire && Structures[i].TeamId == teamId)
                    return -1;
            }
        }

        // TER_10 Dwarf Tunnel link distance 12..36 tiles
        if (kind == TerraformKind.TER_10_DwarfTunnel)
        {
            if (exitTileX < 0 || exitTileY < 0)
            {
                exitTileX = Math.Clamp(tx + 16, 2, map.Width - 3);
                exitTileY = ty;
            }
            int dx = exitTileX - tx, dy = exitTileY - ty;
            float dist = MathF.Sqrt(dx * dx + dy * dy);
            if (dist < 12f || dist > 36f) return -1;
        }

        if (!TrySpendTerraformCost(world, teamId, spec))
            return -1;

        int slot = -1;
        for (int i = 0; i < MaxStructures; i++)
        {
            if (Structures[i].Active == 0) { slot = i; break; }
        }
        if (slot < 0) return -1;
        if (slot >= StructureCount) StructureCount = slot + 1;

        float wx = (tx + 0.5f) * map.TileWidth;
        float wy = (ty + 0.5f) * map.TileHeight;
        Structures[slot] = new TerraformStructure
        {
            Active = 1,
            Ruined = 0,
            Kind = kind,
            TeamId = (byte)teamId,
            TileX = (short)tx,
            TileY = (short)ty,
            ExitTileX = (short)Math.Clamp(exitTileX, 1, map.Width - 2),
            ExitTileY = (short)Math.Clamp(exitTileY, 1, map.Height - 2),
            WorldX = wx,
            WorldY = wy,
            Hp = spec.MaxHp,
            MaxHp = spec.MaxHp,
            WaterLevel = kind == TerraformKind.TER_09_HydroAetherDam ? (byte)70 : (byte)0,
            RiverDirX = 1,
            RiverDirY = 0
        };

        ApplyStructureTerrainFootprint(world, slot, added: true);
        return slot;
    }

    private static bool TrySpendTerraformCost(SimWorld world, int teamId, in TerraformSpec spec)
    {
        if (world.InstantBuildEnabled) return true;
        TeamState simT = world.Economy.GetTeam(teamId);
        if (simT.Credits < spec.CrownsCost) return false;

        var ss = world.Colony.Settlements;
        int bestSid = -1;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == teamId &&
                ss.StockAlloy[sid] >= spec.AlloyCost && ss.StockFuel[sid] >= spec.FuelCost)
            {
                bestSid = sid;
                break;
            }
        }
        if (bestSid < 0)
        {
            // Fallback to credits if no settlement stockpile is initialized (skirmish test compatibility)
            if (simT.Credits >= spec.CrownsCost + spec.AlloyCost + spec.FuelCost)
            {
                simT.Credits -= spec.CrownsCost + spec.AlloyCost + spec.FuelCost;
                return true;
            }
            return false;
        }

        simT.Credits -= spec.CrownsCost;
        ss.StockAlloy[bestSid] -= spec.AlloyCost;
        ss.StockFuel[bestSid] -= spec.FuelCost;
        return true;
    }

    private void ApplyStructureTerrainFootprint(SimWorld world, int slot, bool added)
    {
        ref readonly var st = ref Structures[slot];
        RwTmxMap? map = world.CurrentMap;
        if (map == null) return;
        var landLayer = world.Pathing.GetLayer(MovementType.Land);

        if (st.Kind is TerraformKind.TER_03_PontoonBridge or TerraformKind.TER_05_StoneArchBridge)
        {
            int r = st.Kind == TerraformKind.TER_03_PontoonBridge ? 2 : 3;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = Math.Clamp(st.TileX + dx, 0, map.Width - 1);
                    int y = Math.Clamp(st.TileY + dy, 0, map.Height - 1);
                    int idx = y * map.Width + x;
                    if (added)
                        map.TerrainGrid[idx] |= TileTerrainFlags.WaterBridge;
                    else
                        map.TerrainGrid[idx] &= ~TileTerrainFlags.WaterBridge;
                    landLayer.SetBuildingRect(x, y, 1, 1, blocked: !added);
                }
            }
            map.HasRuntimeTerrainEdits = true;
            MarkDirtyTiles(world, st.TileX - r, st.TileY - 1, st.TileX + r, st.TileY + 1);
        }
        else if (st.Kind == TerraformKind.TER_01_CausewayMat && added)
        {
            for (int dy = 0; dy < 2; dy++)
            {
                for (int dx = 0; dx < 2; dx++)
                {
                    int x = Math.Clamp(st.TileX + dx, 0, map.Width - 1);
                    int y = Math.Clamp(st.TileY + dy, 0, map.Height - 1);
                    int idx = y * map.Width + x;
                    int hTier = TileDynamicFlagsHelper.GetHeightTier(map.TerrainDynamicGrid[idx]);
                    map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(hTier, TileSurfaceState.Dry);
                    landLayer.SetBuildingRect(x, y, 1, 1, blocked: false);
                }
            }
            map.HasRuntimeTerrainEdits = true;
            MarkDirtyTiles(world, st.TileX, st.TileY, st.TileX + 1, st.TileY + 1);
        }
    }

    public static void MarkDirtyTiles(SimWorld world, int x0, int y0, int x1, int y1)
    {
        if (world.CurrentMap == null) return;
        int w = world.CurrentMap.Width;
        int h = world.CurrentMap.Height;
        int minX = Math.Clamp(x0, 0, w - 1);
        int maxX = Math.Clamp(x1, 0, w - 1);
        int minY = Math.Clamp(y0, 0, h - 1);
        int maxY = Math.Clamp(y1, 0, h - 1);
        var landHpa = world.Pathing.GetLayer(MovementType.Land).HpaGraph;
        var waterHpa = world.Pathing.GetLayer(MovementType.Water).HpaGraph;

        for (int y = minY; y <= maxY; y += 8)
        {
            for (int x = minX; x <= maxX; x += 8)
            {
                landHpa?.MarkTileDirty(x, y);
                waterHpa?.MarkTileDirty(x, y);
            }
        }
        landHpa?.MarkTileDirty(minX, minY);
        landHpa?.MarkTileDirty(maxX, maxY);
    }

    public SeasonHazardMask QueryHazardAtWorld(float wx, float wy)
    {
        float cellPx = 16f * TilePx;
        int gx = Math.Clamp((int)(wx / cellPx), 0, HazardGridDim - 1);
        int gy = Math.Clamp((int)(wy / cellPx), 0, HazardGridDim - 1);
        return (SeasonHazardMask)SeasonHazardFlags[gy * HazardGridDim + gx];
    }

    public bool HasStructureInRadius(TerraformKind kind, float wx, float wy, float radiusPx, int teamId = -1)
    {
        float rSq = radiusPx * radiusPx;
        for (int i = 0; i < StructureCount; i++)
        {
            ref readonly var st = ref Structures[i];
            if (st.Active == 0 || st.Ruined != 0 || st.Kind != kind) continue;
            if (teamId >= 0 && st.TeamId != teamId) continue;
            float dx = st.WorldX - wx, dy = st.WorldY - wy;
            if (dx * dx + dy * dy <= rSq) return true;
        }
        return false;
    }

    private void UpdateSeasonHazardFlags1Hz(SimWorld world)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null || map.TerrainDynamicGrid.Length == 0) return;

        int cellsX = Math.Min(HazardGridDim, (map.Width + 15) / 16);
        int cellsY = Math.Min(HazardGridDim, (map.Height + 15) / 16);
        bool isWinter = world.Ecology.Season.CurrentSeason == SeasonKind.Winter;
        bool isSummer = world.Ecology.Season.CurrentSeason == SeasonKind.Summer;

        for (int gy = 0; gy < cellsY; gy++)
        {
            int ty = Math.Min(map.Height - 1, gy * 16 + 8);
            for (int gx = 0; gx < cellsX; gx++)
            {
                int tx = Math.Min(map.Width - 1, gx * 16 + 8);
                int idx = ty * map.Width + tx;
                byte mask = 0;

                TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(map.TerrainDynamicGrid[idx]);
                if (surf is TileSurfaceState.Frozen or TileSurfaceState.CrackedIce)
                    mask |= (byte)SeasonHazardMask.BrittleIce;
                if (surf == TileSurfaceState.Flooded || (isSummer && TileDynamicFlagsHelper.GetHeightTier(map.TerrainDynamicGrid[idx]) == 0))
                    mask |= (byte)SeasonHazardMask.FloodRisk;
                if (isWinter)
                {
                    float wx = tx * TilePx, wy = ty * TilePx;
                    if (!HasStructureInRadius(TerraformKind.TER_02_ThermalBrazier, wx, wy, 10f * TilePx))
                        mask |= (byte)SeasonHazardMask.WinterFreezeNoBrazier;
                }
                SeasonHazardFlags[gy * HazardGridDim + gx] = mask;
            }
        }

        // Overlay active Cataclysm warning cells & Flood wavefronts
        for (int i = 0; i < MaxCataclysms; i++)
        {
            ref readonly var cat = ref Cataclysms[i];
            if (cat.Active == 0) continue;
            int gx0 = Math.Clamp((cat.TileX - cat.RadiusTiles) / 16, 0, HazardGridDim - 1);
            int gx1 = Math.Clamp((cat.TileX + cat.RadiusTiles) / 16, 0, HazardGridDim - 1);
            int gy0 = Math.Clamp((cat.TileY - cat.RadiusTiles) / 16, 0, HazardGridDim - 1);
            int gy1 = Math.Clamp((cat.TileY + cat.RadiusTiles) / 16, 0, HazardGridDim - 1);
            for (int gy = gy0; gy <= gy1; gy++)
                for (int gx = gx0; gx <= gx1; gx++)
                    SeasonHazardFlags[gy * HazardGridDim + gx] |= (byte)SeasonHazardMask.CataclysmTelegraph;
        }

        for (int i = 0; i < MaxWavefronts; i++)
        {
            ref readonly var wf = ref Wavefronts[i];
            if (wf.Active == 0) continue;
            int gx = Math.Clamp(wf.TileX / 16, 0, HazardGridDim - 1);
            int gy = Math.Clamp(wf.TileY / 16, 0, HazardGridDim - 1);
            SeasonHazardFlags[gy * HazardGridDim + gx] |= (byte)SeasonHazardMask.FloodRisk;
        }
    }

    public int DrainPendingDispatches(Span<PendingTerraDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++) dest[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++) PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else PendingDispatchCount = 0;
        return n;
    }

    public void PushDispatch(PendingTerraDispatchKind kind, byte teamId, short targetId, byte extraArg, float wx, float wy)
    {
        for (int i = 0; i < PendingDispatchCount; i++)
        {
            if (PendingDispatches[i].Kind == kind &&
                (kind == PendingTerraDispatchKind.BrittleIceCrack || PendingDispatches[i].TargetId == targetId))
                return;
        }
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingTerraDispatch
        {
            Kind = kind,
            TeamId = teamId,
            TargetId = targetId,
            ExtraArg = extraArg,
            WorldX = wx,
            WorldY = wy
        };
    }

    private static ulong SplitMix64(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    private int NextInt(int minInc, int maxExc)
    {
        if (maxExc <= minInc) return minInc;
        RngState = SplitMix64(RngState);
        return minInc + (int)(RngState % (ulong)(maxExc - minInc));
    }
}
