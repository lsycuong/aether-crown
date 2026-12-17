using System;
using System.IO;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.AI;

public sealed partial class DiplomacySystem
{
    private void StepTradeAndVassalTribute(SimWorld world, AetherKingdomBrain.TeamState[] states)
    {
        for (int a = 0; a < MaxTeams; a++)
        {
            if (!states[a].IsAiControlled && a != PlayerTeamId) continue;
            for (int b = a + 1; b < MaxTeams; b++)
            {
                if (!states[b].IsAiControlled && b != PlayerTeamId) continue;
                ref var p = ref _pairs[PairIndex(a, b)];
                if (!p.Discovered) continue;

                if (p.Status == DiplomaticState.TradePartner || p.Status == DiplomaticState.MilitaryAlliance)
                {
                    world.Economy.GetTeam(a).Credits += 18.0;
                    world.Economy.GetTeam(b).Credits += 18.0;
                    if (p.Trust < 45)
                        p.Trust = (sbyte)Math.Min(45, p.Trust + 1);
                }
                else if (p.Status == DiplomaticState.Vassal && p.VassalTeam >= 0)
                {
                    int vassal = p.VassalTeam;
                    int lord = vassal == a ? b : a;
                    TeamState vs = world.Economy.GetTeam(vassal);
                    TeamState ls = world.Economy.GetTeam(lord);
                    double trib = Math.Min(40.0, vs.Credits * 0.02);
                    if (trib > 0.5)
                    {
                        vs.Credits -= trib;
                        ls.Credits += trib;
                    }
                }
            }
        }
    }

    private void EvaluateKingdomRelations(SimWorld world, WWIntel intel, AetherKingdomBrain.TeamState[] states)
    {
        bool isWinter = world.Colony.CurrentSeason == SeasonKind.Winter;

        for (int a = 0; a < MaxTeams; a++)
        {
            if (!intel.Teams[a].Alive) continue;
            for (int b = a + 1; b < MaxTeams; b++)
            {
                if (!intel.Teams[b].Alive) continue;
                ref var p = ref _pairs[PairIndex(a, b)];

                float powA = MathF.Max(1f, intel.Teams[a].TotalCombatPower + states[a].Strategic.PowerPool);
                float powB = MathF.Max(1f, intel.Teams[b].TotalCombatPower + states[b].Strategic.PowerPool);
                float dx = intel.Teams[a].CenterX - intel.Teams[b].CenterX;
                float dy = intel.Teams[a].CenterY - intel.Teams[b].CenterY;
                float dist = MathF.Sqrt(dx * dx + dy * dy);

                if (dist <= 3200f || p.Status == DiplomaticState.TotalWar)
                    p.Discovered = true;

                if (!p.Discovered) continue;

                float thAB = 25f * (powB / powA - 0.8f) + (dist < 1400f ? 15f : 0f) - (p.Status == DiplomaticState.MilitaryAlliance ? 20f : 0f);
                float thBA = 25f * (powA / powB - 0.8f) + (dist < 1400f ? 15f : 0f) - (p.Status == DiplomaticState.MilitaryAlliance ? 20f : 0f);
                p.ThreatAtoB = (byte)Math.Clamp((int)thAB, 0, 100);
                p.ThreatBtoA = (byte)Math.Clamp((int)thBA, 0, 100);

                if (p.GrudgeAtoB > 0 && states[a].NextFloat(0f, 1f) < KingdomCatalog.GetGrudgeDecayMultiplier(states[a].Race))
                    p.GrudgeAtoB--;
                if (p.GrudgeBtoA > 0 && states[b].NextFloat(0f, 1f) < KingdomCatalog.GetGrudgeDecayMultiplier(states[b].Race))
                    p.GrudgeBtoA--;

                if (p.Status == DiplomaticState.TotalWar)
                {
                    p.WarExhaustionA = (byte)Math.Min(100, p.WarExhaustionA + 1);
                    p.WarExhaustionB = (byte)Math.Min(100, p.WarExhaustionB + 1);

                    if (b == PlayerTeamId && (p.WarScoreAtoB <= -55 || p.WarExhaustionA >= 75) && states[a].IsAiControlled)
                        PushDispatch(PendingDiploDispatchKind.PeaceOffer, a, b);
                    else if (a == PlayerTeamId && (p.WarScoreAtoB >= 55 || p.WarExhaustionB >= 75) && states[b].IsAiControlled)
                        PushDispatch(PendingDiploDispatchKind.PeaceOffer, b, a);
                    else if (a != PlayerTeamId && b != PlayerTeamId && (p.WarExhaustionA >= 85 || p.WarExhaustionB >= 85))
                        SignPeaceTreaty(world, p.WarScoreAtoB >= 0 ? a : b, p.WarScoreAtoB >= 0 ? b : a, vassalize: false);
                    continue;
                }

                if (p.TruceTicksLeft > 0) continue;

                EvaluateAiSide(world, intel, states, a, b, powA, powB, isWinter, ref p);
                EvaluateAiSide(world, intel, states, b, a, powB, powA, isWinter, ref p);
            }
        }
    }

