using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Naval;

/// <summary>
/// Deterministic 30Hz zero-allocation simulation for Naval Warfare, Jetstreams, Tidal Shoals,
/// Submarine DiveStamina, Rune Sea-Mines, Sonar Ward Buoys, Offshore Aether Spires,
/// Topology Validation, and Freebooter Corsairs (PHASE_15).
/// </summary>
public sealed partial class NavalAndCorsairSystem
{
    public const int MaxJetstreams = 6;
    public const int MaxHavens = 8;
    public const int MaxSeaMines = 128;
    public const int MaxSonarBuoys = 48;
    public const int MaxSalvageCrates = 32;
    public const int MaxOffshoreSpires = 8;
    public const int MaxPortAnchors = 64;
    public const int MaxBeachRamps = 96;
    public const int MaxTidalShoals = 1024;
    public const int MaxPendingDispatches = 16;

    public const ushort MaxDiveStaminaTicks = 3600; // 120s @ 30Hz
    public const ushort DiveRechargeTicks = 750;    // 25s @ 30Hz
    public const int TidalCycleTicks = 10800;       // 360s (6 min) per phase

    public readonly JetstreamBand[] Jetstreams = new JetstreamBand[MaxJetstreams];
    public readonly CorsairHavenState[] Havens = new CorsairHavenState[MaxHavens];
    public readonly SeaMineSlot[] SeaMines = new SeaMineSlot[MaxSeaMines];
    public readonly SonarBuoySlot[] SonarBuoys = new SonarBuoySlot[MaxSonarBuoys];
    public readonly SalvageCrateSlot[] SalvageCrates = new SalvageCrateSlot[MaxSalvageCrates];
    public readonly OffshoreSpireSlot[] OffshoreSpires = new OffshoreSpireSlot[MaxOffshoreSpires];
    public readonly SubmarineStaminaState[] SubStamina = new SubmarineStaminaState[UnitStore.Capacity];
    public readonly PortSlotAnchor[] PortAnchors = new PortSlotAnchor[MaxPortAnchors];
    public readonly BeachRampAnchor[] BeachRamps = new BeachRampAnchor[MaxBeachRamps];
    public readonly ushort[] TidalShoalX = new ushort[MaxTidalShoals];
    public readonly ushort[] TidalShoalY = new ushort[MaxTidalShoals];
    public readonly uint[] TributeImmunityUntilTick = new uint[EconomyAndBuildSystem.MaxTeams * MaxHavens];
    public readonly byte[] UnlockedMoonBrig = new byte[EconomyAndBuildSystem.MaxTeams];
    public readonly byte[] UnlockedCloudPhantom = new byte[EconomyAndBuildSystem.MaxTeams];
    public readonly PendingNavalDispatch[] PendingDispatches = new PendingNavalDispatch[MaxPendingDispatches];

    public int JetstreamCount { get; private set; }
    public int HavenCount { get; private set; }
    public int SeaMineCount { get; private set; }
    public int SonarBuoyCount { get; private set; }
    public int SalvageCrateCount { get; private set; }
    public int OffshoreSpireCount { get; private set; }
    public int PortAnchorCount { get; private set; }
    public int BeachRampCount { get; private set; }
    public int TidalShoalCount { get; private set; }
    public int PendingDispatchCount { get; private set; }

    public TidalPhase CurrentTide { get; private set; } = TidalPhase.LowTide;
    public int TideTicksLeft { get; private set; } = TidalCycleTicks;
    public int MatchSeed { get; private set; } = 4242;
    public byte TidalWarningSent { get; private set; }
    public TopologyAuditResult LastTopologyAudit { get; private set; }

