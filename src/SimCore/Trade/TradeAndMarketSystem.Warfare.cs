using System;
using System.IO;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Trade;

public sealed partial class TradeAndMarketSystem
{
    public unsafe void AddStanding(int teamId, TradeGuildId guild, int delta)
    {
        if ((uint)teamId >= MaxTeams) return;
        fixed (TeamTradeGuildState* p = &TeamGuilds[teamId])
        {
            int g = (int)guild;
            int next = Math.Clamp(p->GuildStanding[g] + delta, 0, 1000);
            p->GuildStanding[g] = (ushort)next;
            p->GuildRank[g] = TradeCatalogs.GetRankForStanding((ushort)next);
        }
    }

    public unsafe byte GetGuildRank(int teamId, TradeGuildId guild)
    {
        if ((uint)teamId >= MaxTeams) return 1;
        fixed (TeamTradeGuildState* p = &TeamGuilds[teamId])
            return p->GuildRank[(int)guild];
    }

    public unsafe ushort GetGuildStanding(int teamId, TradeGuildId guild)
    {
        if ((uint)teamId >= MaxTeams) return 0;
        fixed (TeamTradeGuildState* p = &TeamGuilds[teamId])
            return p->GuildStanding[(int)guild];
    }

    public unsafe bool TryAcceptContract(SimWorld world, int teamId, TradeContractId id, int destSettlementId)
    {
        if ((uint)teamId >= MaxTeams || id == TradeContractId.None) return false;
        ref readonly var spec = ref TradeCatalogs.GetContract(id);

        fixed (TeamTradeGuildState* p = &TeamGuilds[teamId])
        {
            int free = -1;
            for (int i = 0; i < 2; i++)
            {
                if (p->ActiveContractIds[i] == (byte)id) return false;
                if (p->ActiveContractIds[i] == 0 && free < 0) free = i;
            }
            if (free < 0) return false;

            p->ActiveContractIds[free] = (byte)id;
            p->ContractDeadlines[free] = (uint)(world.TickNumber + spec.DurationSec * 30L);
            p->ContractProgress[free] = 0;
            p->ContractDestSettlements[free] = (short)destSettlementId;
        }
        return true;
    }

