using System;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Governance;

public sealed partial class GovernanceSystem
{
    public bool TryOpenTribunal(
        SimWorld world,
        int teamId,
        TribunalCaseId caseId,
        byte targetTeamId = 0,
        short targetCommanderId = -1,
        short targetSettlementId = -1,
        bool bypassCooldownForTest = false)
    {
        if ((uint)teamId >= MaxTeams || caseId == TribunalCaseId.None) return false;
        ref var law = ref TeamLaws[teamId];
        if (law.Tribunal.CaseId != TribunalCaseId.None) return false;
        if (!bypassCooldownForTest && law.Tribunal.GlobalCdTicks > 0) return false;

        if (caseId == TribunalCaseId.TRB_02_CapturedCommander)
        {
            if ((uint)targetTeamId >= MaxTeams) return false;
            uint cdUntil = Trb02CooldownUntilTick[teamId * MaxTeams + targetTeamId];
            if (!bypassCooldownForTest && (uint)world.TickNumber < cdUntil) return false;
            Trb02CooldownUntilTick[teamId * MaxTeams + targetTeamId] = (uint)(world.TickNumber + Trb02PerEnemyCdTicks);
        }

        ref readonly var spec = ref GovernanceCatalogs.GetTribunal(caseId);
        law.Tribunal = new ActiveTribunalState
        {
            CaseId = caseId,
            TribunalUid = NextTribunalUid++,
            TargetTeamId = targetTeamId,
            TargetCommanderId = targetCommanderId,
            TargetSettlementId = targetSettlementId,
            GraceTicksLeft = TribunalGraceTicks,
            GlobalCdTicks = 0,
            DefaultChoice = spec.DefaultChoice
        };

        float wx = 0f, wy = 0f;
        if (targetSettlementId >= 0 && targetSettlementId < SettlementStore.MaxSettlements && world.Colony.Settlements.Active[targetSettlementId])
        {
            wx = world.Colony.Settlements.PosX[targetSettlementId];
            wy = world.Colony.Settlements.PosY[targetSettlementId];
        }
        PushDispatch(PendingGovernanceDispatchKind.TribunalOpened, (byte)teamId, (short)caseId, (byte)law.Tribunal.DefaultChoice, wx, wy);
        world.Combat.RecentSounds.Add(new SoundEvent("tribunal_gavel", wx, wy, AlwaysPlay: true));
        return true;
    }

    public static float ComputeTrb02RecruitChance(
        int enemyTrust,
        bool targetHasHonorTrait,
        int enemyWarExhaustion,
        bool playerMatchesArchetype)
    {
        float trustTerm = 1f - (enemyTrust / -100f);
        float chance = 0.35f + 0.25f * trustTerm
            + (targetHasHonorTrait ? -0.25f : 0.15f)
            + (enemyWarExhaustion >= 60 ? 0.20f : 0f)
            + (playerMatchesArchetype ? 0.15f : 0f);
        return Math.Clamp(chance, 0.15f, 0.90f);
    }

    public bool ResolveTribunal(SimWorld world, int teamId, int choiceIndex)
    {
        if ((uint)teamId >= MaxTeams) return false;
        ref var law = ref TeamLaws[teamId];
        if (law.Tribunal.CaseId == TribunalCaseId.None) return false;

        int ch = Math.Clamp(choiceIndex, 0, 2);
        TribunalCaseId cid = law.Tribunal.CaseId;
        short sid = law.Tribunal.TargetSettlementId;
        short cmdId = law.Tribunal.TargetCommanderId;
        byte enemyTeam = law.Tribunal.TargetTeamId;

        if (ch == 0) law.TribunalVerdictsA++;
        else if (ch == 1) law.TribunalVerdictsB++;
        else law.TribunalVerdictsC++;

        ApplyTribunalOutcome(world, teamId, cid, ch, sid, cmdId, enemyTeam);

        law.Tribunal.CaseId = TribunalCaseId.None;
        law.Tribunal.GraceTicksLeft = 0;
        law.Tribunal.GlobalCdTicks = TribunalGlobalCdTicks;
        UpdateTeamArchetype(world, teamId);
        world.Combat.RecentSounds.Add(new SoundEvent("tribunal_gavel", 0f, 0f, AlwaysPlay: true));
        return true;
    }

