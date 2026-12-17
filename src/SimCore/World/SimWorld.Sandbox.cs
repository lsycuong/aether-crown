using System;
using System.Collections.Generic;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    public bool UnlockAllTech { get; set; }

    public int ReassignSelectedTeam(int newTeamId)
    {
        int clampedTeam = Math.Clamp(newTeamId, -2, EconomyAndBuildSystem.MaxTeams - 1);
        int changed = 0;
        for (int i = 0; i < Store.ActiveCount; i++)
        {
            int s = Store.ActiveIndices[i];
            if ((Store.Flags[s] & UnitFlags.Selected) == 0) continue;
            if (Store.TeamId[s] == clampedTeam) continue;

            int oldTeam = Store.TeamId[s];
            if ((uint)oldTeam < EconomyAndBuildSystem.MaxTeams)
            {
                TeamState oldState = Economy.GetTeam(oldTeam);
                if (oldState.UnitCount > 0) oldState.UnitCount--;
            }
            Store.TeamId[s] = clampedTeam;
            if ((uint)clampedTeam < EconomyAndBuildSystem.MaxTeams)
                Economy.GetTeam(clampedTeam).UnitCount++;
            changed++;
        }
        return changed;
    }

    public int ReassignUnitsInRadius(float cx, float cy, float radius, int newTeamId)
    {
        int clampedTeam = Math.Clamp(newTeamId, -2, EconomyAndBuildSystem.MaxTeams - 1);
        float rSq = radius * radius;
        int changed = 0;
        for (int i = 0; i < Store.ActiveCount; i++)
        {
            int s = Store.ActiveIndices[i];
            float dx = Store.PosX[s] - cx;
            float dy = Store.PosY[s] - cy;
            if (dx * dx + dy * dy > rSq) continue;
            if (Store.TeamId[s] == clampedTeam) continue;

            int oldTeam = Store.TeamId[s];
            if ((uint)oldTeam < EconomyAndBuildSystem.MaxTeams)
            {
                TeamState oldState = Economy.GetTeam(oldTeam);
                if (oldState.UnitCount > 0) oldState.UnitCount--;
            }
            Store.TeamId[s] = clampedTeam;
            if ((uint)clampedTeam < EconomyAndBuildSystem.MaxTeams)
                Economy.GetTeam(clampedTeam).UnitCount++;
            changed++;
        }
        return changed;
    }

    public int TeleportSelectedUnits(float worldX, float worldY)
    {
        if (CurrentMap == null) return 0;
        float maxW = Math.Max(32f, CurrentMap.WorldWidth - 16f);
        float maxH = Math.Max(32f, CurrentMap.WorldHeight - 16f);

        var mobile = new List<int>(32);
        for (int i = 0; i < Store.ActiveCount; i++)
        {
            int s = Store.ActiveIndices[i];
            if ((Store.Flags[s] & UnitFlags.Selected) != 0 && (Store.Flags[s] & UnitFlags.Building) == 0)
                mobile.Add(s);
        }
        if (mobile.Count == 0) return 0;

        int cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(mobile.Count)));
        const float spacing = 36f;
        for (int idx = 0; idx < mobile.Count; idx++)
        {
            int s = mobile[idx];
            int gx = idx % cols - cols / 2;
            int gy = idx / cols - (mobile.Count / cols) / 2;
            float tx = Math.Clamp(worldX + gx * spacing, 16f, maxW);
            float ty = Math.Clamp(worldY + gy * spacing, 16f, maxH);
            Store.PosX[s] = tx;
            Store.PosY[s] = ty;
            Store.PrevPosX[s] = tx;
            Store.PrevPosY[s] = ty;
            Store.TargetX[s] = tx;
            Store.TargetY[s] = ty;
            Store.Order[s] = OrderType.None;
            Store.Flags[s] &= ~UnitFlags.HasQueuedWaypoint;
            Store.TargetSlot[s] = -1;
            Store.TargetGen[s] = 0u;
        }
        return mobile.Count;
    }

    public void RevealAllMap()
    {
        Fog.FogEnabled = false;
        Fog.RevealAllActiveAlliances();
    }

    public int SpawnEnemyWave(int enemyTeamId, float spawnCenterX, float spawnCenterY, int waveNumber, float attackTargetX, float attackTargetY)
    {
        if (Registry == null || CurrentMap == null) return 0;
        int tier = Math.Max(1, waveNumber);
        string[] pool = tier switch
        {
            1 => new[] { "t1_spear", "t1_slinger", "t1_scout", "t1_shaman" },
            2 => new[] { "hum_knight", "hum_arbalest", "hum_lancer", "hum_catapult", "t1_shaman" },
            _ => new[] { "hum_knight", "hum_steamwagon", "hum_mortar", "hum_cleric", "hum_skyclipper", "hum_paladin_mech" }
        };

        int count = Math.Clamp(3 + tier * 2, 4, 14);
        var spawnedSlots = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            string uName = pool[i % pool.Length];
            RwUnitDef? def = Registry.GetUnit(uName) ?? Registry.GetUnit("t1_spear");
            if (def == null) continue;
            float ox = ((i % 4) - 1.5f) * 34f;
            float oy = ((i / 4) - 1f) * 34f;
            UnitHandle h = SpawnUnitByDef(def, spawnCenterX + ox, spawnCenterY + oy, enemyTeamId, builtInstant: true);
            if (h.IsValid) spawnedSlots.Add(h.Index);
        }

        if (spawnedSlots.Count > 0)
            IssueAttackMoveOrder(spawnedSlots.ToArray(), attackTargetX, attackTargetY, waitForFlowField: false);
        return spawnedSlots.Count;
    }
}
