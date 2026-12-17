using System;
using System.IO;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Empire;
using AetherCrown.SimCore.Trade;

namespace AetherCrown.SimCore.Command;

public sealed partial class AcademyAndExpeditionSystem
{
    public unsafe int CountTeamActiveExpeditions(int teamId)
    {
        int count = 0;
        for (int i = 0; i < MaxExpeditions; i++)
        {
            if (Expeditions[i].State != ExpeditionState.Empty && Expeditions[i].OwnerTeamId == teamId)
                count++;
        }
        return count;
    }

    public static float ComputeSuccessChance(in CommanderSlot cmd, in ExpeditionSpec spec, bool hasCounterTag)
    {
        int traitMatch = 0;
        if (cmd.LearnedMentorTrait == spec.PreferredTrait) traitMatch++;
        if (cmd.AcademyOriginId != OfficerOriginId.None &&
            AcademyCatalogs.GetOrigin(cmd.AcademyOriginId).PreferredMentorTrait == spec.PreferredTrait)
            traitMatch++;

        float raw = 0.58f
                  + cmd.Level * 0.012f
                  + MathF.Min(0.25f, traitMatch * 0.14f)
                  + (hasCounterTag ? 0.12f : 0f)
                  - spec.TierPenalty;
        return Math.Clamp(raw, 0.55f, 0.95f);
    }

    public unsafe int TryDispatchExpedition(
        SimWorld world,
        int teamId,
        ExpeditionId missionId,
        int commanderId,
        ReadOnlySpan<int> escortUnitSlots,
        ushort targetId = 0,
        bool bypassCost = false)
    {
        if ((uint)teamId >= MaxTeams || missionId == ExpeditionId.None) return -1;
        if (TeamStates[teamId].AcademyBuildingSlot < 0) return -1;
        if (CountTeamActiveExpeditions(teamId) >= MaxConcurrentPerTeam) return -1;

        CommanderStore cs = world.Commanders.Store;
        if ((uint)commanderId >= (uint)cs.CommanderCount) return -1;
        ref var cmd = ref cs.Commanders[commanderId];
        if (cmd.Active == 0 || cmd.TeamId != teamId) return -1;
        if (cmd.RoleMode is CommanderRoleMode.Wounded or CommanderRoleMode.OnStrike or CommanderRoleMode.Expedition or CommanderRoleMode.ElderCounselor)
            return -1;

        ref readonly var spec = ref AcademyCatalogs.GetExpedition(missionId);
        int slotIdx = -1;
        for (int i = 0; i < MaxExpeditions; i++)
            if (Expeditions[i].State == ExpeditionState.Empty) { slotIdx = i; break; }
        if (slotIdx < 0) return -1;

        if (!bypassCost)
        {
            TeamState eco = world.Economy.GetTeam(teamId);
            if (eco.Credits < spec.CrownCost) return -1;
            eco.Credits -= spec.CrownCost;
        }

        // Gather 6..12 Supply escort units (or minimum count in headless test)
        int takeCount = Math.Min(12, Math.Max(0, escortUnitSlots.Length));
        ref var ex = ref Expeditions[slotIdx];
        ex = new ExpeditionSlot
        {
            State = ExpeditionState.MarchingOut,
            OwnerTeamId = (byte)teamId,
            MissionId = missionId,
            CommanderId = (byte)commanderId,
            TargetId = targetId,
            EscortSupply = (ushort)Math.Max(spec.MinSupply, takeCount),
            EscortUnitCount = 0,
            MissionSeed = Hash((uint)MatchSeed, (uint)world.TickNumber, (uint)missionId),
            RemainingTicks = (uint)(spec.DurationMinutes * 60 * 30),
            ExitTimeoutTicks = 600, // 20s timeout fallback if walled in (Watchlist #3)
            AmbushGraceTicks = 0,
            SuccessChance = ComputeSuccessChance(in cmd, in spec, escortUnitSlots.Length >= 6),
            AnchorX = TeamStates[teamId].AcademyX,
            AnchorY = TeamStates[teamId].AcademyY
        };

        UnitStore us = world.Store;
        for (int i = 0; i < takeCount; i++)
        {
            int u = escortUnitSlots[i];
            if ((uint)u >= UnitStore.Capacity || (us.Flags[u] & UnitFlags.Active) == 0) continue;
            if (us.TeamId[u] != teamId || (us.Flags[u] & UnitFlags.Building) != 0) continue;
            ex.EscortUnitSlots[ex.EscortUnitCount] = (ushort)u;
            ex.EscortUnitGens[ex.EscortUnitCount] = us.Gen[u];
            ex.EscortUnitCount++;
            // Order towards nearest map edge
            float edgeX = ex.AnchorX < world.CurrentMap!.WorldWidth * 0.5f ? 32f : world.CurrentMap.WorldWidth - 32f;
            world.IssueMoveOrder(new[] { u }, edgeX, ex.AnchorY);
        }

        cmd.RoleMode = CommanderRoleMode.Expedition;
        if (cmd.UnitSlot >= 0 && us.IsAlive(new UnitHandle(cmd.UnitSlot, cmd.UnitGen)))
            us.Order[cmd.UnitSlot] = OrderType.HoldPosition;

        world.Combat.RecentSounds.Add(new SoundEvent("expedition_horn_depart", ex.AnchorX, ex.AnchorY));
        return slotIdx;
    }

