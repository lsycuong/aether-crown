using System;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Governance;
using AetherCrown.SimCore.Terraforming;

namespace AetherCrown.AI;

/// <summary>
/// Phase 16 &amp; 17 AI Doctrine (WWBrain.Seasonal.cs):
/// - Reads SeasonHazardFlags (64 KB coarse 16x16 grid) in O(1) so Heavy/Titan squads steer around BrittleIce
///   and retreat from FloodRisk / CataclysmTelegraph zones (Watchlist #3).
/// - Respects Council of Races resolutions (CNC_01 bans LAW_15 unless Honor &lt; 30 &amp;&amp; Threat &gt;= 70).
/// </summary>
public static class WWBrainSeasonal
{
    public static int LastIceAvoidanceRedirects { get; private set; }
    public static int LastHazardEvacuations { get; private set; }

    public static void ResetTestCounters()
    {
        LastIceAvoidanceRedirects = 0;
        LastHazardEvacuations = 0;
    }

    public static void StepAiSeasonalAndGovernance(SimWorld world, int teamId, AetherKingdomBrain.TeamState st)
    {
        if (world.CurrentMap == null) return;

        // 1. Council compliance vs Rogue Hegemon choice (PHASE_16 §5.2)
        if (world.Governance.Council.IsActive != 0)
        {
            bool banCataclysm = (world.Governance.Council.ActiveResolutionMask & (1 << 0)) != 0;
            if (banCataclysm && world.Governance.IsLawActive(teamId, 14) && st.Personality.Honor >= 30)
            {
                world.Governance.TryToggleLaw(world, teamId, 14, enact: false);
            }
            if (world.Governance.Council.PendingProposal != CouncilResolutionId.None &&
                world.Governance.CouncilVotes[teamId] == CouncilVoteChoice.None)
            {
                int score = world.Governance.EvaluateAiVoteScore(teamId, world.Governance.Council.PendingProposal);
                world.Governance.TryCastCouncilVote(teamId, score >= 0 ? CouncilVoteChoice.Yes : CouncilVoteChoice.No);
            }
        }

        // 2. O(1) Hazard Avoidance for Heavy/Land units near BrittleIce, FloodRisk, or CataclysmTelegraph
        float anchorX = st.BaseZones.Count > 0 ? st.BaseZones[0].X : world.CurrentMap.WorldWidth * 0.5f;
        float anchorY = st.BaseZones.Count > 0 ? st.BaseZones[0].Y : world.CurrentMap.WorldHeight * 0.5f;

        UnitStore store = world.Store;
        Span<int> evadeSlots = stackalloc int[16];
        int evadeCount = 0;

        for (int i = 0; i < store.ActiveCount && evadeCount < 16; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId || store.ArenaId[s] != 0) continue;
            if ((store.Flags[s] & (UnitFlags.Building | UnitFlags.Air)) != 0) continue;

            SeasonHazardMask haz = world.Terraforming.QueryHazardAtWorld(store.PosX[s], store.PosY[s]);
            if (haz == SeasonHazardMask.None) continue;

            bool isHeavyOrTitan = (ArmorClass)(store.ArmorAndDmgClass[s] >> 4) >= ArmorClass.Heavy || (store.Flags[s] & UnitFlags.Experimental) != 0;
            bool iceRisk = isHeavyOrTitan && (haz & SeasonHazardMask.BrittleIce) != 0;
            bool waveOrCat = (haz & (SeasonHazardMask.FloodRisk | SeasonHazardMask.CataclysmTelegraph)) != 0;

            if (iceRisk || waveOrCat)
            {
                evadeSlots[evadeCount++] = s;
                if (iceRisk) LastIceAvoidanceRedirects++;
                if (waveOrCat) LastHazardEvacuations++;
            }
            else if (store.Order[s] == OrderType.Move || store.Order[s] == OrderType.AttackMove)
            {
                // Redirect move target if destination sits on BrittleIce for Heavy/Titan
                SeasonHazardMask dstHaz = world.Terraforming.QueryHazardAtWorld(store.TargetX[s], store.TargetY[s]);
                if (isHeavyOrTitan && (dstHaz & SeasonHazardMask.BrittleIce) != 0)
                {
                    evadeSlots[evadeCount++] = s;
                    LastIceAvoidanceRedirects++;
                }
            }
        }

        if (evadeCount > 0)
        {
            // Steer safely toward home base anchor away from ice/flood/cataclysm
            world.IssueMoveOrder(evadeSlots.Slice(0, evadeCount), anchorX, anchorY, waitForFlowField: false);
        }
    }
}
