using System;

namespace AetherCrown.SimCore.Empire;

public sealed partial class EmpireProgressionSystem
{
    private void StepHatchery1Hz(SimWorld world, long tick)
    {
        for (int t = 0; t < MaxTeams; t++)
        {
            int incBase = t * IncubatorsPerTeam;
            bool autoFeed = ErasAndFaith[t].AutoFeedEnabled != 0;
            for (int n = 0; n < IncubatorsPerTeam; n++)
            {
                ref var inc = ref Incubators[incBase + n];
                if (inc.Active == 0) continue;

                inc.ProgressTicks = (ushort)Math.Min((int)inc.TargetTicks, inc.ProgressTicks + 30);
                if (autoFeed)
                {
                    if (inc.FeedTimerTicks > 30) inc.FeedTimerTicks -= 30;
                    else
                    {
                        inc.FeedTimerTicks = 30 * 30;
                        TryFeedIncubator(world, t, n);
                    }
                }
                if (inc.ProgressTicks >= inc.TargetTicks)
                    CompleteIncubatorHatch(world, t, n);
            }

            int beastBase = t * BeastsPerTeam;
            for (int i = 0; i < BeastsPerTeam; i++)
            {
                ref var b = ref TamedBeasts[beastBase + i];
                if (b.Active == 0) continue;

                if (b.Role == BeastRoleKind.Juvenile)
                {
                    if (b.JuvenileTicksLeft > 30) b.JuvenileTicksLeft -= 30;
                    else
                    {
                        b.JuvenileTicksLeft = 0;
                        b.Role = BeastRoleKind.AdultIdle;
                    }
                    if ((tick % 450L) == 0L && ErasAndFaith[t].AutoFeedEnabled != 0 && b.Bond < 80)
                        TryNurtureBeast(world, t, i, 15);
                }
                else if (b.Role == BeastRoleKind.RecoveringEgg && b.RecoverTicks > 0)
                {
                    b.RecoverTicks = b.RecoverTicks > 30 ? (ushort)(b.RecoverTicks - 30) : (ushort)0;
                }
            }
        }
    }

    private static float GetTeamRations(SimWorld world, int teamId)
    {
        float r = 0f;
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
            if (ss.Active[sid] && ss.OwnerTeam[sid] == teamId) r += ss.StockRations[sid];
        return r;
    }
}
