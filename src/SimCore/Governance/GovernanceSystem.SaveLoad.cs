using System.IO;

namespace AetherCrown.SimCore.Governance;

public sealed partial class GovernanceSystem
{
    public void ExportState(BinaryWriter bw)
    {
        bw.Write(MatchSeed);
        bw.Write(RngState);
        bw.Write(NextTribunalUid);

        bw.Write(Council.IsActive);
        bw.Write(Council.HostFactionId);
        bw.Write(Council.ActiveResolutionMask);
        bw.Write((byte)Council.PendingProposal);
        bw.Write(Council.TargetFactionId);
        bw.Write(Council.CycleTicksLeft);
        bw.Write(Council.VoteTicksLeft);
        bw.Write((byte)Council.LastResolvedId);
        bw.Write(Council.LastPassed);

        for (int t = 0; t < MaxTeams; t++)
        {
            bw.Write((byte)CouncilVotes[t]);
            bw.Write(CouncilLobbyBonus[t]);

            ref readonly var l = ref TeamLaws[t];
            bw.Write(l.ActiveLawFlags);
            bw.Write(l.BranchCd0);
            bw.Write(l.BranchCd1);
            bw.Write(l.BranchCd2);
            bw.Write(l.BranchCd3);
            bw.Write(l.Shock0);
            bw.Write(l.Shock1);
            bw.Write(l.Shock2);
            bw.Write(l.Shock3);
            bw.Write(l.RampUpTicks);
            bw.Write(l.RoyalInfluence);
            bw.Write((byte)l.Archetype);
            bw.Write(l.RogueTicksLeft);
            bw.Write(l.InfluenceAccum);
            bw.Write(l.TribunalVerdictsA);
            bw.Write(l.TribunalVerdictsB);
            bw.Write(l.TribunalVerdictsC);
            bw.Write(l.HighHappinessTicks);

            bw.Write((byte)l.Tribunal.CaseId);
            bw.Write(l.Tribunal.TribunalUid);
            bw.Write(l.Tribunal.TargetTeamId);
            bw.Write(l.Tribunal.TargetCommanderId);
            bw.Write(l.Tribunal.TargetSettlementId);
            bw.Write(l.Tribunal.GraceTicksLeft);
            bw.Write(l.Tribunal.GlobalCdTicks);
            bw.Write(l.Tribunal.DefaultChoice);
        }
    }

    public void ImportState(BinaryReader br)
    {
        MatchSeed = br.ReadInt32();
        RngState = br.ReadUInt64();
        NextTribunalUid = br.ReadUInt32();

        Council.IsActive = br.ReadByte();
        Council.HostFactionId = br.ReadByte();
        Council.ActiveResolutionMask = br.ReadUInt16();
        Council.PendingProposal = (CouncilResolutionId)br.ReadByte();
        Council.TargetFactionId = br.ReadByte();
        Council.CycleTicksLeft = br.ReadUInt16();
        Council.VoteTicksLeft = br.ReadUInt16();
        Council.LastResolvedId = (CouncilResolutionId)br.ReadByte();
        Council.LastPassed = br.ReadByte();

        for (int t = 0; t < MaxTeams; t++)
        {
            CouncilVotes[t] = (CouncilVoteChoice)br.ReadByte();
            CouncilLobbyBonus[t] = br.ReadSByte();

            ref var l = ref TeamLaws[t];
            l.ActiveLawFlags = br.ReadUInt32();
            l.BranchCd0 = br.ReadUInt16();
            l.BranchCd1 = br.ReadUInt16();
            l.BranchCd2 = br.ReadUInt16();
            l.BranchCd3 = br.ReadUInt16();
            l.Shock0 = br.ReadUInt16();
            l.Shock1 = br.ReadUInt16();
            l.Shock2 = br.ReadUInt16();
            l.Shock3 = br.ReadUInt16();
            l.RampUpTicks = br.ReadUInt16();
            l.RoyalInfluence = br.ReadByte();
            l.Archetype = (RealmArchetype)br.ReadByte();
            l.RogueTicksLeft = br.ReadUInt16();
            l.InfluenceAccum = br.ReadSingle();
            l.TribunalVerdictsA = br.ReadUInt16();
            l.TribunalVerdictsB = br.ReadUInt16();
            l.TribunalVerdictsC = br.ReadUInt16();
            l.HighHappinessTicks = br.ReadUInt16();

            l.Tribunal.CaseId = (TribunalCaseId)br.ReadByte();
            l.Tribunal.TribunalUid = br.ReadUInt32();
            l.Tribunal.TargetTeamId = br.ReadByte();
            l.Tribunal.TargetCommanderId = br.ReadInt16();
            l.Tribunal.TargetSettlementId = br.ReadInt16();
            l.Tribunal.GraceTicksLeft = br.ReadUInt16();
            l.Tribunal.GlobalCdTicks = br.ReadUInt16();
            l.Tribunal.DefaultChoice = br.ReadByte();

            RecomputeMultipliers(t);
        }
        PendingDispatchCount = 0;
    }
}
