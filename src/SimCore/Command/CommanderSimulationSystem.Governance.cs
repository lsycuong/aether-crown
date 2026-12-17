using System;
using AetherCrown.SimCore.Colony;
using AetherCrown.UI;

namespace AetherCrown.SimCore.Command;

public sealed partial class CommanderSimulationSystem
{
    public void ApplyManualLock(UnitStore store, ReadOnlySpan<int> slots)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
            store.ControlLockFlags[s] |= (uint)ControlLockFlags.ManualLock;
        }
    }

    public int ReleaseManualLock(SimWorld world, ReadOnlySpan<int> slots)
    {
        UnitStore store = world.Store;
        int released = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
            if ((store.ControlLockFlags[s] & (uint)ControlLockFlags.ManualLock) != 0)
            {
                store.ControlLockFlags[s] &= ~(uint)ControlLockFlags.ManualLock;
                released++;
            }
        }
        if (released > 0)
            PushDispatch(PendingCommandDispatchKind.ManualLockReleased, -1, (short)released, 0f, 0f);
        return released;
    }

    public int ReleaseManualLockSelectedOrAll(SimWorld world, int teamId)
    {
        UnitStore store = world.Store;
        int releasedSelected = 0;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId || (store.Flags[s] & UnitFlags.Selected) == 0) continue;
            if ((store.ControlLockFlags[s] & (uint)ControlLockFlags.ManualLock) != 0)
            {
                store.ControlLockFlags[s] &= ~(uint)ControlLockFlags.ManualLock;
                releasedSelected++;
            }
        }
        if (releasedSelected > 0) return releasedSelected;

        int releasedAll = 0;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId) continue;
            if ((store.ControlLockFlags[s] & (uint)ControlLockFlags.ManualLock) != 0)
            {
                store.ControlLockFlags[s] &= ~(uint)ControlLockFlags.ManualLock;
                releasedAll++;
            }
        }
        return releasedAll;
    }

    public int AssignUnitsToCommander(SimWorld world, ReadOnlySpan<int> slots, int cmdId)
    {
        if ((uint)cmdId >= (uint)Store.CommanderCount || Store.Commanders[cmdId].Active == 0)
            return 0;

        UnitStore store = world.Store;
        byte cmdTeam = Store.Commanders[cmdId].TeamId;
        int count = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
            if ((store.Flags[s] & UnitFlags.Building) != 0) continue;
            if (store.TeamId[s] != cmdTeam) continue;

            store.SquadCaptainId[s] = (ushort)cmdId;
            store.ControlLockFlags[s] |= (uint)ControlLockFlags.CaptainControlled;
            count++;
        }
        return count;
    }

    public bool SetCommanderStandingOrder(int cmdId, StandingOrderStance stance, StandingOrderFlags toggles)
    {
        if ((uint)cmdId >= (uint)Store.CommanderCount || Store.Commanders[cmdId].Active == 0)
            return false;
        Store.Commanders[cmdId].PrimaryStance = stance;
        Store.Commanders[cmdId].AutoToggles = toggles;
        return true;
    }

    public bool AssignGovernor(SimWorld world, int cmdId, int settlementId)
    {
        if ((uint)cmdId >= (uint)Store.CommanderCount || Store.Commanders[cmdId].Active == 0) return false;
        var ss = world.Colony.Settlements;
        if ((uint)settlementId >= SettlementStore.MaxSettlements || !ss.Active[settlementId]) return false;

        ref var c = ref Store.Commanders[cmdId];
        c.AssignedSettlementId = (short)settlementId;
        c.RoleMode = CommanderRoleMode.Governor;
        c.Tier = CommandTier.Governor;
        c.PatrolX = ss.PosX[settlementId];
        c.PatrolY = ss.PosY[settlementId];
        c.PatrolRadius = 420f;
        c.AutoToggles |= StandingOrderFlags.CivicCare | StandingOrderFlags.AutoUpkeep;
        world.Empire.OnNativeGovernorAssigned(world, settlementId, cmdId);
        return true;
    }

    public bool IssueOrderedRetreatUnits(SimWorld world, int teamId, ReadOnlySpan<int> selectedSlots)
    {
        var ss = world.Colony.Settlements;
        float rx = 0f, ry = 0f;
        bool hasHome = false;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == teamId)
            {
                rx = ss.PosX[sid];
                ry = ss.PosY[sid] + 38f;
                hasHome = true;
                break;
            }
        }
        if (!hasHome || selectedSlots.Length == 0) return false;
        world.IssueMoveOrder(selectedSlots, rx, ry);
        return true;
    }

    public int CommissionOfficerFromUnit(SimWorld world, int unitSlot, bool bypassLv5ForSandbox = false)
    {
        UnitStore store = world.Store;
        if ((uint)unitSlot >= UnitStore.Capacity || (store.Flags[unitSlot] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active)
            return -1;
        if ((store.Flags[unitSlot] & UnitFlags.Building) != 0) return -1;
        if ((store.CustomFlags[unitSlot] & UnitStore.CustomFlagCommander) != 0) return -1;
        if (!bypassLv5ForSandbox && store.VeterancyRank[unitSlot] < 5) return -1;

        int teamId = store.TeamId[unitSlot];
        int maxOff = world.Economy.GetTeam(teamId).IsAi ? 6 : MaxFieldOfficersPerTeam;
        if (CountTeamFieldOfficers(teamId) >= maxOff) return -1;
        if (!bypassLv5ForSandbox && world.Academy.TeamStates[teamId].DismissLockoutTicks > 0) return -1;
        if (!bypassLv5ForSandbox && SimTimeSec - _teamLastCommissionSec[teamId] < 180f && _teamLastCommissionSec[teamId] > 0f)
            return -1;

        _teamLastCommissionSec[teamId] = SimTimeSec;
        store.CustomFlags[unitSlot] |= UnitStore.CustomFlagCommander;
        float maxHp = MathF.Max(420f, store.MaxHp[unitSlot] * 1.4f);
        store.MaxHp[unitSlot] = maxHp;
        store.Hp[unitSlot] = maxHp;

        uint pSeed = AcademyAndExpeditionSystem.Hash((uint)world.MatchSeed, (uint)(Store.CommanderCount + 1), (uint)world.TickNumber);
        OfficerOriginId origin = (OfficerOriginId)(1 + (pSeed % 6));
        OfficerEpithetId epithet = (OfficerEpithetId)(1 + ((pSeed >> 8) % 12));

        var slot = new CommanderSlot
        {
            Active = 1,
            TeamId = (byte)teamId,
            Archetype = CommanderArchetype.FieldOfficer,
            Race = CommanderRace.Human,
            RoleMode = CommanderRoleMode.Field,
            Tier = CommandTier.Captain,
            IsFieldOfficer = 1,
            Level = 1,
            StarRank = 1,
            Dir5 = 4,
            UnitSlot = (short)unitSlot,
            UnitGen = store.Gen[unitSlot],
            AssignedSettlementId = -1,
            CorpsId = store.CorpsId[unitSlot] != 0xFFFF ? (short)store.CorpsId[unitSlot] : (short)-1,
            PrimaryStance = StandingOrderStance.SectorSweep,
            AutoToggles = StandingOrderFlags.AutoUpkeep,
            PosX = store.PosX[unitSlot],
            PosY = store.PosY[unitSlot],
            Hp = maxHp,
            MaxHp = maxHp,
            Energy = 50f,
            Loyalty = 85f,
            BudgetCapRatio = 0.25f,
            PatrolX = store.PosX[unitSlot],
            PatrolY = store.PosY[unitSlot],
            PatrolRadius = 360f,
            OriginKind = 1,
            AcademyOriginId = origin,
            EpithetId = epithet,
            MentorCommanderId = -1,
            PortraitSeed = pSeed,
            AgeYears = (byte)(22 + (pSeed % 12))
        };

        int cmdId = Store.AddCommander(in slot);
        if (cmdId >= 0)
        {
            // Preserve 100% of unit's actor profile when promoted to Field Officer
            ref var unitProfile = ref world.Actors.UnitProfiles[unitSlot];
            if (unitProfile.Enabled == 0)
                Actors.ActorProgressionSystem.InitUnit(world.Actors, store, unitSlot, world.Registry?.GetUnitById(store.TypeId[unitSlot]), world.MatchSeed, world.TickNumber);
            unitProfile.Flags |= (byte)Actors.ActorProfileFlags.IsOfficer;
            Actors.ActorProgressionSystem.AutoAllocateSkills(world.Actors.Catalog, ref unitProfile, unchecked((int)pSeed));
            Actors.ActorProgressionSystem.RecomputeStats(ref unitProfile, out _);

            if (world.Academy.TeamStates[teamId].AcademyXpBank > 0)
            {
                uint grant = Math.Min(2500u, world.Academy.TeamStates[teamId].AcademyXpBank);
                world.Academy.TeamStates[teamId].AcademyXpBank -= grant;
                AddCommanderXp(cmdId, grant);
            }
            world.Combat.RecentSounds.Add(new SoundEvent("officer_promote_fanfare", slot.PosX, slot.PosY));
            PushDispatch(PendingCommandDispatchKind.OfficerPromoted, (short)cmdId, (short)unitSlot, slot.PosX, slot.PosY);
        }
        return cmdId;
    }

    public int CommissionOfficerFromCitizen(SimWorld world, int citizenIndex)
    {
        var col = world.Colony;
        if ((uint)citizenIndex >= (uint)col.VisualCitizenCount) return -1;
        ref var cit = ref col.Citizens[citizenIndex];
        if (cit.Alive == 0 || cit.AgeGroup == CitizenAgeGroup.Child) return -1;
        if (CountTeamFieldOfficers(cit.TeamId) >= MaxFieldOfficersPerTeam) return -1;

        int sid = cit.HomeSettlementId;
        Actors.ActorProfileData preservedProfile = cit.Profile;
        int cmdId = SpawnHeroCommander(world, cit.TeamId, CommanderArchetype.FieldOfficer, cit.PosX, cit.PosY, createCorps: false);
        if (cmdId < 0) return -1;

        ref var c = ref Store.Commanders[cmdId];
        c.IsFieldOfficer = 1;
        c.OriginKind = 2; // Civic Artisan
        c.Tier = CommandTier.Foreman;
        uint pSeed = AcademyAndExpeditionSystem.Hash((uint)world.MatchSeed, (uint)citizenIndex, (uint)world.TickNumber);
        c.AcademyOriginId = (OfficerOriginId)(7 + ((int)cit.JobId % 6));
        c.EpithetId = OfficerEpithetId.OFC_T07_IronAnvil;
        c.MentorCommanderId = -1;
        c.PortraitSeed = pSeed;
        c.AgeYears = cit.AgeYears;
        if (preservedProfile.Enabled != 0 && (uint)c.UnitSlot < UnitStore.Capacity)
        {
            // Preserve 100% of Citizen's identity, gender, class, level, XP, skills, gear, mount & pet
            preservedProfile.Flags = (byte)((preservedProfile.Flags & ~(byte)Actors.ActorProfileFlags.IsCitizen) | (byte)Actors.ActorProfileFlags.IsOfficer);
            world.Actors.UnitProfiles[c.UnitSlot] = preservedProfile;
            Actors.ActorProgressionSystem.AutoAllocateSkills(world.Actors.Catalog, ref world.Actors.UnitProfiles[c.UnitSlot], unchecked((int)pSeed));
            Actors.ActorProgressionSystem.RecomputeStats(ref world.Actors.UnitProfiles[c.UnitSlot], out _);
        }
        if (sid >= 0 && sid < SettlementStore.MaxSettlements && col.Settlements.Active[sid])
            AssignGovernor(world, cmdId, sid);

        cit.Alive = 0;
        col.SyncCohortStatsForSettlement(sid);
        world.Combat.RecentSounds.Add(new SoundEvent("officer_promote_fanfare", c.PosX, c.PosY));
        PushDispatch(PendingCommandDispatchKind.OfficerPromoted, (short)cmdId, (short)sid, c.PosX, c.PosY);
        return cmdId;
    }

    private int CountTeamFieldOfficers(int teamId)
    {
        int count = 0;
        for (int i = 0; i < Store.CommanderCount; i++)
        {
            ref readonly var c = ref Store.Commanders[i];
            if (c.Active != 0 && c.TeamId == teamId && c.IsFieldOfficer != 0)
                count++;
        }
        return count;
    }

    private void StepGovernorsAndMarshals(SimWorld world)
    {
        var ss = world.Colony.Settlements;
        for (int i = 0; i < Store.CommanderCount; i++)
        {
            ref var c = ref Store.Commanders[i];
            if (c.Active == 0 || c.RoleMode is CommanderRoleMode.Wounded or CommanderRoleMode.OnStrike) continue;

            if (c.RoleMode == CommanderRoleMode.Governor && c.AssignedSettlementId >= 0 && c.AssignedSettlementId < ss.SettlementCount)
            {
                int sid = c.AssignedSettlementId;
                if (!ss.Active[sid]) continue;

                // Governor Administration: +Prosperity & +Loyalty, plus Governance XP (60% rate)
                float adminBoost = 0.04f + c.Level * 0.004f;
                ss.Prosperity[sid] = MathF.Min(100f, ss.Prosperity[sid] + adminBoost);
                ss.Loyalty[sid] = MathF.Min(100f, ss.Loyalty[sid] + adminBoost * 0.8f);
                AddCommanderXp(i, 4.5f);

                // Civic Care (PHASE_03 §3.1 + PHASE_24): prevent Famine / Low Mood / Strikes automatically
                if ((c.AutoToggles & StandingOrderFlags.CivicCare) != 0)
                {
                    TeamState team = world.Economy.GetTeam(c.TeamId);
                    if (ss.StockRations[sid] < 18f && team.Credits >= 50.0)
                    {
                        if (world.Colony.TryPumpEmergencyRations(world, sid))
                            PushDispatch(PendingCommandDispatchKind.GovernorCareTriggered, (short)i, (short)sid, ss.PosX[sid], ss.PosY[sid]);
                    }
                    if (ss.Cohorts[sid].AvgMood < 40 && ss.FestivalCooldownSec[sid] <= 0f && ss.StockRations[sid] >= 60f && team.Credits >= 80.0)
                    {
                        world.Colony.TryHoldFestival(world, sid);
                    }
                }
            }

            // 3-Tier Lock Hierarchy: Only move Commander-assigned units that do NOT have ManualLock set
            StepCommanderStandingOrder(world, i, ref c);
        }
    }

    private void StepCommanderStandingOrder(SimWorld world, int cmdId, ref CommanderSlot cmd)
    {
        UnitStore store = world.Store;
        int myAlly = world.Economy.GetTeam(cmd.TeamId).Alliance;
        float anchorX = cmd.AssignedSettlementId >= 0 ? world.Colony.Settlements.PosX[cmd.AssignedSettlementId] : cmd.PosX;
        float anchorY = cmd.AssignedSettlementId >= 0 ? world.Colony.Settlements.PosY[cmd.AssignedSettlementId] : cmd.PosY;
        float scanRad = cmd.PrimaryStance == StandingOrderStance.IronBastion ? 240f : 420f;

        Span<int> enemies = stackalloc int[16];
        int eCount = world.SpatialGrid.QueryRadius(store, anchorX, anchorY, scanRad, SpatialHashGrid.PlaneGround, enemies);
        int nearestEnemy = -1;
        float bestD2 = scanRad * scanRad;
        for (int i = 0; i < eCount; i++)
        {
            int e = enemies[i];
            if ((store.Flags[e] & UnitFlags.Dead) != 0) continue;
            if (world.Economy.GetTeam(store.TeamId[e]).Alliance == myAlly) continue;
            float dx = store.PosX[e] - anchorX;
            float dy = store.PosY[e] - anchorY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                nearestEnemy = e;
            }
        }

        if (nearestEnemy < 0) return;

        // Gather idle Commander-assigned units that are NOT ManualLocked (Watchlist #15)
        Span<int> movers = stackalloc int[64];
        int mCount = 0;
        for (int i = 0; i < store.ActiveCount && mCount < movers.Length; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.SquadCaptainId[s] != cmdId) continue;
            if ((store.Flags[s] & UnitFlags.Building) != 0) continue;
            if ((store.ControlLockFlags[s] & (uint)ControlLockFlags.ManualLock) != 0) continue;
            if (store.Order[s] != OrderType.None) continue;
            movers[mCount++] = s;
        }
        if (mCount > 0)
            world.IssueAttackMoveOrder(movers[..mCount], store.PosX[nearestEnemy], store.PosY[nearestEnemy]);
    }

    public void SyncToUiSnapshot(UiViewStateSnapshot snap, int playerTeamId)
    {
        _ = snap;
        _ = playerTeamId;
    }
}