    private void EvaluateAiSide(
        SimWorld world, WWIntel intel, AetherKingdomBrain.TeamState[] states,
        int ai, int target, float myPow, float targetPow, bool isWinter, ref RelationPairState p)
    {
        if (!states[ai].IsAiControlled) return;
        ref readonly var pers = ref states[ai].Personality;
        byte grudge = ai < target ? p.GrudgeAtoB : p.GrudgeBtoA;
        byte threat = ai < target ? p.ThreatAtoB : p.ThreatBtoA;

        float warUtil = pers.Aggression * 0.45f + grudge * 0.65f - p.Trust * 0.55f
            + (threat >= 75 ? 25f : 0f)
            + (isWinter && states[ai].Race == KingdomRace.Orc ? 24f : 0f)
            - (targetPow / MathF.Max(1f, myPow)) * 32f;

        if (warUtil >= 42f && p.Status != DiplomaticState.MilitaryAlliance && p.Status != DiplomaticState.Vassal)
        {
            DeclareWar(world, ai, target, states);
            return;
        }

        if (target == PlayerTeamId)
        {
            if (p.Status == DiplomaticState.Neutral && p.Trust >= 10 && pers.DiplomacyOpenness >= 50)
                PushDispatch(PendingDiploDispatchKind.TradeOffer, ai, target);
            else if (p.Status == DiplomaticState.TradePartner && p.Trust >= 50 && pers.DiplomacyOpenness >= 55)
                PushDispatch(PendingDiploDispatchKind.AllianceOffer, ai, target);
            else if (isWinter && states[ai].Race == KingdomRace.Solarian && world.Economy.GetTeam(ai).Credits < 1200.0)
                PushDispatch(PendingDiploDispatchKind.ReliefRequest, ai, target);
        }
        else if (states[target].IsAiControlled)
        {
            if (p.Status == DiplomaticState.Neutral && p.Trust >= 10 && pers.DiplomacyOpenness >= 50 && states[target].Personality.DiplomacyOpenness >= 45)
                SignTreaty(world, ai, target, DiplomaticTreatyMask.TradePact, states);
            else if (p.Status == DiplomaticState.TradePartner && p.Trust >= 48)
                SignTreaty(world, ai, target, DiplomaticTreatyMask.MilitaryAlliance, states);
        }
    }

    public void SyncWorldMasks(SimWorld world)
    {
        world.DiplomacyMaskActive = true;
        for (int a = 0; a < MaxTeams; a++)
        {
            uint hostile = 0u;
            uint allied = 1u << a;
            for (int b = 0; b < MaxTeams; b++)
            {
                if (a == b) continue;
                ref readonly var p = ref _pairs[PairIndex(a, b)];
                if (p.Status == DiplomaticState.TotalWar || p.Status == DiplomaticState.Hostile)
                    hostile |= 1u << b;
                else if (p.Status == DiplomaticState.MilitaryAlliance || p.Status == DiplomaticState.Vassal)
                    allied |= 1u << b;
            }
            world.HostileTeamMask[a] = hostile;
            world.AlliedTeamMask[a] = allied;
        }
    }

