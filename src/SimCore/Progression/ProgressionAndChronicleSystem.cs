using System;
using System.IO;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.SimCore.Progression;

/// <summary>
/// Phase 20 — Chronicle (512 ring, CHR_01..24), Dynasty Genealogy (256 nodes, <= 64 Civic cap),
/// Delta-Compressed Territory Timelapse (64x64 4-bit XOR-RLE + 128 DailyStatSamples),
/// and 24 Battlefield Monuments (MON_01..06, BattleClusterTracker, NonBlockingDecal, Watchlist #3/#10/#12).
/// </summary>
public sealed partial class ProgressionAndChronicleSystem
{
    public const int MaxChronicleEntries = 512;
    public const int MaxDynastyNodes = 256;
    public const int MaxCivicLegends = 64;
    public const int MaxMonuments = 24;
    public const int TimelapseGridDim = 64;
    public const int TimelapseSectorBytes = 2048; // 4096 sectors x 4-bit = 2 KB
    public const int MaxDailySamples = 128;
    public const int MaxBattleBuckets = 64;
    public const int MaxPendingDispatches = 16;

    public readonly ChronicleEntry[] Chronicles = new ChronicleEntry[MaxChronicleEntries];
    public int ChronicleCount { get; private set; }
    private int _chronicleWriteCursor;

    public readonly DynastyNode[] DynastyNodes = new DynastyNode[MaxDynastyNodes];
    public int DynastyNodeCount { get; private set; }

    public readonly MonumentRecord[] Monuments = new MonumentRecord[MaxMonuments];
    public int MonumentCount { get; private set; }

    // Timelapse 64x64 4-bit keyframe + XOR-RLE daily deltas (~150-400B/day)
    public readonly byte[] TimelapseKeyframe = new byte[TimelapseSectorBytes];
    public readonly byte[] TimelapsePrevGrid = new byte[TimelapseSectorBytes];
    public readonly byte[] TimelapseDeltaStream = new byte[65536];
    public readonly int[] TimelapseDayOffsets = new int[MaxDailySamples];
    public readonly DailyStatSample[] DailyStats = new DailyStatSample[MaxDailySamples];
    public int TimelapseDeltaBytesUsed { get; private set; }
    public int DailySampleCount { get; private set; }
    public bool HasTimelapseKeyframe { get; private set; }

    private struct BattleClusterBucket
    {
        public byte Active;
        public short CellX;
        public short CellY;
        public byte OwnerFactionId;
        public ushort CasualtySupply;
        public ushort EnemySupplyKilled;
        public uint LastFightTick;
    }
    private readonly BattleClusterBucket[] _buckets = new BattleClusterBucket[MaxBattleBuckets];

    public readonly PendingProgressionDispatch[] PendingDispatches = new PendingProgressionDispatch[MaxPendingDispatches];
    public int PendingDispatchCount { get; private set; }
    public int MatchSeed { get; private set; } = 4242;
    private uint _nextMonumentId = 1;

    public void Reset(int matchSeed = 4242)
    {
        MatchSeed = matchSeed;
        Array.Clear(Chronicles);
        Array.Clear(DynastyNodes);
        Array.Clear(Monuments);
        Array.Clear(TimelapseKeyframe);
        Array.Clear(TimelapsePrevGrid);
        Array.Clear(TimelapseDeltaStream);
        Array.Clear(TimelapseDayOffsets);
        Array.Clear(DailyStats);
        Array.Clear(_buckets);
        Array.Clear(PendingDispatches);
        ChronicleCount = 0;
        _chronicleWriteCursor = 0;
        DynastyNodeCount = 0;
        MonumentCount = 0;
        TimelapseDeltaBytesUsed = 0;
        DailySampleCount = 0;
        HasTimelapseKeyframe = false;
        PendingDispatchCount = 0;
        _nextMonumentId = 1;
    }

    public int RecordChronicle(
        ChronicleEventCode code,
        uint tick,
        ushort actor0 = 0,
        ushort actor1 = 0,
        short tileX = 0,
        short tileY = 0,
        int numericArg = 0)
    {
        var entry = new ChronicleEntry
        {
            TickStamp = tick,
            EventCode = (ushort)code,
            ActorId0 = actor0,
            ActorId1 = actor1,
            TileX = tileX,
            TileY = tileY,
            NumericArg = numericArg
        };

        if (ChronicleCount < MaxChronicleEntries)
        {
            int idx = ChronicleCount++;
            Chronicles[idx] = entry;
            _chronicleWriteCursor = ChronicleCount % MaxChronicleEntries;
            return idx;
        }

        // Ring buffer overwrite: preserve Major events (Era, Boss, Titan, Succession, Crisis, Victory)
        for (int tries = 0; tries < MaxChronicleEntries; tries++)
        {
            int idx = (_chronicleWriteCursor + tries) % MaxChronicleEntries;
            if (!IsMajorChronicle((ChronicleEventCode)Chronicles[idx].EventCode))
            {
                Chronicles[idx] = entry;
                _chronicleWriteCursor = (idx + 1) % MaxChronicleEntries;
                return idx;
            }
        }
        int fallback = _chronicleWriteCursor;
        Chronicles[fallback] = entry;
        _chronicleWriteCursor = (fallback + 1) % MaxChronicleEntries;
        return fallback;
    }

