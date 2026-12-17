using System;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Exploration;

namespace AetherCrown.AI;

/// <summary>
/// Phase 21 AI Doctrine (WWBrain.Waygates.cs):
/// - Rapid Defense Intercept via Waygates (strictly respects 30..48 Supply &amp; bans Convoy/Titan)
/// - Anti-Waygate Sealing (WG_SEAL at border Citadels from Era III+)
/// - Ambush reaction to DSP_18 Waygate surge pulses.
/// </summary>
public static class WWBrainWaygates
{
    public static void StepAiWaygates(SimWorld world, int teamId, AetherKingdomBrain.TeamState st, WWIntel intel)
    {
        var wgSys = world.Waygates;
        if (wgSys.WaygateCount == 0) return;

        // 1. Border WG_SEAL placement for defensive kingdoms (Era III+)
        if (world.Empire.GetTeamEra(teamId) >= 3 && (st.DefensivePersonality || st.Personality.Honor >= 60) && wgSys.SealPillarCount < WaygateAndSecretsCatalogs.MaxSealPillars)
        {
            var ss = world.Colony.Settlements;
            int myAlly = world.Economy.GetTeam(teamId).Alliance;
            for (int sid = 0; sid < ss.SettlementCount; sid++)
            {
                if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
                bool hasHostileGateNear = false;
                for (int g = 0; g < wgSys.WaygateCount; g++)
                {
                    ref readonly var gNode = ref wgSys.Waygates[g];
                    if (gNode.ActiveSlot == 0 || gNode.OwnerFactionId == 255 || world.Economy.GetTeam(gNode.OwnerFactionId).Alliance == myAlly) continue;
                    float dx = gNode.TileX - ss.TileX[sid], dy = gNode.TileY - ss.TileY[sid];
                    if (dx * dx + dy * dy <= 45f * 45f) { hasHostileGateNear = true; break; }
                }
                if (hasHostileGateNear && !wgSys.IsInsideEnemySealPillar(world, teamId ^ 1, ss.TileX[sid], ss.TileY[sid]))
                {
                    wgSys.TryBuildSealPillar(world, teamId, ss.TileX[sid], ss.TileY[sid]);
                    break;
                }
            }
        }

        // 2. Active WG_SEAL pulse against channeling hostile gates
        for (int p = 0; p < wgSys.SealPillarCount; p++)
        {
            if (wgSys.SealPillars[p].Active != 0 && wgSys.SealPillars[p].OwnerFactionId == teamId)
                wgSys.TryPulseSealPillar(world, p, teamId);
        }

        // 3. Rapid Defense Intercept: if own Citadel is under threat & we control >= 2 Waygates, jump squad
        int srcGate = -1, dstGate = -1;
        for (int g = 0; g < wgSys.WaygateCount; g++)
        {
            ref readonly var gNode = ref wgSys.Waygates[g];
            if (gNode.ActiveSlot == 0 || gNode.OwnerFactionId != teamId) continue;
            if ((gNode.StateFlags & (WaygateFlags.DormantNoFuel | WaygateFlags.Channeling)) != 0) continue;
            if (world.TickNumber < gNode.CooldownExpireTick) continue;
            if (srcGate < 0) srcGate = g;
            else if (dstGate < 0) { dstGate = g; break; }
        }
        bool baseUnderAttack = false;
        for (int z = 0; z < st.BaseZones.Count; z++)
        {
            if (st.BaseZones[z].UnderAttack) { baseUnderAttack = true; break; }
        }
        if (srcGate >= 0 && dstGate >= 0 && baseUnderAttack)
        {
            Span<int> cand = stackalloc int[16];
            int cnt = 0;
            for (int i = 0; i < world.Store.ActiveCount && cnt < 16; i++)
            {
                int s = world.Store.ActiveIndices[i];
                if (world.Store.TeamId[s] != teamId || world.Store.ArenaId[s] != 0) continue;
                if (!WaygateAndCodexSystem.TryComputeWaygateUnitWeight(world, s, out _, out _)) continue;
                cand[cnt++] = s;
            }
            if (cnt > 0)
                wgSys.TryBeginWaygateJump(world, srcGate, dstGate, teamId, cand.Slice(0, cnt));
        }
    }
}