    private static void EstablishMutualTradeConvoys(SimWorld world, int teamA, int teamB)
    {
        var ss = world.Colony.Settlements;
        int sidA = -1, sidB = -1;
        for (int s = 0; s < ss.SettlementCount; s++)
        {
            if (!ss.Active[s]) continue;
            if (sidA < 0 && ss.OwnerTeam[s] == teamA) sidA = s;
            if (sidB < 0 && ss.OwnerTeam[s] == teamB) sidB = s;
        }
        if (sidA >= 0 && sidB >= 0)
            world.Colony.CreateSupplyRoute((byte)teamA, sidA, sidB, ColonyResourceKind.Rations, autoReplace: true);
    }

    private static void PushReason(ref RelationPairState p, DiplomaticReasonKind kind, sbyte delta)
    {
        for (int i = 0; i < p.ReasonCount; i++)
        {
            DiplomaticReasonEntry e = GetReasonAt(in p, i);
            if (e.Kind == kind)
            {
                e.Delta = (sbyte)Math.Clamp(e.Delta + delta, -127, 127);
                SetReasonAt(ref p, i, e);
                return;
            }
        }
        if (p.ReasonCount < 6)
        {
            SetReasonAt(ref p, p.ReasonCount++, new DiplomaticReasonEntry { Kind = kind, Delta = delta });
            return;
        }
        p.R0 = p.R1; p.R1 = p.R2; p.R2 = p.R3; p.R3 = p.R4; p.R4 = p.R5;
        p.R5 = new DiplomaticReasonEntry { Kind = kind, Delta = delta };
    }

    public static DiplomaticReasonEntry GetReasonAt(in RelationPairState p, int idx) => idx switch
    {
        0 => p.R0, 1 => p.R1, 2 => p.R2, 3 => p.R3, 4 => p.R4, _ => p.R5
    };

    private static void SetReasonAt(ref RelationPairState p, int idx, DiplomaticReasonEntry val)
    {
        switch (idx)
        {
            case 0: p.R0 = val; break;
            case 1: p.R1 = val; break;
            case 2: p.R2 = val; break;
            case 3: p.R3 = val; break;
            case 4: p.R4 = val; break;
            default: p.R5 = val; break;
        }
    }

    public void ExportState(BinaryWriter bw)
    {
        bw.Write(PlayerTeamId);
        bw.Write(_pairs.Length);
        for (int i = 0; i < _pairs.Length; i++)
        {
            ref readonly var p = ref _pairs[i];
            bw.Write(p.Discovered);
            bw.Write(p.Trust);
            bw.Write(p.ThreatAtoB);
            bw.Write(p.ThreatBtoA);
            bw.Write(p.GrudgeAtoB);
            bw.Write(p.GrudgeBtoA);
            bw.Write((byte)p.Status);
            bw.Write((ushort)p.Treaties);
            bw.Write(p.WarScoreAtoB);
            bw.Write(p.WarExhaustionA);
            bw.Write(p.WarExhaustionB);
            bw.Write(p.TruceTicksLeft);
            bw.Write(p.VassalTeam);
        }
    }

    public void ImportState(BinaryReader br)
    {
        PlayerTeamId = br.ReadInt32();
        int len = br.ReadInt32();
        for (int i = 0; i < len; i++)
        {
            bool disc = br.ReadBoolean();
            sbyte trust = br.ReadSByte();
            byte thA = br.ReadByte();
            byte thB = br.ReadByte();
            byte grA = br.ReadByte();
            byte grB = br.ReadByte();
            var st = (DiplomaticState)br.ReadByte();
            var tr = (DiplomaticTreatyMask)br.ReadUInt16();
            short ws = br.ReadInt16();
            byte weA = br.ReadByte();
            byte weB = br.ReadByte();
            ushort truce = br.ReadUInt16();
            sbyte vassal = br.ReadSByte();
            if (i < _pairs.Length)
            {
                _pairs[i] = new RelationPairState
                {
                    Discovered = disc, Trust = trust, ThreatAtoB = thA, ThreatBtoA = thB,
                    GrudgeAtoB = grA, GrudgeBtoA = grB, Status = st, Treaties = tr,
                    WarScoreAtoB = ws, WarExhaustionA = weA, WarExhaustionB = weB,
                    TruceTicksLeft = truce, VassalTeam = vassal
                };
            }
        }
    }
}
