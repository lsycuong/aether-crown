using System;
using System.Collections.Generic;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

/// <summary>
/// Aether Crown AI subsystem: maintains Anti-Nuke ammo reserves
/// (keeping at least 1 Anti-Nuke stocked before buying Nuke ammo) and coordinates
/// range-checked single/salvo nuclear strikes on uncovered or overwhelmable enemy clusters.
/// </summary>
public static class WWStrategicWeapons
{
    public static void TickStrategicWeapons(
        SimWorld world,
        int teamId,
        AetherAiConfig cfg,
        WWIntel intel,
        EnemyThreatProfile threat,
        Random rng)
        => TickStrategicWeapons(world, teamId, cfg, intel, threat, null, rng);

    public static void TickStrategicWeapons(
        SimWorld world,
        int teamId,
        AetherAiConfig cfg,
        WWIntel intel,
        EnemyThreatProfile threat,
        AetherKingdomBrain.TeamState? state,
        Random? rng = null)
    {
        int diff = state?.AiDifficulty ?? 0;
        if (!cfg.AllowNukesForDifficulty(diff)) return;
        if (world.CurrentMap == null) return;

        WWIntel.TeamSnapshot own = intel.GetTeam(teamId);
        TeamState team = world.Economy.GetTeam(teamId);

        // 1. Keep Anti-Nuke stockpiles loaded cleanly (up to 12 when nuke threats exist!)
        int desiredAntiAmmo = threat.NukeThreat > 0 ? 12 : (team.Credits >= 40000.0 ? 8 : 5);
        int aliveAntiCount = 0;
        bool hasFullAntiNuke = false;
        foreach (UnitHandle anti in own.AntiNukeList)
        {
            if (!world.Store.IsAlive(anti)) continue;
            if ((world.Store.Flags[anti.Index] & UnitFlags.UnderConstruction) != 0) continue;
            aliveAntiCount++;
            if (world.Store.Ammo[anti.Index] < desiredAntiAmmo)
            {
                if (world.Economy.GetActionQueueCount(anti.Index) == 0 && world.Economy.GetQueueCount(anti.Index) == 0)
                    world.Combat.TryQueueAntiNukeAmmo(world, anti);
            }
            if (world.Store.Ammo[anti.Index] >= desiredAntiAmmo)
                hasFullAntiNuke = true;
        }

        // 2. Build Nuke ammo & coordinate salvo strikes
        if (own.NukeSiloList.Count == 0)
            return;

        // Keep at least 1 Anti-Nuke stocked to desired level before spending 13,000 on Nuke Silo ammo
        bool canSpendOnNukeAmmo = aliveAntiCount == 0 || hasFullAntiNuke;

        var readySilos = new List<UnitHandle>(own.NukeSiloList.Count);
        foreach (UnitHandle silo in own.NukeSiloList)
        {
            if (!world.Store.IsAlive(silo)) continue;
            if ((world.Store.Flags[silo.Index] & UnitFlags.UnderConstruction) != 0) continue;

            if (canSpendOnNukeAmmo &&
                world.Economy.GetQueueCount(silo.Index) == 0 &&
                world.Store.Ammo[silo.Index] < 4 &&
                team.Credits >= 13000.0)
            {
                team.Credits -= 13000.0;
                if (world.Store.MaxAmmo[silo.Index] < 4) world.Store.MaxAmmo[silo.Index] = 4;
                world.Store.Ammo[silo.Index]++;
            }

            if (world.Store.Ammo[silo.Index] > 0)
                readySilos.Add(silo);
        }

        if (readySilos.Count == 0) return;

        // First pick uncovered high-value target within ready silo's max range
        foreach (UnitHandle silo in readySilos)
        {
            if (TryPickBestNukeSpot(world, teamId, intel, state, silo, allowAntiNukeCovered: false, out float tx, out float ty, out _, rng))
            {
                world.Combat.LaunchNuke(world, silo, tx, ty);
                return;
            }
        }

        // All in-range high-value targets are Anti-Nuke covered: wait until enough in-range silos can overwhelm
        float salvoX = 0f, salvoY = 0f;
        int salvoAmmo = 1;
        bool hasSalvoTarget = false;
        foreach (UnitHandle silo in readySilos)
        {
            if (TryPickBestNukeSpot(world, teamId, intel, state, silo, allowAntiNukeCovered: true, out float sx, out float sy, out int coverAmmo, rng))
            {
                salvoX = sx;
                salvoY = sy;
                salvoAmmo = Math.Max(1, coverAmmo);
                hasSalvoTarget = true;
                break;
            }
        }

        if (!hasSalvoTarget) return;

        var inRangeSilos = new List<UnitHandle>(readySilos.Count);
        foreach (UnitHandle silo in readySilos)
        {
            if (IsWithinSiloRange(world, silo, salvoX, salvoY, 160f))
                inRangeSilos.Add(silo);
        }

        int needed = Math.Max(2, salvoAmmo + 1);
        if (inRangeSilos.Count >= needed)
        {
            int toFire = Math.Min(inRangeSilos.Count, salvoAmmo + 2);
            for (int i = 0; i < toFire; i++)
            {
                float jx = salvoX + NextRange(state, rng, -55f, 55f);
                float jy = salvoY + NextRange(state, rng, -55f, 55f);
                world.Combat.LaunchNuke(world, inRangeSilos[i], jx, jy);
            }
        }
    }

