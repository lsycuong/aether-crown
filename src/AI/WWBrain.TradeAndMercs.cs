using System;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Mercenaries;
using AetherCrown.SimCore.Trade;
using AetherCrown.Units;

namespace AetherCrown.AI;

/// <summary>
/// AI Doctrine for Trade Guilds, Winter Food Imports, Mercenary Hiring &amp; Counter-Bidding,
/// and Kingdom Collapse Nemesis Reassignment (PHASE_18, PHASE_22, PHASE_19 — 0-alloc).
/// </summary>
public static class WWBrainTradeAndMercs
{
    public static void StepAiTradeAndMercenaries(
        SimWorld world,
        int teamId,
        AetherKingdomBrain.TeamState st,
        WWIntel.TeamSnapshot own,
        DiplomacySystem diplo)
    {
        if (!own.Alive && st.Strategic.SettlementCount == 0)
        {
            if (!st.IsDefeated)
            {
                st.IsDefeated = true;
                world.Mercenaries.OnKingdomCollapsed(world, teamId);
            }
            return;
        }

        // 1. Trade Guilds & WinterPrepMode (PHASE_22 §5)
        var ss = world.Colony.Settlements;
        int mySid = -1;
        for (int s = 0; s < ss.SettlementCount; s++)
        {
            if (ss.Active[s] && ss.OwnerTeam[s] == teamId) { mySid = s; break; }
        }
        if (mySid >= 0)
        {
            bool winterNear = world.Ecology.Season.CurrentSeason is SeasonKind.Autumn or SeasonKind.Winter;
            if (winterNear && ss.StockRations[mySid] < 220f)
            {
                if (st.Personality.Honor >= 50 && world.Economy.GetTeam(teamId).Credits >= 180)
                {
                    int partnerSid = FindTradePartnerSettlement(world, diplo, teamId, mySid);
                    if (partnerSid >= 0)
                    {
                        world.Trade.TryCreateTradeRoute(world, teamId, partnerSid, mySid, CommodityKind.Rations, isSkySkiff: st.Race == KingdomRace.SylvanElf);
                    }
                }
            }
            else if (st.Personality.Greed >= 80 && world.Trade.CountTeamRoutes(teamId) < 2)
            {
                int partnerSid = FindTradePartnerSettlement(world, diplo, teamId, mySid);
                if (partnerSid >= 0)
                {
                    int srcReg = world.Trade.GetRegionForSettlement(world, mySid);
                    var exo = (ExoticBiomeItemId)world.Trade.GetSlot(srcReg, CommodityKind.Exotic).ExoticItemId;
                    world.Trade.TryCreateTradeRoute(world, teamId, mySid, partnerSid, CommodityKind.Exotic,
                        isSkySkiff: st.Race is KingdomRace.SylvanElf or KingdomRace.IronDwarf, exotic: exo);
                }
            }
        }

        // 2. Mercenary Hiring (1..2 cap, TacticalTag counter bias) & Counter-Bidding (PHASE_18 §2.2)
        // Gate early-match AI spending so kingdoms establish factories first (keeps early build order clean).
        double credits = world.Economy.GetTeam(teamId).Credits;
        if (world.TickNumber >= 2400 && own.TotalBuildings >= 5 && credits >= 2200 &&
            world.Mercenaries.CountActiveHired(teamId) < MercenaryCatalogs.GetRankSpec(world.Mercenaries.GetTeamRank(teamId)).MaxCompanies)
        {
            byte bestComp = PickCounterCompany(st);
            if (bestComp > 0)
                world.Mercenaries.TryHireCompany(world, teamId, bestComp, MercMissionType.Raid, 0);
        }

        // Counter-bid hostile team's mercenaries in final 90s when treasury >= 2.2x HireCost
        for (int i = 0; i < MercenaryAndNemesisSystem.MaxHiredSlots; i++)
        {
            ref readonly var slot = ref world.Mercenaries.HiredSlots[i];
            if (slot.Active == 0 || slot.HiredByTeamId == teamId || slot.RivalBidderTeamId != 0xFFFF) continue;
            if (!world.AreTeamsHostile(teamId, slot.HiredByTeamId)) continue;
            if (slot.ContractTicksLeft <= MercenaryAndNemesisSystem.CounterBidGraceTicks &&
                credits >= slot.HireCostCrowns * 2.2)
            {
                if (world.Mercenaries.TryTriggerCounterBid(world, i, teamId))
                    break;
            }
        }
    }

    private static byte PickCounterCompany(AetherKingdomBrain.TeamState st)
    {
        float[] exp = st.EnemyTagExposure;
        if (exp[14] > 0.22f) return 7; // Anti-Air Clockwork Sky-Wing
        if (exp[5] > 0.25f) return 6;  // Anti-Armor Deepmine Iron-Hammers
        if (exp[3] > 0.22f) return 1;  // Escort / Raider White-Ram Cuirassiers
        return (byte)(1 + (st.Race == KingdomRace.Orc ? 7 : (st.Race == KingdomRace.IronDwarf ? 5 : 1)));
    }

    private static int FindTradePartnerSettlement(SimWorld world, DiplomacySystem diplo, int teamId, int excludeSid)
    {
        var ss = world.Colony.Settlements;
        for (int s = 0; s < ss.SettlementCount; s++)
        {
            if (s == excludeSid || !ss.Active[s]) continue;
            int ot = ss.OwnerTeam[s];
            if (ot == teamId) continue;
            if (!world.AreTeamsHostile(teamId, ot) || diplo.GetPair(teamId, ot).Trust >= 0)
                return s;
        }
        return -1;
    }
}
