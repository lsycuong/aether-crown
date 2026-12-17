using System;
using AetherCrown.SimCore.Campaign;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Mercenaries;

public sealed partial class MercenaryAndNemesisSystem
{
    public const int MaxTeams = 8;
    public const int MaxHiredSlots = 32;
    public const int MaxActiveContractsPerTeam = 2;
    public const int MaxNemeses = 48;
    public const int MaxBountyEntries = 8;
    public const int MaxRegions = 32;
    public const int MaxPendingDispatches = 16;
    public const ushort StandardDurationTicks = 14400; // 480s @ 30Hz
    public const ushort ExtendDurationTicks = 10800;   // 360s @ 30Hz
    public const ushort CounterBidGraceTicks = 2700;   // 90s @ 30Hz

    public readonly int[] TeamGuildRep = new int[MaxTeams];
    public readonly byte[] TeamConsecutiveAbandons = new byte[MaxTeams];
    public readonly ushort[] TeamContractLockoutTicks = new ushort[MaxTeams];
    public readonly ushort[] RegionContractCooldownTicks = new ushort[MaxRegions];
    public readonly HiredMercenarySlot[] HiredSlots = new HiredMercenarySlot[MaxHiredSlots];
    public readonly GuildContractSlot[,] ActiveContracts = new GuildContractSlot[MaxTeams, MaxActiveContractsPerTeam];
    public readonly NemesisProfileState[] Nemeses = new NemesisProfileState[MaxNemeses];
    public readonly BountyBoardEntry[] BountyBoard = new BountyBoardEntry[MaxBountyEntries];
    public readonly PendingMercDispatch[] PendingDispatches = new PendingMercDispatch[MaxPendingDispatches];
    public int PendingDispatchCount { get; private set; }

    public int MatchSeed { get; private set; } = 4242;
    private ushort _nextNemesisUid = 1;
    private uint _bountyRotateTicksLeft = 21600u;

    public void Reset(int matchSeed = 4242)
    {
        MatchSeed = matchSeed;
        Array.Clear(TeamGuildRep);
        Array.Clear(TeamConsecutiveAbandons);
        Array.Clear(TeamContractLockoutTicks);
        Array.Clear(RegionContractCooldownTicks);
        Array.Clear(HiredSlots);
        Array.Clear(ActiveContracts);
        Array.Clear(Nemeses);
        Array.Clear(BountyBoard);
        Array.Clear(PendingDispatches);
        PendingDispatchCount = 0;
        _nextNemesisUid = 1;
        _bountyRotateTicksLeft = 21600u;
    }

    public GuildRank GetTeamRank(int teamId)
        => (uint)teamId < MaxTeams ? MercenaryCatalogs.GetRankForRep(TeamGuildRep[teamId]) : GuildRank.E;

    public int CountActiveHired(int teamId, bool excludeAsyncPinned = true)
    {
        int n = 0;
        for (int i = 0; i < MaxHiredSlots; i++)
        {
            if (HiredSlots[i].Active == 0 || HiredSlots[i].HiredByTeamId != teamId) continue;
            if (excludeAsyncPinned && (HiredSlots[i].Flags & 1) != 0) continue;
            n++;
        }
        return n;
    }

