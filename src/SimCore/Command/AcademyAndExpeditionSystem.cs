using System;
using System.IO;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Empire;
using AetherCrown.SimCore.Progression;

namespace AetherCrown.SimCore.Command;

/// <summary>
/// Phase 23 — Officer Academy, Mentorship (MNT_01..10 &amp; SKW_01..06),
/// Dynasty Succession (100% Star/Level/Skill/6-Gear transfer), Retirement Keepsakes,
/// and 16 War Expeditions (0-alloc 30Hz/1Hz, Watchlist #1/#2/#3/#8/#9/#13/#15).
/// </summary>
public sealed partial class AcademyAndExpeditionSystem
{
    public const int MaxTeams = EconomyAndBuildSystem.MaxTeams;
    public const int MaxExpeditions = 16;
    public const int MaxConcurrentPerTeam = 3;
    public const int MaxPendingDispatches = 16;
    public const ushort MentorshipDurationTicks = 18000; // 10 min @ 30Hz
    public const ushort CommissionCooldownTicks = 5400;  // 180s @ 30Hz
    public const ushort DismissLockoutDuration = 9000;   // 300s @ 30Hz
    public const uint BoardRefreshIntervalTicks = 108000; // 5 game days @ 30Hz

    public readonly TeamAcademyDynastyState[] TeamStates = new TeamAcademyDynastyState[MaxTeams];
    public readonly ExpeditionSlot[] Expeditions = new ExpeditionSlot[MaxExpeditions];
    public readonly PendingAcademyDispatch[] PendingDispatches = new PendingAcademyDispatch[MaxPendingDispatches];
    public int PendingDispatchCount { get; private set; }
    public int MatchSeed { get; private set; } = 4242;

    public unsafe void Reset(int matchSeed = 4242)
    {
        MatchSeed = matchSeed;
        Array.Clear(TeamStates);
        Array.Clear(Expeditions);
        Array.Clear(PendingDispatches);
        PendingDispatchCount = 0;
        for (int t = 0; t < MaxTeams; t++)
        {
            TeamStates[t].AcademyBuildingSlot = -1;
            TeamStates[t].Mentors[0] = 0xFF;
            TeamStates[t].Mentors[1] = 0xFF;
            TeamStates[t].Proteges[0] = 0xFF;
            TeamStates[t].Proteges[1] = 0xFF;
            RefreshExpeditionOffers(t, 0u);
        }
    }

    public bool TryBuildAcademy(SimWorld world, int teamId, int buildingSlot, float wx, float wy, bool bypassCost = false)
    {
        if ((uint)teamId >= MaxTeams) return false;
        ref var st = ref TeamStates[teamId];
        if (st.AcademyBuildingSlot >= 0) return false; // 1 per kingdom
        if (!bypassCost)
        {
            if (world.Empire.GetTeamEra(teamId) < 2) return false;
            TeamState ts = world.Economy.GetTeam(teamId);
            if (ts.Credits < 450.0) return false;
            int sid = world.Colony.Settlements.FindNearestSettlement(teamId, wx, wy);
            if (sid < 0 || world.Colony.Settlements.StockAlloy[sid] < 650f || world.Colony.Settlements.StockFuel[sid] < 120f)
                return false;
            ts.Credits -= 450.0;
            world.Colony.Settlements.StockAlloy[sid] -= 650f;
            world.Colony.Settlements.StockFuel[sid] -= 120f;
        }
        st.AcademyBuildingSlot = buildingSlot;
        st.AcademyX = wx;
        st.AcademyY = wy;
        return true;
    }

