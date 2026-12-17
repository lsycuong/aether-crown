using System;
using System.IO;
using AetherCrown.SimCore.Command;

namespace AetherCrown.SimCore.Mercenaries;

public sealed partial class MercenaryAndNemesisSystem
{
    public unsafe int TryPromoteToNemesis(
        SimWorld world, int commanderId, byte ownerFactionId, byte raceId, byte vendettaTargetTeam, bool isAlpha = false)
    {
        // Watchlist #13: Gacha Mythic/Epic heroes (Vaelen/Lyra/Mira or StarRank >= 4) never defect to Nemesis
        if (!isAlpha && (uint)commanderId < (uint)world.Commanders.Store.CommanderCount)
        {
            ref readonly var cmd = ref world.Commanders.Store.Commanders[commanderId];
            if (cmd.StarRank >= 4 || cmd.Archetype is CommanderArchetype.Vaelen or CommanderArchetype.Lyra or CommanderArchetype.Mira)
                return -1;
        }

        for (int i = 0; i < MaxNemeses; i++)
        {
            if (Nemeses[i].State != NemesisLifecycleState.Empty &&
                Nemeses[i].CommanderId == commanderId &&
                Nemeses[i].IsAlpha == (isAlpha ? (byte)1 : (byte)0))
            {
                return i;
            }
        }

        int freeIdx = -1;
        for (int i = 0; i < MaxNemeses; i++)
            if (Nemeses[i].State == NemesisLifecycleState.Empty) { freeIdx = i; break; }
        if (freeIdx < 0) return -1;

        var np = new NemesisProfileState
        {
            NemesisUid = _nextNemesisUid++,
            CommanderId = (ushort)Math.Max(0, commanderId),
            OwnerFactionId = ownerFactionId,
            State = NemesisLifecycleState.Active,
            VendettaTargetTeam = vendettaTargetTeam,
            IsAlpha = isAlpha ? (byte)1 : (byte)0,
            BountyCrowns = 350u
        };
        np.SetRaceAndTier(raceId, 1);

        if (!isAlpha && (uint)commanderId < (uint)world.Commanders.Store.CommanderCount)
        {
            ref readonly var c = ref world.Commanders.Store.Commanders[commanderId];
            np.UnitSlot = c.UnitSlot;
            np.UnitGen = c.UnitGen;
            np.LastX = c.PosX;
            np.LastY = c.PosY;
        }

        Nemeses[freeIdx] = np;
        RefreshBountyBoard();
        return freeIdx;
    }

    public unsafe void RecordNemesisDamageByUnit(int unitSlot, byte dmgChannel, float amount)
    {
        if (amount <= 0f || dmgChannel >= 8) return;
        for (int i = 0; i < MaxNemeses; i++)
        {
            ref var n = ref Nemeses[i];
            if (n.State != NemesisLifecycleState.Active || n.UnitSlot != unitSlot) continue;
            uint next = n.DmgTakenByType[dmgChannel] + (uint)MathF.Min(5000f, amount);
            n.DmgTakenByType[dmgChannel] = (ushort)Math.Min(ushort.MaxValue, next);
            return;
        }
    }

    public int FindNemesisByUnitSlot(int unitSlot)
    {
        for (int i = 0; i < MaxNemeses; i++)
            if (Nemeses[i].State == NemesisLifecycleState.Active && Nemeses[i].UnitSlot == unitSlot)
                return i;
        return -1;
    }

