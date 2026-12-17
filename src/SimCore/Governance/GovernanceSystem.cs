using System;
using System.Numerics;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Empire;

namespace AetherCrown.SimCore.Governance;

public readonly record struct LawImpactPreview(
    bool Allowed,
    string Reason,
    sbyte MoodDelta,
    sbyte FaithPctDelta,
    byte AffectedCommanders,
    sbyte TrustDelta,
    bool TriggersRogueHegemon);

/// <summary>
/// Deterministic 30Hz zero-allocation controller for Phase 16:
/// Royal Influence (0..200), 20 Royal Edicts across 4 Branches (Anti-Flip-Flop + Ramp-Up + Transition Shock),
/// 10 Sim-Driven Realm Tribunals, Council of Races (8 Resolutions), and Rogue Hegemon state.
/// </summary>
public sealed partial class GovernanceSystem
{
    public const int MaxTeams = EconomyAndBuildSystem.MaxTeams;
    public const int BranchCdTicks = 9000;      // 300s @ 30Hz
    public const int ShockDurationTicks = 5400; // 180s @ 30Hz
    public const int RampUpDurationTicks = 1800;// 60s @ 30Hz
    public const int TribunalGraceTicks = 7200; // 240s @ 30Hz
    public const int TribunalGlobalCdTicks = 7200; // 240s @ 30Hz
    public const int Trb02PerEnemyCdTicks = 18000; // 600s @ 30Hz (Watchlist #1)
    public const int CouncilCycleTicks = 18000; // 600s @ 30Hz
    public const int RogueDurationTicks = 18000;// 600s @ 30Hz
    public const int MaxPendingDispatches = 16;
    public const byte MaxRoyalInfluence = 200;

    public readonly TeamLawState[] TeamLaws = new TeamLawState[MaxTeams];
    public readonly CouncilVoteChoice[] CouncilVotes = new CouncilVoteChoice[MaxTeams];
    public readonly sbyte[] CouncilLobbyBonus = new sbyte[MaxTeams];
    public readonly uint[] Trb02CooldownUntilTick = new uint[MaxTeams * MaxTeams];
    public readonly PendingGovernanceDispatch[] PendingDispatches = new PendingGovernanceDispatch[MaxPendingDispatches];

    public CouncilState Council;
    public int MatchSeed { get; private set; } = 4242;
    public ulong RngState { get; private set; } = 0x9E3779B97F4A7C15UL;
    public uint NextTribunalUid { get; private set; } = 1;
    public int PendingDispatchCount { get; private set; }

    public GovernanceSystem()
    {
        Reset(4242);
    }

    public void Reset(int matchSeed)
    {
        MatchSeed = matchSeed;
        RngState = SplitMix64((ulong)(uint)matchSeed ^ 0xD1B54A32D192ED03UL);
        NextTribunalUid = 1;
        PendingDispatchCount = 0;
        Array.Clear(TeamLaws);
        Array.Clear(CouncilVotes);
        Array.Clear(CouncilLobbyBonus);
        Array.Clear(Trb02CooldownUntilTick);
        Array.Clear(PendingDispatches);
        Council = new CouncilState
        {
            CycleTicksLeft = CouncilCycleTicks,
            HostFactionId = 0
        };

        for (int t = 0; t < MaxTeams; t++)
        {
            TeamLaws[t].RoyalInfluence = 25;
            TeamLaws[t].RampUpTicks = RampUpDurationTicks;
            RecomputeMultipliers(t);
        }
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f || world.CurrentMap == null) return;
        // Watchlist #2: Tactical Stasis 0.0x in Single-Player Dungeons freezes all Governance timers
        if (world.Dungeons.IsOverworldStasisActive) return;

        long tick = world.TickNumber;
        bool step1Hz = (tick % 30L) == 0L;

        for (int t = 0; t < MaxTeams; t++)
        {
            ref var law = ref TeamLaws[t];
            if (law.BranchCd0 > 0) law.BranchCd0--;
            if (law.BranchCd1 > 0) law.BranchCd1--;
            if (law.BranchCd2 > 0) law.BranchCd2--;
            if (law.BranchCd3 > 0) law.BranchCd3--;
            if (law.Shock0 > 0) law.Shock0--;
            if (law.Shock1 > 0) law.Shock1--;
            if (law.Shock2 > 0) law.Shock2--;
            if (law.Shock3 > 0) law.Shock3--;
            if (law.RogueTicksLeft > 0) law.RogueTicksLeft--;

            if (law.RampUpTicks < RampUpDurationTicks)
            {
                law.RampUpTicks++;
                if ((tick % 15L) == 0L)
                    RecomputeMultipliers(t);
            }

            if (law.Tribunal.GlobalCdTicks > 0) law.Tribunal.GlobalCdTicks--;
            if (law.Tribunal.CaseId != TribunalCaseId.None)
            {
                if (law.Tribunal.GraceTicksLeft > 0)
                    law.Tribunal.GraceTicksLeft--;
                if (law.Tribunal.GraceTicksLeft == 0)
                    ResolveTribunal(world, t, law.Tribunal.DefaultChoice);
            }

            if (step1Hz)
                StepTeamGovernance1Hz(world, t, 1.0f);
        }

