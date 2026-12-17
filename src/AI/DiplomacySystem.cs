using System;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

/// <summary>
/// 3-Axis Living Kingdom Diplomacy (Trust/Trade, Alliance/Vassal, War/Peace/Grudge) + Non-blocking Dispatch Envoy queue.
/// Zero-alloc fixed matrix for 20 factions (O(1) lookup, synced with SimWorld Hostile/Allied masks).
/// </summary>
public sealed partial class DiplomacySystem
{
    public const int MaxTeams = EconomyAndBuildSystem.MaxTeams;
    public const int MaxPendingDispatches = 16;

    private readonly RelationPairState[] _pairs = new RelationPairState[MaxTeams * MaxTeams];
    public readonly PendingDiplomaticDispatch[] PendingDispatches = new PendingDiplomaticDispatch[MaxPendingDispatches];
    public int PendingDispatchCount { get; private set; }

    private float _evalTimerSec;
    private float _tradeTickTimerSec;
    public int PlayerTeamId { get; set; } = 0;

    private static int PairIndex(int a, int b)
    {
        int lo = a < b ? a : b;
        int hi = a < b ? b : a;
        return lo * MaxTeams + hi;
    }

    public void Reset(AetherKingdomBrain.TeamState[]? states = null)
    {
        Array.Clear(_pairs);
        Array.Clear(PendingDispatches);
        PendingDispatchCount = 0;
        _evalTimerSec = 2.0f;
        _tradeTickTimerSec = 1.0f;

        for (int a = 0; a < MaxTeams; a++)
        {
            for (int b = a + 1; b < MaxTeams; b++)
            {
                ref var p = ref _pairs[PairIndex(a, b)];
                p.VassalTeam = -1;
                p.Status = DiplomaticState.Neutral;
                if (states != null)
                {
                    // Natural racial disposition at start (still Neutral/Hostile, never hardcoded instant war except Orc vs Elf/Solarian friction)
                    KingdomRace ra = states[a].Race;
                    KingdomRace rb = states[b].Race;
                    if ((ra == KingdomRace.Orc && rb != KingdomRace.Orc) || (rb == KingdomRace.Orc && ra != KingdomRace.Orc))
                    {
                        p.Trust = -15;
                        p.ThreatAtoB = 20;
                        p.ThreatBtoA = 20;
                    }
                    else if ((ra == KingdomRace.Solarian && rb == KingdomRace.IronDwarf) || (rb == KingdomRace.Solarian && ra == KingdomRace.IronDwarf))
                    {
                        p.Trust = 15;
                    }
                }
            }
        }
    }

    public ref RelationPairState GetPairRef(int a, int b)
    {
        if ((uint)a >= MaxTeams || (uint)b >= MaxTeams || a == b)
            return ref _pairs[0];
        return ref _pairs[PairIndex(a, b)];
    }

    public RelationPairState GetPair(int a, int b)
    {
        if ((uint)a >= MaxTeams || (uint)b >= MaxTeams || a == b)
            return default;
        return _pairs[PairIndex(a, b)];
    }

    public byte GetThreatFromTo(int observer, int target)
    {
        if ((uint)observer >= MaxTeams || (uint)target >= MaxTeams || observer == target) return 0;
        ref readonly var p = ref _pairs[PairIndex(observer, target)];
        return observer < target ? p.ThreatAtoB : p.ThreatBtoA;
    }

    public byte GetGrudgeFromTo(int observer, int target)
    {
        if ((uint)observer >= MaxTeams || (uint)target >= MaxTeams || observer == target) return 0;
        ref readonly var p = ref _pairs[PairIndex(observer, target)];
        return observer < target ? p.GrudgeAtoB : p.GrudgeBtoA;
    }