    private unsafe void StepExpeditions1Hz(SimWorld world, long tick)
    {
        for (int i = 0; i < MaxExpeditions; i++)
        {
            ref var ex = ref Expeditions[i];
            if (ex.State == ExpeditionState.Empty) continue;

            // Watchlist #8: if ally target fell mid-diplomacy mission -> 50% refund & clean cancel
            if (ex.MissionId is ExpeditionId.EXP_05_FrontierGoodwillEnvoy or ExpeditionId.EXP_06_LobbyCouncilVote &&
                ex.TargetId < EconomyAndBuildSystem.MaxTeams &&
                world.Economy.GetTeam(ex.TargetId).Defeated)
            {
                RefundAndReturnExpedition(world, ref ex, 0.50f);
                continue;
            }

            if (ex.State == ExpeditionState.MarchingOut)
            {
                if (ex.ExitTimeoutTicks > 30) ex.ExitTimeoutTicks -= 30;
                else TransitionExpeditionOffMap(world, ref ex);
                continue;
            }

            if (ex.State == ExpeditionState.OffMap)
            {
                if (ex.RemainingTicks > 30)
                {
                    ex.RemainingTicks -= 30;
                    continue;
                }
                ResolveExpeditionArrival(world, i, ref ex, tick);
                continue;
            }

            if (ex.State == ExpeditionState.AmbushActive)
            {
                if (ex.AmbushGraceTicks > 30)
                {
                    ex.AmbushGraceTicks -= 30;
                    continue;
                }
                // Rescue window expired -> Commander returns Wounded (never deleted!)
                ReturnCommanderWounded(world, ref ex, 180f);
                ex.State = ExpeditionState.Empty;
            }
        }
    }

    private unsafe void TransitionExpeditionOffMap(SimWorld world, ref ExpeditionSlot ex)
    {
        ex.State = ExpeditionState.OffMap;
        UnitStore us = world.Store;
        for (int k = 0; k < ex.EscortUnitCount; k++)
        {
            int u = ex.EscortUnitSlots[k];
            uint g = ex.EscortUnitGens[k];
            if (us.IsAlive(new UnitHandle(u, g)))
            {
                us.Flags[u] |= UnitFlags.CarriedInTransport;
                us.Order[u] = OrderType.Stop;
            }
        }
    }