    public void Reset(int matchSeed = 4242)
    {
        MatchSeed = matchSeed;
        Array.Clear(Jetstreams);
        Array.Clear(Havens);
        Array.Clear(SeaMines);
        Array.Clear(SonarBuoys);
        Array.Clear(SalvageCrates);
        Array.Clear(OffshoreSpires);
        Array.Clear(SubStamina);
        Array.Clear(PortAnchors);
        Array.Clear(BeachRamps);
        Array.Clear(TidalShoalX);
        Array.Clear(TidalShoalY);
        Array.Clear(TributeImmunityUntilTick);
        Array.Clear(UnlockedMoonBrig);
        Array.Clear(UnlockedCloudPhantom);
        Array.Clear(PendingDispatches);
        JetstreamCount = HavenCount = SeaMineCount = SonarBuoyCount = SalvageCrateCount = 0;
        OffshoreSpireCount = PortAnchorCount = BeachRampCount = TidalShoalCount = PendingDispatchCount = 0;
        CurrentTide = TidalPhase.LowTide;
        TideTicksLeft = TidalCycleTicks;
        TidalWarningSent = 0;
        LastTopologyAudit = default;
    }

    public int DrainPendingDispatches(Span<PendingNavalDispatch> dest)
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

    private void PushDispatch(PendingNavalDispatchKind kind, byte teamId, short targetId, float wx, float wy)
    {
        for (int i = 0; i < PendingDispatchCount; i++)
            if (PendingDispatches[i].Kind == kind && PendingDispatches[i].TeamId == teamId && PendingDispatches[i].TargetId == targetId) return;
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingNavalDispatch
        {
            Kind = kind,
            TeamId = teamId,
            TargetId = targetId,
            WorldX = wx,
            WorldY = wy
        };
    }

    public unsafe void InitializeFromMap(RwTmxMap map, int matchSeed)
    {
        Reset(matchSeed);
        int w = map.Width, h = map.Height;

        // 1. Seed 3..5 closed-loop Jetstream bands across the map
        int bandCount = Math.Clamp(w >= 2000 ? 5 : 3, 3, MaxJetstreams);
        for (int b = 0; b < bandCount; b++)
        {
            ref var jb = ref Jetstreams[b];
            jb.Active = 1;
            jb.BandId = (byte)b;
            jb.WaypointCount = 6;
            jb.HalfWidthTiles = 4.0f;
            float cx = w * (0.25f + (b % 3) * 0.25f);
            float cy = h * (0.25f + (b / 3) * 0.45f);
            float rx = w * 0.22f, ry = h * 0.18f;
            for (int k = 0; k < 6; k++)
            {
                float ang = (k / 6f) * MathF.Tau;
                jb.WaypointX[k] = (ushort)Math.Clamp((int)(cx + MathF.Cos(ang) * rx), 8, w - 9);
                jb.WaypointY[k] = (ushort)Math.Clamp((int)(cy + MathF.Sin(ang) * ry), 8, h - 9);
            }
        }
        JetstreamCount = bandCount;

        // 2. Scan coastal PortSlots, BeachRamps, TidalShoals & Offshore Spires deterministically
        int step = Math.Max(2, w / 96);
        for (int ty = 4; ty < h - 4; ty += step)
        {
            for (int tx = 4; tx < w - 4; tx += step)
            {
                bool isLand = map.IsPassable(tx, ty, MovementType.Land);
                bool isWater = map.IsPassable(tx, ty, MovementType.Water);
                if (isLand && !isWater)
                {
                    bool adjWater = map.IsPassable(tx + 2, ty, MovementType.Water) ||
                                    map.IsPassable(tx - 2, ty, MovementType.Water) ||
                                    map.IsPassable(tx, ty + 2, MovementType.Water) ||
                                    map.IsPassable(tx, ty - 2, MovementType.Water);
                    if (adjWater)
                    {
                        if (PortAnchorCount < MaxPortAnchors)
                            PortAnchors[PortAnchorCount++] = new PortSlotAnchor { TileX = (ushort)tx, TileY = (ushort)ty, IsSkyDock = 0, RegionId = 0 };
                        if (BeachRampCount < MaxBeachRamps)
                            BeachRamps[BeachRampCount++] = new BeachRampAnchor { TileX = (ushort)tx, TileY = (ushort)ty, RegionId = 0 };
                    }
                }
                else if (isWater && (map.GetTerrainFlags(tx, ty) & TileTerrainFlags.ShallowWater) != 0 && TidalShoalCount < MaxTidalShoals)
                {
                    TidalShoalX[TidalShoalCount] = (ushort)tx;
                    TidalShoalY[TidalShoalCount] = (ushort)ty;
                    TidalShoalCount++;
                }
            }
        }

        // 3. Seed Offshore Aether Spires (2..4 on deep water away from shore)
        int targetSpires = w >= 3000 ? 4 : 2;
        for (int s = 0; s < targetSpires && OffshoreSpireCount < MaxOffshoreSpires; s++)
        {
            int sx = (int)(w * (0.20f + 0.60f * ((s + 0.5f) / targetSpires)));
            int sy = (int)(h * ((s & 1) == 0 ? 0.30f : 0.70f));
            if (FindNearestWaterTile(map, sx, sy, 48, out int wxTile, out int wyTile))
            {
                OffshoreSpires[OffshoreSpireCount++] = new OffshoreSpireSlot
                {
                    Active = 1,
                    OwnerTeam = -1,
                    WorldX = (wxTile + 0.5f) * map.TileWidth,
                    WorldY = (wyTile + 0.5f) * map.TileHeight,
                    Hp = 3600f,
                    MaxHp = 3600f,
                    Shield = 1000f,
                    MaxShield = 1000f
                };
            }
        }

        // 4. Seed Freebooter Corsair Havens (2..8 by map size)
        SeedCorsairHavens(map, matchSeed);

        // 5. Run TopologyValidator BFS audit (Watchlist #6)
        LastTopologyAudit = RunTopologyValidator(map);
    }