    public int TryHireCompany(
        SimWorld world, int teamId, byte companyId, MercMissionType mission, int targetSectorId,
        float spawnX = -1f, float spawnY = -1f, bool bypassCostForTest = false)
    {
        if ((uint)teamId >= MaxTeams || companyId < 1 || companyId > MercenaryCatalogs.MaxCompanies) return -1;

        GuildRank rank = GetTeamRank(teamId);
        ref readonly var rankSpec = ref MercenaryCatalogs.GetRankSpec(rank);
        if (CountActiveHired(teamId, excludeAsyncPinned: true) >= rankSpec.MaxCompanies) return -1;

        // Prevent hiring the exact same company twice simultaneously
        for (int i = 0; i < MaxHiredSlots; i++)
        {
            if (HiredSlots[i].Active != 0 && HiredSlots[i].HiredByTeamId == teamId && HiredSlots[i].CompanyCatalogId == companyId)
                return -1;
        }

        ref readonly var comp = ref MercenaryCatalogs.GetCompany(companyId);
        int hireCost = rank == GuildRank.S ? (int)MathF.Round(comp.HireCostCrowns * 0.80f) : comp.HireCostCrowns;
        TeamState ts = world.Economy.GetTeam(teamId);
        if (!bypassCostForTest && ts.Credits < hireCost) return -1;

        int slotIdx = -1;
        for (int i = 0; i < MaxHiredSlots; i++)
            if (HiredSlots[i].Active == 0) { slotIdx = i; break; }
        if (slotIdx < 0) return -1;

        if (!bypassCostForTest) ts.Credits -= hireCost;

        if (spawnX < 0f || spawnY < 0f)
            ResolveTeamSpawn(world, teamId, out spawnX, out spawnY);

        int leadSlot = -1;
        uint leadGen = 0;
        SpawnCompanySquad(world, teamId, in comp, spawnX, spawnY, out leadSlot, out leadGen);

        HiredSlots[slotIdx] = new HiredMercenarySlot
        {
            Active = 1,
            CompanyCatalogId = companyId,
            CompanyUid = 0xAC18000000000000UL | companyId,
            HiredByTeamId = (ushort)teamId,
            RivalBidderTeamId = 0xFFFF,
            MissionType = mission,
            Flags = 0,
            TargetSectorId = (ushort)Math.Max(0, targetSectorId),
            ContractTicksLeft = StandardDurationTicks,
            CounterBidTicksLeft = 0,
            HireCostCrowns = (ushort)hireCost,
            UpkeepCrownsPerMin = comp.UpkeepPerMin,
            UpkeepUnpaidTicks = 0,
            TacticalTagMask = comp.TacticalTagMask,
            SupplyUsed = comp.TotalSupply,
            AnchorX = spawnX,
            AnchorY = spawnY,
            LeadUnitSlot = leadSlot,
            LeadUnitGen = leadGen
        };
        return slotIdx;
    }

    public unsafe int TryHireSnapshot128B(
        SimWorld world, int teamId, ref MercenaryCompanySnapshot snap, MercMissionType mission, int targetSectorId)
    {
        if ((uint)teamId >= MaxTeams) return -1;
        uint savedCrc = snap.ContentCrc32;
        uint computed = snap.ComputeCrc32();
        snap.ContentCrc32 = savedCrc;
        if (savedCrc == 0 || savedCrc != computed) return -1;
        // Watchlist #8: reject modded or sandbox snapshots
        if ((snap.SchemaAndRuleFlags & 0x2u) != 0 || (snap.SchemaAndRuleFlags & 0x4u) != 0) return -1;

        GuildRank rank = GetTeamRank(teamId);
        // Rank S gets +1 Async friend slot; lower ranks share the 1..2 company cap
        if (rank == GuildRank.S)
        {
            int asyncCount = 0;
            for (int i = 0; i < MaxHiredSlots; i++)
                if (HiredSlots[i].Active != 0 && HiredSlots[i].HiredByTeamId == teamId && (HiredSlots[i].Flags & 1) != 0)
                    asyncCount++;
            if (asyncCount >= 1) return -1;
        }
        else if (CountActiveHired(teamId, excludeAsyncPinned: false) >= MercenaryCatalogs.GetRankSpec(rank).MaxCompanies)
        {
            return -1;
        }

        // Apply Hyperbolic Soft-Cap clamp on HireCost & PowerScore (Watchlist #8, #9)
        int cost = Math.Clamp((int)snap.HireCostCrowns, 400, 1600);
        TeamState ts = world.Economy.GetTeam(teamId);
        if (ts.Credits < cost) return -1;

        int slotIdx = -1;
        for (int i = 0; i < MaxHiredSlots; i++)
            if (HiredSlots[i].Active == 0) { slotIdx = i; break; }
        if (slotIdx < 0) return -1;

        ts.Credits -= cost;
        ResolveTeamSpawn(world, teamId, out float sx, out float sy);
        byte catId = (byte)Math.Clamp((int)(snap.CompanyUid & 0xFF), 1, MercenaryCatalogs.MaxCompanies);
        ref readonly var comp = ref MercenaryCatalogs.GetCompany(catId);
        SpawnCompanySquad(world, teamId, in comp, sx, sy, out int leadSlot, out uint leadGen);

        HiredSlots[slotIdx] = new HiredMercenarySlot
        {
            Active = 1,
            CompanyCatalogId = 255,
            CompanyUid = snap.CompanyUid,
            HiredByTeamId = (ushort)teamId,
            RivalBidderTeamId = 0xFFFF,
            MissionType = mission,
            Flags = 1, // Bit0: IsAsyncPinned -> 100% immune to Counter-Bidding
            TargetSectorId = (ushort)Math.Max(0, targetSectorId),
            ContractTicksLeft = StandardDurationTicks,
            CounterBidTicksLeft = 0,
            HireCostCrowns = (ushort)cost,
            UpkeepCrownsPerMin = comp.UpkeepPerMin,
            TacticalTagMask = snap.TacticalTagMask,
            SupplyUsed = comp.TotalSupply,
            AnchorX = sx,
            AnchorY = sy,
            LeadUnitSlot = leadSlot,
            LeadUnitGen = leadGen
        };
        return slotIdx;
    }