    private void ApplyTribunalOutcome(SimWorld world, int teamId, TribunalCaseId cid, int ch, short sid, short cmdId, byte enemyTeam)
    {
        TeamState simTeam = world.Economy.GetTeam(teamId);
        var ss = world.Colony.Settlements;
        bool validTown = sid >= 0 && sid < SettlementStore.MaxSettlements && ss.Active[sid];
        var cs = world.Commanders.Store;
        bool validCmd = cmdId >= 0 && cmdId < cs.CommanderCount && cs.Commanders[cmdId].Active != 0;

        switch (cid)
        {
            case TribunalCaseId.TRB_01_FamineDeputy:
                if (ch == 0)
                {
                    if (validCmd) cs.Commanders[cmdId].RoleMode = CommanderRoleMode.Wounded;
                    if (validTown) ss.Loyalty[sid] = Math.Clamp(ss.Loyalty[sid] + 15f, 0f, 100f);
                }
                else if (ch == 1)
                {
                    if (validTown) ss.StockRations[sid] = MathF.Min(5000f, ss.StockRations[sid] + 450f);
                    simTeam.Credits += 300;
                    if (validCmd) cs.Commanders[cmdId].Loyalty = Math.Clamp(cs.Commanders[cmdId].Loyalty - 20f, 0f, 100f);
                }
                else
                {
                    if (simTeam.Credits >= 200) simTeam.Credits -= 200;
                    if (validTown)
                    {
                        ss.StockRations[sid] = MathF.Min(5000f, ss.StockRations[sid] + 300f);
                        ss.Cohorts[sid].AvgMood = (byte)Math.Min(100, ss.Cohorts[sid].AvgMood + 8);
                    }
                    if (validCmd) cs.Commanders[cmdId].Loyalty = Math.Clamp(cs.Commanders[cmdId].Loyalty - 8f, 0f, 100f);
                }
                break;

            case TribunalCaseId.TRB_02_CapturedCommander:
                if (ch == 0 && simTeam.Credits >= 400)
                {
                    simTeam.Credits -= 400;
                    float chance = ComputeTrb02RecruitChance(0, false, 60, true);
                    if (NextFloat01() <= chance)
                        world.Commanders.SpawnHeroCommander(world, (byte)teamId, CommanderArchetype.FieldOfficer, 300f, 300f, createCorps: false);
                    else
                        simTeam.Credits += 500; // Fallback ransom so player doesn't lose investment
                }
                else if (ch == 1)
                {
                    simTeam.Credits += 700;
                }
                else
                {
                    GrantInfluence(teamId, 20);
                }
                break;

            case TribunalCaseId.TRB_03_FestivalSpy:
                if (ch == 0) GrantInfluence(teamId, 10);
                else if (ch == 1) simTeam.Credits += 350;
                else
                {
                    GrantInfluence(teamId, 10);
                    if (validTown) ss.Loyalty[sid] = Math.Clamp(ss.Loyalty[sid] + 12f, 0f, 100f);
                }
                break;

            case TribunalCaseId.TRB_04_DwarfVsSanctuary:
                if (ch == 0)
                {
                    if (validTown) ss.StockAlloy[sid] += 140f;
                    world.Empire.ErasAndFaith[teamId].Faith = (ushort)Math.Max(0, world.Empire.ErasAndFaith[teamId].Faith - 15);
                }
                else if (ch == 1 && simTeam.Credits >= 250)
                {
                    simTeam.Credits -= 250;
                    if (validTown) ss.Cohorts[sid].SetRaceHarmony(2, (byte)Math.Min(100, ss.Cohorts[sid].GetRaceHarmony(2) + 8));
                }
                else
                {
                    world.Empire.ErasAndFaith[teamId].Faith += 60;
                    if (validTown) ss.Cohorts[sid].AvgMood = (byte)Math.Min(100, ss.Cohorts[sid].AvgMood + 10);
                }
                break;

            case TribunalCaseId.TRB_05_ExposedMarque:
                if (ch == 0 && TeamLaws[teamId].RoyalInfluence >= 40)
                    TeamLaws[teamId].RoyalInfluence -= 40;
                else if (ch == 1 && simTeam.Credits >= 600)
                {
                    simTeam.Credits -= 600;
                    GrantInfluence(teamId, -15);
                }
                else
                {
                    TriggerRogueHegemon(world, teamId);
                }
                break;

            case TribunalCaseId.TRB_06_LostConvoyOrTown:
                if (ch == 0 && validCmd)
                {
                    cs.Commanders[cmdId].RoleMode = CommanderRoleMode.Field;
                    cs.Commanders[cmdId].Loyalty = Math.Clamp(cs.Commanders[cmdId].Loyalty - 10f, 0f, 100f);
                }
                else if (ch == 1)
                {
                    simTeam.Credits += 200;
                    if (validCmd) cs.Commanders[cmdId].Loyalty = Math.Clamp(cs.Commanders[cmdId].Loyalty - 15f, 0f, 100f);
                }
                else
                {
                    GrantInfluence(teamId, -10);
                }
                break;

            case TribunalCaseId.TRB_07_MartialStrike:
                if (ch == 0 && validTown)
                {
                    ss.Loyalty[sid] = Math.Clamp(ss.Loyalty[sid] - 20f, 0f, 100f);
                    ss.StatusFlags[sid] &= ~SettlementStatusFlags.StrikeActive;
                }
                else if (ch == 1 && validTown && ss.StockRations[sid] >= 300f && simTeam.Credits >= 200)
                {
                    ss.StockRations[sid] -= 300f;
                    simTeam.Credits -= 200;
                    ss.StatusFlags[sid] &= ~SettlementStatusFlags.StrikeActive;
                }
                else
                {
                    TeamLaws[teamId].ActiveLawFlags &= ~(1u << 2); // Suspend LAW_03
                    if (validTown)
                    {
                        ss.Cohorts[sid].AvgMood = (byte)Math.Min(100, ss.Cohorts[sid].AvgMood + 15);
                        ss.StatusFlags[sid] &= ~SettlementStatusFlags.StrikeActive;
                    }
                    RecomputeMultipliers(teamId);
                }
                break;

            case TribunalCaseId.TRB_08_DeforestationHeat:
                if (ch == 0 && validTown) ss.Cohorts[sid].EcoHeat = (byte)Math.Max(0, ss.Cohorts[sid].EcoHeat - 20);
                else if (ch == 1 && validTown && simTeam.Credits >= 250)
                {
                    simTeam.Credits -= 250;
                    ss.Cohorts[sid].EcoHeat = (byte)Math.Max(0, ss.Cohorts[sid].EcoHeat - 30);
                }
                else GrantInfluence(teamId, 5);
                break;

            case TribunalCaseId.TRB_09_WinterHoarder:
                if (ch == 0 && validTown)
                {
                    ss.StockRations[sid] = MathF.Min(5000f, ss.StockRations[sid] + 500f);
                    ss.Cohorts[sid].AvgMood = (byte)Math.Min(100, ss.Cohorts[sid].AvgMood + 12);
                }
                else if (ch == 1)
                {
                    simTeam.Credits += 350;
                    if (validTown) ss.StockRations[sid] = MathF.Min(5000f, ss.StockRations[sid] + 250f);
                }
                else
                {
                    simTeam.Credits += 150;
                    if (validTown) ss.Cohorts[sid].AvgMood = (byte)Math.Max(0, ss.Cohorts[sid].AvgMood - 10);
                }
                break;

            case TribunalCaseId.TRB_10_ForbiddenArcana:
                if (ch == 0) GrantInfluence(teamId, 20);
                else if (ch == 1 && TeamLaws[teamId].RoyalInfluence >= 30) TeamLaws[teamId].RoyalInfluence -= 30;
                else GrantInfluence(teamId, 5);
                break;
        }
    }