    public short GetWarScoreFromTo(int viewer, int other)
    {
        if ((uint)viewer >= MaxTeams || (uint)other >= MaxTeams || viewer == other) return 0;
        ref readonly var p = ref _pairs[PairIndex(viewer, other)];
        return viewer < other ? p.WarScoreAtoB : (short)(-p.WarScoreAtoB);
    }

    public int DrainPendingDispatches(Span<PendingDiplomaticDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++) dest[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++)
                PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else PendingDispatchCount = 0;
        return n;
    }

    public void PushDispatch(PendingDiploDispatchKind kind, int sourceTeam, int targetTeam, byte extra = 0, float wx = 0f, float wy = 0f)
    {
        for (int i = 0; i < PendingDispatchCount; i++)
        {
            if (PendingDispatches[i].Kind == kind && PendingDispatches[i].SourceTeamId == sourceTeam && PendingDispatches[i].TargetTeamId == targetTeam)
                return;
        }
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++)
                PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingDiplomaticDispatch
        {
            Kind = kind,
            SourceTeamId = (byte)sourceTeam,
            TargetTeamId = (byte)targetTeam,
            ExtraArg = extra,
            WorldX = wx,
            WorldY = wy
        };
    }

    public void ModifyRelation(int teamA, int teamB, int trustDelta, int grudgeDeltaAtoB, int grudgeDeltaBtoA, DiplomaticReasonKind reason, AetherKingdomBrain.TeamState[]? states = null)
    {
        if ((uint)teamA >= MaxTeams || (uint)teamB >= MaxTeams || teamA == teamB) return;
        ref var p = ref _pairs[PairIndex(teamA, teamB)];
        p.Discovered = true;
        p.Trust = (sbyte)Math.Clamp(p.Trust + trustDelta, -100, 100);

        int lo = teamA < teamB ? teamA : teamB;
        int dLo = teamA < teamB ? grudgeDeltaAtoB : grudgeDeltaBtoA;
        int dHi = teamA < teamB ? grudgeDeltaBtoA : grudgeDeltaAtoB;
        p.GrudgeAtoB = (byte)Math.Clamp(p.GrudgeAtoB + dLo, 0, 100);
        p.GrudgeBtoA = (byte)Math.Clamp(p.GrudgeBtoA + dHi, 0, 100);

        if (reason != DiplomaticReasonKind.None && trustDelta != 0)
            PushReason(ref p, reason, (sbyte)Math.Clamp(trustDelta, -127, 127));

        if (p.Status != DiplomaticState.TotalWar && p.Status != DiplomaticState.Vassal)
        {
            if (p.Trust <= -60 || p.GrudgeAtoB >= 70 || p.GrudgeBtoA >= 70)
                p.Status = DiplomaticState.TotalWar;
            else if (p.Trust <= -25)
                p.Status = DiplomaticState.Hostile;
            else if (p.Status == DiplomaticState.Hostile && p.Trust >= -10)
                p.Status = (p.Treaties & DiplomaticTreatyMask.TradePact) != 0 ? DiplomaticState.TradePartner : DiplomaticState.Neutral;
        }
        _ = lo;
    }

    public void AddWarScore(int winnerTeam, int loserTeam, int delta)
    {
        if ((uint)winnerTeam >= MaxTeams || (uint)loserTeam >= MaxTeams || winnerTeam == loserTeam) return;
        ref var p = ref _pairs[PairIndex(winnerTeam, loserTeam)];
        int signed = winnerTeam < loserTeam ? delta : -delta;
        p.WarScoreAtoB = (short)Math.Clamp(p.WarScoreAtoB + signed, -100, 100);
    }

    public bool DeclareWar(SimWorld world, int aggressor, int defender, AetherKingdomBrain.TeamState[]? states = null)
    {
        if ((uint)aggressor >= MaxTeams || (uint)defender >= MaxTeams || aggressor == defender) return false;
        ref var p = ref _pairs[PairIndex(aggressor, defender)];
        p.Discovered = true;

        bool brokeTruce = p.TruceTicksLeft > 0 || (p.Treaties & (DiplomaticTreatyMask.NonAggression | DiplomaticTreatyMask.MilitaryAlliance)) != 0;
        p.Treaties &= ~(DiplomaticTreatyMask.NonAggression | DiplomaticTreatyMask.TradePact | DiplomaticTreatyMask.OpenBorders | DiplomaticTreatyMask.DefensivePact | DiplomaticTreatyMask.MilitaryAlliance | DiplomaticTreatyMask.Truce);
        p.TruceTicksLeft = 0;
        p.VassalTeam = -1;
        p.Status = DiplomaticState.TotalWar;
        p.Trust = (sbyte)Math.Clamp(p.Trust - (brokeTruce ? 50 : 30), -100, 100);
        if (aggressor < defender) p.GrudgeBtoA = (byte)Math.Min(100, p.GrudgeBtoA + (brokeTruce ? 55 : 30));
        else p.GrudgeAtoB = (byte)Math.Min(100, p.GrudgeAtoB + (brokeTruce ? 55 : 30));
        PushReason(ref p, brokeTruce ? DiplomaticReasonKind.TreatyBroken : DiplomaticReasonKind.WarDeclared, (sbyte)(brokeTruce ? -50 : -30));

        if (brokeTruce)
        {
            for (int t = 0; t < MaxTeams; t++)
            {
                if (t == aggressor || t == defender) continue;
                ref var other = ref _pairs[PairIndex(aggressor, t)];
                if (other.Discovered)
                    other.Trust = (sbyte)Math.Clamp(other.Trust - 25, -100, 100);
            }
        }

        SyncWorldMasks(world);
        if (defender == PlayerTeamId || aggressor == PlayerTeamId)
            PushDispatch(PendingDiploDispatchKind.WarDeclared, aggressor, defender);
        return true;
    }

    public bool SignTreaty(SimWorld world, int teamA, int teamB, DiplomaticTreatyMask treaty, AetherKingdomBrain.TeamState[]? states = null)
    {
        if ((uint)teamA >= MaxTeams || (uint)teamB >= MaxTeams || teamA == teamB) return false;
        ref var p = ref _pairs[PairIndex(teamA, teamB)];
        if (p.Status == DiplomaticState.TotalWar) return false;

        p.Discovered = true;
        if (treaty == DiplomaticTreatyMask.TradePact)
        {
            if (p.Trust < 5 && states != null && states[teamA].Personality.DiplomacyOpenness < 70 && states[teamB].Personality.DiplomacyOpenness < 70)
                return false;
            p.Treaties |= DiplomaticTreatyMask.TradePact | DiplomaticTreatyMask.OpenBorders;
            if (p.Status < DiplomaticState.TradePartner) p.Status = DiplomaticState.TradePartner;
            p.Trust = (sbyte)Math.Clamp(p.Trust + 10, -100, 100);
            PushReason(ref p, DiplomaticReasonKind.TradePartners, 10);
            EstablishMutualTradeConvoys(world, teamA, teamB);
        }
        else if (treaty == DiplomaticTreatyMask.NonAggression)
        {
            p.Treaties |= DiplomaticTreatyMask.NonAggression;
            p.Trust = (sbyte)Math.Clamp(p.Trust + 8, -100, 100);
            if (p.Status < DiplomaticState.Neutral) p.Status = DiplomaticState.Neutral;
        }
        else if (treaty == DiplomaticTreatyMask.MilitaryAlliance)
        {
            if (p.Trust < 40) return false;
            p.Treaties |= DiplomaticTreatyMask.MilitaryAlliance | DiplomaticTreatyMask.DefensivePact | DiplomaticTreatyMask.OpenBorders | DiplomaticTreatyMask.TradePact;
            p.Status = DiplomaticState.MilitaryAlliance;
            p.Trust = (sbyte)Math.Clamp(p.Trust + 15, -100, 100);
        }
        else
        {
            p.Treaties |= treaty;
        }

        SyncWorldMasks(world);
        return true;
    }

    public bool SignPeaceTreaty(SimWorld world, int victorTeam, int loserTeam, bool vassalize = false, int truceTicks = 1800)
    {
        if ((uint)victorTeam >= MaxTeams || (uint)loserTeam >= MaxTeams || victorTeam == loserTeam) return false;
        ref var p = ref _pairs[PairIndex(victorTeam, loserTeam)];
        p.Discovered = true;
        p.WarScoreAtoB = 0;
        p.WarExhaustionA = 0;
        p.WarExhaustionB = 0;
        p.TruceTicksLeft = (ushort)Math.Clamp(truceTicks, 300, 36000);
        p.Treaties |= DiplomaticTreatyMask.Truce | DiplomaticTreatyMask.NonAggression;

        if (vassalize)
        {
            p.Status = DiplomaticState.Vassal;
            p.Treaties |= DiplomaticTreatyMask.VassalOf | DiplomaticTreatyMask.TradePact | DiplomaticTreatyMask.OpenBorders;
            p.VassalTeam = (sbyte)loserTeam;
        }
        else
        {
            p.Status = DiplomaticState.Neutral;
            p.VassalTeam = -1;
            // War reparations
            TeamState loser = world.Economy.GetTeam(loserTeam);
            TeamState victor = world.Economy.GetTeam(victorTeam);
            double rep = Math.Min(loser.Credits * 0.30, 800.0);
            if (rep > 10.0)
            {
                loser.Credits -= rep;
                victor.Credits += rep;
            }
        }
        p.Trust = (sbyte)Math.Clamp(p.Trust + 20, -100, 100);
        PushReason(ref p, DiplomaticReasonKind.PeaceSigned, 20);
        SyncWorldMasks(world);
        return true;
    }

    public bool SendReliefAid(SimWorld world, int senderTeam, int receiverTeam, AetherKingdomBrain.TeamState[]? states = null)
    {
        if ((uint)senderTeam >= MaxTeams || (uint)receiverTeam >= MaxTeams || senderTeam == receiverTeam) return false;
        TeamState sender = world.Economy.GetTeam(senderTeam);
        if (sender.Credits < 150.0) return false;
        sender.Credits -= 150.0;

        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == receiverTeam)
                ss.StockRations[sid] = MathF.Min(5000f, ss.StockRations[sid] + 180f);
        }

        int mult = (states != null && (states[receiverTeam].Race == KingdomRace.Solarian || states[receiverTeam].Race == KingdomRace.SylvanElf)) ? 30 : 25;
        ModifyRelation(senderTeam, receiverTeam, mult, -15, -15, DiplomaticReasonKind.ReliefAidSent, states);
        SyncWorldMasks(world);
        return true;
    }

    public void Step(SimWorld world, WWIntel intel, AetherKingdomBrain.TeamState[] states, float dt)
    {
        // Tick down truces every step
        for (int a = 0; a < MaxTeams; a++)
        {
            for (int b = a + 1; b < MaxTeams; b++)
            {
                ref var p = ref _pairs[PairIndex(a, b)];
                if (p.TruceTicksLeft > 0)
                {
                    p.TruceTicksLeft--;
                    if (p.TruceTicksLeft == 0)
                        p.Treaties &= ~DiplomaticTreatyMask.Truce;
                }
            }
        }

        _tradeTickTimerSec -= dt;
        if (_tradeTickTimerSec <= 0f)
        {
            _tradeTickTimerSec = 5.0f;
            StepTradeAndVassalTribute(world, states);
        }

        _evalTimerSec -= dt;
        if (_evalTimerSec <= 0f)
        {
            _evalTimerSec = 6.0f;
            EvaluateKingdomRelations(world, intel, states);
            SyncWorldMasks(world);
        }
    }
}