    private static bool IsMajorChronicle(ChronicleEventCode c) => c is
        ChronicleEventCode.CHR_03_EraAscended or
        ChronicleEventCode.CHR_10_KingdomRegimeFormed or
        ChronicleEventCode.CHR_14_DynastySuccession or
        ChronicleEventCode.CHR_20_MonumentConsecrated or
        ChronicleEventCode.CHR_21_WorldBossSlain or
        ChronicleEventCode.CHR_22_FirstTitanLaunched or
        ChronicleEventCode.CHR_23_EndgameCrisisEvent or
        ChronicleEventCode.CHR_24_CampaignConcluded;

    public ushort RecordDynastyNode(
        ushort parentNodeId,
        ushort cmdOrJobId,
        byte generation,
        byte raceId,
        byte stars,
        DynastyNodeKind kind,
        ushort birthDay,
        ushort retireDay,
        ushort battlesWon,
        ushort heirloomsPassed,
        uint portraitSeed,
        uint nameToken)
    {
        uint renown = (uint)(stars * 100 + battlesWon * 25 + heirloomsPassed * 40 + (kind == DynastyNodeKind.Commander ? 500 : 100));

        // Watchlist #12: CivicLegend capped at 64 slots; evict lowest RenownScore when full
        if (kind == DynastyNodeKind.CivicLegend)
        {
            int civicCount = 0;
            int minCivicIdx = -1;
            uint minRenown = uint.MaxValue;
            for (int i = 0; i < DynastyNodeCount; i++)
            {
                if (DynastyNodes[i].NodeKind != DynastyNodeKind.CivicLegend) continue;
                civicCount++;
                if (DynastyNodes[i].RenownScore < minRenown)
                {
                    minRenown = DynastyNodes[i].RenownScore;
                    minCivicIdx = i;
                }
            }
            if (civicCount >= MaxCivicLegends && minCivicIdx >= 0)
            {
                if (renown <= minRenown) return 0;
                ushort reuseId = DynastyNodes[minCivicIdx].NodeId;
                DynastyNodes[minCivicIdx] = new DynastyNode
                {
                    NodeId = reuseId, ParentNodeId = parentNodeId, CommanderOrJobId = cmdOrJobId,
                    Generation = generation, RaceId = raceId, Stars = stars, NodeKind = kind,
                    BirthDay = birthDay, RetireOrDeathDay = retireDay, BattlesWon = battlesWon,
                    HeirloomsPassed = heirloomsPassed, PortraitSeed = portraitSeed,
                    NameHashOrToken = nameToken, RenownScore = renown
                };
                return reuseId;
            }
        }

        if (DynastyNodeCount >= MaxDynastyNodes)
        {
            // Never overwrite Commanders; evict lowest CivicLegend if full
            int evictIdx = -1;
            uint minR = uint.MaxValue;
            for (int i = 0; i < MaxDynastyNodes; i++)
            {
                if (DynastyNodes[i].NodeKind == DynastyNodeKind.Commander) continue;
                if (DynastyNodes[i].RenownScore < minR) { minR = DynastyNodes[i].RenownScore; evictIdx = i; }
            }
            if (evictIdx < 0) return 0;
            ushort nid = DynastyNodes[evictIdx].NodeId;
            DynastyNodes[evictIdx] = new DynastyNode
            {
                NodeId = nid, ParentNodeId = parentNodeId, CommanderOrJobId = cmdOrJobId,
                Generation = generation, RaceId = raceId, Stars = stars, NodeKind = kind,
                BirthDay = birthDay, RetireOrDeathDay = retireDay, BattlesWon = battlesWon,
                HeirloomsPassed = heirloomsPassed, PortraitSeed = portraitSeed,
                NameHashOrToken = nameToken, RenownScore = renown
            };
            return nid;
        }

        int slot = DynastyNodeCount++;
        ushort newId = (ushort)(slot + 1);
        DynastyNodes[slot] = new DynastyNode
        {
            NodeId = newId,
            ParentNodeId = parentNodeId,
            CommanderOrJobId = cmdOrJobId,
            Generation = generation,
            RaceId = raceId,
            Stars = stars,
            NodeKind = kind,
            BirthDay = birthDay,
            RetireOrDeathDay = retireDay,
            BattlesWon = battlesWon,
            HeirloomsPassed = heirloomsPassed,
            PortraitSeed = portraitSeed,
            NameHashOrToken = nameToken,
            RenownScore = renown
        };
        return newId;
    }