    private void EvaluateAutomaticTribunals(SimWorld world)
    {
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid]) continue;
            int t = ss.OwnerTeam[sid];
            if ((uint)t >= MaxTeams || TeamLaws[t].Tribunal.CaseId != TribunalCaseId.None || TeamLaws[t].Tribunal.GlobalCdTicks > 0)
                continue;

            if ((ss.StatusFlags[sid] & SettlementStatusFlags.Famine) != 0)
            {
                TryOpenTribunal(world, t, TribunalCaseId.TRB_01_FamineDeputy, targetSettlementId: (short)sid);
                continue;
            }
            if ((ss.StatusFlags[sid] & SettlementStatusFlags.StrikeActive) != 0 && (IsLawActive(t, 1) || IsLawActive(t, 2)))
            {
                TryOpenTribunal(world, t, TribunalCaseId.TRB_07_MartialStrike, targetSettlementId: (short)sid);
                continue;
            }
            if (ss.Cohorts[sid].EcoHeat > 70)
            {
                TryOpenTribunal(world, t, TribunalCaseId.TRB_08_DeforestationHeat, targetSettlementId: (short)sid);
                continue;
            }
            if (world.Ecology.Season.CurrentSeason == SeasonKind.Winter && ss.StockRations[sid] < 160f)
            {
                TryOpenTribunal(world, t, TribunalCaseId.TRB_09_WinterHoarder, targetSettlementId: (short)sid);
            }
        }
    }
}