    public bool TryExtendContract(SimWorld world, int teamId, int slotIdx)
    {
        if ((uint)slotIdx >= MaxHiredSlots) return false;
        ref var s = ref HiredSlots[slotIdx];
        if (s.Active == 0 || s.HiredByTeamId != teamId) return false;
        if ((s.Flags & 2) != 0 || s.ContractTicksLeft > 3600) return false; // < 120s left, max 1 extend

        int extCost = (int)MathF.Round(s.HireCostCrowns * 0.75f);
        TeamState ts = world.Economy.GetTeam(teamId);
        if (ts.Credits < extCost) return false;

        ts.Credits -= extCost;
        s.ContractTicksLeft = (ushort)Math.Min(ushort.MaxValue, s.ContractTicksLeft + ExtendDurationTicks);
        s.Flags |= 2;
        return true;
    }

    public bool TryTriggerCounterBid(SimWorld world, int slotIdx, int rivalTeamId)
    {
        if ((uint)slotIdx >= MaxHiredSlots || (uint)rivalTeamId >= MaxTeams) return false;
        ref var s = ref HiredSlots[slotIdx];
        if (s.Active == 0 || s.HiredByTeamId == rivalTeamId) return false;
        if ((s.Flags & 1) != 0 || (s.Flags & 4) != 0) return false; // Async or BidLocked immune
        if (s.RivalBidderTeamId != 0xFFFF) return false;
        if (s.ContractTicksLeft > CounterBidGraceTicks && s.UpkeepUnpaidTicks < 900) return false;

        GuildRank ownerRank = GetTeamRank(s.HiredByTeamId);
        float mult = ownerRank >= GuildRank.A ? 2.0f : (ownerRank == GuildRank.C ? 1.90f : 1.75f);
        double bidCost = s.HireCostCrowns * mult;
        double minBank = s.HireCostCrowns * 2.2;
        if (world.Economy.GetTeam(rivalTeamId).Credits < Math.Max(bidCost, minBank)) return false;

        s.RivalBidderTeamId = (ushort)rivalTeamId;
        s.CounterBidTicksLeft = CounterBidGraceTicks;
        PushDispatch(PendingMercDispatchKind.CounterBidAlert, (byte)s.HiredByTeamId, (short)slotIdx, s.AnchorX, s.AnchorY);
        return true;
    }

    public bool ResolveCounterBid(SimWorld world, int teamId, int slotIdx, int action)
    {
        if ((uint)slotIdx >= MaxHiredSlots) return false;
        ref var s = ref HiredSlots[slotIdx];
        if (s.Active == 0 || s.HiredByTeamId != teamId || s.RivalBidderTeamId == 0xFFFF) return false;

        if (action == 0) // Match 1.5x
        {
            double matchCost = Math.Round(s.HireCostCrowns * 1.5);
            TeamState ts = world.Economy.GetTeam(teamId);
            if (ts.Credits < matchCost) return false;
            ts.Credits -= matchCost;
            s.RivalBidderTeamId = 0xFFFF;
            s.CounterBidTicksLeft = 0;
            s.ContractTicksLeft = (ushort)Math.Min(ushort.MaxValue, s.ContractTicksLeft + ExtendDurationTicks);
            s.Flags |= 4; // BidLocked next turn
            return true;
        }
        if (action == 1) // Release peacefully
        {
            s.Active = 0;
            s.RivalBidderTeamId = 0xFFFF;
            return true;
        }
        // Reject / Expire -> switches to rival at >= 18 tiles from owner's Citadel
        int rival = s.RivalBidderTeamId;
        float bidCost = s.HireCostCrowns * 1.75f;
        TeamState rts = world.Economy.GetTeam(rival);
        if (rts.Credits >= bidCost) rts.Credits -= bidCost;
        s.HiredByTeamId = (ushort)rival;
        s.RivalBidderTeamId = 0xFFFF;
        s.CounterBidTicksLeft = 0;
        s.ContractTicksLeft = ExtendDurationTicks;
        ResolveSafeBorderPoint(world, teamId, rival, out s.AnchorX, out s.AnchorY);
        if (s.LeadUnitSlot >= 0 && world.Store.IsAlive(new UnitHandle(s.LeadUnitSlot, s.LeadUnitGen)))
        {
            world.Store.TeamId[s.LeadUnitSlot] = rival;
            world.Store.PosX[s.LeadUnitSlot] = s.AnchorX;
            world.Store.PosY[s.LeadUnitSlot] = s.AnchorY;
        }
        return true;
    }