    private unsafe void ResolveExpeditionArrival(SimWorld world, int slotIdx, ref ExpeditionSlot ex, long tick)
    {
        // Re-materialize escort near Academy (or nearest surviving Settlement if Academy fell)
        float retX = TeamStates[ex.OwnerTeamId].AcademyBuildingSlot >= 0 ? TeamStates[ex.OwnerTeamId].AcademyX : ex.AnchorX;
        float retY = TeamStates[ex.OwnerTeamId].AcademyBuildingSlot >= 0 ? TeamStates[ex.OwnerTeamId].AcademyY : ex.AnchorY;
        var ss = world.Colony.Settlements;
        if (TeamStates[ex.OwnerTeamId].AcademyBuildingSlot < 0)
        {
            for (int s = 0; s < ss.SettlementCount; s++)
            {
                if (ss.Active[s] && ss.OwnerTeam[s] == ex.OwnerTeamId)
                {
                    retX = ss.PosX[s];
                    retY = ss.PosY[s] + 40f;
                    break;
                }
            }
        }

        RestoreEscortUnits(world, ref ex, retX, retY);

        uint roll = Hash(ex.MissionSeed, (uint)tick, ex.CommanderId);
        float roll01 = (roll % 10000u) / 10000f;
        bool success = roll01 <= ex.SuccessChance;

        if (success)
        {
            ApplyExpeditionSuccessReward(world, ref ex, tick);
            CommanderStore cs = world.Commanders.Store;
            if (ex.CommanderId < cs.CommanderCount && cs.Commanders[ex.CommanderId].Active != 0)
            {
                cs.Commanders[ex.CommanderId].RoleMode = cs.Commanders[ex.CommanderId].AssignedSettlementId >= 0
                    ? CommanderRoleMode.Governor
                    : CommanderRoleMode.Field;
                world.Commanders.AddCommanderXp(ex.CommanderId, 160f);
            }
            PushDispatch(PendingAcademyDispatchKind.ExpeditionReturned, ex.OwnerTeamId, (short)slotIdx, (byte)ex.MissionId, retX, retY);
            ex.State = ExpeditionState.Empty;
            return;
        }

        // Failure: Tier 3-4 has 45% chance to trigger Ambush Rescue (DSP_51, 240s)
        ref readonly var spec = ref AcademyCatalogs.GetExpedition(ex.MissionId);
        bool triggerAmbush = spec.Tier >= 3 && ((roll >> 16) % 100u) < 45u;
        if (triggerAmbush)
        {
            ex.State = ExpeditionState.AmbushActive;
            ex.AmbushGraceTicks = 7200; // 240s
            ex.AnchorX = Math.Clamp(retX + 180f, 64f, (world.CurrentMap?.WorldWidth ?? 1280f) - 64f);
            ex.AnchorY = retY;
            PushDispatch(PendingAcademyDispatchKind.ExpeditionAmbushed, ex.OwnerTeamId, (short)slotIdx, (byte)ex.MissionId, ex.AnchorX, ex.AnchorY);
            return;
        }

        // Standard fair failure: 35% consolation materials, Commander Wounded 180s (never deleted)
        world.Economy.GetTeam(ex.OwnerTeamId).Credits += spec.CrownCost * 0.35f;
        ReturnCommanderWounded(world, ref ex, 180f);
        PushDispatch(PendingAcademyDispatchKind.ExpeditionReturned, ex.OwnerTeamId, (short)slotIdx, (byte)ex.MissionId, retX, retY);
        ex.State = ExpeditionState.Empty;
    }

    public unsafe bool TryClaimAmbushRescue(SimWorld world, int slotIdx)
    {
        if ((uint)slotIdx >= MaxExpeditions) return false;
        ref var ex = ref Expeditions[slotIdx];
        if (ex.State != ExpeditionState.AmbushActive) return false;

        ApplyExpeditionSuccessReward(world, ref ex, world.TickNumber);
        CommanderStore cs = world.Commanders.Store;
        if (ex.CommanderId < cs.CommanderCount && cs.Commanders[ex.CommanderId].Active != 0)
        {
            ref var c = ref cs.Commanders[ex.CommanderId];
            c.RoleMode = c.AssignedSettlementId >= 0 ? CommanderRoleMode.Governor : CommanderRoleMode.Field;
            c.Loyalty = MathF.Min(100f, c.Loyalty + 15f);
            c.EpithetId = OfficerEpithetId.OFC_T05_RoadGuardian;
        }
        ex.State = ExpeditionState.Empty;
        return true;
    }

