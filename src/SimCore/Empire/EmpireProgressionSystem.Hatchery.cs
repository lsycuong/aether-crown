using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Empire;

public sealed partial class EmpireProgressionSystem
{
    public const int MaxBreedCooldownTicks = 300 * 30; // 300s
    public const int JuvenileGrowTicks = 60 * 30;      // 60s
    public const int RebirthEggTicks = 150 * 30;       // 150s

    public void GrantEgg(int teamId, BeastSpeciesId species, int count = 1)
    {
        if ((uint)teamId >= MaxTeams || count <= 0) return;
        ErasAndFaith[teamId].AddEggCount((int)species, count);
    }

    public int CountActiveBeasts(int teamId)
    {
        if ((uint)teamId >= MaxTeams) return 0;
        int n = 0;
        int baseIdx = teamId * BeastsPerTeam;
        for (int i = 0; i < BeastsPerTeam; i++)
            if (TamedBeasts[baseIdx + i].Active != 0) n++;
        return n;
    }

    public int CountActiveDragons(int teamId)
    {
        if ((uint)teamId >= MaxTeams) return 0;
        int n = 0;
        int baseIdx = teamId * BeastsPerTeam;
        for (int i = 0; i < BeastsPerTeam; i++)
        {
            ref readonly var b = ref TamedBeasts[baseIdx + i];
            if (b.Active != 0 &&
                b.SpeciesId >= (byte)BeastSpeciesId.DragonFire &&
                b.Role != BeastRoleKind.RecoveringEgg)
                n++;
        }
        return n;
    }

    public int FindBeastByUnitSlot(int unitSlot)
    {
        if (unitSlot < 0) return -1;
        for (int i = 0; i < TamedBeasts.Length; i++)
        {
            ref readonly var b = ref TamedBeasts[i];
            if (b.Active != 0 && b.Role == BeastRoleKind.CombatSquadron && b.AssignedId == unitSlot)
                return i;
        }
        return -1;
    }

    public int InsertEggIntoIncubator(SimWorld world, int teamId, BeastSpeciesId species, bool isF1 = false, BeastSpeciesId parentB = BeastSpeciesId.Wolf)
    {
        if ((uint)teamId >= MaxTeams) return -1;
        ref readonly var spec = ref EmpireCatalogs.GetBeastSpec(species);
        byte era = GetTeamEra(teamId);
        if (spec.IsDragon && era < 3 && !world.InstantBuildEnabled) return -1;

        if (!isF1)
        {
            if (ErasAndFaith[teamId].GetEggCount((int)species) == 0) return -1;
        }

        int cap = GetIncubatorNestCap(teamId);
        int baseIdx = teamId * IncubatorsPerTeam;
        int freeNest = -1;
        for (int i = 0; i < cap; i++)
        {
            if (Incubators[baseIdx + i].Active == 0) { freeNest = i; break; }
        }
        if (freeNest < 0) return -1;

        if (!isF1) ErasAndFaith[teamId].AddEggCount((int)species, -1);

        float speedMult = 1.0f;
        if ((ForgeStates[teamId].BlueprintUnlockedMask & (1 << (int)BlueprintId.CrystalIncubator)) != 0)
            speedMult *= 0.70f; // BP06 -30% hatch time
        if ((GuardianDeityId)ErasAndFaith[teamId].PatronDeityId == GuardianDeityId.Sylvara)
            speedMult *= 0.85f;
        if ((GuardianDeityId)ErasAndFaith[teamId].PatronDeityId == GuardianDeityId.OuroborosZul && spec.IsDragon)
            speedMult *= 0.75f;

        ushort targetTicks = (ushort)Math.Max(30, (int)(spec.HatchSeconds * 30 * speedMult));
        Incubators[baseIdx + freeNest] = new EggIncubatorSlot
        {
            Active = 1,
            SpeciesId = (byte)species,
            FedCount = 0,
            ParentBSpecies = isF1 ? (byte)parentB : (byte)255,
            Flags = (byte)(isF1 ? 1 : 0),
            ProgressTicks = 0,
            TargetTicks = targetTicks,
            FeedTimerTicks = 30 * 30,
            Seed = (uint)(MatchSeed ^ (teamId * 7919) ^ (int)world.TickNumber ^ (freeNest * 131))
        };
        return freeNest;
    }