    /// <summary>
    /// Handles Nemesis reaching 0 HP: checks Spatial-Lock, Surrounded (>= 6/8), Dungeon, KneelingDuel (DSP_36), or Emergency Recall.
    /// </summary>
    public unsafe bool HandleNemesisZeroHp(SimWorld world, int unitSlot, int killerTeam, float forceRoll01 = -1f)
    {
        int idx = FindNemesisByUnitSlot(unitSlot);
        if (idx < 0) return false;

        ref var n = ref Nemeses[idx];
        float ux = world.Store.PosX[unitSlot];
        float uy = world.Store.PosY[unitSlot];
        n.LastX = ux;
        n.LastY = uy;

        bool insideDungeon = world.Dungeons.IsOverworldStasisActive || world.Store.ArenaId[unitSlot] > 0;
        bool spatialLocked = IsSpatialLockedOrSurrounded(world, unitSlot, killerTeam);

        // Tier >= 3 near a friendly commander opens 12s KneelingDuel execution window (DSP_36)
        if (!insideDungeon && !spatialLocked && n.Tier >= 3 && IsFriendlyCommanderNear(world, killerTeam, ux, uy, 14f * 20f))
        {
            n.State = NemesisLifecycleState.KneelingDuel;
            n.RecoveryTicksLeft = 360; // 12s
            world.Store.Hp[unitSlot] = 1f;
            PushDispatch(PendingMercDispatchKind.ExecuteWindow, (byte)Math.Clamp(killerTeam, 0, MaxTeams - 1), (short)idx, ux, uy);
            return true;
        }

        if (insideDungeon || spatialLocked)
        {
            KillNemesisPermanently(world, ref n, killerTeam);
            return false;
        }

        float escapeChance = Math.Clamp(0.35f + (n.Tier - 1) * 0.08f + (world.Director.ActiveAscensionTier >= 5 ? 0.12f : 0f), 0.15f, 0.75f);
        uint h = (uint)((MatchSeed * 1664525L + world.TickNumber * 1013904223L + n.NemesisUid * 97L) & 0x7FFFFFFF);
        float roll = forceRoll01 >= 0f ? forceRoll01 : (h % 1000u) / 1000f;
        if (roll < escapeChance)
        {
            TriggerEmergencyRecall(world, ref n);
            return true;
        }

        KillNemesisPermanently(world, ref n, killerTeam);
        return false;
    }

    public bool ResolveKneelingDuel(SimWorld world, int teamId, int nemesisIdx, bool execute)
    {
        if ((uint)nemesisIdx >= MaxNemeses) return false;
        ref var n = ref Nemeses[nemesisIdx];
        if (n.State != NemesisLifecycleState.KneelingDuel) return false;

        if (execute)
        {
            KillNemesisPermanently(world, ref n, teamId);
            if (n.UnitSlot >= 0 && world.Store.IsAlive(new UnitHandle(n.UnitSlot, n.UnitGen)))
                world.Store.Despawn(new UnitHandle(n.UnitSlot, n.UnitGen));
            return true;
        }

        TriggerEmergencyRecall(world, ref n);
        return true;
    }

    private unsafe void TriggerEmergencyRecall(SimWorld world, ref NemesisProfileState n)
    {
        byte topChannel = 0;
        ushort topDmg = 0;
        uint totalDmg = 0;
        for (int ch = 0; ch < 8; ch++)
        {
            totalDmg += n.DmgTakenByType[ch];
            if (n.DmgTakenByType[ch] > topDmg)
            {
                topDmg = n.DmgTakenByType[ch];
                topChannel = (byte)ch;
            }
            n.DmgTakenByType[ch] = 0;
        }

        byte scarId = PickScarId(n.RaceId, topChannel, (byte)n.Tier);
        n.ScarMask |= 1u << (scarId - 1);

        // Max 2 Counter-Runes per Nemesis (Watchlist #9: never 100% immune)
        if (n.CounterRuneCount < 2)
        {
            byte shift = (byte)(n.CounterRuneCount * 8);
            n.CounterRunePacked |= (ushort)((topChannel + 1) << shift);
            n.CounterRuneCount++;
        }

        byte nextTier = (byte)Math.Min(5, n.Tier + 1);
        n.SetRaceAndTier(n.RaceId, nextTier);
        n.BountyCrowns = nextTier switch { 2 => 550u, 3 => 850u, 4 => 1350u, 5 => 2200u, _ => 350u };
        n.State = NemesisLifecycleState.Recovering;
        n.RecoveryTicksLeft = (ushort)(7200 + ((n.NemesisUid * 521) % 3600)); // 240..360s

        if (n.UnitSlot >= 0 && world.Store.IsAlive(new UnitHandle(n.UnitSlot, n.UnitGen)))
        {
            world.Store.Hp[n.UnitSlot] = world.Store.MaxHp[n.UnitSlot];
            world.Store.PosX[n.UnitSlot] = -9999f;
            world.Store.PosY[n.UnitSlot] = -9999f;
        }
        RefreshBountyBoard();
        _ = totalDmg;
    }