    private void ApplyExpeditionSuccessReward(SimWorld world, ref ExpeditionSlot ex, long tick)
    {
        int teamId = ex.OwnerTeamId;
        ref var ts = ref TeamStates[teamId];
        uint dayIndex = (uint)(tick / 21600);
        TeamState eco = world.Economy.GetTeam(teamId);
        int sid = world.Colony.Settlements.FindNearestSettlement(teamId, ex.AnchorX, ex.AnchorY);

        switch (ex.MissionId)
        {
            case ExpeditionId.EXP_01_ProbeAncientVault:
                if (world.Dungeons.VaultPoiCount > 0)
                    world.Dungeons.VaultPois[0].FirstClearMask |= (1u << Math.Min(31, teamId));
                break;
            case ExpeditionId.EXP_02_TrackRareBeastNest:
                // Watchlist #1: EggPity bonus max 1 per 10 days
                if (ts.LastEggPityExpCycleDay == 0 || dayIndex >= ts.LastEggPityExpCycleDay + 10)
                {
                    ts.LastEggPityExpCycleDay = dayIndex == 0 ? 1 : dayIndex;
                    byte curPity = world.Ecology.TeamLoot[teamId].GetPity(0);
                    world.Ecology.TeamLoot[teamId].SetPity(0, (byte)Math.Min(100, curPity + 10));
                }
                break;
            case ExpeditionId.EXP_04_ExploreExoticBiome:
                eco.Credits += 120.0;
                world.Trade.GetSlot(0, CommodityKind.Exotic).RegionalStock += 8f;
                break;
            case ExpeditionId.EXP_09_BurnHiveOutposts:
                if (sid >= 0) world.Colony.Settlements.StockAlloy[sid] += 140f;
                break;
            case ExpeditionId.EXP_10_RescueDistantRefugees:
                if (sid >= 0)
                {
                    world.Colony.Settlements.StockRations[sid] += 120f;
                    world.Colony.Settlements.Loyalty[sid] = MathF.Min(100f, world.Colony.Settlements.Loyalty[sid] + 8f);
                }
                break;
            case ExpeditionId.EXP_12_SalvageAncientBattlefield:
                if (sid >= 0)
                {
                    world.Colony.Settlements.StockAlloy[sid] += 280f;
                    world.Colony.Settlements.StockFuel[sid] += 100f;
                }
                // Watchlist #1: Relic Shards strictly capped <= 1 per 10-day cycle (25..40 Shards)
                if (ts.LastShardExpCycleDay == 0 || dayIndex >= ts.LastShardExpCycleDay + 10)
                {
                    ts.LastShardExpCycleDay = dayIndex == 0 ? 1 : dayIndex;
                    int shards = 25 + (int)(Hash(ex.MissionSeed, (uint)tick, 12u) % 16u);
                    world.Ecology.TeamLoot[teamId].RelicShards += shards;
                }
                break;
            case ExpeditionId.EXP_13_EscortWinterGranary:
                eco.Credits += 220.0;
                if (sid >= 0) world.Colony.Settlements.StockRations[sid] += 150f;
                world.Trade.AddStanding(teamId, TradeGuildId.GoldenGranary, 35);
                break;
            case ExpeditionId.EXP_14_GuardRuneforgeVein:
                world.Trade.AddStanding(teamId, TradeGuildId.RuneforgeSyndicate, 40);
                break;
            case ExpeditionId.EXP_16_EscortVelvetLedger:
                eco.Credits += 450.0;
                world.Trade.AddStanding(teamId, TradeGuildId.VelvetLedger, 45);
                world.Dungeons.VaultKeys[teamId]++;
                break;
            default:
                eco.Credits += 140.0;
                break;
        }
    }

