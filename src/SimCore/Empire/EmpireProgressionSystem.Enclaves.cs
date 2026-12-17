using System;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Empire;

public sealed partial class EmpireProgressionSystem
{
    public const ushort PolicyOverrideCdTicks = 180 * 30;
    public const ushort DoctrineCdTicks = 300 * 30;
    public const ushort UnityFestivalCdTicks = 480 * 30;
    public const uint NativeGovHarmonyCdTicks = 600 * 30; // Anti-exploit CD (PHASE_26 §5.2)

    public void SeedSettlementDemographics(SimWorld world, int sid, byte dominantRace, int totalPop, int minorRace = -1, float minorRatio = 0.30f)
    {
        var ss = world.Colony.Settlements;
        if ((uint)sid >= SettlementStore.MaxSettlements || !ss.Active[sid]) return;

        ref var ch = ref ss.Cohorts[sid];
        if (minorRace >= 0 && minorRace <= 3 && minorRace != dominantRace)
        {
            ushort minorPop = (ushort)Math.Max(1, (int)MathF.Round(totalPop * Math.Clamp(minorRatio, 0.05f, 0.90f)));
            ushort domPop = (ushort)Math.Max(1, totalPop - minorPop);
            ch.SetRacePop(dominantRace, domPop);
            ch.SetRacePop(minorRace, minorPop);
            ch.SetRaceHarmony(dominantRace, 100);
            ch.SetRaceHarmony(minorRace, EmpireCatalogs.AffinityBase[dominantRace, minorRace]);
        }
        else
        {
            ch.SetRacePop(dominantRace, (ushort)Math.Max(1, totalPop));
            ch.SetRaceHarmony(dominantRace, 100);
        }

        byte teamId = ss.OwnerTeam[sid];
        if (minorRace >= 0 && minorRace <= 3 && minorRace != dominantRace &&
            (Multiracial[teamId].FirstRaceAlertMask & (1 << minorRace)) == 0)
        {
            Multiracial[teamId].FirstRaceAlertMask |= (byte)(1 << minorRace);
            PushDispatch(PendingEmpireDispatchKind.RaceJoined, teamId, (short)sid, ss.PosX[sid], ss.PosY[sid], (byte)minorRace);
        }
    }