    public void RecordBattleCasualty(float worldX, float worldY, byte victimTeamId, ushort supplyCost, bool victimIsEnemy, uint tick)
    {
        short cx = (short)Math.Clamp((int)(worldX / 480f), 0, 255); // 24x24 tile bucket
        short cy = (short)Math.Clamp((int)(worldY / 480f), 0, 255);

        int empty = -1, oldest = 0;
        uint minTick = uint.MaxValue;
        for (int i = 0; i < MaxBattleBuckets; i++)
        {
            if (_buckets[i].Active != 0 && _buckets[i].CellX == cx && _buckets[i].CellY == cy)
            {
                if (tick - _buckets[i].LastFightTick > 5400u)
                {
                    _buckets[i].CasualtySupply = 0;
                    _buckets[i].EnemySupplyKilled = 0;
                }
                _buckets[i].CasualtySupply = (ushort)Math.Min(65000, _buckets[i].CasualtySupply + supplyCost);
                if (victimIsEnemy)
                    _buckets[i].EnemySupplyKilled = (ushort)Math.Min(65000, _buckets[i].EnemySupplyKilled + supplyCost);
                _buckets[i].LastFightTick = tick;
                return;
            }
            if (_buckets[i].Active == 0 && empty < 0) empty = i;
            if (_buckets[i].LastFightTick < minTick) { minTick = _buckets[i].LastFightTick; oldest = i; }
        }

        int target = empty >= 0 ? empty : oldest;
        _buckets[target] = new BattleClusterBucket
        {
            Active = 1,
            CellX = cx,
            CellY = cy,
            OwnerFactionId = victimTeamId,
            CasualtySupply = supplyCost,
            EnemySupplyKilled = victimIsEnemy ? supplyCost : (ushort)0,
            LastFightTick = tick
        };
    }

    public bool TryConsecrateMonument(
        SimWorld world,
        MonumentTypeId typeId,
        byte ownerTeamId,
        float wx,
        float wy,
        ushort battleScore,
        ushort casualtySupply)
    {
        if (world.CurrentMap == null) return false;
        short tx = (short)Math.Clamp((int)(wx / world.CurrentMap.TileWidth), 1, world.CurrentMap.Width - 2);
        short ty = (short)Math.Clamp((int)(wy / world.CurrentMap.TileHeight), 1, world.CurrentMap.Height - 2);

        // Min 48-tile spacing between monuments (Watchlist #3)
        for (int i = 0; i < MonumentCount; i++)
        {
            int dx = Monuments[i].TileX - tx;
            int dy = Monuments[i].TileY - ty;
            if (dx * dx + dy * dy < 48 * 48) return false;
        }

        // Find nearby open tile avoiding Roads, Rune-Rails & Buildings; fallback to NonBlockingDecal
        bool nonBlocking = false;
        bool foundClean = TryFindMonumentClearTile(world, ref tx, ref ty);
        if (!foundClean) nonBlocking = true;

        int targetSlot = -1;
        if (MonumentCount < MaxMonuments)
        {
            targetSlot = MonumentCount++;
        }
        else
        {
            // Replace lowest BattleScore MON_03 only if new battle is >= 1.5x larger (never remove Boss MON_01 or Crisis MON_06)
            ushort minScore = ushort.MaxValue;
            int minIdx = -1;
            for (int i = 0; i < MaxMonuments; i++)
            {
                if (Monuments[i].TypeId != MonumentTypeId.MON_03_WarObelisk) continue;
                if (Monuments[i].BattleScore < minScore) { minScore = Monuments[i].BattleScore; minIdx = i; }
            }
            if (minIdx < 0 || battleScore < minScore * 1.5f) return false;
            targetSlot = minIdx;
        }

        int chrIdx = RecordChronicle(ChronicleEventCode.CHR_20_MonumentConsecrated, (uint)world.TickNumber, ownerTeamId, (ushort)typeId, tx, ty, battleScore);
        Monuments[targetSlot] = new MonumentRecord
        {
            MonumentId = (ushort)_nextMonumentId++,
            TypeId = typeId,
            OwnerFactionId = ownerTeamId,
            NonBlockingDecal = (byte)(nonBlocking ? 1 : 0),
            TileX = tx,
            TileY = ty,
            CreatedTick = (uint)world.TickNumber,
            NextPilgrimEventTick = (uint)world.TickNumber + 21600u,
            BattleScore = battleScore,
            CasualtySupply = casualtySupply,
            ChronicleEntryIdx = (uint)Math.Max(0, chrIdx)
        };

        float mwx = tx * world.CurrentMap.TileWidth;
        float mwy = ty * world.CurrentMap.TileHeight;
        PushDispatch(PendingProgressionDispatchKind.MonumentConsecrated, ownerTeamId, (short)targetSlot, (byte)typeId, mwx, mwy);
        world.Combat.RecentSounds.Add(new SoundEvent("monument_erect_horn", mwx, mwy));
        return true;
    }