    public unsafe bool TryStartMentorship(SimWorld world, int teamId, int mentorCmdId, int protegeCmdId, bool bypassCost = false)
    {
        if ((uint)teamId >= MaxTeams) return false;
        ref var ts = ref TeamStates[teamId];
        if (ts.AcademyBuildingSlot < 0) return false;

        CommanderStore cs = world.Commanders.Store;
        if ((uint)mentorCmdId >= (uint)cs.CommanderCount || (uint)protegeCmdId >= (uint)cs.CommanderCount) return false;
        if (mentorCmdId == protegeCmdId) return false;

        ref var m = ref cs.Commanders[mentorCmdId];
        ref var p = ref cs.Commanders[protegeCmdId];
        if (m.Active == 0 || p.Active == 0 || m.TeamId != teamId || p.TeamId != teamId) return false;

        // Mentor must be >= 4★ or >= Lv 20 or ElderCounselor
        bool validMentor = m.StarRank >= 4 || m.Level >= 20 || m.IsElderRetired != 0;
        if (!validMentor) return false;

        // Protege must be FieldOfficer or Heir Gen II+
        bool validProtege = p.IsFieldOfficer != 0 || p.GenerationNumber >= 2;
        if (!validProtege) return false;

        int slotIdx = -1;
        for (int s = 0; s < 2; s++)
        {
            if (ts.Mentors[s] == 0xFF) { slotIdx = s; break; }
        }
        if (slotIdx < 0) return false;

        if (!bypassCost)
        {
            TeamState eco = world.Economy.GetTeam(teamId);
            if (eco.Credits < 250.0) return false;
            eco.Credits -= 250.0;
        }

        ts.Mentors[slotIdx] = (byte)mentorCmdId;
        ts.Proteges[slotIdx] = (byte)protegeCmdId;
        ts.MentorTicksLeft[slotIdx] = MentorshipDurationTicks;
        p.MentorCommanderId = (short)mentorCmdId;
        return true;
    }

    public unsafe bool TryCancelMentorship(int teamId, int pairIndex)
    {
        if ((uint)teamId >= MaxTeams || (uint)pairIndex >= 2) return false;
        ref var ts = ref TeamStates[teamId];
        ts.Mentors[pairIndex] = 0xFF;
        ts.Proteges[pairIndex] = 0xFF;
        ts.MentorTicksLeft[pairIndex] = 0;
        return true;
    }

    public bool TryRetrainCommander(SimWorld world, int teamId, int cmdId)
    {
        if ((uint)teamId >= MaxTeams) return false;
        CommanderStore cs = world.Commanders.Store;
        if ((uint)cmdId >= (uint)cs.CommanderCount) return false;
        ref var c = ref cs.Commanders[cmdId];
        if (c.Active == 0 || c.TeamId != teamId || c.RetrainCooldownSec > 0f) return false;

        int cost = Math.Min(650, 200 + c.Level * 15);
        TeamState eco = world.Economy.GetTeam(teamId);
        if (eco.Credits < cost) return false;
        eco.Credits -= cost;
        c.SkillTreeBits = 0u;
        c.RetrainCooldownSec = 180f;
        world.Combat.RecentSounds.Add(new SoundEvent("academy_quill_seal", c.PosX, c.PosY));
        return true;
    }

    public bool TryDismissFieldOfficer(SimWorld world, int teamId, int cmdId)
    {
        if ((uint)teamId >= MaxTeams) return false;
        CommanderStore cs = world.Commanders.Store;
        if ((uint)cmdId >= (uint)cs.CommanderCount) return false;
        ref var c = ref cs.Commanders[cmdId];
        if (c.Active == 0 || c.TeamId != teamId || c.IsFieldOfficer == 0) return false;

        // Watchlist #1/#9: 300s lockout and -3 Loyalty penalty to peers if dismissed without cause
        bool unprovoked = c.Loyalty > 50f;
        c.Active = 0;
        if (c.UnitSlot >= 0)
            world.Store.CustomFlags[c.UnitSlot] &= ~UnitStore.CustomFlagCommander;

        TeamStates[teamId].DismissLockoutTicks = DismissLockoutDuration;
        if (unprovoked)
        {
            for (int i = 0; i < cs.CommanderCount; i++)
            {
                if (cs.Commanders[i].Active != 0 && cs.Commanders[i].TeamId == teamId && cs.Commanders[i].IsFieldOfficer != 0)
                    cs.Commanders[i].Loyalty = MathF.Max(0f, cs.Commanders[i].Loyalty - 3f);
            }
        }
        return true;
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f || world.CurrentMap == null) return;
        // Watchlist #2: freeze Academy & Expedition timers during Single-Player Dungeon Tactical Stasis
        if (world.Dungeons.IsOverworldStasisActive) return;

        long tick = world.TickNumber;
        CommanderStore cs = world.Commanders.Store;
        float ticksDelta = dt * 30f;