    public TopologyAuditResult RunTopologyValidator(RwTmxMap map)
    {
        int w = map.Width, h = map.Height;
        int stride = w > 512 ? 2 : 1; // Fast grid sample for 2560..4096 maps while keeping exact small-map precision
        int gw = (w + stride - 1) / stride;
        int gh = (h + stride - 1) / stride;
        bool[] vis = new bool[gw * gh];
        int[] q = new int[gw * gh];
        int totalWater = 0, largest = 0, isolatedOver300 = 0;

        for (int sy = 0; sy < gh; sy++)
        {
            for (int sx = 0; sx < gw; sx++)
            {
                int gi = sy * gw + sx;
                if (vis[gi]) continue;
                int tx = Math.Min(w - 1, sx * stride);
                int ty = Math.Min(h - 1, sy * stride);
                if (!map.IsPassable(tx, ty, MovementType.Water)) continue;

                int head = 0, tail = 0;
                q[tail++] = gi;
                vis[gi] = true;
                while (head < tail)
                {
                    int cur = q[head++];
                    int cx = cur % gw, cy = cur / gw;
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = cx + (d == 0 ? 1 : (d == 1 ? -1 : 0));
                        int ny = cy + (d == 2 ? 1 : (d == 3 ? -1 : 0));
                        if ((uint)nx >= (uint)gw || (uint)ny >= (uint)gh) continue;
                        int ni = ny * gw + nx;
                        if (vis[ni]) continue;
                        if (map.IsPassable(Math.Min(w - 1, nx * stride), Math.Min(h - 1, ny * stride), MovementType.Water))
                        {
                            vis[ni] = true;
                            q[tail++] = ni;
                        }
                    }
                }
                int tileArea = tail * stride * stride;
                totalWater += tileArea;
                if (tileArea > largest) largest = tileArea;
                else if (tileArea > 300) isolatedOver300++;
            }
        }