        StepCouncil(world, dt);

        if ((tick % 150L) == 0L) // every 5s check sim-driven tribunal triggers
            EvaluateAutomaticTribunals(world);
    }

    private void StepTeamGovernance1Hz(SimWorld world, int teamId, float sec)
    {
        TeamState simTeam = world.Economy.GetTeam(teamId);
        if (simTeam.Defeated) return;

        ref var law = ref TeamLaws[teamId];
        var ss = world.Colony.Settlements;
        int highLoyaltyTowns = 0;
        bool hasTownT2Plus = false;
        float moodSum = 0f;
        int ownTowns = 0;

        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            ownTowns++;
            if (ss.Tier[sid] >= SettlementTier.MarketTownT2) hasTownT2Plus = true;
            if (ss.Loyalty[sid] >= 75f) highLoyaltyTowns++;
            moodSum += ss.Cohorts[sid].AvgMood;

            // Transition shock applies controlled mood/loyalty drain across active shock branches
            int shockCount = (law.Shock0 > 0 ? 1 : 0) + (law.Shock1 > 0 ? 1 : 0) + (law.Shock2 > 0 ? 1 : 0) + (law.Shock3 > 0 ? 1 : 0);
            if (shockCount > 0)
            {
                ss.Cohorts[sid].AvgMood = (byte)Math.Clamp(ss.Cohorts[sid].AvgMood - shockCount, 0, 100);
                ss.Loyalty[sid] = Math.Clamp(ss.Loyalty[sid] - 0.03f * shockCount, 0f, 100f);
            }
        }

        if (ownTowns > 0 && (moodSum / ownTowns) >= 75f)
            law.HighHappinessTicks = (ushort)Math.Min(ushort.MaxValue, law.HighHappinessTicks + 30);

        float infPerMin = (hasTownT2Plus ? 2.0f : 0.5f) + highLoyaltyTowns * 0.5f;
        law.InfluenceAccum += (infPerMin / 60f) * sec;
        if (law.InfluenceAccum >= 1f)
        {
            int add = (int)law.InfluenceAccum;
            law.InfluenceAccum -= add;
            GrantInfluence(teamId, add);
        }

        // Upkeep deduction (Crowns/min across active laws)
        float crownUpkeepPerSec = 0f;
        for (int b = 0; b < GovernanceCatalogs.LawCount; b++)
        {
            if ((law.ActiveLawFlags & (1u << b)) != 0)
                crownUpkeepPerSec += GovernanceCatalogs.Laws[b].UpkeepCrownsPerMin / 60f;
        }
        if (crownUpkeepPerSec > 0f && simTeam.Credits >= crownUpkeepPerSec * sec)
            simTeam.Credits -= crownUpkeepPerSec * sec;

        // Archetype check every 1s
        UpdateTeamArchetype(world, teamId);
    }

    public void GrantInfluence(int teamId, int delta)
    {
        if ((uint)teamId >= MaxTeams || delta == 0) return;
        int next = Math.Clamp(TeamLaws[teamId].RoyalInfluence + delta, 0, MaxRoyalInfluence);
        TeamLaws[teamId].RoyalInfluence = (byte)next;
    }

    public int GetEraLawLimit(SimWorld world, int teamId)
    {
        byte era = world.Empire.GetTeamEra(teamId);
        return Math.Clamp((int)era, 1, 4);
    }

    public bool IsLawActive(int teamId, int lawBit)
        => (uint)teamId < MaxTeams && (uint)lawBit < GovernanceCatalogs.LawCount &&
           (TeamLaws[teamId].ActiveLawFlags & (1u << lawBit)) != 0;

    public bool CanToggleLaw(SimWorld world, int teamId, int lawBit, bool enact, out string reason)
    {
        if ((uint)teamId >= MaxTeams || (uint)lawBit >= GovernanceCatalogs.LawCount)
        {
            reason = "Invalid law or team";
            return false;
        }

        ref readonly var spec = ref GovernanceCatalogs.Laws[lawBit];
        ref readonly var law = ref TeamLaws[teamId];
        bool already = (law.ActiveLawFlags & (1u << lawBit)) != 0;
        if (enact == already)
        {
            reason = enact ? "Already active" : "Not active";
            return false;
        }

        if (law.GetBranchCd(spec.Branch) > 0 && !world.InstantBuildEnabled)
        {
            reason = $"Branch cooldown ({law.GetBranchCd(spec.Branch) / 30}s)";
            return false;
        }

        if (!enact)
        {
            if (law.RoyalInfluence < 10 && !world.InstantBuildEnabled)
            {
                reason = "Need 10 Influence to repeal";
                return false;
            }
            reason = "OK";
            return true;
        }

        byte era = world.Empire.GetTeamEra(teamId);
        if (era < spec.MinEra && !world.InstantBuildEnabled)
        {
            reason = $"Requires Era {spec.MinEra}";
            return false;
        }

        if (law.RoyalInfluence < spec.InfluenceCost && !world.InstantBuildEnabled)
        {
            reason = $"Need {spec.InfluenceCost} Influence";
            return false;
        }

        // Count active laws excluding mutually exclusive ones that will be replaced
        int activeAfter = 1;
        for (int b = 0; b < GovernanceCatalogs.LawCount; b++)
        {
            if ((law.ActiveLawFlags & (1u << b)) == 0) continue;
            if (GovernanceCatalogs.Laws[b].ExclGroup == spec.ExclGroup && spec.ExclGroup != LawExclGroup.None) continue;
            activeAfter++;
        }
        int cap = GetEraLawLimit(world, teamId);
        if (activeAfter > cap && !world.InstantBuildEnabled)
        {
            reason = $"Era {era} cap ({cap} active laws)";
            return false;
        }

        reason = "OK";
        return true;
    }

    public LawImpactPreview PreviewLawImpact(SimWorld world, int teamId, int lawBit, bool enact)
    {
        bool ok = CanToggleLaw(world, teamId, lawBit, enact, out string reason);
        if ((uint)lawBit >= GovernanceCatalogs.LawCount)
            return new LawImpactPreview(false, reason, 0, 0, 0, 0, false);

        ref readonly var spec = ref GovernanceCatalogs.Laws[lawBit];
        sbyte mood = lawBit switch
        {
            0 => (sbyte)-4,
            1 => (sbyte)-12,
            2 => (sbyte)-15,
            3 => (sbyte)-6,
            5 => (sbyte)-10,
            6 => (sbyte)5,
            7 => (sbyte)18,
            9 => (sbyte)10,
            10 => (sbyte)6,
            15 or 16 => (sbyte)-8,
            17 => (sbyte)8,
            _ => (sbyte)0
        };
        if (!enact) mood = (sbyte)(-mood - 6);

        sbyte faithPct = lawBit switch
        {
            7 => (sbyte)30,
            10 => (sbyte)35,
            12 => (sbyte)50,
            _ => (sbyte)0
        };
        if (!enact) faithPct = (sbyte)-faithPct;

        byte affectedCmds = CountReactingCommanders(world, teamId, lawBit);
        sbyte trust = lawBit switch
        {
            8 => (sbyte)10,
            12 => (sbyte)-20,
            13 => (sbyte)-35,
            19 => (sbyte)-35,
            _ => (sbyte)0
        };
        bool triggersRogue = enact && lawBit == 14 && (Council.ActiveResolutionMask & (1 << 0)) != 0;
        return new LawImpactPreview(ok, reason, mood, faithPct, affectedCmds, trust, triggersRogue);
    }

    public bool TryToggleLaw(SimWorld world, int teamId, int lawBit, bool enact)
    {
        if (!CanToggleLaw(world, teamId, lawBit, enact, out _))
            return false;

        ref var law = ref TeamLaws[teamId];
        ref readonly var spec = ref GovernanceCatalogs.Laws[lawBit];
        bool replacedExclusive = false;
        bool replacedLaw08With06 = false;

        if (enact)
        {
            if (!world.InstantBuildEnabled)
                law.RoyalInfluence = (byte)Math.Max(0, law.RoyalInfluence - spec.InfluenceCost);

            for (int b = 0; b < GovernanceCatalogs.LawCount; b++)
            {
                if ((law.ActiveLawFlags & (1u << b)) == 0) continue;
                if (GovernanceCatalogs.Laws[b].ExclGroup == spec.ExclGroup && spec.ExclGroup != LawExclGroup.None)
                {
                    law.ActiveLawFlags &= ~(1u << b);
                    replacedExclusive = true;
                    if (b == 7 && lawBit == 5) replacedLaw08With06 = true;
                }
            }
            law.ActiveLawFlags |= 1u << lawBit;
            law.RampUpTicks = 0;

            // Sync with Empire Multiracial Law (PHASE_26 bridge)
            if (lawBit == 17) world.Empire.SetImperialRaceLaw(teamId, ImperialRaceLaw.IntegrationLaw18);
            else if (lawBit == 18) world.Empire.SetImperialRaceLaw(teamId, ImperialRaceLaw.AutonomyLaw19);
            else if (lawBit == 19) world.Empire.SetImperialRaceLaw(teamId, ImperialRaceLaw.AssimilationLaw20);
        }
        else
        {
            if (!world.InstantBuildEnabled)
                law.RoyalInfluence = (byte)Math.Max(0, law.RoyalInfluence - 10);
            law.ActiveLawFlags &= ~(1u << lawBit);
            replacedExclusive = true;
        }

        if (!world.InstantBuildEnabled)
            law.SetBranchCd(spec.Branch, BranchCdTicks);

        // Transition Shock (PHASE_16 §2.2)
        if (replacedExclusive)
        {
            law.SetShock(spec.Branch, ShockDurationTicks);
            int moodPenalty = replacedLaw08With06 ? -12 : -6;
            int loyPenalty = replacedLaw08With06 ? -10 : -5;
            ApplySettlementShock(world, teamId, moodPenalty, loyPenalty);
            if (replacedLaw08With06 || moodPenalty <= -6)
                PushDispatch(PendingGovernanceDispatchKind.LawTransitionShock, (byte)teamId, (short)lawBit, (byte)spec.Branch, 0f, 0f);
        }

        // Commander trait reaction
        ApplyCommanderTraitReaction(world, teamId, lawBit, enact);

        // Check CNC_01 violation (LAW_15 Unseal Cataclysm Arcana)
        if (enact && lawBit == 14 && Council.IsActive != 0 && (Council.ActiveResolutionMask & (1 << 0)) != 0)
            TriggerRogueHegemon(world, teamId);

        RecomputeMultipliers(teamId);
        UpdateTeamArchetype(world, teamId);
        world.Combat.RecentSounds.Add(new SoundEvent("law_seal_stamp", 0f, 0f, AlwaysPlay: true));
        return true;
    }

    private void ApplySettlementShock(SimWorld world, int teamId, int moodDelta, int loyaltyDelta)
    {
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            ss.Cohorts[sid].AvgMood = (byte)Math.Clamp(ss.Cohorts[sid].AvgMood + moodDelta, 0, 100);
            ss.Loyalty[sid] = Math.Clamp(ss.Loyalty[sid] + loyaltyDelta, 0f, 100f);
        }
    }

    private byte CountReactingCommanders(SimWorld world, int teamId, int lawBit)
    {
        var cs = world.Commanders.Store;
        byte cnt = 0;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref readonly var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != teamId) continue;
            if (GetCommanderLawLoyaltyDelta(in c, lawBit) != 0) cnt++;
        }
        return cnt;
    }

    private void ApplyCommanderTraitReaction(SimWorld world, int teamId, int lawBit, bool enact)
    {
        var cs = world.Commanders.Store;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != teamId) continue;
            int delta = GetCommanderLawLoyaltyDelta(in c, lawBit);
            if (!enact) delta = -delta / 2;
            c.Loyalty = Math.Clamp(c.Loyalty + delta, 0f, 100f);
        }
    }

    private static int GetCommanderLawLoyaltyDelta(in CommanderSlot c, int lawBit)
    {
        bool martial = c.Archetype == CommanderArchetype.Vaelen || c.Race == CommanderRace.Orc || (c.TraitMask & 1u) != 0;
        bool pious = c.Archetype == CommanderArchetype.Lyra || (c.TraitMask & 2u) != 0;
        bool honest = c.Archetype == CommanderArchetype.Vaelen || c.Race == CommanderRace.IronDwarf || (c.TraitMask & 4u) != 0;
        bool xenophobe = c.Race == CommanderRace.Orc || (c.TraitMask & 8u) != 0;

        return lawBit switch
        {
            0 => honest ? 2 : 0,
            1 => martial ? 5 : 0,
            10 => pious ? 6 : 0,
            15 => honest ? -12 : 0,
            17 => xenophobe ? -12 : 0,
            _ => 0
        };
    }
}
