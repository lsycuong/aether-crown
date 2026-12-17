using System;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Governance;

public sealed partial class GovernanceSystem
{
    private void StepCouncil(SimWorld world, float dt)
    {
        int livingKingdoms = CountLivingKingdoms(world);
        bool eraReady = world.TickNumber >= 27000;
        if (!eraReady)
        {
            for (int t = 0; t < MaxTeams; t++)
            {
                if (world.Empire.GetTeamEra(t) >= 2) { eraReady = true; break; }
            }
        }

        if (livingKingdoms < 3 || !eraReady)
        {
            if (Council.IsActive != 0)
            {
                Council.IsActive = 0;
                Council.PendingProposal = CouncilResolutionId.None;
                Council.VoteTicksLeft = 0;
            }
            return;
        }

        if (Council.IsActive == 0)
        {
            Council.IsActive = 1;
            Council.CycleTicksLeft = 1800; // first session after 60s of formation
        }

        if (Council.PendingProposal != CouncilResolutionId.None)
        {
            if (Council.VoteTicksLeft > 0) Council.VoteTicksLeft--;
            if (Council.VoteTicksLeft == 0)
                FinalizeCouncilVote(world);
        }
        else
        {
            if (Council.CycleTicksLeft > 0) Council.CycleTicksLeft--;
            if (Council.CycleTicksLeft == 0)
                OpenNextCouncilProposal(world);
        }
    }