        float ratio = totalWater > 0 ? (float)largest / totalWater : 1f;
        return new TopologyAuditResult
        {
            TotalWaterTiles = totalWater,
            LargestWaterComponent = largest,
            ConnectedWaterRatio = ratio,
            IsolatedPondCountOver300 = isolatedOver300,
            PortSlotCount = PortAnchorCount,
            BeachRampCount = BeachRampCount,
            JetstreamCount = JetstreamCount,
            OffshoreSpireCount = OffshoreSpireCount,
            TidalShoalTileCount = TidalShoalCount,
            Passed = (totalWater == 0 || ratio >= 0.70f) && JetstreamCount >= 3
        };
    }

    public void RegisterSubmarineUnit(int unitSlot)
    {
        if ((uint)unitSlot >= UnitStore.Capacity) return;
        SubStamina[unitSlot] = new SubmarineStaminaState
        {
            Active = 1,
            IsRecharging = 0,
            StaminaTicks = MaxDiveStaminaTicks
        };
    }

    public bool ToggleSubmarineDive(SimWorld world, int unitSlot)
    {
        if ((uint)unitSlot >= UnitStore.Capacity || (world.Store.Flags[unitSlot] & UnitFlags.Active) == 0)
            return false;
        ref var st = ref SubStamina[unitSlot];
        if (st.Active == 0) RegisterSubmarineUnit(unitSlot);

        bool currentlySub = (world.Store.Flags[unitSlot] & UnitFlags.Submerged) != 0 || world.Store.TargetDepthHeight[unitSlot] <= -1f;
        if (currentlySub)
        {
            world.Store.TargetDepthHeight[unitSlot] = 0f;
            world.Combat.RecentSounds.Add(new SoundEvent("sub_dive_sonar", world.Store.PosX[unitSlot], world.Store.PosY[unitSlot]));
            return true;
        }
        if (st.IsRecharging != 0 || st.StaminaTicks < 60) return false;
        world.Store.TargetDepthHeight[unitSlot] = -6.0f;
        world.Combat.RecentSounds.Add(new SoundEvent("sub_dive_sonar", world.Store.PosX[unitSlot], world.Store.PosY[unitSlot]));
        return true;
    }

    public bool TryDeploySeaMineCluster(SimWorld world, int teamId, float wx, float wy, bool free = false)
    {
        int teamMines = 0;
        for (int i = 0; i < SeaMineCount; i++)
            if (SeaMines[i].Active != 0 && SeaMines[i].TeamId == teamId) teamMines++;
        if (teamMines + 3 > 36) return false;

        if (!free)
        {
            TeamState ts = world.Economy.GetTeam(teamId);
            if (ts.Credits < 80) return false;
            ts.Credits -= 80;
        }

        ushort ally = (ushort)world.Economy.GetTeam(teamId).Alliance;
        for (int k = 0; k < 3; k++)
        {
            float ang = k * (MathF.Tau / 3f);
            float mx = wx + MathF.Cos(ang) * 28f;
            float my = wy + MathF.Sin(ang) * 28f;
            InsertSeaMine((byte)teamId, ally, mx, my);
        }
        return true;
    }

    private void InsertSeaMine(byte teamId, ushort ally, float wx, float wy)
    {
        for (int i = 0; i < MaxSeaMines; i++)
        {
            if (SeaMines[i].Active == 0)
            {
                SeaMines[i] = new SeaMineSlot
                {
                    Active = 1,
                    TeamId = teamId,
                    Alliance = ally,
                    WorldX = wx,
                    WorldY = wy,
                    TriggerRadiusPx = 70f, // 3.5 tiles
                    Damage = 260f
                };
                if (i >= SeaMineCount) SeaMineCount = i + 1;
                return;
            }
        }
    }

    public bool TryDeploySonarBuoy(SimWorld world, int teamId, float wx, float wy, bool free = false)
    {
        int count = 0;
        for (int i = 0; i < SonarBuoyCount; i++)
            if (SonarBuoys[i].Active != 0 && SonarBuoys[i].TeamId == teamId) count++;
        if (count >= 12) return false;

        if (!free)
        {
            TeamState ts = world.Economy.GetTeam(teamId);
            if (ts.Credits < 100) return false;
            ts.Credits -= 100;
        }

        ushort ally = (ushort)world.Economy.GetTeam(teamId).Alliance;
        for (int i = 0; i < MaxSonarBuoys; i++)
        {
            if (SonarBuoys[i].Active == 0)
            {
                SonarBuoys[i] = new SonarBuoySlot
                {
                    Active = 1,
                    TeamId = (byte)teamId,
                    Alliance = ally,
                    WorldX = wx,
                    WorldY = wy,
                    RevealRadiusPx = 400f, // 20 tiles
                    Hp = 450f,
                    MaxHp = 450f
                };
                if (i >= SonarBuoyCount) SonarBuoyCount = i + 1;
                return true;
            }
        }
        return false;
    }

    public bool IsPositionRevealedBySonar(int viewerAlliance, float wx, float wy)
    {
        for (int i = 0; i < SonarBuoyCount; i++)
        {
            ref readonly var b = ref SonarBuoys[i];
            if (b.Active == 0 || b.Alliance != viewerAlliance) continue;
            float dx = b.WorldX - wx, dy = b.WorldY - wy;
            if (dx * dx + dy * dy <= b.RevealRadiusPx * b.RevealRadiusPx) return true;
        }
        return false;
    }

    public unsafe float GetJetstreamSpeedMultiplier(float wx, float wy, float headingRad, bool isTitanSky = false)
    {
        if (!TrySampleJetstreamTangent(wx, wy, out float tx, out float ty)) return 1f;
        float dot = MathF.Cos(headingRad) * tx + MathF.Sin(headingRad) * ty;
        if (dot >= 0.25f) return isTitanSky ? 1.35f : 1.45f;
        if (dot <= -0.25f) return 0.80f;
        return 1f;
    }

    public float GetJetstreamFuelMultiplier(float wx, float wy, float headingRad)
    {
        if (!TrySampleJetstreamTangent(wx, wy, out float tx, out float ty)) return 1f;
        float dot = MathF.Cos(headingRad) * tx + MathF.Sin(headingRad) * ty;
        return dot >= 0.25f ? 0.70f : 1f;
    }

    public unsafe bool TrySampleJetstreamTangent(float wx, float wy, out float tanX, out float tanY)
    {
        tanX = tanY = 0f;
        float tileX = wx * 0.05f;
        float tileY = wy * 0.05f;
        for (int b = 0; b < JetstreamCount; b++)
        {
            ref var jb = ref Jetstreams[b];
            if (jb.Active == 0 || jb.WaypointCount < 2) continue;
            float hwSq = jb.HalfWidthTiles * jb.HalfWidthTiles;
            int cnt = jb.WaypointCount;
            for (int k = 0; k < cnt; k++)
            {
                int next = (k + 1) % cnt;
                float ax = jb.WaypointX[k], ay = jb.WaypointY[k];
                float bx = jb.WaypointX[next], by = jb.WaypointY[next];
                float vx = bx - ax, vy = by - ay;
                float lenSq = vx * vx + vy * vy;
                if (lenSq < 1f) continue;
                float proj = Math.Clamp(((tileX - ax) * vx + (tileY - ay) * vy) / lenSq, 0f, 1f);
                float cx = ax + vx * proj, cy = ay + vy * proj;
                float dx = tileX - cx, dy = tileY - cy;
                if (dx * dx + dy * dy <= hwSq)
                {
                    float inv = 1f / MathF.Sqrt(lenSq);
                    tanX = vx * inv;
                    tanY = vy * inv;
                    return true;
                }
            }
        }
        return false;
    }

    public void SpawnSalvageCrate(float wx, float wy, byte resourceKind, float amount)
    {
        if (amount <= 0f) return;
        for (int i = 0; i < MaxSalvageCrates; i++)
        {
            if (SalvageCrates[i].Active == 0)
            {
                SalvageCrates[i] = new SalvageCrateSlot
                {
                    Active = 1,
                    ResourceKind = resourceKind,
                    WorldX = wx,
                    WorldY = wy,
                    Amount = amount,
                    RemainingTicks = 5400 // 3 min
                };
                if (i >= SalvageCrateCount) SalvageCrateCount = i + 1;
                return;
            }
        }
    }

    public bool TryGetNearestPortPos(float nearX, float nearY, bool skyDock, out float portX, out float portY)
    {
        portX = nearX;
        portY = nearY;
        float bestSq = float.MaxValue;
        bool found = false;
        for (int i = 0; i < PortAnchorCount; i++)
        {
            if (skyDock && PortAnchors[i].IsSkyDock == 0) continue;
            float px = (PortAnchors[i].TileX + 0.5f) * 20f;
            float py = (PortAnchors[i].TileY + 0.5f) * 20f;
            float d2 = (px - nearX) * (px - nearX) + (py - nearY) * (py - nearY);
            if (d2 < bestSq) { bestSq = d2; portX = px; portY = py; found = true; }
        }
        return found;
    }
}
