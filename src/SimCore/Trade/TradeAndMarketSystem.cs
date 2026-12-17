using System;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Governance;

namespace AetherCrown.SimCore.Trade;

public sealed partial class TradeAndMarketSystem
{
    public const int MaxRegions = 32;
    public const int MaxTeams = 8;
    public const int MaxTradeRoutes = 32;
    public const int MaxPendingDispatches = 16;

    // 32 Regions x 4 Commodities = 128 fixed slots (2.5 KB, 0-alloc)
    public readonly RegionCommoditySlot[] MarketSlots = new RegionCommoditySlot[MaxRegions * TradeCatalogs.MaxCommodities];
    public readonly TeamTradeGuildState[] TeamGuilds = new TeamTradeGuildState[MaxTeams];
    public readonly CommercialTradeRouteSlot[] TradeRoutes = new CommercialTradeRouteSlot[MaxTradeRoutes];
    public readonly PendingTradeDispatch[] PendingDispatches = new PendingTradeDispatch[MaxPendingDispatches];
    public int PendingDispatchCount { get; private set; }
    public int MatchSeed { get; private set; } = 4242;

    public unsafe void Reset(int matchSeed = 4242, RwTmxMap? map = null)
    {
        MatchSeed = matchSeed;
        Array.Clear(MarketSlots);
        Array.Clear(TeamGuilds);
        Array.Clear(TradeRoutes);
        Array.Clear(PendingDispatches);
        PendingDispatchCount = 0;

        for (int r = 0; r < MaxRegions; r++)
        {
            BiomeId biome = (map != null && map.Regions.Count > 0)
                ? map.Regions[r % map.Regions.Count].Biome
                : (BiomeId)(r % 8);
            byte exoId = (byte)TradeCatalogs.GetExoticForBiome(biome);
            for (int c = 0; c < TradeCatalogs.MaxCommodities; c++)
            {
                ref readonly var spec = ref TradeCatalogs.Commodities[c];
                MarketSlots[r * TradeCatalogs.MaxCommodities + c] = new RegionCommoditySlot
                {
                    CurrentPrice = spec.BasePrice,
                    SlippageBuffer = 0f,
                    RecentDemand = 180f,
                    RecentSupply = 220f,
                    RegionalStock = 220f,
                    ExoticItemId = exoId,
                    ControllingTeam = 0xFFFF
                };
            }
        }

        for (int t = 0; t < MaxTeams; t++)
        {
            fixed (TeamTradeGuildState* p = &TeamGuilds[t])
            {
                p->GuildRank[0] = 1;
                p->GuildRank[1] = 1;
                p->GuildRank[2] = 1;
                p->ContractDestSettlements[0] = -1;
                p->ContractDestSettlements[1] = -1;
            }
        }
    }

    public ref RegionCommoditySlot GetSlot(int regionId, CommodityKind kind)
        => ref MarketSlots[Math.Clamp(regionId, 0, MaxRegions - 1) * TradeCatalogs.MaxCommodities + (int)kind];