    private unsafe void RefundAndReturnExpedition(SimWorld world, ref ExpeditionSlot ex, float ratio)
    {
        ref readonly var spec = ref AcademyCatalogs.GetExpedition(ex.MissionId);
        world.Economy.GetTeam(ex.OwnerTeamId).Credits += spec.CrownCost * ratio;
        RestoreEscortUnits(world, ref ex, TeamStates[ex.OwnerTeamId].AcademyX, TeamStates[ex.OwnerTeamId].AcademyY);
        CommanderStore cs = world.Commanders.Store;
        if (ex.CommanderId < cs.CommanderCount && cs.Commanders[ex.CommanderId].Active != 0)
            cs.Commanders[ex.CommanderId].RoleMode = cs.Commanders[ex.CommanderId].AssignedSettlementId >= 0
                ? CommanderRoleMode.Governor : CommanderRoleMode.Field;
        ex.State = ExpeditionState.Empty;
    }

    private unsafe void RestoreEscortUnits(SimWorld world, ref ExpeditionSlot ex, float x, float y)
    {
        UnitStore us = world.Store;
        for (int k = 0; k < ex.EscortUnitCount; k++)
        {
            int u = ex.EscortUnitSlots[k];
            uint g = ex.EscortUnitGens[k];
            if (us.IsAlive(new UnitHandle(u, g)))
            {
                us.Flags[u] &= ~UnitFlags.CarriedInTransport;
                us.PosX[u] = x + ((k & 3) - 1.5f) * 18f;
                us.PosY[u] = y + 36f + (k >> 2) * 18f;
            }
        }
    }

    private void ReturnCommanderWounded(SimWorld world, ref ExpeditionSlot ex, float sec)
    {
        CommanderStore cs = world.Commanders.Store;
        if (ex.CommanderId < cs.CommanderCount && cs.Commanders[ex.CommanderId].Active != 0)
        {
            ref var c = ref cs.Commanders[ex.CommanderId];
            c.RoleMode = CommanderRoleMode.Wounded;
            c.WoundedTimerSec = sec;
        }
    }

    public unsafe void ExportState(BinaryWriter bw, System.Collections.Generic.Dictionary<int, int>? slotToIdx = null)
    {
        bw.Write(MatchSeed);
        for (int t = 0; t < MaxTeams; t++)
        {
            ref readonly var st = ref TeamStates[t];
            int acadIdx = st.AcademyBuildingSlot;
            if (acadIdx >= 0 && slotToIdx != null)
                acadIdx = slotToIdx.TryGetValue(acadIdx, out int mapped) ? mapped : -1;
            bw.Write(acadIdx);
            bw.Write(st.AcademyX);
            bw.Write(st.AcademyY);
            bw.Write(st.LastCommissionTickHi);
            bw.Write(st.ActiveFieldOfficerCount);
            bw.Write(st.ElderCount);
            bw.Write(st.AcademyXpBank);
            bw.Write(st.LastShardExpCycleDay);
            bw.Write(st.LastEggPityExpCycleDay);
            bw.Write(st.Mentors[0]); bw.Write(st.Mentors[1]);
            bw.Write(st.Proteges[0]); bw.Write(st.Proteges[1]);
            bw.Write(st.MentorTicksLeft[0]); bw.Write(st.MentorTicksLeft[1]);
            for (int k = 0; k < 6; k++) bw.Write(st.OfferedExpIds[k]);
            bw.Write(st.LastBoardRefreshTick);
            bw.Write(st.DismissLockoutTicks);
            bw.Write(st.PendingCommissionSlot);
            bw.Write(st.PendingCommissionOrigin);
            bw.Write(st.PendingCommissionTicksLeft);
        }
        for (int i = 0; i < MaxExpeditions; i++)
        {
            ref readonly var ex = ref Expeditions[i];
            bw.Write((byte)ex.State);
            bw.Write(ex.OwnerTeamId);
            bw.Write((byte)ex.MissionId);
            bw.Write(ex.CommanderId);
            bw.Write(ex.TargetId);
            bw.Write(ex.EscortSupply);
            bw.Write(ex.EscortUnitCount);
            for (int k = 0; k < 12; k++)
            {
                int es = ex.EscortUnitSlots[k];
                int outIdx = (k < ex.EscortUnitCount && slotToIdx != null && slotToIdx.TryGetValue(es, out int mIdx)) ? mIdx : (k < ex.EscortUnitCount ? es : -1);
                bw.Write(outIdx);
            }
            bw.Write(ex.MissionSeed);
            bw.Write(ex.RemainingTicks);
            bw.Write(ex.ExitTimeoutTicks);
            bw.Write(ex.AmbushGraceTicks);
            bw.Write(ex.SuccessChance);
            bw.Write(ex.AnchorX);
            bw.Write(ex.AnchorY);
        }
    }