    public void AddRaceHarmony(SimWorld world, int teamId, int raceId, int delta)
    {
        if ((uint)teamId >= MaxTeams || (uint)raceId >= 4) return;
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            byte cur = ss.Cohorts[sid].GetRaceHarmony(raceId);
            ss.Cohorts[sid].SetRaceHarmony(raceId, (byte)Math.Clamp(cur + delta, 0, 100));
        }
    }

    public bool SetImperialRaceLaw(int teamId, ImperialRaceLaw law)
    {
        if ((uint)teamId >= MaxTeams) return false;
        Multiracial[teamId].ImperialLaw = law;
        return true;
    }

    public bool SetPerRacePolicy(SimWorld world, int teamId, int raceId, RacePolicyMode mode)
    {
        if ((uint)teamId >= MaxTeams || (uint)raceId >= 4) return false;
        ref var mr = ref Multiracial[teamId];
        if (mr.ImperialLaw != ImperialRaceLaw.IntegrationLaw18 && !world.InstantBuildEnabled) return false;
        if (mr.GetPolicyCd(raceId) > 0 && !world.InstantBuildEnabled) return false;

        mr.SetRacePolicy(raceId, mode);
        mr.SetPolicyCd(raceId, PolicyOverrideCdTicks);
        return true;
    }

    public RacePolicyMode GetEffectiveRacePolicy(int teamId, int raceId)
    {
        ref readonly var mr = ref Multiracial[teamId];
        var over = mr.GetRacePolicy(raceId);
        if (mr.ImperialLaw == ImperialRaceLaw.IntegrationLaw18 && over != RacePolicyMode.FollowImperialLaw)
            return over;
        return mr.ImperialLaw switch
        {
            ImperialRaceLaw.IntegrationLaw18 => RacePolicyMode.Integration,
            ImperialRaceLaw.AssimilationLaw20 => RacePolicyMode.Assimilation,
            _ => RacePolicyMode.Autonomy
        };
    }

    public bool TryBuildEnclave(SimWorld world, int sid, int raceId)
    {
        var ss = world.Colony.Settlements;
        if ((uint)sid >= SettlementStore.MaxSettlements || !ss.Active[sid] || (uint)raceId >= 4) return false;

        byte teamId = ss.OwnerTeam[sid];
        if (ss.Tier[sid] < SettlementTier.MarketTownT2 && !world.InstantBuildEnabled) return false;

        ref var ch = ref ss.Cohorts[sid];
        int popR = ch.GetRacePop(raceId);
        int tot = Math.Max(1, ch.TotalRacePop);
        if (popR < 20 && (popR / (float)tot) < 0.25f && !world.InstantBuildEnabled) return false;

        if (GetEffectiveRacePolicy(teamId, raceId) != RacePolicyMode.Integration && !world.InstantBuildEnabled)
            return false;

        ColonyBuildingKind bKind = (ColonyBuildingKind)((int)ColonyBuildingKind.EnclaveHuman + raceId);
        if (ss.CountBuildings(sid, bKind) > 0) return false;

        ref readonly var spec = ref EmpireCatalogs.GetEnclaveSpec(raceId);
        float alloyCost = spec.AlloyCost * 0.75f; // LAW_18 -25% build cost
        if (!world.InstantBuildEnabled)
        {
            if (ss.StockAlloy[sid] < alloyCost || world.Economy.GetTeam(teamId).Credits < spec.CrownsCost)
                return false;
            ss.StockAlloy[sid] -= alloyCost;
            world.Economy.GetTeam(teamId).Credits -= spec.CrownsCost;
        }

        float offX = (raceId == 1 ? -72f : (raceId == 2 ? 72f : (raceId == 3 ? 0f : -68f)));
        float offY = (raceId == 3 ? 68f : -48f);
        float wx = ss.PosX[sid] + offX;
        float wy = ss.PosY[sid] + offY;
        int tx = world.CurrentMap != null ? (int)(wx / world.CurrentMap.TileWidth) : ss.TileX[sid];
        int ty = world.CurrentMap != null ? (int)(wy / world.CurrentMap.TileHeight) : ss.TileY[sid];

        if (ss.AddBuilding(sid, bKind, wx, wy, tx, ty) < 0) return false;
        Multiracial[teamId].UnlockedEnclaveMask |= (byte)(1 << raceId);

        // Spawn 2 racial visual citizens around the new enclave so they're visibly animated!
        for (int k = 0; k < 2; k++)
        {
            int ci = world.Colony.SpawnVisualCitizen(teamId, (ushort)sid, (CitizenGender)(k & 1), (byte)(20 + k * 6), wx + k * 14f, wy + 22f, sid * 13 + raceId * 7 + k);
            if (ci >= 0) world.Colony.Citizens[ci].RaceId = (byte)raceId;
        }
        return true;
    }

    public int ComputeMaxAuxSupplyCap(SimWorld world, int teamId)
    {
        int empireCap = Math.Max(40, world.Economy.TeamUnitCap > 0 ? Math.Min(200, world.Economy.TeamUnitCap / 5) : 100);
        // Scale by settlements if standard cap
        var ss = world.Colony.Settlements;
        int settleCap = 0;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
            if (ss.Active[sid] && ss.OwnerTeam[sid] == teamId) settleCap += Math.Max(20, (int)ss.Cohorts[sid].PopCap);
        if (settleCap > 0) empireCap = settleCap;
        return Math.Max(10, (int)MathF.Floor(empireCap * 0.20f)); // Hard 20% Auxiliary Cap (Watchlist #4, #9)
    }

    public int ComputeActiveAuxSupply(SimWorld world, int teamId)
    {
        UnitStore store = world.Store;
        int used = 0;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId || (store.Flags[s] & UnitFlags.Dead) != 0) continue;
            if ((store.CustomFlags[s] & UnitStore.CustomFlagAuxUnit) != 0)
            {
                RwUnitDef? d = world.Registry?.GetUnitById(store.TypeId[s]);
                used += d != null ? Math.Max(1, (int)d.Core.SupplyCost) : 2;
            }
        }
        return used;
    }

    public UnitHandle TryRecruitAuxiliaryUnit(SimWorld world, int sid, int raceId, int unitChoice01)
    {
        var ss = world.Colony.Settlements;
        if ((uint)sid >= SettlementStore.MaxSettlements || !ss.Active[sid] || (uint)raceId >= 4 || world.Registry == null)
            return UnitHandle.Invalid;

        byte teamId = ss.OwnerTeam[sid];
        ColonyBuildingKind bKind = (ColonyBuildingKind)((int)ColonyBuildingKind.EnclaveHuman + raceId);
        if (ss.CountBuildings(sid, bKind) == 0) return UnitHandle.Invalid;

        ref var ch = ref ss.Cohorts[sid];
        if (ch.GetRacePop(raceId) < 10 && !world.InstantBuildEnabled) return UnitHandle.Invalid; // Soft threshold 10 pop
        if (ch.GetRaceHarmony(raceId) < 70 && !world.InstantBuildEnabled) return UnitHandle.Invalid;

        ref readonly var spec = ref EmpireCatalogs.GetEnclaveSpec(raceId);
        string unitName = unitChoice01 == 0 ? spec.AuxUnitA : spec.AuxUnitB;
        byte supCost = unitChoice01 == 0 ? spec.AuxSupplyA : spec.AuxSupplyB;

        // Enforce Empire-wide <= 20% Supply Cap (Watchlist #4)
        int maxAux = ComputeMaxAuxSupplyCap(world, teamId);
        int curAux = ComputeActiveAuxSupply(world, teamId);
        Multiracial[teamId].MaxAuxSupply = (ushort)maxAux;
        Multiracial[teamId].ActiveAuxSupply = (ushort)curAux;

        if (curAux + supCost > maxAux)
            return UnitHandle.Invalid;

        RwUnitDef? def = world.Registry.GetUnit(unitName);
        if (def == null) return UnitHandle.Invalid;

        // Hard lock against T4 Capstones even if misconfigured
        if (def.Core.EraTier >= 4) return UnitHandle.Invalid;

        UnitHandle uh = world.Economy.SpawnFromDef(world, def, ss.PosX[sid] + 36f, ss.PosY[sid] + 36f, teamId, builtInstant: true);
        if (!uh.IsValid) return UnitHandle.Invalid;

        world.Store.CustomFlags[uh.Index] |= UnitStore.CustomFlagAuxUnit;
        Multiracial[teamId].ActiveAuxSupply = (ushort)(curAux + supCost);
        return uh;
    }

    public bool TrySetHybridDoctrine(SimWorld world, int teamId, HybridDoctrineId doc)
    {
        if ((uint)teamId >= MaxTeams) return false;
        ref var mr = ref Multiracial[teamId];
        if (mr.DoctrineCdTicks > 0 && !world.InstantBuildEnabled) return false;
        if (doc != HybridDoctrineId.None && mr.UnlockedEnclaveMask == 0 && !world.InstantBuildEnabled) return false;

        mr.ActiveHybridDoctrine = doc;
        mr.DoctrineCdTicks = DoctrineCdTicks;
        return true;
    }

    public void OnNativeGovernorAssigned(SimWorld world, int sid, int commanderId)
    {
        var ss = world.Colony.Settlements;
        if ((uint)sid >= SettlementStore.MaxSettlements || !ss.Active[sid]) return;
        if ((uint)commanderId >= (uint)world.Commanders.Store.CommanderCount) return;

        ref readonly var cmd = ref world.Commanders.Store.Commanders[commanderId];
        int raceId = (int)cmd.Race;
        if (raceId < 0 || raceId > 3) return;

        byte teamId = ss.OwnerTeam[sid];
        ref var mr = ref Multiracial[teamId];
        // Guard against attach/detach Harmony farming (600s CD per race per team, PHASE_26 §5.2)
        if (world.TickNumber - mr.GetLastGovHarmonyTick(raceId) < NativeGovHarmonyCdTicks && mr.GetLastGovHarmonyTick(raceId) > 0)
            return;

        ref var ch = ref ss.Cohorts[sid];
        if (ch.GetRacePop(raceId) > 0)
        {
            byte next = (byte)Math.Min(100, ch.GetRaceHarmony(raceId) + 25);
            ch.SetRaceHarmony(raceId, next);
            mr.SetLastGovHarmonyTick(raceId, (uint)world.TickNumber);
            if (next >= 70 && raceId > 0)
                PushDispatch(PendingEmpireDispatchKind.AuxUnlocked, teamId, (short)sid, ss.PosX[sid], ss.PosY[sid], (byte)raceId);
        }
    }

    public bool TryHoldGrandUnityFestival(SimWorld world, int sid, out ushort grantedCosmoRelicId)
    {
        grantedCosmoRelicId = 0;
        var ss = world.Colony.Settlements;
        if ((uint)sid >= SettlementStore.MaxSettlements || !ss.Active[sid]) return false;
        byte teamId = ss.OwnerTeam[sid];
        ref var mr = ref Multiracial[teamId];

        if (mr.UnityFestivalCdTicks > 0 && !world.InstantBuildEnabled) return false;
        if (ss.Tier[sid] < SettlementTier.CitadelT3 && !world.InstantBuildEnabled) return false;

        // Require >= 3 races with Harmony >= 75
        ref var ch = ref ss.Cohorts[sid];
        int highRaces = 0;
        for (int r = 0; r < 4; r++)
            if (ch.GetRacePop(r) > 0 && ch.GetRaceHarmony(r) >= 75) highRaces++;
        if (highRaces < 3 && !world.InstantBuildEnabled) return false;

        if (!world.InstantBuildEnabled)
        {
            if (world.Economy.GetTeam(teamId).Credits < 250 || ss.StockRations[sid] < 180f)
                return false;
            world.Economy.GetTeam(teamId).Credits -= 250;
            ss.StockRations[sid] -= 180f;
        }

        mr.UnityFestivalCdTicks = UnityFestivalCdTicks;
        ss.FestivalTimerSec[sid] = 45f;

        for (int r = 0; r < 4; r++)
            if (ch.GetRacePop(r) > 0)
                ch.SetRaceHarmony(r, (byte)Math.Min(100, ch.GetRaceHarmony(r) + 15));

        // 2x Faith (+140 Faith, PHASE_26 §4)
        AddFaith(teamId, 140, ss.PosX[sid], ss.PosY[sid]);

        // Smart No-Dupe Cosmopolitan Relic (CREL_01..06, max 6/6 per campaign)
        for (int bit = 0; bit < 6; bit++)
        {
            if ((mr.CosmoRelicMask & (1 << bit)) == 0)
            {
                mr.CosmoRelicMask |= (byte)(1 << bit);
                grantedCosmoRelicId = (ushort)(26 + bit);
                GrantItem(world, teamId, grantedCosmoRelicId, EmpireCatalogs.GetItemSpec(grantedCosmoRelicId).MaxRarity, 0, ItemFlags.Cosmopolitan);
                PushDispatch(PendingEmpireDispatchKind.UnityFestivalRelic, teamId, (short)grantedCosmoRelicId, ss.PosX[sid], ss.PosY[sid], (byte)bit);
                break;
            }
        }
        return true;
    }

    public bool TryRecruitNativeEnvoy(SimWorld world, int sid, int raceId)
    {
        var ss = world.Colony.Settlements;
        if ((uint)sid >= SettlementStore.MaxSettlements || !ss.Active[sid] || (uint)raceId >= 4) return false;
        byte teamId = ss.OwnerTeam[sid];
        ref var mr = ref Multiracial[teamId];

        if ((mr.NativeEnvoyMask & (1 << raceId)) != 0) return false; // Hard cap 1 per race per campaign (Watchlist #1)
        if (ss.Tier[sid] < SettlementTier.CitadelT3 && !world.InstantBuildEnabled) return false;
        if (ss.Cohorts[sid].GetRaceHarmony(raceId) < 85 && !world.InstantBuildEnabled) return false;

        if (!world.InstantBuildEnabled)
        {
            if (world.Economy.GetTeam(teamId).Credits < 600) return false;
            world.Economy.GetTeam(teamId).Credits -= 600;
        }

        mr.NativeEnvoyMask |= (byte)(1 << raceId);
        var arch = raceId == 1 ? CommanderArchetype.Lyra : (raceId == 2 ? CommanderArchetype.Mira : CommanderArchetype.FieldOfficer);
        int cmdId = world.Commanders.SpawnHeroCommander(world, teamId, arch, ss.PosX[sid] + 32f, ss.PosY[sid] + 32f, createCorps: true, level: 5, starRank: 3);
        if (cmdId >= 0)
            world.Commanders.Store.Commanders[cmdId].Race = (CommanderRace)raceId;
        return cmdId >= 0;
    }

    private void StepMultiracial01Hz(SimWorld world, long tick)
    {
        var ss = world.Colony.Settlements;
        for (int t = 0; t < MaxTeams; t++)
        {
            ref var mr = ref Multiracial[t];
            if (mr.PolicyCd0 > 300) mr.PolicyCd0 -= 300; else mr.PolicyCd0 = 0;
            if (mr.PolicyCd1 > 300) mr.PolicyCd1 -= 300; else mr.PolicyCd1 = 0;
            if (mr.PolicyCd2 > 300) mr.PolicyCd2 -= 300; else mr.PolicyCd2 = 0;
            if (mr.PolicyCd3 > 300) mr.PolicyCd3 -= 300; else mr.PolicyCd3 = 0;
            if (mr.DoctrineCdTicks > 300) mr.DoctrineCdTicks -= 300; else mr.DoctrineCdTicks = 0;
            if (mr.UnityFestivalCdTicks > 300) mr.UnityFestivalCdTicks -= 300; else mr.UnityFestivalCdTicks = 0;

            mr.MaxAuxSupply = (ushort)ComputeMaxAuxSupplyCap(world, t);
            mr.ActiveAuxSupply = (ushort)ComputeActiveAuxSupply(world, t);
        }

        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid]) continue;
            byte teamId = ss.OwnerTeam[sid];
            ref var ch = ref ss.Cohorts[sid];

            for (int r = 1; r < 4; r++) // Minor races Elf, Dwarf, Orc
            {
                int pop = ch.GetRacePop(r);
                if (pop <= 0) continue;

                RacePolicyMode pol = GetEffectiveRacePolicy(teamId, r);
                float delta = pol switch
                {
                    RacePolicyMode.Integration => +0.25f, // +1.5 / min (6 steps/min)
                    RacePolicyMode.Autonomy => +0.08f,
                    RacePolicyMode.Assimilation => -0.42f, // -2.5 / min
                    _ => 0f
                };

                ColonyBuildingKind encKind = (ColonyBuildingKind)((int)ColonyBuildingKind.EnclaveHuman + r);
                if (ss.CountBuildings(sid, encKind) > 0) delta += 0.17f;
                if (r == 1 && ch.EcoHeat >= 50) delta -= ch.EcoHeat >= 75 ? 0.85f : 0.35f; // Elf EcoHeat penalty
                if ((ss.StatusFlags[sid] & SettlementStatusFlags.Famine) != 0) delta -= 0.50f;

                int curH = ch.GetRaceHarmony(r);
                int nextH = Math.Clamp((int)MathF.Round(curH + delta), pol == RacePolicyMode.Autonomy ? 45 : 10, 100);
                ch.SetRaceHarmony(r, (byte)nextH);

                if (curH < 70 && nextH >= 70)
                    PushDispatch(PendingEmpireDispatchKind.AuxUnlocked, teamId, (short)sid, ss.PosX[sid], ss.PosY[sid], (byte)r);
                else if (nextH < 15)
                    PushDispatch(PendingEmpireDispatchKind.RacialUnrest, teamId, (short)sid, ss.PosX[sid], ss.PosY[sid], (byte)r);
            }
        }
        _ = tick;
    }

    private static void ApplyRuneToUnitSlot(SimWorld world, int unitSlot, RuneId rune)
    {
        if ((uint)unitSlot >= UnitStore.Capacity || rune == RuneId.None) return;
        TacticalTagMask tag = rune switch
        {
            RuneId.TungstenPierce => TacticalTagMask.AntiArmor,
            RuneId.StormWingBreak => TacticalTagMask.AntiAir,
            RuneId.PyreSplash => TacticalTagMask.SwarmClear,
            RuneId.AegisDisrupt => TacticalTagMask.AntiShield,
            RuneId.ShatterSiege => TacticalTagMask.Siege,
            RuneId.NightShroud => TacticalTagMask.Stealth,
            _ => TacticalTagMask.Support
        };
        world.Store.TacticalTagMask[unitSlot] |= (ushort)tag;
    }
}