    private static bool TryFindMonumentClearTile(SimWorld world, ref short tx, ref short ty)
    {
        RwTmxMap map = world.CurrentMap!;
        var land = world.Pathing.GetLayer(MovementType.Land);
        for (int r = 0; r <= 4; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    int cx = tx + dx, cy = ty + dy;
                    if (cx <= 1 || cy <= 1 || cx >= map.Width - 2 || cy >= map.Height - 2) continue;
                    if (!land.IsPassable(cx, cy)) continue;
                    // Avoid Rune-Rail tiles
                    if (TileDynamicFlagsHelper.HasRail(map.TerrainDynamicGrid[cy * map.Width + cx])) continue;
                    tx = (short)cx;
                    ty = (short)cy;
                    return true;
                }
            }
        }
        return false;
    }

    public bool ResolveMonumentPilgrim(SimWorld world, int monumentIdx, bool purgeGraverobbers)
    {
        if ((uint)monumentIdx >= (uint)MonumentCount) return false;
        ref var mon = ref Monuments[monumentIdx];
        if (mon.PilgrimEventKind == 0) return false;

        int teamId = mon.OwnerFactionId;
        if (purgeGraverobbers || mon.PilgrimEventKind == 2)
        {
            world.Ecology.TeamLoot[teamId].RelicShards += 40;
            int sid = world.Colony.Settlements.FindNearestSettlement(teamId, mon.TileX * 20f, mon.TileY * 20f);
            if (sid >= 0) world.Colony.Settlements.Loyalty[sid] = MathF.Min(100f, world.Colony.Settlements.Loyalty[sid] + 3f);
        }
        else
        {
            world.Economy.GetTeam(teamId).Credits += 45.0;
            world.Empire.ErasAndFaith[teamId].Faith += 2;
        }
        mon.PilgrimEventKind = 0;
        return true;
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f || world.CurrentMap == null || world.Dungeons.IsOverworldStasisActive) return;
        long tick = world.TickNumber;

        // 1Hz BattleCluster check & Monument Pilgrim events
        if ((tick % 30) == 0)
        {
            for (int i = 0; i < MaxBattleBuckets; i++)
            {
                ref var b = ref _buckets[i];
                if (b.Active == 0) continue;
                if (tick - b.LastFightTick < 450) continue; // Wait 15s quiet
                if (b.CasualtySupply >= 300 && b.EnemySupplyKilled >= 100)
                {
                    TryConsecrateMonument(world, MonumentTypeId.MON_03_WarObelisk, 0, b.CellX * 480f + 240f, b.CellY * 480f + 240f, b.CasualtySupply, b.CasualtySupply);
                }
                b.Active = 0;
            }

            for (int m = 0; m < MonumentCount; m++)
            {
                ref var mon = ref Monuments[m];
                if (mon.NextPilgrimEventTick > 0 && tick >= mon.NextPilgrimEventTick)
                {
                    mon.NextPilgrimEventTick = (uint)tick + 43200u; // ~24 min
                    uint roll = AcademyAndExpeditionSystem.Hash((uint)MatchSeed, (uint)tick, mon.MonumentId) % 100u;
                    if (roll < 35u)
                    {
                        mon.PilgrimEventKind = 1; // Pilgrim gift
                        PushDispatch(PendingProgressionDispatchKind.MonumentPilgrimEvent, mon.OwnerFactionId, (short)m, 1, mon.TileX * 20f, mon.TileY * 20f);
                    }
                    else if (roll < 50u)
                    {
                        mon.PilgrimEventKind = 2; // Graverobbers
                        PushDispatch(PendingProgressionDispatchKind.MonumentPilgrimEvent, mon.OwnerFactionId, (short)m, 2, mon.TileX * 20f, mon.TileY * 20f);
                    }
                }
            }
        }

        // Daily Territory Timelapse capture (1 per game day = 21,600 ticks, < 0.3ms)
        if (tick > 0 && (tick % 21600) == 0)
            CaptureDailyTimelapseSnapshot(world, (ushort)(tick / 21600));
    }

    internal void PushDispatch(PendingProgressionDispatchKind kind, byte teamId, short targetId, byte extra, float wx, float wy)
    {
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++)
                PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingProgressionDispatch
        {
            Kind = kind, TeamId = teamId, TargetId = targetId, ExtraArg = extra, WorldX = wx, WorldY = wy
        };
    }

    public int DrainPendingDispatches(Span<PendingProgressionDispatch> dest)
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
}