    public unsafe void ImportState(BinaryReader br, UnitHandle[]? spawnedHandles = null)
    {
        Reset(br.ReadInt32());
        for (int t = 0; t < MaxTeams; t++)
        {
            ref var st = ref TeamStates[t];
            int acadIdx = br.ReadInt32();
            if (spawnedHandles != null)
                st.AcademyBuildingSlot = ((uint)acadIdx < (uint)spawnedHandles.Length && spawnedHandles[acadIdx].IsValid)
                    ? spawnedHandles[acadIdx].Index : -1;
            else
                st.AcademyBuildingSlot = acadIdx;
            st.AcademyX = br.ReadSingle();
            st.AcademyY = br.ReadSingle();
            st.LastCommissionTickHi = br.ReadUInt16();
            st.ActiveFieldOfficerCount = br.ReadByte();
            st.ElderCount = br.ReadByte();
            st.AcademyXpBank = br.ReadUInt32();
            st.LastShardExpCycleDay = br.ReadUInt32();
            st.LastEggPityExpCycleDay = br.ReadUInt32();
            st.Mentors[0] = br.ReadByte(); st.Mentors[1] = br.ReadByte();
            st.Proteges[0] = br.ReadByte(); st.Proteges[1] = br.ReadByte();
            st.MentorTicksLeft[0] = br.ReadUInt16(); st.MentorTicksLeft[1] = br.ReadUInt16();
            for (int k = 0; k < 6; k++) st.OfferedExpIds[k] = br.ReadByte();
            st.LastBoardRefreshTick = br.ReadUInt32();
            st.DismissLockoutTicks = br.ReadUInt16();
            st.PendingCommissionSlot = br.ReadByte();
            st.PendingCommissionOrigin = br.ReadByte();
            st.PendingCommissionTicksLeft = br.ReadUInt32();
        }
        for (int i = 0; i < MaxExpeditions; i++)
        {
            ref var ex = ref Expeditions[i];
            ex.State = (ExpeditionState)br.ReadByte();
            ex.OwnerTeamId = br.ReadByte();
            ex.MissionId = (ExpeditionId)br.ReadByte();
            ex.CommanderId = br.ReadByte();
            ex.TargetId = br.ReadUInt16();
            ex.EscortSupply = br.ReadUInt16();
            ex.EscortUnitCount = br.ReadByte();
            for (int k = 0; k < 12; k++)
            {
                int savedEsc = br.ReadInt32();
                if (spawnedHandles != null && (uint)savedEsc < (uint)spawnedHandles.Length && spawnedHandles[savedEsc].IsValid)
                {
                    ex.EscortUnitSlots[k] = (ushort)spawnedHandles[savedEsc].Index;
                    ex.EscortUnitGens[k] = spawnedHandles[savedEsc].Generation;
                }
                else
                {
                    ex.EscortUnitSlots[k] = savedEsc >= 0 ? (ushort)savedEsc : (ushort)0;
                    ex.EscortUnitGens[k] = 0;
                }
            }
            ex.MissionSeed = br.ReadUInt32();
            ex.RemainingTicks = br.ReadUInt32();
            ex.ExitTimeoutTicks = br.ReadUInt16();
            ex.AmbushGraceTicks = br.ReadUInt16();
            ex.SuccessChance = br.ReadSingle();
            ex.AnchorX = br.ReadSingle();
            ex.AnchorY = br.ReadSingle();
        }
    }
}