    private void KillNemesisPermanently(SimWorld world, ref NemesisProfileState n, int killerTeam)
    {
        byte tierBit = (byte)(1 << (n.Tier - 1));
        if ((uint)killerTeam < MaxTeams)
        {
            TeamState ts = world.Economy.GetTeam(killerTeam);
            if ((n.BountyRewardedMask & tierBit) == 0)
            {
                n.BountyRewardedMask |= tierBit;
                ts.Credits += n.BountyCrowns;
                if (n.Tier >= 2) world.Ecology.TeamLoot[killerTeam].GloryTokens++;
                if (n.Tier >= 3) world.Ecology.TeamLoot[killerTeam].CrystalCores++;
                if (n.IsAlpha != 0 && n.Tier >= 4)
                {
                    int bIdx = Math.Clamp(n.RaceId % 8, 0, 7);
                    world.Ecology.TeamLoot[killerTeam].SetPity(bIdx, (byte)(world.Ecology.TeamLoot[killerTeam].GetPity(bIdx) + 15));
                }
            }
            else
            {
                ts.Credits += 150.0; // Watchlist #1 anti-farm cap
            }
            TeamGuildRep[killerTeam] += 40 * n.Tier;
        }
        n.State = NemesisLifecycleState.Dead;
        RefreshBountyBoard();
    }

    /// <summary>
    /// Watchlist #8: When an AI Kingdom collapses, surviving Nemesis Warlords defect (60%) or turn Rebel/Corsair (40%).
    /// </summary>
    public int OnKingdomCollapsed(SimWorld world, int collapsedTeamId)
    {
        int reassigned = 0;
        for (int i = 0; i < MaxNemeses; i++)
        {
            ref var n = ref Nemeses[i];
            if (n.State is NemesisLifecycleState.Empty or NemesisLifecycleState.Dead) continue;
            if (n.OwnerFactionId != collapsedTeamId) continue;

            uint roll = (uint)((MatchSeed * 1103515245L + n.NemesisUid * 97L + collapsedTeamId * 31L) & 0x7FFFFFFF) % 100u;
            int targetAiTeam = FindAliveHostileAiTeam(world, collapsedTeamId, n.VendettaTargetTeam, i);
            if (roll < 60u && targetAiTeam >= 0)
            {
                n.OwnerFactionId = (ushort)targetAiTeam;
                if (n.UnitSlot >= 0 && world.Store.IsAlive(new UnitHandle(n.UnitSlot, n.UnitGen)))
                    world.Store.TeamId[n.UnitSlot] = targetAiTeam;
                reassigned++;
            }
            else
            {
                n.OwnerFactionId = (ushort)Ecology.EcologySystem.AbyssalTeamId;
                n.State = NemesisLifecycleState.RebelOrCorsair;
                world.Naval.TryDefectNemesisToCorsair(Math.Max(1, (int)n.CommanderId));
                if (n.UnitSlot >= 0 && world.Store.IsAlive(new UnitHandle(n.UnitSlot, n.UnitGen)))
                    world.Store.TeamId[n.UnitSlot] = Ecology.EcologySystem.AbyssalTeamId;
                reassigned++;
            }
        }
        RefreshBountyBoard();
        return reassigned;
    }

    private void StepNemesesAndBountyBoard(SimWorld world)
    {
        for (int i = 0; i < MaxNemeses; i++)
        {
            ref var n = ref Nemeses[i];
            if (n.State == NemesisLifecycleState.Recovering)
            {
                if (n.RecoveryTicksLeft > 0) n.RecoveryTicksLeft--;
                if (n.RecoveryTicksLeft == 0)
                {
                    n.State = NemesisLifecycleState.Active;
                    ResolveTeamSpawn(world, n.OwnerFactionId < MaxTeams ? n.OwnerFactionId : 1, out float sx, out float sy);
                    n.LastX = sx; n.LastY = sy;
                    if (n.UnitSlot >= 0 && world.Store.IsAlive(new UnitHandle(n.UnitSlot, n.UnitGen)))
                    {
                        world.Store.PosX[n.UnitSlot] = sx;
                        world.Store.PosY[n.UnitSlot] = sy;
                        world.Store.Hp[n.UnitSlot] = world.Store.MaxHp[n.UnitSlot];
                    }
                    PushDispatch(PendingMercDispatchKind.NemesisReturn, n.VendettaTargetTeam, (short)i, sx, sy);
                }
            }
            else if (n.State == NemesisLifecycleState.KneelingDuel)
            {
                if (n.RecoveryTicksLeft > 0) n.RecoveryTicksLeft--;
                if (n.RecoveryTicksLeft == 0) TriggerEmergencyRecall(world, ref n);
            }
        }

        if (_bountyRotateTicksLeft > 0) _bountyRotateTicksLeft--;
        if (_bountyRotateTicksLeft == 0)
        {
            _bountyRotateTicksLeft = 21600u;
            RefreshBountyBoard();
        }
    }