    public bool TryAcceptContract(int teamId, MercContractId id, byte regionId, ushort targetId = 0)
    {
        if ((uint)teamId >= MaxTeams || id == MercContractId.None) return false;
        if (TeamContractLockoutTicks[teamId] > 0) return false;
        if (regionId < MaxRegions && RegionContractCooldownTicks[regionId] > 0) return false;

        ref readonly var spec = ref MercenaryCatalogs.GetContract(id);
        if (GetTeamRank(teamId) < spec.MinRank) return false;

        int freeSlot = -1;
        for (int i = 0; i < MaxActiveContractsPerTeam; i++)
        {
            if (ActiveContracts[teamId, i].Active != 0 && ActiveContracts[teamId, i].ContractId == id) return false;
            if (ActiveContracts[teamId, i].Active == 0 && freeSlot < 0) freeSlot = i;
        }
        if (freeSlot < 0) return false;

        ActiveContracts[teamId, freeSlot] = new GuildContractSlot
        {
            Active = 1,
            ContractId = id,
            RegionId = regionId,
            TargetId = targetId,
            TicksLeft = (ushort)(spec.DurationSec * 30),
            Progress = 0,
            Goal = 1
        };
        return true;
    }

    public bool CompleteContract(SimWorld world, int teamId, int contractSlotIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)contractSlotIdx >= MaxActiveContractsPerTeam) return false;
        ref var c = ref ActiveContracts[teamId, contractSlotIdx];
        if (c.Active == 0) return false;

        ref readonly var spec = ref MercenaryCatalogs.GetContract(c.ContractId);
        TeamState ts = world.Economy.GetTeam(teamId);
        ts.Credits += spec.RewardCrowns;
        world.Ecology.TeamLoot[teamId].RelicShards += (ushort)spec.RewardShards;
        world.Ecology.TeamLoot[teamId].GloryTokens = (ushort)(world.Ecology.TeamLoot[teamId].GloryTokens + spec.RewardTokens);
        world.Ecology.TeamLoot[teamId].CrystalCores = (ushort)(world.Ecology.TeamLoot[teamId].CrystalCores + spec.RewardCores);
        TeamGuildRep[teamId] += spec.RepGain;
        TeamConsecutiveAbandons[teamId] = 0;
        if (c.RegionId < MaxRegions) RegionContractCooldownTicks[c.RegionId] = 10800; // 360s
        c.Active = 0;
        PushDispatch(PendingMercDispatchKind.ContractStatus, (byte)teamId, (short)contractSlotIdx, 0f, 0f);
        return true;
    }

    public bool AbandonContract(int teamId, int contractSlotIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)contractSlotIdx >= MaxActiveContractsPerTeam) return false;
        ref var c = ref ActiveContracts[teamId, contractSlotIdx];
        if (c.Active == 0) return false;
        ref readonly var spec = ref MercenaryCatalogs.GetContract(c.ContractId);
        TeamGuildRep[teamId] = Math.Max(0, TeamGuildRep[teamId] - spec.RepPenalty);
        TeamConsecutiveAbandons[teamId]++;
        if (TeamConsecutiveAbandons[teamId] >= 2)
        {
            TeamContractLockoutTicks[teamId] = 7200; // 240s lockout
            TeamConsecutiveAbandons[teamId] = 0;
        }
        c.Active = 0;
        return true;
    }

    public void Step(SimWorld world, float dt)
    {
        _ = dt;
        // Watchlist #2: Tactical Stasis freezes all contract/counter-bid/nemesis timers
        if (world.Dungeons.IsOverworldStasisActive) return;

        for (int t = 0; t < MaxTeams; t++)
        {
            if (TeamContractLockoutTicks[t] > 0) TeamContractLockoutTicks[t]--;
            for (int c = 0; c < MaxActiveContractsPerTeam; c++)
            {
                if (ActiveContracts[t, c].Active == 0) continue;
                if (ActiveContracts[t, c].TicksLeft > 0) ActiveContracts[t, c].TicksLeft--;
                if (ActiveContracts[t, c].TicksLeft == 0) AbandonContract(t, c);
            }
        }
        for (int r = 0; r < MaxRegions; r++)
            if (RegionContractCooldownTicks[r] > 0) RegionContractCooldownTicks[r]--;

        for (int i = 0; i < MaxHiredSlots; i++)
        {
            ref var s = ref HiredSlots[i];
            if (s.Active == 0) continue;

            if (s.RivalBidderTeamId != 0xFFFF && s.CounterBidTicksLeft > 0)
            {
                s.CounterBidTicksLeft--;
                if (s.CounterBidTicksLeft == 0)
                {
                    ResolveCounterBid(world, s.HiredByTeamId, i, action: 2);
                    continue;
                }
            }

            if ((world.TickNumber % 1800L) == (i % 1800L))
            {
                TeamState ts = world.Economy.GetTeam(s.HiredByTeamId);
                if (ts.Credits >= s.UpkeepCrownsPerMin) { ts.Credits -= s.UpkeepCrownsPerMin; s.UpkeepUnpaidTicks = 0; }
                else s.UpkeepUnpaidTicks += 1800;
            }

            if (s.ContractTicksLeft > 0) s.ContractTicksLeft--;
            if (s.ContractTicksLeft == 0) s.Active = 0;
        }

        StepNemesesAndBountyBoard(world);
    }

    private void SpawnCompanySquad(SimWorld world, int teamId, in MercCompanySpec comp, float sx, float sy, out int leadSlot, out uint leadGen)
    {
        leadSlot = -1;
        leadGen = 0;
        if (world.Registry == null) return;
        RwUnitDef? pDef = world.Registry.GetUnit(comp.PrimaryUnitDef);
        RwUnitDef? sDef = world.Registry.GetUnit(comp.SecondaryUnitDef);
        for (int i = 0; i < comp.PrimaryCount && pDef != null; i++)
        {
            float ox = ((i % 4) - 1.5f) * 24f;
            float oy = (i / 4) * 24f;
            UnitHandle h = world.Economy.SpawnFromDef(world, pDef, sx + ox, sy + oy, teamId, builtInstant: true);
            if (h.IsValid && leadSlot < 0) { leadSlot = h.Index; leadGen = h.Generation; }
        }
        for (int i = 0; i < comp.SecondaryCount && sDef != null; i++)
        {
            float ox = ((i % 4) - 1.5f) * 24f;
            float oy = 48f + (i / 4) * 24f;
            UnitHandle h = world.Economy.SpawnFromDef(world, sDef, sx + ox, sy + oy, teamId, builtInstant: true);
            if (h.IsValid && leadSlot < 0) { leadSlot = h.Index; leadGen = h.Generation; }
        }
    }

    private static void ResolveTeamSpawn(SimWorld world, int teamId, out float x, out float y)
    {
        var ss = world.Colony.Settlements;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (ss.Active[i] && ss.OwnerTeam[i] == teamId)
            {
                x = ss.PosX[i] + 72f;
                y = ss.PosY[i] + 72f;
                return;
            }
        }
        var (ax, ay) = world.FindMapSpawnAnchor(teamId);
        x = ax; y = ay;
    }

    private static void ResolveSafeBorderPoint(SimWorld world, int ownerTeam, int rivalTeam, out float x, out float y)
    {
        ResolveTeamSpawn(world, ownerTeam, out float ox, out float oy);
        ResolveTeamSpawn(world, rivalTeam, out float rx, out float ry);
        float dx = rx - ox, dy = ry - oy;
        float dist = MathF.Max(1f, MathF.Sqrt(dx * dx + dy * dy));
        float minSafePx = 18f * 20f; // >= 18 tiles away from owner Citadel
        float t = MathF.Max(minSafePx / dist, 0.45f);
        x = ox + dx * t;
        y = oy + dy * t;
    }

    public int DrainPendingDispatches(Span<PendingMercDispatch> dst)
    {
        int n = Math.Min(PendingDispatchCount, dst.Length);
        for (int i = 0; i < n; i++) dst[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++) PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else PendingDispatchCount = 0;
        return n;
    }

    private void PushDispatch(PendingMercDispatchKind kind, byte teamId, short targetId, float wx, float wy)
    {
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingMercDispatch
        {
            Kind = kind, TeamId = teamId, TargetId = targetId, WorldX = wx, WorldY = wy
        };
    }
}