    public static bool IsWithinSiloRange(SimWorld world, UnitHandle silo, float tx, float ty, float margin = 160f)
    {
        if (!world.Store.IsAlive(silo)) return false;
        int s = silo.Index;
        float maxR = world.Store.AttackRange[s] > 0f ? world.Store.AttackRange[s] : 9900f;
        float safeMax = MathF.Max(400f, maxR - margin);
        float dx = tx - world.Store.PosX[s];
        float dy = ty - world.Store.PosY[s];
        float d2 = dx * dx + dy * dy;
        return d2 >= 300f * 300f && d2 <= safeMax * safeMax;
    }

    private static bool TryPickBestNukeSpot(
        SimWorld world,
        int myTeamId,
        WWIntel intel,
        AetherKingdomBrain.TeamState? state,
        UnitHandle refSilo,
        bool allowAntiNukeCovered,
        out float outX,
        out float outY,
        out int outAmmo,
        Random? rng = null)
    {
        outX = 0f;
        outY = 0f;
        outAmmo = 0;
        if (world.CurrentMap == null) return false;

        float bestScore = -1f;
        bool found = false;

        for (int i = 0; i < intel.Grid.Length; i++)
        {
            WWIntel.GridCell cell = intel.Grid[i];
            for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
            {
                int anchor = cell.TeamAnchorSlot[tid];
                if (anchor < 0 || (world.Store.Flags[anchor] & UnitFlags.Active) == 0) continue;
                if (!world.AreTeamsHostile(myTeamId, tid)) continue;

                float ax = world.Store.PosX[anchor];
                float ay = world.Store.PosY[anchor];
                if (refSilo.IsValid && !IsWithinSiloRange(world, refSilo, ax, ay, 160f))
                    continue;

                float value = cell.TeamBuildingValue[tid] + cell.TeamPower[tid] * 400f;
                if (value < 4500f) continue;

                // O(1) grid friendly-fire guard
                if (intel.HasFriendlyNear(world, myTeamId, ax, ay, 1))
                    continue;

                int coverAmmo = intel.GetCoveringEnemyAntiNukeAmmo(world, tid, ax, ay);
                if (coverAmmo > 0 && !allowAntiNukeCovered) continue;

                float score = value / (1f + coverAmmo * 0.45f) + NextRange(state, rng, 0f, 1500f);
                if (score > bestScore)
                {
                    bestScore = score;
                    outX = ax;
                    outY = ay;
                    outAmmo = coverAmmo;
                    found = true;
                }
            }
        }

        return found;
    }

    private static float NextRange(AetherKingdomBrain.TeamState? state, Random? rng, float minVal, float maxVal)
    {
        if (state != null) return state.NextFloat(minVal, maxVal);
        double u = rng?.NextDouble() ?? 0.5;
        return minVal + (float)u * (maxVal - minVal);
    }
}