    public void RefreshBountyBoard()
    {
        Array.Clear(BountyBoard);
        int cursor = 0;
        for (int i = 0; i < MaxNemeses && cursor < MaxBountyEntries; i++)
        {
            ref readonly var n = ref Nemeses[i];
            if (n.State is NemesisLifecycleState.Empty or NemesisLifecycleState.Dead) continue;
            BountyBoard[cursor++] = new BountyBoardEntry
            {
                Active = 1,
                EntryKind = n.IsAlpha != 0 ? (byte)1 : (byte)(n.State == NemesisLifecycleState.RebelOrCorsair ? 2 : 0),
                TargetUid = n.NemesisUid,
                Tier = n.Tier,
                RewardCrowns = n.BountyCrowns,
                WorldX = n.LastX,
                WorldY = n.LastY
            };
        }
    }

    private static bool IsSpatialLockedOrSurrounded(SimWorld world, int unitSlot, int killerTeam)
    {
        float ux = world.Store.PosX[unitSlot], uy = world.Store.PosY[unitSlot];
        // Check Waygate seal pillars or nearby enemy units blocking >= 6/8 octants within 10 tiles (200px)
        Span<int> nearby = stackalloc int[64];
        int count = world.SpatialGrid.QueryRadius(world.Store, ux, uy, 200f, SpatialHashGrid.PlaneGround, nearby);
        byte octantMask = 0;
        for (int i = 0; i < count; i++)
        {
            int o = nearby[i];
            if (o == unitSlot || (world.Store.Flags[o] & UnitFlags.Dead) != 0) continue;
            if (killerTeam >= 0 && world.Store.TeamId[o] != killerTeam && !world.AreTeamsAllied(killerTeam, world.Store.TeamId[o])) continue;
            float ang = MathF.Atan2(world.Store.PosY[o] - uy, world.Store.PosX[o] - ux);
            int oct = ((int)MathF.Floor((ang + MathF.PI) / (MathF.PI * 0.25f))) & 7;
            octantMask |= (byte)(1 << oct);
        }
        return System.Numerics.BitOperations.PopCount(octantMask) >= 6;
    }