    public int GetRegionForSettlement(SimWorld world, int settlementId)
    {
        var ss = world.Colony.Settlements;
        if ((uint)settlementId >= (uint)ss.SettlementCount || !ss.Active[settlementId]) return 0;
        if (world.CurrentMap == null || world.CurrentMap.Regions.Count == 0)
            return settlementId % MaxRegions;

        float sx = ss.PosX[settlementId] / MathF.Max(1, world.CurrentMap.TileWidth);
        float sy = ss.PosY[settlementId] / MathF.Max(1, world.CurrentMap.TileHeight);
        int bestIdx = 0;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < Math.Min(MaxRegions, world.CurrentMap.Regions.Count); i++)
        {
            var reg = world.CurrentMap.Regions[i];
            float dx = reg.CenterTileX - sx, dy = reg.CenterTileY - sy;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
        }
        return bestIdx;
    }

    public static int GetSettlementTradeRouteCap(SettlementStore ss, int sid)
    {
        if ((uint)sid >= (uint)ss.SettlementCount || !ss.Active[sid]) return 0;
        int cap = ss.Tier[sid] switch
        {
            SettlementTier.HamletT1 => 1,
            SettlementTier.MarketTownT2 => 2,
            SettlementTier.CitadelT3 => 3,
            _ => 5
        };
        if (ss.Profession[sid] == SettlementProfession.CaravanBazaar) cap += 1;
        return cap;
    }

    public int CountTeamRoutes(int teamId)
    {
        int n = 0;
        for (int i = 0; i < MaxTradeRoutes; i++)
            if (TradeRoutes[i].Active != 0 && TradeRoutes[i].OwnerTeam == teamId) n++;
        return n;
    }

    /// <summary>
    /// Creates a commercial, smuggling, or lend-lease trade route (blocks Titans &amp; same-team Crowns arbitrage: Watchlist #1, #5).
    /// </summary>
    public int TryCreateTradeRoute(
        SimWorld world, int teamId, int srcSettlementId, int destSettlementId,
        CommodityKind commodity, bool isSmuggling = false, bool isLendLease = false,
        bool isSkySkiff = false, ExoticBiomeItemId exotic = ExoticBiomeItemId.None,
        RefinedGoodId refined = RefinedGoodId.None, bool targetIsTitan = false)
    {
        // Watchlist #5: Titans & Pioneer Rigs forbidden from CommercialTrade profit routes
        if (targetIsTitan) return -1;
        if ((uint)teamId >= MaxTeams) return -1;
        var ss = world.Colony.Settlements;
        if ((uint)srcSettlementId >= (uint)ss.SettlementCount || !ss.Active[srcSettlementId]) return -1;
        if ((uint)destSettlementId >= (uint)ss.SettlementCount || !ss.Active[destSettlementId]) return -1;
        if (srcSettlementId == destSettlementId) return -1;

        // Watchlist #1: prohibit domestic same-team commercial route printing Crowns out of thin air
        bool sameOwner = ss.OwnerTeam[srcSettlementId] == ss.OwnerTeam[destSettlementId];
        if (sameOwner && !isLendLease) return -1;

        int cap = GetSettlementTradeRouteCap(ss, srcSettlementId);
        if (CountTeamRoutes(teamId) >= Math.Max(cap, 2)) return -1;

        int slotIdx = -1;
        for (int i = 0; i < MaxTradeRoutes; i++)
            if (TradeRoutes[i].Active == 0) { slotIdx = i; break; }
        if (slotIdx < 0) return -1;

        int srcReg = GetRegionForSettlement(world, srcSettlementId);
        float buyPrice = GetSlot(srcReg, commodity).CurrentPrice;
        byte flags = 0;
        if (isSmuggling) flags |= 1;
        if (isLendLease) flags |= 2;
        if (isSkySkiff) flags |= 4;

        TradeRoutes[slotIdx] = new CommercialTradeRouteSlot
        {
            Active = 1,
            OwnerTeam = (byte)teamId,
            SourceSettlementId = (short)srcSettlementId,
            DestSettlementId = (short)destSettlementId,
            Commodity = commodity,
            ExoticId = exotic,
            RefinedId = refined,
            Flags = flags,
            Progress01 = 0f,
            CargoUnits = refined != RefinedGoodId.None ? 10f : 100f,
            BuyPrice = buyPrice,
            WorldX = ss.PosX[srcSettlementId],
            WorldY = ss.PosY[srcSettlementId]
        };
        return slotIdx;
    }

    public bool ToggleCancelTradeRoute(int teamId, int routeIdx)
    {
        if ((uint)routeIdx >= MaxTradeRoutes || TradeRoutes[routeIdx].Active == 0) return false;
        if (TradeRoutes[routeIdx].OwnerTeam != teamId) return false;
        TradeRoutes[routeIdx].Active = 0;
        return true;
    }

    /// <summary>
    /// Immediate Price Slippage when selling Q units into a Region (Watchlist #1):
    /// SlippageBuffer increases immediately (pushing ScarcityRatio &amp; CurrentPrice down), and decays ONLY via real Cohort consumption.
    /// </summary>
    public float SellGoodsToRegion(int regionId, CommodityKind commodity, float quantityUnits, out float priceBefore, out float priceAfter)
    {
        ref var slot = ref GetSlot(regionId, commodity);
        priceBefore = slot.CurrentPrice;
        slot.SlippageBuffer += MathF.Max(0f, quantityUnits);
        slot.RegionalStock += MathF.Max(0f, quantityUnits);
        RecomputeSlotPriceImmediate(ref slot);
        priceAfter = slot.CurrentPrice;
        return (quantityUnits / 100f) * priceBefore;
    }

    private static void RecomputeSlotPriceImmediate(ref RegionCommoditySlot slot)
    {
        ref readonly var spec = ref TradeCatalogs.GetCommodity(0); // replaced below
        float baseP = 80f, minP = 40f, maxP = 256f;
        // Identify spec by matching min/base bounds or caller sets it; compute relative to RecentDemand
        float targetSupply = MathF.Max(100f, slot.RecentDemand);
        float effSupply = MathF.Max(25f, slot.RegionalStock + slot.SlippageBuffer);
        float scarcity = Math.Clamp(targetSupply / effSupply, 0.45f, 2.40f);
        float mult = 1.0f;
        if ((slot.StatusFlags & RegionMarketStatusFlags.WinterSpike) != 0) mult += 0.45f;
        if ((slot.StatusFlags & RegionMarketStatusFlags.PlagueSpike) != 0) mult += 0.55f;
        if ((slot.StatusFlags & RegionMarketStatusFlags.UnderSiege) != 0) mult += 0.35f;
        if ((slot.StatusFlags & RegionMarketStatusFlags.Blockaded) != 0) mult += 0.60f;
        if ((slot.StatusFlags & RegionMarketStatusFlags.PriceCapLAW10) != 0) mult -= 0.50f;
        if ((slot.StatusFlags & RegionMarketStatusFlags.Dumped) != 0) mult *= 0.55f;

        // Use current price ratio safely when called directly outside Step
        float anchor = Math.Clamp(slot.CurrentPrice, minP, maxP * 3f);
        if (slot.SlippageBuffer > 10f)
        {
            float dropRatio = Math.Clamp(100f / (100f + slot.SlippageBuffer * 0.18f), 0.45f, 1.0f);
            slot.CurrentPrice = Math.Max(baseP * 0.45f, anchor * dropRatio);
        }
        _ = scarcity; _ = mult; _ = spec;
    }

    public void Step(SimWorld world, float dt)
    {
        if (world.Dungeons.IsOverworldStasisActive) return;

        // 1. Update 32 Regions x 4 Commodities at 5.0s cadence (150 ticks), staggered by regionId (0-alloc)
        long tick = world.TickNumber;
        if ((tick % 5) == 0)
        {
            int regionId = (int)((tick / 5) % MaxRegions);
            StepSingleRegionMarket(world, regionId);
        }

        // 2. Step Guild Cooldowns & Active TGC Contracts (Watchlist #8 collapse safety)
        StepContractsAndCooldowns(world);

        // 3. Step active Commercial / Smuggling / LendLease routes
        StepTradeRoutes(world, dt);
    }

    private void StepSingleRegionMarket(SimWorld world, int regionId)
    {
        var ss = world.Colony.Settlements;
        bool isWinter = world.Ecology.Season.CurrentSeason == SeasonKind.Winter;

        float totalPop = 0f, totalSick = 0f, kitchenSlots = 0f, danceSlots = 0f, medSlots = 0f;
        bool anyPlague = false, anySiege = false;
        int ownerTeam = -1;

        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid]) continue;
            if (GetRegionForSettlement(world, sid) != regionId) continue;
            if (ownerTeam < 0) ownerTeam = ss.OwnerTeam[sid];

            ref readonly var coh = ref ss.Cohorts[sid];
            totalPop += Math.Max(10, coh.TotalPopulation);
            totalSick += coh.SickCount;
            kitchenSlots += Math.Max(1, (int)coh.KitchenSlots);
            danceSlots += Math.Max(1, (int)coh.DanceSlots);
            medSlots += Math.Max(1, (int)coh.MedSlots);
            if ((ss.StatusFlags[sid] & SettlementStatusFlags.Plague) != 0) anyPlague = true;
            if ((ss.StatusFlags[sid] & SettlementStatusFlags.UnderSiege) != 0) anySiege = true;
        }

        for (int c = 0; c < TradeCatalogs.MaxCommodities; c++)
        {
            var kind = (CommodityKind)c;
            ref readonly var spec = ref TradeCatalogs.GetCommodity(kind);
            ref var slot = ref MarketSlots[regionId * TradeCatalogs.MaxCommodities + c];
            slot.ControllingTeam = ownerTeam >= 0 ? (ushort)ownerTeam : (ushort)0xFFFF;

            if (slot.BlockadeTicksLeft > 0) slot.BlockadeTicksLeft = (ushort)Math.Max(0, slot.BlockadeTicksLeft - 150);
            if (slot.DumpingTicksLeft > 0) slot.DumpingTicksLeft = (ushort)Math.Max(0, slot.DumpingTicksLeft - 150);
            if (slot.CorneringTicksLeft > 0) slot.CorneringTicksLeft = (ushort)Math.Max(0, slot.CorneringTicksLeft - 150);

            RegionMarketStatusFlags flags = RegionMarketStatusFlags.None;
            if (isWinter && kind == CommodityKind.Rations) flags |= RegionMarketStatusFlags.WinterSpike;
            if (anyPlague && kind == CommodityKind.HerbOre) flags |= RegionMarketStatusFlags.PlagueSpike;
            if (anySiege) flags |= RegionMarketStatusFlags.UnderSiege;
            if (slot.BlockadeTicksLeft > 0) flags |= RegionMarketStatusFlags.Blockaded;
            if (slot.DumpingTicksLeft > 0) flags |= RegionMarketStatusFlags.Dumped;
            if (ownerTeam >= 0 && world.Governance.IsLawActive(ownerTeam, 9))
                flags |= RegionMarketStatusFlags.PriceCapLAW10;
            slot.StatusFlags = flags;

            // Real Cohort consumption drives Demand AND decays SlippageBuffer (Watchlist #1, #12)
            float realConsumption5s = kind switch
            {
                CommodityKind.Rations => 8f + totalPop * 0.25f + kitchenSlots * 6f,
                CommodityKind.HerbOre => 6f + totalSick * 1.5f + medSlots * 5f,
                CommodityKind.Aether => 5f + totalPop * 0.12f,
                _ => 4f + danceSlots * 6f + totalPop * 0.10f
            };
            slot.RecentDemand = MathF.Max(100f, realConsumption5s * 4.5f);
            slot.RegionalStock = MathF.Max(20f, slot.RegionalStock - realConsumption5s * 0.35f + 4f);
            slot.SlippageBuffer = MathF.Max(0f, slot.SlippageBuffer - realConsumption5s);

            float scarcity = Math.Clamp(slot.RecentDemand / MathF.Max(25f, slot.RegionalStock + slot.SlippageBuffer), 0.45f, 2.40f);
            float mult = 1.0f;
            if ((flags & RegionMarketStatusFlags.WinterSpike) != 0) mult += 0.45f;
            if ((flags & RegionMarketStatusFlags.PlagueSpike) != 0) mult += 0.55f;
            if ((flags & RegionMarketStatusFlags.UnderSiege) != 0) mult += 0.35f;
            if ((flags & RegionMarketStatusFlags.Blockaded) != 0) mult += 0.60f;
            if ((flags & RegionMarketStatusFlags.PriceCapLAW10) != 0 && kind == CommodityKind.Rations) mult -= 0.50f;
            if ((flags & RegionMarketStatusFlags.Dumped) != 0) mult *= 0.55f;

            float target = Math.Clamp(spec.BasePrice * scarcity * mult, spec.MinPrice, spec.MaxPrice);
            slot.CurrentPrice += (target - slot.CurrentPrice) * 0.20f;
            float pct = ((slot.CurrentPrice - spec.BasePrice) / spec.BasePrice) * 100f;
            slot.PriceDeltaPct = (sbyte)Math.Clamp((int)MathF.Round(pct), -127, 127);

            if (slot.PriceDeltaPct >= 65 && ownerTeam >= 0 && ownerTeam < MaxTeams)
                PushDispatch(PendingTradeDispatchKind.PriceSpike, (byte)ownerTeam, (short)regionId, 0f, 0f);
        }
    }

    private void StepTradeRoutes(SimWorld world, float dt)
    {
        var ss = world.Colony.Settlements;
        for (int i = 0; i < MaxTradeRoutes; i++)
        {
            ref var r = ref TradeRoutes[i];
            if (r.Active == 0 || (r.Flags & 8) != 0) continue;

            int src = r.SourceSettlementId, dst = r.DestSettlementId;
            if ((uint)src >= (uint)ss.SettlementCount || !ss.Active[src] ||
                (uint)dst >= (uint)ss.SettlementCount || !ss.Active[dst])
            {
                r.Active = 0;
                continue;
            }

            float sx = ss.PosX[src], sy = ss.PosY[src];
            float dx = ss.PosX[dst], dy = ss.PosY[dst];
            float dist = MathF.Max(80f, MathF.Sqrt((dx - sx) * (dx - sx) + (dy - sy) * (dy - sy)));
            float speedPx = (r.Flags & 4) != 0 ? 88f : 64f;
            r.Progress01 += (speedPx * dt) / dist;
            r.WorldX = sx + (dx - sx) * Math.Clamp(r.Progress01, 0f, 1f);
            r.WorldY = sy + (dy - sy) * Math.Clamp(r.Progress01, 0f, 1f);

            if (r.Progress01 >= 1f)
            {
                r.Progress01 -= 1f;
                CompleteTradeTrip(world, ref r, src, dst);
            }
        }
    }

    private unsafe void CompleteTradeTrip(SimWorld world, ref CommercialTradeRouteSlot r, int src, int dst)
    {
        int srcReg = GetRegionForSettlement(world, src);
        int dstReg = GetRegionForSettlement(world, dst);
        var ss = world.Colony.Settlements;
        int dstOwner = ss.OwnerTeam[dst];
        bool isSmuggle = (r.Flags & 1) != 0;
        bool isLendLease = (r.Flags & 2) != 0;

        if (isLendLease)
        {
            ss.StockRations[dst] += 80f;
            ss.StockAlloy[dst] += 60f;
            r.TripsCompleted++;
            return;
        }

        // Smuggling check against Blockaded destination
        if (isSmuggle)
        {
            byte velvetRank;
            fixed (TeamTradeGuildState* p = &TeamGuilds[r.OwnerTeam])
                velvetRank = p->GuildRank[(int)TradeGuildId.VelvetLedger];

            int risk = 28 - (velvetRank >= 5 ? 10 : 0) - (world.Clock.CurrentPhase == DayPhase.Night ? 8 : 0);
            uint roll = (uint)((MatchSeed * 1664525L + world.TickNumber * 97L + r.TripsCompleted * 31L) & 0x7FFFFFFF) % 100u;
            if (roll < (uint)Math.Max(5, risk))
            {
                // Confiscated (Rank V Velvet gives 50% insurance refund)
                if (velvetRank >= 5)
                    world.Economy.GetTeam(r.OwnerTeam).Credits += r.BuyPrice * 0.5f;
                PushDispatch(PendingTradeDispatchKind.CaravanBlockaded, r.OwnerTeam, (short)dst, r.WorldX, r.WorldY);
                r.TripsCompleted++;
                return;
            }
            AddStanding(r.OwnerTeam, TradeGuildId.VelvetLedger, 10);
        }

        float sellGross = SellGoodsToRegion(dstReg, r.Commodity, r.CargoUnits, out _, out _);
        if (r.RefinedId != RefinedGoodId.None)
        {
            ref readonly var refSpec = ref TradeCatalogs.GetRefined(r.RefinedId);
            sellGross = refSpec.BaseExportValue;
        }
        else if (r.ExoticId != ExoticBiomeItemId.None)
        {
            ref readonly var exoSpec = ref TradeCatalogs.GetExotic(r.ExoticId);
            sellGross = exoSpec.BaseValue * (srcReg != dstReg ? 1.25f : 1.0f);
        }

        float tariffRate = isSmuggle ? 0f : 0.10f;
        if (!isSmuggle && dstOwner != r.OwnerTeam)
        {
            if (world.Governance.IsLawActive(r.OwnerTeam, 8)) tariffRate -= 0.02f;
            if (world.Governance.TeamLaws[r.OwnerTeam].RogueTicksLeft > 0) tariffRate += 0.35f;
            if (GetSlot(dstReg, r.Commodity).BlockadeTicksLeft > 0) tariffRate += 0.40f;
        }
        tariffRate = Math.Clamp(tariffRate, 0f, 0.75f);

        float netProfit = MathF.Max(20f, sellGross - r.BuyPrice * 0.55f - sellGross * tariffRate);
        world.Economy.GetTeam(r.OwnerTeam).Credits += netProfit;
        r.TotalNetProfitCrowns += (int)MathF.Round(netProfit);
        r.TripsCompleted++;

        // Advance matching active TGC contracts
        AdvanceContractsOnDelivery(world, r.OwnerTeam, dst, r.Commodity, (ushort)r.CargoUnits);
    }
}