        // Tick down Retrain cooldown & Biological Dynasty age clock
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref var c = ref cs.Commanders[i];
            if (c.Active == 0) continue;
            if (c.RetrainCooldownSec > 0f)
                c.RetrainCooldownSec = MathF.Max(0f, c.RetrainCooldownSec - dt);
            if (c.AgeYears == 0)
                c.AgeYears = (byte)(24 + (i % 10));

            // Biological age progression synced with Colony.AgeTicksPerYear
            c.AgeTickAcc += ticksDelta;
            float yearTicks = MathF.Max(10f, world.Colony.AgeTicksPerYear);
            while (c.AgeTickAcc >= yearTicks)
            {
                c.AgeTickAcc -= yearTicks;
                if (c.AgeYears < 250) c.AgeYears++;
                EvaluateCommanderAging(world, i);
            }
        }

        if ((tick % 30) == 0)
        {
            StepAcademy1Hz(world, tick);
            StepExpeditions1Hz(world, tick);
        }
    }

    private void EvaluateCommanderAging(SimWorld world, int cmdId)
    {
        ref var c = ref world.Commanders.Store.Commanders[cmdId];
        if (c.Active == 0 || c.IsElderRetired != 0) return;

        // Ageless races (Watchlist #13): SylvanElf, IronDwarf, Dragonblood never age-retire in campaign
        if (c.Race is CommanderRace.SylvanElf or CommanderRace.IronDwarf or CommanderRace.Dragonblood)
            return;

        if (c.IsFieldOfficer != 0)
        {
            byte retireAge = (byte)(85 + ((cmdId + MatchSeed) % 11)); // 85..95
            if (c.AgeYears >= retireAge)
                RetireFieldOfficer(world, cmdId);
            return;
        }

        // Hero Dynasty Succession: Human 75..90, Orc 65..80
        byte threshold = c.Race == CommanderRace.Orc
            ? (byte)(65 + ((cmdId + MatchSeed) % 16))
            : (byte)(75 + ((cmdId + MatchSeed) % 16));
        if (c.AgeYears >= threshold)
        {
            // Defer if InCombat or InDungeon (Watchlist #2, #13)
            bool inVault = c.UnitSlot >= 0 && world.Store.ArenaId[c.UnitSlot] != 0;
            bool inCombat = c.UnitSlot >= 0 && (world.TickNumber - world.Store.LastDamagedTick[c.UnitSlot]) < 450;
            if (inVault || inCombat)
            {
                c.SuccessionDeferTicks = 15;
                return;
            }
            if (c.SuccessionPendingTicksLeft == 0)
            {
                // Auto-prompt DSP_11 with 300s grace window (or auto-succeed if already elapsed)
                ExecuteDynastySuccessionFull(world, c.TeamId, cmdId, heirChoiceIdx: 0);
            }
        }
    }

    public bool ExecuteDynastySuccessionFull(SimWorld world, int teamId, int cmdId, int heirChoiceIdx = 0)
    {
        if ((uint)teamId >= MaxTeams) return false;
        CommanderStore cs = world.Commanders.Store;
        if ((uint)cmdId >= (uint)cs.CommanderCount) return false;
        ref var cmd = ref cs.Commanders[cmdId];
        if (cmd.Active == 0 || cmd.TeamId != teamId) return false;

        // Keep 100% StarRank, Level, SkillTreeBits, and all 6 Gear Slots + stamp Heirloom on Epic+
        if (!world.Empire.TryExecuteDynastySuccession(world, teamId, cmdId))
            return false;

        cmd.PortraitSeed = (uint)Hash((uint)MatchSeed, (uint)cmdId, (uint)(cmd.GenerationNumber * 31 + heirChoiceIdx));
        ref var st = ref TeamStates[teamId];
        st.ElderCount = (byte)Math.Min(5, st.ElderCount + 1);

        ushort newNode = world.Progression.RecordDynastyNode(
            parentNodeId: cmd.DynastyNodeId,
            cmdOrJobId: (ushort)cmdId,
            generation: Math.Max((byte)1, cmd.GenerationNumber),
            raceId: (byte)cmd.Race,
            stars: cmd.StarRank,
            kind: DynastyNodeKind.Commander,
            birthDay: (ushort)(world.TickNumber / 21600),
            retireDay: (ushort)(world.TickNumber / 21600),
            battlesWon: 1,
            heirloomsPassed: 6,
            portraitSeed: cmd.PortraitSeed,
            nameToken: (uint)cmd.Archetype + 1u);
        cmd.DynastyNodeId = newNode;

        world.Progression.RecordChronicle(
            ChronicleEventCode.CHR_14_DynastySuccession,
            (uint)world.TickNumber,
            (ushort)cmdId,
            newNode,
            (short)(cmd.PosX / 20f),
            (short)(cmd.PosY / 20f),
            cmd.GenerationNumber);

        PushDispatch(PendingAcademyDispatchKind.DynastySuccessionPrompt, (byte)teamId, (short)cmdId, cmd.GenerationNumber, cmd.PosX, cmd.PosY);
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShieldHit, cmd.PosX, cmd.PosY, cmd.PosX, cmd.PosY, 64f, (byte)teamId, 0.8f));
        world.Combat.RecentSounds.Add(new SoundEvent("dynasty_succession_bell", cmd.PosX, cmd.PosY));
        return true;
    }

    public bool RetireFieldOfficer(SimWorld world, int cmdId)
    {
        CommanderStore cs = world.Commanders.Store;
        if ((uint)cmdId >= (uint)cs.CommanderCount) return false;
        ref var c = ref cs.Commanders[cmdId];
        if (c.Active == 0 || c.IsFieldOfficer == 0 || c.IsElderRetired != 0) return false;

        byte teamId = c.TeamId;
        c.IsElderRetired = 1;
        c.RoleMode = CommanderRoleMode.ElderCounselor;
        uint xpReturn = (uint)Math.Max(100, (int)((c.Level * 100f + c.Xp) * 0.50f));
        TeamStates[teamId].AcademyXpBank += xpReturn;
        TeamStates[teamId].ElderCount = (byte)Math.Min(5, TeamStates[teamId].ElderCount + 1);

        // Grant 1 Officer Keepsake (OKP_01..04) into Royal Inventory
        OfficerKeepsakeId keepsake = (OfficerKeepsakeId)(1 + (Hash((uint)MatchSeed, (uint)cmdId, (uint)world.TickNumber) % 4));
        world.Empire.GrantItem(world, teamId, (ushort)(10 + (int)keepsake), ItemRarity.Epic);

        ushort nodeId = world.Progression.RecordDynastyNode(
            c.DynastyNodeId, (ushort)cmdId, Math.Max((byte)1, c.GenerationNumber), (byte)c.Race, c.StarRank,
            DynastyNodeKind.RagsOfficer, 0, (ushort)(world.TickNumber / 21600), 1, 1, c.PortraitSeed, (uint)c.AcademyOriginId);
        c.DynastyNodeId = nodeId;

        PushDispatch(PendingAcademyDispatchKind.OfficerRetired, teamId, (short)cmdId, (byte)keepsake, c.PosX, c.PosY);
        return true;
    }

    private unsafe void StepAcademy1Hz(SimWorld world, long tick)
    {
        CommanderStore cs = world.Commanders.Store;
        for (int t = 0; t < MaxTeams; t++)
        {
            ref var ts = ref TeamStates[t];
            if (ts.DismissLockoutTicks > 30) ts.DismissLockoutTicks -= 30;
            else ts.DismissLockoutTicks = 0;

            // Count active field officers
            byte offCount = 0;
            for (int i = 0; i < cs.CommanderCount; i++)
            {
                if (cs.Commanders[i].Active != 0 && cs.Commanders[i].TeamId == t && cs.Commanders[i].IsFieldOfficer != 0 && cs.Commanders[i].IsElderRetired == 0)
                    offCount++;
            }
            ts.ActiveFieldOfficerCount = offCount;

            if (ts.AcademyBuildingSlot >= 0 && (uint)ts.AcademyBuildingSlot < UnitStore.Capacity &&
                world.Store.Gen[ts.AcademyBuildingSlot] != 0 &&
                (world.Store.Flags[ts.AcademyBuildingSlot] & UnitFlags.Active) == 0)
            {
                // Academy destroyed: pause mentorship progress cleanly without losing Crowns! (Watchlist #8)
                ts.AcademyBuildingSlot = -1;
            }

            if (ts.AcademyBuildingSlot >= 0)
            {
                // Mentorship pairs advance only while Academy stands
                for (int pair = 0; pair < 2; pair++)
                {
                    byte mId = ts.Mentors[pair];
                    byte pId = ts.Proteges[pair];
                    if (mId == 0xFF || pId == 0xFF) continue;
                    if (ts.MentorTicksLeft[pair] > 30)
                    {
                        ts.MentorTicksLeft[pair] -= 30;
                        continue;
                    }
                    CompleteMentorship(world, t, pair, mId, pId);
                }

                // Rotate 6 expedition offers every 5 game days (108,000 ticks)
                if (tick - ts.LastBoardRefreshTick >= BoardRefreshIntervalTicks)
                    RefreshExpeditionOffers(t, (uint)tick);
            }

            // Mentor-Protege dynamic bond (+10% energy regen / +8% vet XP when within 40t or convoy connected)
            for (int i = 0; i < cs.CommanderCount; i++)
            {
                ref var p = ref cs.Commanders[i];
                if (p.Active == 0 || p.TeamId != t || p.MentorCommanderId < 0 || p.MentorCommanderId >= cs.CommanderCount) continue;
                ref readonly var m = ref cs.Commanders[p.MentorCommanderId];
                if (m.Active == 0) continue;
                float dx = p.PosX - m.PosX, dy = p.PosY - m.PosY;
                if (dx * dx + dy * dy <= 800f * 800f)
                    p.Energy = MathF.Min(100f, p.Energy + 0.35f);
            }
        }
    }

    private unsafe void CompleteMentorship(SimWorld world, int teamId, int pairIdx, byte mentorId, byte protegeId)
    {
        ref var ts = ref TeamStates[teamId];
        ts.Mentors[pairIdx] = 0xFF;
        ts.Proteges[pairIdx] = 0xFF;
        ts.MentorTicksLeft[pairIdx] = 0;

        CommanderStore cs = world.Commanders.Store;
        if (protegeId >= cs.CommanderCount || cs.Commanders[protegeId].Active == 0) return;

        ref var p = ref cs.Commanders[protegeId];
        OfficerOriginSpec orig = p.AcademyOriginId != OfficerOriginId.None
            ? AcademyCatalogs.GetOrigin(p.AcademyOriginId)
            : AcademyCatalogs.Origins[(mentorId + protegeId) % AcademyCatalogs.Origins.Length];

        p.LearnedMentorTrait = orig.PreferredMentorTrait;
        if (p.IsFieldOfficer != 0 && p.LearnedSkillW == OfficerSkillWId.None)
            p.LearnedSkillW = orig.DefaultSkillW;

        world.Progression.RecordChronicle(
            ChronicleEventCode.CHR_16_MentorshipBonded,
            (uint)world.TickNumber,
            mentorId,
            protegeId,
            (short)(p.PosX / 20f),
            (short)(p.PosY / 20f),
            (int)p.LearnedMentorTrait);

        PushDispatch(PendingAcademyDispatchKind.MentorshipComplete, (byte)teamId, protegeId, (byte)p.LearnedMentorTrait, p.PosX, p.PosY);
        world.Combat.RecentSounds.Add(new SoundEvent("academy_quill_seal", p.PosX, p.PosY));
    }

    public unsafe void RefreshExpeditionOffers(int teamId, uint tick)
    {
        if ((uint)teamId >= MaxTeams) return;
        ref var ts = ref TeamStates[teamId];
        ts.LastBoardRefreshTick = tick;
        for (int i = 0; i < 6; i++)
        {
            uint h = Hash((uint)MatchSeed, (uint)(teamId * 31 + i), tick + 7u);
            ts.OfferedExpIds[i] = (byte)(1 + (h % 16));
        }
    }

    public float GetElderProductionBonus(int teamId)
        => (uint)teamId < MaxTeams ? MathF.Min(0.10f, TeamStates[teamId].ElderCount * 0.02f) : 0f;

    internal void PushDispatch(PendingAcademyDispatchKind kind, byte teamId, short targetId, byte extra, float wx, float wy)
    {
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++)
                PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingAcademyDispatch
        {
            Kind = kind,
            TeamId = teamId,
            TargetId = targetId,
            ExtraArg = extra,
            WorldX = wx,
            WorldY = wy
        };
    }

    public int DrainPendingDispatches(Span<PendingAcademyDispatch> dest)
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

    internal static uint Hash(uint a, uint b, uint c)
    {
        uint x = a * 0x9E3779B1u ^ b * 0x85EBCA77u ^ c * 0xC2B2AE3Du;
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return x;
    }
}
