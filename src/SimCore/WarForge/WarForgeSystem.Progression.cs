using System;

namespace AetherCrown.SimCore.WarForge;

public sealed partial class WarForgeSystem
{
    public bool StealPatternProgress(int teamId, int partBit, int bonusPct = 35)
    {
        if ((uint)teamId >= MaxFactions || (uint)partBit >= WarForgeCatalogs.TotalPartsCount) return false;
        if (partBit < WarForgeCatalogs.MaxChassis)
        {
            ref readonly var ch = ref WarForgeCatalogs.Chassis[partBit];
            if (ch.IsExclusiveLock && ch.FactionOwnerId != (teamId % 4)) return false;
        }
        if (IsPartUnlocked(teamId, partBit)) return false;
        int next = ReverseProgress[teamId, partBit] + bonusPct;
        if (next >= 100) UnlockPart(teamId, partBit, emitDispatch: true);
        else ReverseProgress[teamId, partBit] = (byte)next;
        return true;
    }

    public void Step(SimWorld world, float dt)
    {
        _ = dt;
        // Periodically reset per-minute reverse-engineering window (1800 ticks = 60s)
        if ((world.TickNumber % 1800L) == 0)
        {
            for (int f = 0; f < MaxFactions; f++)
            {
                if (world.TickNumber - ReclaimWindowStartTick[f] >= 1800L)
                {
                    ReclaimWindowStartTick[f] = world.TickNumber;
                    ReclaimMinuteProgress[f] = 0;
                }
            }
        }
    }
}