    private static bool IsFriendlyCommanderNear(SimWorld world, int teamId, float x, float y, float radiusPx)
    {
        if (teamId < 0) return false;
        var cs = world.Commanders.Store;
        float r2 = radiusPx * radiusPx;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref readonly var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != teamId || c.RoleMode == CommanderRoleMode.Wounded) continue;
            float dx = c.PosX - x, dy = c.PosY - y;
            if (dx * dx + dy * dy <= r2) return true;
        }
        return false;
    }

    private static int FindAliveHostileAiTeam(SimWorld world, int collapsedTeam, int playerTeam, int seedSalt)
    {
        var ss = world.Colony.Settlements;
        for (int off = 0; off < MaxTeams; off++)
        {
            int cand = (seedSalt + off) % MaxTeams;
            if (cand == collapsedTeam || cand == playerTeam) continue;
            if (!world.AreTeamsHostile(cand, playerTeam)) continue;
            for (int sid = 0; sid < ss.SettlementCount; sid++)
                if (ss.Active[sid] && ss.OwnerTeam[sid] == cand) return cand;
        }
        return -1;
    }

    private static byte PickScarId(byte raceId, byte dmgChannel, byte tier)
    {
        if (tier >= 4 && dmgChannel == 0) return 16;
        return raceId switch
        {
            3 => dmgChannel == 2 ? (byte)1 : (dmgChannel == 4 ? (byte)3 : (byte)2),   // Orc
            1 => dmgChannel == 2 ? (byte)5 : (dmgChannel == 1 ? (byte)6 : (byte)4),   // Elf
            2 => dmgChannel == 2 ? (byte)7 : (dmgChannel == 4 ? (byte)9 : (byte)8),   // Dwarf
            4 => dmgChannel == 1 ? (byte)13 : (dmgChannel == 4 ? (byte)15 : (byte)14),// Blood-Drake
            _ => dmgChannel == 2 ? (byte)11 : (dmgChannel == 3 ? (byte)12 : (byte)10) // Human
        };
    }

    public unsafe void ExportState(BinaryWriter bw)
    {
        bw.Write(_nextNemesisUid);
        bw.Write(_bountyRotateTicksLeft);
        for (int t = 0; t < MaxTeams; t++)
        {
            bw.Write(TeamGuildRep[t]);
            bw.Write(TeamConsecutiveAbandons[t]);
            bw.Write(TeamContractLockoutTicks[t]);
        }
        for (int i = 0; i < MaxHiredSlots; i++)
        {
            ref readonly var s = ref HiredSlots[i];
            bw.Write(s.Active);
            if (s.Active == 0) continue;
            bw.Write(s.CompanyCatalogId);
            bw.Write(s.CompanyUid);
            bw.Write(s.HiredByTeamId);
            bw.Write(s.RivalBidderTeamId);
            bw.Write((byte)s.MissionType);
            bw.Write(s.Flags);
            bw.Write(s.TargetSectorId);
            bw.Write(s.ContractTicksLeft);
            bw.Write(s.CounterBidTicksLeft);
            bw.Write(s.HireCostCrowns);
            bw.Write(s.UpkeepCrownsPerMin);
            bw.Write(s.TacticalTagMask);
            bw.Write(s.SupplyUsed);
        }
        for (int i = 0; i < MaxNemeses; i++)
        {
            ref readonly var n = ref Nemeses[i];
            bw.Write((byte)n.State);
            if (n.State == NemesisLifecycleState.Empty) continue;
            bw.Write(n.NemesisUid);
            bw.Write(n.CommanderId);
            bw.Write(n.OwnerFactionId);
            bw.Write(n.RaceAndTier);
            bw.Write(n.VendettaTargetTeam);
            bw.Write(n.BountyRewardedMask);
            bw.Write(n.IsAlpha);
            bw.Write(n.CounterRuneCount);
            bw.Write(n.ScarMask);
            bw.Write(n.CounterRunePacked);
            bw.Write(n.RecoveryTicksLeft);
            bw.Write(n.BountyCrowns);
        }
    }

    public void ImportState(BinaryReader br)
    {
        Reset(MatchSeed);
        _nextNemesisUid = br.ReadUInt16();
        _bountyRotateTicksLeft = br.ReadUInt32();
        for (int t = 0; t < MaxTeams; t++)
        {
            TeamGuildRep[t] = br.ReadInt32();
            TeamConsecutiveAbandons[t] = br.ReadByte();
            TeamContractLockoutTicks[t] = br.ReadUInt16();
        }
        for (int i = 0; i < MaxHiredSlots; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            HiredSlots[i] = new HiredMercenarySlot
            {
                Active = 1,
                CompanyCatalogId = br.ReadByte(),
                CompanyUid = br.ReadUInt64(),
                HiredByTeamId = br.ReadUInt16(),
                RivalBidderTeamId = br.ReadUInt16(),
                MissionType = (MercMissionType)br.ReadByte(),
                Flags = br.ReadByte(),
                TargetSectorId = br.ReadUInt16(),
                ContractTicksLeft = br.ReadUInt16(),
                CounterBidTicksLeft = br.ReadUInt16(),
                HireCostCrowns = br.ReadUInt16(),
                UpkeepCrownsPerMin = br.ReadUInt16(),
                TacticalTagMask = br.ReadUInt32(),
                SupplyUsed = br.ReadByte()
            };
        }
        for (int i = 0; i < MaxNemeses; i++)
        {
            var st = (NemesisLifecycleState)br.ReadByte();
            if (st == NemesisLifecycleState.Empty) continue;
            Nemeses[i] = new NemesisProfileState
            {
                State = st,
                NemesisUid = br.ReadUInt16(),
                CommanderId = br.ReadUInt16(),
                OwnerFactionId = br.ReadUInt16(),
                RaceAndTier = br.ReadByte(),
                VendettaTargetTeam = br.ReadByte(),
                BountyRewardedMask = br.ReadByte(),
                IsAlpha = br.ReadByte(),
                CounterRuneCount = br.ReadByte(),
                ScarMask = br.ReadUInt32(),
                CounterRunePacked = br.ReadUInt16(),
                RecoveryTicksLeft = br.ReadUInt16(),
                BountyCrowns = br.ReadUInt32()
            };
        }
        RefreshBountyBoard();
    }
}
