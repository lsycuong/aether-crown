using System;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Command;

namespace AetherCrown.AI;

/// <summary>
/// Phase 23 AI Doctrine (0.2Hz, 0-alloc):
/// - Promotes Field Officers (capped &lt;= 6 per AI kingdom) &amp; assigns Governors
/// - Establishes Officer Academy at Era III+, pairs Mentorships for officers lacking W skill
/// - Dispatches 1-2 personality-aligned Expeditions (Purge for Orc/Dwarf, Envoy/Guild for Solarian/Elf)
/// </summary>
public static class WWBrainAcademyHelper
{
    public static void StepAcademyAi02Hz(SimWorld world, int teamId, byte kingdomArchetypeId)
    {
        if ((uint)teamId >= AcademyAndExpeditionSystem.MaxTeams) return;
        ref var ts = ref world.Academy.TeamStates[teamId];
        CommanderStore cs = world.Commanders.Store;

        // 1. Field Commission for Lv5 units (cap <= 6 for AI)
        if (ts.ActiveFieldOfficerCount < 6)
        {
            UnitStore us = world.Store;
            for (int i = 0; i < us.ActiveCount; i++)
            {
                int s = us.ActiveIndices[i];
                if (us.TeamId[s] != teamId || (us.Flags[s] & (UnitFlags.Dead | UnitFlags.Building)) != 0) continue;
                if (us.VeterancyRank[s] < 5 || (us.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0) continue;
                int newCmd = world.Commanders.CommissionOfficerFromUnit(world, s);
                if (newCmd >= 0)
                {
                    int emptySid = FindUngovernedSettlement(world, teamId);
                    if (emptySid >= 0) world.Commanders.AssignGovernor(world, newCmd, emptySid);
                    break;
                }
            }
        }

        // 2. Era III+ AI builds Academy & runs Mentorship + 1-2 Expeditions
        if (world.Empire.GetTeamEra(teamId) < 3) return;
        if (ts.AcademyBuildingSlot < 0)
        {
            var ss = world.Colony.Settlements;
            for (int sid = 0; sid < ss.SettlementCount; sid++)
            {
                if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
                world.Academy.TryBuildAcademy(world, teamId, sid + 1000, ss.PosX[sid] + 48f, ss.PosY[sid] + 48f, bypassCost: false);
                break;
            }
        }
        if (ts.AcademyBuildingSlot < 0) return;

        // Mentorship pairing
        int mentorId = -1, protegeId = -1;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref readonly var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != teamId) continue;
            if (mentorId < 0 && (c.StarRank >= 4 || c.Level >= 20 || c.IsElderRetired != 0)) mentorId = i;
            if (protegeId < 0 && c.IsFieldOfficer != 0 && c.LearnedSkillW == OfficerSkillWId.None) protegeId = i;
        }
        if (mentorId >= 0 && protegeId >= 0)
            world.Academy.TryStartMentorship(world, teamId, mentorId, protegeId);

        // Dispatch up to 1-2 personality-aligned Expeditions
        if (world.Academy.CountTeamActiveExpeditions(teamId) < 2)
        {
            int freeCmd = -1;
            for (int i = 0; i < cs.CommanderCount; i++)
            {
                ref readonly var c = ref cs.Commanders[i];
                if (c.Active == 0 || c.TeamId != teamId || c.IsFieldOfficer == 0) continue;
                if (c.RoleMode is CommanderRoleMode.Field or CommanderRoleMode.Governor) { freeCmd = i; break; }
            }
            if (freeCmd >= 0)
            {
                ExpeditionId exp = (kingdomArchetypeId % 2 == 1)
                    ? ExpeditionId.EXP_09_BurnHiveOutposts
                    : ExpeditionId.EXP_05_FrontierGoodwillEnvoy;
                world.Academy.TryDispatchExpedition(world, teamId, exp, freeCmd, ReadOnlySpan<int>.Empty);
            }
        }
    }

    private static int FindUngovernedSettlement(SimWorld world, int teamId)
    {
        var ss = world.Colony.Settlements;
        CommanderStore cs = world.Commanders.Store;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            bool covered = false;
            for (int c = 0; c < cs.CommanderCount; c++)
            {
                if (cs.Commanders[c].Active != 0 && cs.Commanders[c].AssignedSettlementId == sid) { covered = true; break; }
            }
            if (!covered) return sid;
        }
        return -1;
    }
}
