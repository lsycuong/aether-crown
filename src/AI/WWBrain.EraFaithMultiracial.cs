using System;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Empire;

namespace AetherCrown.AI;

public sealed partial class AetherKingdomBrain
{
    private void StepKingdomEraFaithAndMultiracial(SimWorld world, int teamId, TeamState st, WWIntel.TeamSnapshot own)
    {
        if ((world.TickNumber % 150L) != (teamId % 150L)) return;

        var emp = world.Empire;
        // 1. Era Ascension when 2/3 milestones + resources met (or peaceful fallback)
        if (emp.GetTeamEra(teamId) < 4)
        {
            emp.TryAdvanceEra(world, teamId, usePeacefulFallback: true);
        }

        // 2. Choose race-aligned Guardian Deity
        if (emp.ErasAndFaith[teamId].PatronDeityId == 0)
        {
            GuardianDeityId preferred = st.Race switch
            {
                KingdomRace.SylvanElf => GuardianDeityId.Sylvara,
                KingdomRace.IronDwarf => GuardianDeityId.Thormir,
                KingdomRace.Orc => GuardianDeityId.Kaelgor,
                _ => GuardianDeityId.Aurelia
            };
            emp.SelectPatronDeity(world, teamId, preferred, freeFirstOrLaw13: true);
        }

        // 3. Auto-insert any dropped eggs into Hatchery
        ref readonly var ef = ref emp.ErasAndFaith[teamId];
        for (int e = 0; e < EmpireCatalogs.MaxBeasts; e++)
        {
            if (ef.GetEggCount(e) > 0)
            {
                emp.InsertEggIntoIncubator(world, teamId, (BeastSpeciesId)e);
                break;
            }
        }

        // 4. Cast Miracle defensively if Faith >= MajorMiracleCost and base under attack
        if (ef.Faith >= EmpireProgressionSystem.MajorMiracleCost &&
            world.Combat.IsTeamUnderAttack(teamId, world.TickNumber))
        {
            emp.TryCastMiracle(world, teamId, 1, own.CenterX, own.CenterY);
        }

        // 5. Multiracial policy by Personality & Race (PHASE_26 §6)
        if (st.Race is KingdomRace.Solarian or KingdomRace.SylvanElf && st.Personality.DiplomacyOpenness >= 55)
            emp.SetImperialRaceLaw(teamId, ImperialRaceLaw.IntegrationLaw18);
        else if (st.Race == KingdomRace.Orc && st.Personality.Honor < 35 && emp.GetTeamEra(teamId) >= 3)
            emp.SetImperialRaceLaw(teamId, ImperialRaceLaw.AssimilationLaw20);
        else
            emp.SetImperialRaceLaw(teamId, ImperialRaceLaw.AutonomyLaw19);

        // Build enclave or recruit aux if Integration active
        if (emp.Multiracial[teamId].ImperialLaw == ImperialRaceLaw.IntegrationLaw18)
        {
            var ss = world.Colony.Settlements;
            for (int sid = 0; sid < ss.SettlementCount; sid++)
            {
                if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
                for (int r = 0; r < 4; r++)
                {
                    if (ss.Cohorts[sid].GetRacePop(r) >= 20)
                        emp.TryBuildEnclave(world, sid, r);
                }
                break;
            }
        }
    }
}