    public bool TryFeedIncubator(SimWorld world, int teamId, int nestIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)nestIdx >= IncubatorsPerTeam) return false;
        ref var slot = ref Incubators[teamId * IncubatorsPerTeam + nestIdx];
        if (slot.Active == 0) return false;

        ref readonly var spec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)slot.SpeciesId);
        if (!world.InstantBuildEnabled)
        {
            GetTeamSettlementStocks(world, teamId, out float alloy, out float fuel);
            float rations = GetTeamRations(world, teamId);
            if (rations < spec.FeedRationsCost * 0.5f || alloy < spec.FeedAlloyCost * 0.5f || fuel < spec.FeedFuelCost * 0.5f)
                return false;
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.Rations, spec.FeedRationsCost * 0.5f);
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.Alloy, spec.FeedAlloyCost * 0.5f);
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.AetherFuel, spec.FeedFuelCost * 0.5f);
        }

        slot.FedCount++;
        uint boost = (uint)Math.Max(30, (slot.TargetTicks * 15) / 100); // -15% hatch time
        slot.ProgressTicks = (ushort)Math.Min((int)slot.TargetTicks, slot.ProgressTicks + (int)boost);
        return true;
    }

    public bool TryInstantHatchForTestOrSandbox(SimWorld world, int teamId, int nestIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)nestIdx >= IncubatorsPerTeam) return false;
        ref var slot = ref Incubators[teamId * IncubatorsPerTeam + nestIdx];
        if (slot.Active == 0) return false;
        slot.ProgressTicks = slot.TargetTicks;
        return CompleteIncubatorHatch(world, teamId, nestIdx) >= 0;
    }

    private int CompleteIncubatorHatch(SimWorld world, int teamId, int nestIdx)
    {
        int absNest = teamId * IncubatorsPerTeam + nestIdx;
        ref var inc = ref Incubators[absNest];
        if (inc.Active == 0) return -1;

        int baseBeast = teamId * BeastsPerTeam;
        int freeBeast = -1;
        for (int i = 0; i < BeastsPerTeam; i++)
        {
            if (TamedBeasts[baseBeast + i].Active == 0) { freeBeast = i; break; }
        }
        if (freeBeast < 0) return -1;

        byte bond = (byte)Math.Clamp(45 + inc.FedCount * 15, 45, 95);
        bool isF1 = (inc.Flags & 1) != 0 && inc.ParentBSpecies < EmpireCatalogs.MaxBeasts;
        var flags = isF1 ? BeastFlags.IsF1Hybrid : BeastFlags.None;
        BeastTraitId trait = BeastTraitId.None;
        if (bond >= 80)
        {
            trait = (BeastTraitId)(1 + (inc.Seed % 6));
            flags |= BeastFlags.TraitUnlocked;
        }

        TamedBeasts[baseBeast + freeBeast] = new TamedBeastSlot
        {
            Active = 1,
            SpeciesId = inc.SpeciesId,
            HybridSubId = isF1 ? (byte)(inc.ParentBSpecies + 1) : (byte)0,
            Role = JuvenileGrowTicks > 0 && !world.InstantBuildEnabled ? BeastRoleKind.Juvenile : BeastRoleKind.AdultIdle,
            Bond = bond,
            TraitId = trait,
            RuneId = RuneId.None,
            Flags = flags,
            TeamId = (byte)teamId,
            AssignedId = -1,
            JuvenileTicksLeft = JuvenileGrowTicks,
            RecoverTicks = 0,
            LastBreedTick = 0,
            Seed = inc.Seed
        };

        inc.Active = 0;
        ref readonly var hatchedSpec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)TamedBeasts[baseBeast + freeBeast].SpeciesId);
        GetTeamCapitalPos(world, teamId, out float cx, out float cy);
        world.Combat.RecentVfx.Add(new VfxEvent(hatchedSpec.IsDragon ? VfxKind.FireBurst : VfxKind.SanctifiedPulse, cx, cy, cx, cy, hatchedSpec.IsDragon ? 56f : 44f, teamId, 0.75f, hatchedSpec.IsDragon ? 0xFFAA44FFu : 0xFFDD88FFu));
        world.Combat.RecentSounds.Add(new SoundEvent(hatchedSpec.IsDragon ? "beast_dragon_roar" : "beast_egg_crack", cx, cy));
        PushDispatch(PendingEmpireDispatchKind.BeastHatched, (byte)teamId, (short)freeBeast, cx, cy, TamedBeasts[baseBeast + freeBeast].SpeciesId);
        return freeBeast;
    }

    public bool TryNurtureBeast(SimWorld world, int teamId, int beastSlotIdx, int bondGain = 20)
    {
        if ((uint)teamId >= MaxTeams || (uint)beastSlotIdx >= BeastsPerTeam) return false;
        ref var b = ref TamedBeasts[teamId * BeastsPerTeam + beastSlotIdx];
        if (b.Active == 0) return false;

        if (!world.InstantBuildEnabled)
        {
            if (GetTeamRations(world, teamId) < 15f) return false;
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.Rations, 15f);
        }

        b.Bond = (byte)Math.Min(100, b.Bond + bondGain);
        if (b.Role == BeastRoleKind.Juvenile && b.Bond >= 60)
        {
            b.Role = BeastRoleKind.AdultIdle;
            b.JuvenileTicksLeft = 0;
        }
        if (b.Bond >= 80 && (b.Flags & BeastFlags.TraitUnlocked) == 0)
        {
            b.TraitId = (BeastTraitId)(1 + (b.Seed % 6));
            b.Flags |= BeastFlags.TraitUnlocked;
        }
        return true;
    }

    /// <summary>
    /// F1 Crossbreeding (PHASE_25 §3.2 &amp; Watchlist #1):
    /// Requires Era III+, Adult beasts in same TerrainGroup, Bond >= 70, NOT already F1 (hard cap F1!),
    /// costs 150 Rations + 120 Aether-Fuel, CD 300s. Prohibits selling/salvaging F1 for Crowns/Shards.
    /// </summary>
    public int TryCrossbreedF1(SimWorld world, int teamId, int beastAIdx, int beastBIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)beastAIdx >= BeastsPerTeam || (uint)beastBIdx >= BeastsPerTeam || beastAIdx == beastBIdx)
            return -1;
        if (GetTeamEra(teamId) < 3 && !world.InstantBuildEnabled) return -1;
        if (CountActiveBeasts(teamId) >= BeastsPerTeam) return -1;

        int baseIdx = teamId * BeastsPerTeam;
        ref var a = ref TamedBeasts[baseIdx + beastAIdx];
        ref var b = ref TamedBeasts[baseIdx + beastBIdx];
        if (a.Active == 0 || b.Active == 0) return -1;

        // Hard F1 cap (Watchlist #1): F1 hybrids cannot crossbreed again!
        if ((a.Flags & BeastFlags.IsF1Hybrid) != 0 || (b.Flags & BeastFlags.IsF1Hybrid) != 0)
            return -1;
        if (a.Role is BeastRoleKind.Juvenile or BeastRoleKind.RecoveringEgg) return -1;
        if (b.Role is BeastRoleKind.Juvenile or BeastRoleKind.RecoveringEgg) return -1;
        if (a.Bond < 70 || b.Bond < 70) return -1;

        if (world.TickNumber - a.LastBreedTick < MaxBreedCooldownTicks && a.LastBreedTick > 0) return -1;
        if (world.TickNumber - b.LastBreedTick < MaxBreedCooldownTicks && b.LastBreedTick > 0) return -1;

        ref readonly var specA = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)a.SpeciesId);
        ref readonly var specB = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)b.SpeciesId);
        if (specA.TerrainGroup != specB.TerrainGroup) return -1;

        if (!world.InstantBuildEnabled)
        {
            if (GetTeamRations(world, teamId) < 150f) return -1;
            GetTeamSettlementStocks(world, teamId, out _, out float fuel);
            if (fuel < 120f) return -1;
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.Rations, 150f);
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.AetherFuel, 120f);
        }

        int nest = InsertEggIntoIncubator(world, teamId, specA.Species, isF1: true, parentB: specB.Species);
        if (nest < 0) return -1;

        a.LastBreedTick = (uint)world.TickNumber;
        b.LastBreedTick = (uint)world.TickNumber;
        return nest;
    }

    // Watchlist #1 Guard: Beasts & F1 eggs can NEVER be sold for Crowns or salvaged for Relic Shards/Cores.
    public bool TrySellOrSalvageBeast(int teamId, int beastSlotIdx) => false;

    public bool TryAssignBeastToCommanderMount(SimWorld world, int teamId, int beastSlotIdx, int commanderId)
    {
        if ((uint)teamId >= MaxTeams || (uint)beastSlotIdx >= BeastsPerTeam) return false;
        if ((uint)commanderId >= (uint)world.Commanders.Store.CommanderCount) return false;
        ref var cmd = ref world.Commanders.Store.Commanders[commanderId];
        if (cmd.Active == 0 || cmd.TeamId != teamId) return false;

        int baseIdx = teamId * BeastsPerTeam;
        ref var b = ref TamedBeasts[baseIdx + beastSlotIdx];
        if (b.Active == 0 || b.Role is BeastRoleKind.Juvenile or BeastRoleKind.RecoveringEgg) return false;

        // Unequip any previous mount on this commander
        for (int i = 0; i < BeastsPerTeam; i++)
        {
            ref var prev = ref TamedBeasts[baseIdx + i];
            if (prev.Active != 0 && prev.Role == BeastRoleKind.CommanderMount && prev.AssignedId == commanderId)
            {
                prev.Role = BeastRoleKind.AdultIdle;
                prev.AssignedId = -1;
            }
        }

        b.Role = BeastRoleKind.CommanderMount;
        b.AssignedId = (short)commanderId;
        cmd.MountSpeciesId = (byte)(b.SpeciesId + 1);
        ApplyCommanderGearAndMountStats(world, commanderId);
        return true;
    }

    public bool TryUnequipCommanderMount(SimWorld world, int teamId, int commanderId)
    {
        if ((uint)teamId >= MaxTeams || (uint)commanderId >= (uint)world.Commanders.Store.CommanderCount) return false;
        int baseIdx = teamId * BeastsPerTeam;
        for (int i = 0; i < BeastsPerTeam; i++)
        {
            ref var b = ref TamedBeasts[baseIdx + i];
            if (b.Active != 0 && b.Role == BeastRoleKind.CommanderMount && b.AssignedId == commanderId)
            {
                b.Role = BeastRoleKind.AdultIdle;
                b.AssignedId = -1;
            }
        }
        world.Commanders.Store.Commanders[commanderId].MountSpeciesId = 0;
        ApplyCommanderGearAndMountStats(world, commanderId);
        SnapCommanderNearestWalkable(world, commanderId);
        return true;
    }

    public bool TryAssignBeastToConvoy(SimWorld world, int teamId, int beastSlotIdx, int routeIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)beastSlotIdx >= BeastsPerTeam) return false;
        if ((uint)routeIdx >= ColonySimulationSystem.MaxSupplyRoutes || world.Colony.Routes[routeIdx].Active == 0) return false;
        ref var b = ref TamedBeasts[teamId * BeastsPerTeam + beastSlotIdx];
        if (b.Active == 0 || b.Role is BeastRoleKind.Juvenile or BeastRoleKind.RecoveringEgg) return false;

        ref readonly var spec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)b.SpeciesId);
        b.Role = BeastRoleKind.ConvoyPack;
        b.AssignedId = (short)routeIdx;
        world.Colony.Routes[routeIdx].CargoCapacity = 120f * (1f + spec.PackCargoBonusPct);
        return true;
    }

    public UnitHandle TryDeployBeastCombat(SimWorld world, int teamId, int beastSlotIdx, float wx, float wy)
    {
        if ((uint)teamId >= MaxTeams || (uint)beastSlotIdx >= BeastsPerTeam || world.Registry == null)
            return UnitHandle.Invalid;

        int baseIdx = teamId * BeastsPerTeam;
        ref var b = ref TamedBeasts[baseIdx + beastSlotIdx];
        if (b.Active == 0 || b.Role == BeastRoleKind.RecoveringEgg)
            return UnitHandle.Invalid;
        if (b.Role == BeastRoleKind.Juvenile)
        {
            if (b.JuvenileTicksLeft == 0 || world.InstantBuildEnabled)
                b.Role = BeastRoleKind.AdultIdle;
            else
                return UnitHandle.Invalid;
        }

        ref readonly var spec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)b.SpeciesId);

        // Mythic unique cap: max 1 MYT_01 (DragonVoid) & 1 MYT_02 (PhoenixStar) deployed per team (Watchlist #13)
        if (spec.IsMythicUnique)
        {
            for (int i = 0; i < BeastsPerTeam; i++)
            {
                if (i == beastSlotIdx) continue;
                ref readonly var ob = ref TamedBeasts[baseIdx + i];
                if (ob.Active != 0 && ob.Role == BeastRoleKind.CombatSquadron && ob.SpeciesId == b.SpeciesId)
                    return UnitHandle.Invalid;
            }
        }

        RwUnitDef? def = world.Registry.GetUnit(spec.UnitDefName);
        if (def == null) return UnitHandle.Invalid;

        UnitHandle uh = world.Economy.SpawnFromDef(world, def, wx, wy, teamId, builtInstant: true);
        if (!uh.IsValid) return UnitHandle.Invalid;

        b.Role = BeastRoleKind.CombatSquadron;
        b.AssignedId = (short)uh.Index;
        if (b.RuneId != RuneId.None)
            ApplyRuneToUnitSlot(world, uh.Index, b.RuneId);
        return uh;
    }

    public bool TryAwakenRebirthEgg(SimWorld world, int teamId, int beastSlotIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)beastSlotIdx >= BeastsPerTeam) return false;
        ref var b = ref TamedBeasts[teamId * BeastsPerTeam + beastSlotIdx];
        if (b.Active == 0 || b.Role != BeastRoleKind.RecoveringEgg) return false;
        if (b.RecoverTicks > 0 && !world.InstantBuildEnabled) return false;

        ref readonly var spec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)b.SpeciesId);
        if (!world.InstantBuildEnabled)
        {
            float halfRations = spec.FeedRationsCost * 0.5f;
            if (GetTeamRations(world, teamId) < halfRations) return false;
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.Rations, halfRations);
        }

        b.Role = BeastRoleKind.AdultIdle;
        b.Flags &= ~BeastFlags.RecoveringEgg;
        b.RecoverTicks = 0;
        b.AssignedId = -1;
        return true;
    }

    public bool OnCombatUnitKilled(SimWorld world, int unitSlot)
    {
        int bIdx = FindBeastByUnitSlot(unitSlot);
        if (bIdx < 0) return false;

        ref var b = ref TamedBeasts[bIdx];
        ref readonly var spec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)b.SpeciesId);
        bool protectedBeast = b.Bond >= 80 || spec.IsMythicUnique || (b.Flags & BeastFlags.IsF1Hybrid) != 0;
        if (protectedBeast)
        {
            // Rebirth Egg Recovery (Watchlist #13): never permanently lost!
            b.Role = BeastRoleKind.RecoveringEgg;
            b.Flags |= BeastFlags.RecoveringEgg;
            b.AssignedId = -1;
            int ticks = RebirthEggTicks;
            if (b.TraitId == BeastTraitId.Unbreakable) ticks = (int)(ticks * 0.65f);
            b.RecoverTicks = (ushort)ticks;
        }
        else
        {
            b.Active = 0;
        }
        return true;
    }

    public static void SnapCommanderNearestWalkable(SimWorld world, int commanderId)
    {
        if ((uint)commanderId >= (uint)world.Commanders.Store.CommanderCount || world.CurrentMap == null) return;
        ref var c = ref world.Commanders.Store.Commanders[commanderId];
        if (c.UnitSlot < 0 || !world.Store.IsAlive(new UnitHandle(c.UnitSlot, c.UnitGen))) return;

        int s = c.UnitSlot;
        world.Store.MoveType[s] = MovementType.Land;
        world.Store.Flags[s] &= ~UnitFlags.Air;
        world.Store.Height[s] = 0f;

        int tx = world.Pathing.WorldToTileX(world.Store.PosX[s]);
        int ty = world.Pathing.WorldToTileY(world.Store.PosY[s]);
        var land = world.Pathing.GetLayer(MovementType.Land);
        if (!land.IsPassable(tx, ty) && PathingWorld.TryFindNearestPassableTile(land, tx, ty, 6, out int ntx, out int nty))
        {
            float nx = (ntx + 0.5f) * world.CurrentMap.TileWidth;
            float ny = (nty + 0.5f) * world.CurrentMap.TileHeight;
            world.Store.PosX[s] = nx;
            world.Store.PosY[s] = ny;
            world.Store.PrevPosX[s] = nx;
            world.Store.PrevPosY[s] = ny;
            c.PosX = nx;
            c.PosY = ny;
        }
    }
}