    public unsafe bool TryAbandonContract(int teamId, int slotIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)slotIdx >= 2) return false;
        fixed (TeamTradeGuildState* p = &TeamGuilds[teamId])
        {
            byte cid = p->ActiveContractIds[slotIdx];
            if (cid == 0) return false;
            ref readonly var spec = ref TradeCatalogs.GetContract((TradeContractId)cid);
            AddStanding(teamId, spec.Guild, -spec.PenaltyStanding);
            p->ActiveContractIds[slotIdx] = 0;
            p->ContractDeadlines[slotIdx] = 0;
            p->ContractProgress[slotIdx] = 0;
            p->ContractDestSettlements[slotIdx] = -1;
        }
        return true;
    }

    public unsafe void AdvanceContractsOnDelivery(SimWorld world, int teamId, int destSettlementId, CommodityKind commodity, ushort amount)
    {
        if ((uint)teamId >= MaxTeams) return;
        fixed (TeamTradeGuildState* p = &TeamGuilds[teamId])
        {
            for (int i = 0; i < 2; i++)
            {
                byte cid = p->ActiveContractIds[i];
                if (cid == 0) continue;
                ref readonly var spec = ref TradeCatalogs.GetContract((TradeContractId)cid);
                if (spec.Commodity != commodity) continue;
                if (p->ContractDestSettlements[i] >= 0 && p->ContractDestSettlements[i] != destSettlementId) continue;

                p->ContractProgress[i] = (ushort)Math.Min(ushort.MaxValue, p->ContractProgress[i] + amount);
                if (p->ContractProgress[i] >= spec.GoalAmount)
                {
                    world.Economy.GetTeam(teamId).Credits += spec.RewardCrowns;
                    AddStanding(teamId, spec.Guild, spec.RewardStanding);
                    // Watchlist #1: Weekly Relic Shards cap <= 120 from TGC
                    ushort availShard = (ushort)Math.Max(0, TradeCatalogs.WeeklyRelicShardCap - p->WeeklyShardEarnedFromTrade);
                    ushort grantShard = Math.Min(spec.RewardShards, availShard);
                    p->WeeklyShardEarnedFromTrade += grantShard;
                    world.Ecology.TeamLoot[teamId].RelicShards += grantShard;

                    p->ActiveContractIds[i] = 0;
                    p->ContractDeadlines[i] = 0;
                    p->ContractProgress[i] = 0;
                    p->ContractDestSettlements[i] = -1;
                }
            }
        }
    }

    private unsafe void StepContractsAndCooldowns(SimWorld world)
    {
        var ss = world.Colony.Settlements;
        for (int t = 0; t < MaxTeams; t++)
        {
            fixed (TeamTradeGuildState* p = &TeamGuilds[t])
            {
                if (p->ReliefConvoyCdTicks > 0) p->ReliefConvoyCdTicks--;
                if (p->CorneringCdTicks > 0) p->CorneringCdTicks--;
                if (p->DumpingCdTicks > 0) p->DumpingCdTicks--;
                if (p->LendLeaseCdTicks > 0) p->LendLeaseCdTicks--;

                for (int i = 0; i < 2; i++)
                {
                    byte cid = p->ActiveContractIds[i];
                    if (cid == 0) continue;

                    // Watchlist #8: If target settlement fell or changed ownership, cancel cleanly with No Penalty
                    short dst = p->ContractDestSettlements[i];
                    if (dst >= 0 && ((uint)dst >= (uint)ss.SettlementCount || !ss.Active[dst]))
                    {
                        p->ActiveContractIds[i] = 0;
                        p->ContractDeadlines[i] = 0;
                        p->ContractProgress[i] = 0;
                        p->ContractDestSettlements[i] = -1;
                        continue;
                    }

                    if (world.TickNumber >= p->ContractDeadlines[i])
                    {
                        ref readonly var spec = ref TradeCatalogs.GetContract((TradeContractId)cid);
                        AddStanding(t, spec.Guild, -spec.PenaltyStanding);
                        p->ActiveContractIds[i] = 0;
                        p->ContractDeadlines[i] = 0;
                        p->ContractProgress[i] = 0;
                        p->ContractDestSettlements[i] = -1;
                    }
                }
            }
        }
    }

    /// <summary>
    /// OnSettlementDestroyed / Captured hook (Watchlist #8): cancels affected TGC contracts with zero penalty.
    /// </summary>
    public unsafe void OnSettlementFallen(int settlementId)
    {
        for (int t = 0; t < MaxTeams; t++)
        {
            fixed (TeamTradeGuildState* p = &TeamGuilds[t])
            {
                for (int i = 0; i < 2; i++)
                {
                    if (p->ActiveContractIds[i] != 0 && p->ContractDestSettlements[i] == settlementId)
                    {
                        p->ActiveContractIds[i] = 0;
                        p->ContractDeadlines[i] = 0;
                        p->ContractProgress[i] = 0;
                        p->ContractDestSettlements[i] = -1;
                    }
                }
            }
        }
    }

    public unsafe bool TryExecuteEconomicWarfare(
        SimWorld world, int teamId, EconomicWarfareActionKind action, int targetRegionId, CommodityKind commodity)
    {
        if ((uint)teamId >= MaxTeams || (uint)targetRegionId >= MaxRegions) return false;
        TeamState ts = world.Economy.GetTeam(teamId);
        ref var slot = ref GetSlot(targetRegionId, commodity);

        fixed (TeamTradeGuildState* p = &TeamGuilds[teamId])
        {
            switch (action)
            {
                case EconomicWarfareActionKind.MarketCornering:
                {
                    if (p->CorneringCdTicks > 0 || ts.Credits < 500) return false;
                    ts.Credits -= 500;
                    p->CorneringCdTicks = 9000; // 300s
                    slot.RegionalStock = MathF.Max(25f, slot.RegionalStock - 180f);
                    slot.CorneringTicksLeft = 7200;
                    slot.CurrentPrice = Math.Min(TradeCatalogs.GetCommodity(commodity).MaxPrice, slot.CurrentPrice * 1.65f);
                    return true;
                }
                case EconomicWarfareActionKind.MarketDumping:
                {
                    if (p->DumpingCdTicks > 0 || ts.Credits < 350) return false;
                    ts.Credits -= 350;
                    p->DumpingCdTicks = 10800; // 360s
                    slot.DumpingTicksLeft = 7200; // 240s
                    slot.StatusFlags |= RegionMarketStatusFlags.Dumped;
                    slot.CurrentPrice = Math.Max(TradeCatalogs.GetCommodity(commodity).MinPrice, slot.CurrentPrice * 0.55f);
                    return true;
                }
                case EconomicWarfareActionKind.TradeBlockade:
                {
                    slot.BlockadeTicksLeft = 7200;
                    slot.StatusFlags |= RegionMarketStatusFlags.Blockaded;
                    PushDispatch(PendingTradeDispatchKind.CaravanBlockaded, (byte)(slot.ControllingTeam < MaxTeams ? slot.ControllingTeam : teamId), (short)targetRegionId, 0f, 0f);
                    return true;
                }
                case EconomicWarfareActionKind.LendLeaseProxy:
                {
                    if (p->LendLeaseCdTicks > 0 || ts.Credits < 250) return false;
                    ts.Credits -= 250;
                    p->LendLeaseCdTicks = 7200; // 240s
                    var ss = world.Colony.Settlements;
                    for (int sid = 0; sid < ss.SettlementCount; sid++)
                    {
                        if (ss.Active[sid] && GetRegionForSettlement(world, sid) == targetRegionId)
                        {
                            ss.StockRations[sid] += 180f;
                            ss.StockAlloy[sid] += 140f;
                            break;
                        }
                    }
                    return true;
                }
            }
        }
        return false;
    }

    public unsafe bool TryTriggerGranaryReliefConvoy(SimWorld world, int teamId, int settlementId)
    {
        if ((uint)teamId >= MaxTeams) return false;
        var ss = world.Colony.Settlements;
        if ((uint)settlementId >= (uint)ss.SettlementCount || !ss.Active[settlementId]) return false;
        fixed (TeamTradeGuildState* p = &TeamGuilds[teamId])
        {
            if (p->GuildRank[(int)TradeGuildId.GoldenGranary] < 4 || p->ReliefConvoyCdTicks > 0) return false;
            p->ReliefConvoyCdTicks = 10800; // 360s
            ss.StockRations[settlementId] += 300f;
            ss.Loyalty[settlementId] = MathF.Min(100f, ss.Loyalty[settlementId] + 15f);
            ss.Cohorts[settlementId].AvgMood = (byte)Math.Min(100, ss.Cohorts[settlementId].AvgMood + 12);
            return true;
        }
    }

    public int DrainPendingDispatches(Span<PendingTradeDispatch> dst)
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

    private void PushDispatch(PendingTradeDispatchKind kind, byte teamId, short targetId, float wx, float wy)
    {
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingTradeDispatch
        {
            Kind = kind, TeamId = teamId, TargetId = targetId, WorldX = wx, WorldY = wy
        };
    }

    public unsafe void ExportState(BinaryWriter bw)
    {
        for (int i = 0; i < MarketSlots.Length; i++)
        {
            ref readonly var m = ref MarketSlots[i];
            bw.Write(m.CurrentPrice);
            bw.Write(m.SlippageBuffer);
            bw.Write(m.RecentDemand);
            bw.Write(m.RecentSupply);
            bw.Write((byte)m.StatusFlags);
            bw.Write(m.ExoticItemId);
            bw.Write(m.ControllingTeam);
            bw.Write(m.BlockadeTicksLeft);
            bw.Write(m.DumpingTicksLeft);
            bw.Write(m.RegionalStock);
        }
        for (int t = 0; t < MaxTeams; t++)
        {
            fixed (TeamTradeGuildState* p = &TeamGuilds[t])
            {
                for (int g = 0; g < 3; g++) { bw.Write(p->GuildStanding[g]); bw.Write(p->GuildRank[g]); }
                bw.Write(p->WeeklyShardEarnedFromTrade);
                bw.Write(p->ReliefConvoyCdTicks);
                for (int c = 0; c < 2; c++)
                {
                    bw.Write(p->ActiveContractIds[c]);
                    bw.Write(p->ContractDeadlines[c]);
                    bw.Write(p->ContractProgress[c]);
                    bw.Write(p->ContractDestSettlements[c]);
                }
            }
        }
        for (int i = 0; i < MaxTradeRoutes; i++)
        {
            ref readonly var r = ref TradeRoutes[i];
            bw.Write(r.Active);
            if (r.Active == 0) continue;
            bw.Write(r.OwnerTeam);
            bw.Write(r.SourceSettlementId);
            bw.Write(r.DestSettlementId);
            bw.Write((byte)r.Commodity);
            bw.Write((byte)r.ExoticId);
            bw.Write((byte)r.RefinedId);
            bw.Write(r.Flags);
            bw.Write(r.Progress01);
            bw.Write(r.CargoUnits);
            bw.Write(r.BuyPrice);
            bw.Write(r.TripsCompleted);
            bw.Write(r.TotalNetProfitCrowns);
        }
    }

    public unsafe void ImportState(BinaryReader br)
    {
        Reset(MatchSeed);
        for (int i = 0; i < MarketSlots.Length; i++)
        {
            MarketSlots[i].CurrentPrice = br.ReadSingle();
            MarketSlots[i].SlippageBuffer = br.ReadSingle();
            MarketSlots[i].RecentDemand = br.ReadSingle();
            MarketSlots[i].RecentSupply = br.ReadSingle();
            MarketSlots[i].StatusFlags = (RegionMarketStatusFlags)br.ReadByte();
            MarketSlots[i].ExoticItemId = br.ReadByte();
            MarketSlots[i].ControllingTeam = br.ReadUInt16();
            MarketSlots[i].BlockadeTicksLeft = br.ReadUInt16();
            MarketSlots[i].DumpingTicksLeft = br.ReadUInt16();
            MarketSlots[i].RegionalStock = br.ReadSingle();
        }
        for (int t = 0; t < MaxTeams; t++)
        {
            fixed (TeamTradeGuildState* p = &TeamGuilds[t])
            {
                for (int g = 0; g < 3; g++) { p->GuildStanding[g] = br.ReadUInt16(); p->GuildRank[g] = br.ReadByte(); }
                p->WeeklyShardEarnedFromTrade = br.ReadUInt16();
                p->ReliefConvoyCdTicks = br.ReadUInt16();
                for (int c = 0; c < 2; c++)
                {
                    p->ActiveContractIds[c] = br.ReadByte();
                    p->ContractDeadlines[c] = br.ReadUInt32();
                    p->ContractProgress[c] = br.ReadUInt16();
                    p->ContractDestSettlements[c] = br.ReadInt16();
                }
            }
        }
        for (int i = 0; i < MaxTradeRoutes; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            TradeRoutes[i] = new CommercialTradeRouteSlot
            {
                Active = 1,
                OwnerTeam = br.ReadByte(),
                SourceSettlementId = br.ReadInt16(),
                DestSettlementId = br.ReadInt16(),
                Commodity = (CommodityKind)br.ReadByte(),
                ExoticId = (ExoticBiomeItemId)br.ReadByte(),
                RefinedId = (RefinedGoodId)br.ReadByte(),
                Flags = br.ReadByte(),
                Progress01 = br.ReadSingle(),
                CargoUnits = br.ReadSingle(),
                BuyPrice = br.ReadSingle(),
                TripsCompleted = br.ReadUInt16(),
                TotalNetProfitCrowns = br.ReadInt32()
            };
        }
    }
}