    private int CountLivingKingdoms(SimWorld world)
    {
        int count = 0;
        var ss = world.Colony.Settlements;
        uint teamMask = 0;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid]) continue;
            byte t = ss.OwnerTeam[sid];
            if (t < EcologySystem.AbyssalTeamId && !world.Economy.GetTeam(t).Defeated)
                teamMask |= 1u << t;
        }
        for (int i = 0; i < world.Store.ActiveCount; i++)
        {
            int s = world.Store.ActiveIndices[i];
            int t = world.Store.TeamId[s];
            if ((uint)t < EcologySystem.AbyssalTeamId && (world.Store.Flags[s] & UnitFlags.Building) != 0 && !world.Economy.GetTeam(t).Defeated)
                teamMask |= 1u << t;
        }
        for (int t = 0; t < EcologySystem.AbyssalTeamId; t++)
            if ((teamMask & (1u << t)) != 0) count++;
        return count;
    }

    public int ComputeSeatVotes(SimWorld world, int teamId)
    {
        if ((uint)teamId >= MaxTeams) return 0;
        if (TeamLaws[teamId].RogueTicksLeft > 0) return 0;
        var ss = world.Colony.Settlements;
        int towns = 0;
        bool hasT4 = false;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            towns++;
            if (ss.Tier[sid] >= SettlementTier.CitadelT3) hasT4 = true;
        }
        return 1 + Math.Clamp(towns / 3, 0, 4) + (hasT4 ? 1 : 0) + (Council.HostFactionId == teamId ? 1 : 0);
    }

    public bool OpenCouncilProposal(SimWorld world, CouncilResolutionId proposalId, byte targetFactionId = 0)
    {
        if (Council.IsActive == 0 || proposalId == CouncilResolutionId.None) return false;
        Array.Clear(CouncilVotes);
        Array.Clear(CouncilLobbyBonus);
        Council.PendingProposal = proposalId;
        Council.TargetFactionId = targetFactionId;
        Council.VoteTicksLeft = TribunalGraceTicks;
        PushDispatch(PendingGovernanceDispatchKind.CouncilVoteOpened, 0, (short)proposalId, targetFactionId, 0f, 0f);
        world.Combat.RecentSounds.Add(new SoundEvent("council_chime", 0f, 0f, AlwaysPlay: true));
        return true;
    }

    private void OpenNextCouncilProposal(SimWorld world)
    {
        CouncilResolutionId pick = CouncilResolutionId.CNC_01_BanCataclysm;
        if (world.Ecology.Season.CurrentSeason is SeasonKind.Autumn or SeasonKind.Winter)
            pick = CouncilResolutionId.CNC_06_WinterReliefFund;
        else if (world.Ecology.ActiveBossCount > 0)
            pick = CouncilResolutionId.CNC_02_WyrmBounty;
        else if (world.Naval.HavenCount >= 2)
            pick = CouncilResolutionId.CNC_05_CorsairSecurity;
        else
            pick = (CouncilResolutionId)(1 + (int)((world.TickNumber / 18000L) % GovernanceCatalogs.ResolutionCount));

        OpenCouncilProposal(world, pick, targetFactionId: 0);
    }

    public bool TryCastCouncilVote(int teamId, CouncilVoteChoice choice)
    {
        if ((uint)teamId >= MaxTeams || Council.IsActive == 0 || Council.PendingProposal == CouncilResolutionId.None)
            return false;
        if (TeamLaws[teamId].RogueTicksLeft > 0) return false;
        CouncilVotes[teamId] = choice;
        return true;
    }

    public bool TryLobbyAiMember(SimWorld world, int payerTeam, int targetAiTeam, bool voteYes, int paymentKind = 0)
    {
        if ((uint)payerTeam >= MaxTeams || (uint)targetAiTeam >= MaxTeams || Council.PendingProposal == CouncilResolutionId.None)
            return false;

        if (!world.InstantBuildEnabled)
        {
            if (paymentKind == 1)
            {
                var ss = world.Colony.Settlements;
                bool paid = false;
                for (int sid = 0; sid < ss.SettlementCount; sid++)
                {
                    if (ss.Active[sid] && ss.OwnerTeam[sid] == payerTeam && ss.StockRations[sid] >= 300f)
                    {
                        ss.StockRations[sid] -= 300f;
                        paid = true;
                        break;
                    }
                }
                if (!paid) return false;
            }
            else if (paymentKind == 2)
            {
                if (world.Economy.GetTeam(payerTeam).Credits < 350) return false;
                world.Economy.GetTeam(payerTeam).Credits -= 350;
            }
            else
            {
                if (TeamLaws[payerTeam].RoyalInfluence < 25) return false;
                TeamLaws[payerTeam].RoyalInfluence -= 25;
            }
        }

        CouncilLobbyBonus[targetAiTeam] = (sbyte)(voteYes ? 35 : -35);
        CouncilVotes[targetAiTeam] = voteYes ? CouncilVoteChoice.Yes : CouncilVoteChoice.No;
        return true;
    }

    public int EvaluateAiVoteScore(int aiTeamId, CouncilResolutionId proposal, int trustToHost = 0, int targetThreat = 0)
    {
        int score = proposal switch
        {
            CouncilResolutionId.CNC_01_BanCataclysm => IsLawActive(aiTeamId, 14) ? -45 : 20,
            CouncilResolutionId.CNC_02_WyrmBounty => 30,
            CouncilResolutionId.CNC_03_HegemonSanctions => (int)(targetThreat * 0.45f) - 10,
            CouncilResolutionId.CNC_04_ForestProtection => 15,
            CouncilResolutionId.CNC_05_CorsairSecurity => 25,
            CouncilResolutionId.CNC_06_WinterReliefFund => 20,
            CouncilResolutionId.CNC_07_HeavyArmsQuota => 10,
            _ => 40
        };
        score += (int)(trustToHost * 0.25f);
        score += CouncilLobbyBonus[aiTeamId];
        return score;
    }

    public bool FinalizeCouncilVote(SimWorld world)
    {
        if (Council.PendingProposal == CouncilResolutionId.None) return false;
        CouncilResolutionId prop = Council.PendingProposal;
        int yesVotes = 0, noVotes = 0;

        for (int t = 0; t < EcologySystem.AbyssalTeamId; t++)
        {
            TeamState simT = world.Economy.GetTeam(t);
            if (simT.Defeated || TeamLaws[t].RogueTicksLeft > 0) continue;
            int weight = ComputeSeatVotes(world, t);
            if (weight <= 0) continue;

            CouncilVoteChoice vc = CouncilVotes[t];
            if (vc == CouncilVoteChoice.None)
            {
                if (simT.IsAi)
                {
                    int aiScore = EvaluateAiVoteScore(t, prop);
                    vc = aiScore >= 10 ? CouncilVoteChoice.Yes : (aiScore <= -10 ? CouncilVoteChoice.No : CouncilVoteChoice.Abstain);
                    CouncilVotes[t] = vc;
                }
                else
                {
                    vc = CouncilVoteChoice.Abstain;
                }
            }

            if (vc == CouncilVoteChoice.Yes) yesVotes += weight;
            else if (vc == CouncilVoteChoice.No) noVotes += weight;
        }

        bool passed = yesVotes > noVotes;
        int bit = 1 << ((int)prop - 1);
        if (passed)
            Council.ActiveResolutionMask |= (ushort)bit;
        else
            Council.ActiveResolutionMask &= (ushort)~bit;

        Council.LastResolvedId = prop;
        Council.LastPassed = (byte)(passed ? 1 : 0);
        Council.PendingProposal = CouncilResolutionId.None;
        Council.VoteTicksLeft = 0;
        Council.CycleTicksLeft = CouncilCycleTicks;

        if (passed)
            ApplyPassedResolutionEffects(world, prop);

        for (int t = 0; t < MaxTeams; t++)
            RecomputeMultipliers(t);

        world.Combat.RecentSounds.Add(new SoundEvent("council_chime", 0f, 0f, AlwaysPlay: true));
        return passed;
    }

    private void ApplyPassedResolutionEffects(SimWorld world, CouncilResolutionId prop)
    {
        if (prop == CouncilResolutionId.CNC_01_BanCataclysm)
        {
            for (int t = 0; t < MaxTeams; t++)
            {
                if (IsLawActive(t, 14))
                    TriggerRogueHegemon(world, t);
            }
        }
        else if (prop == CouncilResolutionId.CNC_06_WinterReliefFund)
        {
            var ss = world.Colony.Settlements;
            float pool = 0f;
            int needSid = -1;
            float minRations = float.MaxValue;
            for (int sid = 0; sid < ss.SettlementCount; sid++)
            {
                if (!ss.Active[sid]) continue;
                float contrib = ss.StockRations[sid] * 0.10f;
                ss.StockRations[sid] -= contrib;
                pool += contrib;
                GrantInfluence(ss.OwnerTeam[sid], 25);
                if (ss.StockRations[sid] < minRations)
                {
                    minRations = ss.StockRations[sid];
                    needSid = sid;
                }
            }
            if (needSid >= 0)
                ss.StockRations[needSid] = MathF.Min(5000f, ss.StockRations[needSid] + pool);
        }
    }

    public void TriggerRogueHegemon(SimWorld world, int teamId)
    {
        if ((uint)teamId >= MaxTeams) return;
        ref var law = ref TeamLaws[teamId];
        bool newlyFlagged = law.RogueTicksLeft == 0;
        law.RogueTicksLeft = RogueDurationTicks;
        UpdateTeamArchetype(world, teamId);
        if (newlyFlagged)
        {
            PushDispatch(PendingGovernanceDispatchKind.RogueHegemonDeclared, (byte)teamId, (short)teamId, 0, 0f, 0f);
            world.Combat.RecentSounds.Add(new SoundEvent("edict_unrest_bell", 0f, 0f, AlwaysPlay: true));
        }
    }

    public bool TryRepentRogueHegemon(SimWorld world, int teamId)
    {
        if ((uint)teamId >= MaxTeams) return false;
        ref var law = ref TeamLaws[teamId];
        if (law.RogueTicksLeft == 0) return false;
        if ((Council.ActiveResolutionMask & (1 << 0)) != 0 && IsLawActive(teamId, 14))
            return false;

        TeamState simT = world.Economy.GetTeam(teamId);
        if (!world.InstantBuildEnabled)
        {
            if (simT.Credits < 800 || law.RoyalInfluence < 30) return false;
            simT.Credits -= 800;
            law.RoyalInfluence -= 30;
        }
        law.RogueTicksLeft = 0;
        UpdateTeamArchetype(world, teamId);
        RecomputeMultipliers(teamId);
        return true;
    }
}
