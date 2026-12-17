using System;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Titans;

/// <summary>
/// Deterministic 30Hz zero-allocation simulation for the 3 Mobile Titan Citadels,
/// Crystal Rune-Rail network, 24 Modular Deck Hardpoints, Deploy Mode (8-12s),
/// Right-of-Way / Crushable Props, Escape Recall Pods, and Titan Salvage Races (PHASE_13).
/// </summary>
public sealed partial class TitanAndRailSystem
{
    public const int MaxTitans = 8;
    public const int MaxWrecks = 8;
    public const int MaxBrokenRails = 128;
    public const int MaxRailSwitches = 64;
    public const int MaxPendingDispatches = 16;

    public readonly TitanRuntimeState[] Titans = new TitanRuntimeState[MaxTitans];
    public readonly TitanWreckState[] Wrecks = new TitanWreckState[MaxWrecks];
    public readonly BrokenRailTile[] BrokenRails = new BrokenRailTile[MaxBrokenRails];
    public readonly ushort[] SwitchTileX = new ushort[MaxRailSwitches];
    public readonly ushort[] SwitchTileY = new ushort[MaxRailSwitches];
    public readonly PendingTitanDispatch[] PendingDispatches = new PendingTitanDispatch[MaxPendingDispatches];
    public readonly TitanLoadoutCode[] LastBlueprints = new TitanLoadoutCode[EconomyAndBuildSystem.MaxTeams];
    public readonly byte[] HasLastBlueprint = new byte[EconomyAndBuildSystem.MaxTeams];
    public readonly float[] ReverseEngProgress = new float[EconomyAndBuildSystem.MaxTeams];

    public int TitanCount { get; private set; }
    public int WreckCount { get; private set; }
    public int BrokenRailCount { get; private set; }
    public int SwitchCount { get; private set; }
    public int PendingDispatchCount { get; private set; }
    public int TotalRailsLaid { get; private set; }
    public int TotalRailBridgesLaid { get; private set; }
    public int TotalPropsCrushed { get; private set; }

    public void Reset()
    {
        Array.Clear(Titans);
        Array.Clear(Wrecks);
        Array.Clear(BrokenRails);
        Array.Clear(SwitchTileX);
        Array.Clear(SwitchTileY);
        Array.Clear(PendingDispatches);
        Array.Clear(LastBlueprints);
        Array.Clear(HasLastBlueprint);
        Array.Clear(ReverseEngProgress);
        TitanCount = 0;
        WreckCount = 0;
        BrokenRailCount = 0;
        SwitchCount = 0;
        PendingDispatchCount = 0;
        TotalRailsLaid = 0;
        TotalRailBridgesLaid = 0;
        TotalPropsCrushed = 0;
    }

    public int DrainPendingDispatches(Span<PendingTitanDispatch> dest)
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

    private void PushDispatch(PendingTitanDispatchKind kind, byte teamId, float wx, float wy)
    {
        for (int i = 0; i < PendingDispatchCount; i++)
            if (PendingDispatches[i].Kind == kind && PendingDispatches[i].TeamId == teamId) return;
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingTitanDispatch
        {
            Kind = kind,
            TeamId = teamId,
            WorldX = wx,
            WorldY = wy
        };
    }

    public int GetTitanCapForTeam(SimWorld world, int teamId)
    {
        int t3Plus = 0;
        var ss = world.Colony.Settlements;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (ss.Active[i] && ss.OwnerTeam[i] == teamId && ss.Tier[i] >= SettlementTier.CitadelT3)
                t3Plus++;
        }
        return t3Plus >= 2 ? 2 : 1;
    }

    public int CountTeamTitans(int teamId)
    {
        int c = 0;
        for (int i = 0; i < MaxTitans; i++)
            if (Titans[i].Active != 0 && Titans[i].TeamId == teamId) c++;
        return c;
    }

    public int FindTitanIndexByUnit(int unitSlot)
    {
        for (int i = 0; i < MaxTitans; i++)
            if (Titans[i].Active != 0 && Titans[i].UnitSlot == unitSlot) return i;
        return -1;
    }

    public static bool IsTitanUnit(UnitStore store, int unitSlot)
        => (uint)unitSlot < UnitStore.Capacity && (store.CustomFlags[unitSlot] & UnitStore.CustomFlagTitan) != 0;

    public unsafe int RegisterTitanUnit(SimWorld world, int unitSlot, TitanArchetypeId arch)
    {
        if ((uint)unitSlot >= UnitStore.Capacity) return -1;
        int existing = FindTitanIndexByUnit(unitSlot);
        if (existing >= 0) return existing;

        int freeIdx = -1;
        for (int i = 0; i < MaxTitans; i++)
        {
            if (Titans[i].Active == 0) { freeIdx = i; break; }
        }
        if (freeIdx < 0) return -1;

        ref readonly TitanArchetypeSpec spec = ref TitanCatalogs.GetArchetype(arch);
        UnitStore store = world.Store;
        int team = store.TeamId[unitSlot];

        store.CustomFlags[unitSlot] |= UnitStore.CustomFlagTitan;
        store.Mass[unitSlot] = MathF.Max(store.Mass[unitSlot], 9000f);
        store.RightOfWayPriority[unitSlot] = 255;

        ref var tr = ref Titans[freeIdx];
        tr = default;
        tr.Active = 1;
        tr.TeamId = (byte)Math.Clamp(team, 0, EconomyAndBuildSystem.MaxTeams - 1);
        tr.Archetype = arch;
        tr.DeployState = TitanDeployState.Transit;
        tr.UnitSlot = unitSlot;
        tr.UnitGen = store.Gen[unitSlot];
        tr.StoredAlloy = spec.AlloyCap * 0.50f;
        tr.StoredFuel = spec.FuelCap * 0.70f;
        tr.StoredRations = spec.RationsCap * 0.50f;
        tr.BaseSpeedPx = store.MaxSpeed[unitSlot] > 1f ? store.MaxSpeed[unitSlot] : spec.BaseSpeedTilesPerSec * 20f;

        // Race chassis passive (CATALOG_TITAN_MODULES §2)
        byte race = world.Empire.GetTeamPrimaryRace(team);
        if (race == 2) // Ironhold Dwarf: +12% Base HP
        {
            store.MaxHp[unitSlot] *= 1.12f;
            store.Hp[unitSlot] = store.MaxHp[unitSlot];
        }

        // Seed RailHistory ring buffer for 4-car articulated train
        float ux = store.PosX[unitSlot], uy = store.PosY[unitSlot], uh = store.Heading[unitSlot];
        for (int k = 0; k < 32; k++)
        {
            float back = k * 14f;
            tr.RailHistoryX[k] = ux - MathF.Cos(uh) * back;
            tr.RailHistoryY[k] = uy - MathF.Sin(uh) * back;
            tr.RailHistoryHeading[k] = uh;
        }
        tr.CarHistoryCount = 32;
        tr.CarHistoryHead = 0;

        if (arch == TitanArchetypeId.Rail && world.CurrentMap != null)
        {
            int tx = world.Pathing.WorldToTileX(ux);
            int ty = world.Pathing.WorldToTileY(uy);
            if (!TileDynamicFlagsHelper.HasRail(world.CurrentMap.GetDynamicFlags(tx, ty)))
                PlaceRuneRailSpline(world, team, Math.Max(2, tx - 3), ty, Math.Min(world.CurrentMap.Width - 3, tx + 3), ty, free: true);
        }

        RecomputeTitanStats(world, freeIdx);
        RecountActive();
        return freeIdx;
    }

    public bool BeginToggleDeployByUnit(SimWorld world, int unitSlot)
    {
        int idx = FindTitanIndexByUnit(unitSlot);
        return idx >= 0 && BeginToggleDeploy(world, idx);
    }

    public bool BeginToggleDeploy(SimWorld world, int titanIdx)
    {
        if ((uint)titanIdx >= MaxTitans || Titans[titanIdx].Active == 0) return false;
        ref var t = ref Titans[titanIdx];
        if (!world.Store.IsAlive(new UnitHandle(t.UnitSlot, t.UnitGen))) return false;
        ref readonly TitanArchetypeSpec spec = ref TitanCatalogs.GetArchetype(t.Archetype);

        if (t.DeployState == TitanDeployState.Transit)
        {
            if (t.Archetype == TitanArchetypeId.Sky && (t.FuelStarved != 0 || t.StoredFuel <= 0f))
                return false; // Fuel Starvation Rule

            ushort ticks = spec.DeployTicks;
            if (HasModule(ref t, TitanModuleId.TM_D02_OverdriveBoiler))
                ticks = (ushort)Math.Max(60, (int)(ticks * 0.70f));

            t.DeployState = TitanDeployState.Deploying;
            t.TransitionTicksLeft = ticks;
            world.Store.Flags[t.UnitSlot] |= UnitFlags.CannotMove;
            world.Store.MaxSpeed[t.UnitSlot] = 0f;
            world.Store.VelX[t.UnitSlot] = 0f;
            world.Store.VelY[t.UnitSlot] = 0f;
            world.Combat.RecentSounds.Add(new SoundEvent("titan_deploy_horn", world.Store.PosX[t.UnitSlot], world.Store.PosY[t.UnitSlot], false));
            return true;
        }
        if (t.DeployState == TitanDeployState.Deployed)
        {
            ushort ticks = spec.PackTicks;
            if (HasModule(ref t, TitanModuleId.TM_D02_OverdriveBoiler))
                ticks = (ushort)Math.Max(60, (int)(ticks * 0.70f));

            t.DeployState = TitanDeployState.Packing;
            t.TransitionTicksLeft = ticks;
            world.Store.Flags[t.UnitSlot] |= UnitFlags.CannotMove;
            world.Store.MaxSpeed[t.UnitSlot] = 0f;
            return true;
        }
        return false;
    }

    public bool PlaceRuneRailSpline(SimWorld world, int teamId, int x0, int y0, int x1, int y1, bool free = false)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null || map.TerrainDynamicGrid.Length == 0) return false;

        x0 = Math.Clamp(x0, 1, map.Width - 2);
        y0 = Math.Clamp(y0, 1, map.Height - 2);
        x1 = Math.Clamp(x1, 1, map.Width - 2);
        y1 = Math.Clamp(y1, 1, map.Height - 2);

        int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (steps == 0) steps = 1;

        float totalAlloy = 0f, totalFuel = 0f;
        int prevTx = -1, prevTy = -1;
        for (int i = 0; i <= steps; i++)
        {
            float u = (float)i / steps;
            int tx = (int)MathF.Round(x0 + (x1 - x0) * u);
            int ty = (int)MathF.Round(y0 + (y1 - y0) * u);
            if (tx == prevTx && ty == prevTy) continue;
            prevTx = tx; prevTy = ty;

            int idx = ty * map.Width + tx;
            if (TileDynamicFlagsHelper.HasRail(map.TerrainDynamicGrid[idx])) continue;
            TileTerrainFlags tf = map.TerrainGrid[idx];
            bool water = (tf & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.ShallowWater)) != 0 &&
                         (tf & TileTerrainFlags.WaterBridge) == 0;
            totalAlloy += water ? 65f : 18f;
            totalFuel += water ? 10f : 2f;
        }

        if (!free && totalAlloy > 0f)
        {
            TeamState ts = world.Economy.GetTeam(teamId);
            if (ts.Credits < totalAlloy) return false;
            ts.Credits -= totalAlloy;
        }

        prevTx = -1; prevTy = -1;
        for (int i = 0; i <= steps; i++)
        {
            float u = (float)i / steps;
            int tx = (int)MathF.Round(x0 + (x1 - x0) * u);
            int ty = (int)MathF.Round(y0 + (y1 - y0) * u);
            if (tx == prevTx && ty == prevTy) continue;
            prevTx = tx; prevTy = ty;

            int idx = ty * map.Width + tx;
            byte dyn = map.TerrainDynamicGrid[idx];
            if (!TileDynamicFlagsHelper.HasRail(dyn))
            {
                bool wasWater = (map.TerrainGrid[idx] & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.ShallowWater)) != 0 &&
                                (map.TerrainGrid[idx] & TileTerrainFlags.WaterBridge) == 0;
                if (wasWater)
                {
                    map.TerrainGrid[idx] |= TileTerrainFlags.WaterBridge;
                    map.PassabilityGrid[idx] |= (1 << (int)MovementType.Land);
                    TotalRailBridgesLaid++;
                }
                map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(
                    TileDynamicFlagsHelper.GetHeightTier(dyn),
                    TileDynamicFlagsHelper.GetSurfaceState(dyn),
                    TileDynamicFlagsHelper.HasCover(dyn),
                    hasRail: true,
                    crushableProp: false);
                map.HasRuntimeTerrainEdits = true;
                TotalRailsLaid++;
            }

            // Detect junction -> register Rail Switch
            int adjRails = 0;
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    if (ox == 0 && oy == 0) continue;
                    if (map.InBounds(tx + ox, ty + oy) && TileDynamicFlagsHelper.HasRail(map.GetDynamicFlags(tx + ox, ty + oy)))
                        adjRails++;
                }
            }
            if (adjRails >= 3)
                RegisterRailSwitch((ushort)tx, (ushort)ty);
        }
        return true;
    }

    private void RegisterRailSwitch(ushort tx, ushort ty)
    {
        for (int i = 0; i < SwitchCount; i++)
            if (SwitchTileX[i] == tx && SwitchTileY[i] == ty) return;
        if (SwitchCount < MaxRailSwitches)
        {
            SwitchTileX[SwitchCount] = tx;
            SwitchTileY[SwitchCount] = ty;
            SwitchCount++;
        }
    }

    public bool DamageRuneRailAt(SimWorld world, int tx, int ty, float siegeDamage, int victimTeam = 0)
    {
        if (siegeDamage < 150f || world.CurrentMap == null || !world.CurrentMap.InBounds(tx, ty))
            return false;
        int idx = ty * world.CurrentMap.Width + tx;
        byte dyn = world.CurrentMap.TerrainDynamicGrid[idx];
        if (!TileDynamicFlagsHelper.HasRail(dyn)) return false;

        world.CurrentMap.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(
            TileDynamicFlagsHelper.GetHeightTier(dyn),
            TileDynamicFlagsHelper.GetSurfaceState(dyn),
            TileDynamicFlagsHelper.HasCover(dyn),
            hasRail: false,
            crushableProp: TileDynamicFlagsHelper.IsCrushableProp(dyn));
        world.CurrentMap.HasRuntimeTerrainEdits = true;

        for (int i = 0; i < MaxBrokenRails; i++)
        {
            if (BrokenRails[i].Active == 0)
            {
                BrokenRails[i] = new BrokenRailTile
                {
                    Active = 1,
                    WasBridge = (byte)((world.CurrentMap.TerrainGrid[idx] & TileTerrainFlags.WaterBridge) != 0 ? 1 : 0),
                    TileX = (ushort)tx,
                    TileY = (ushort)ty
                };
                if (i >= BrokenRailCount) BrokenRailCount = i + 1;
                break;
            }
        }
        PushDispatch(PendingTitanDispatchKind.RailInterrupted, (byte)victimTeam, (tx + 0.5f) * world.CurrentMap.TileWidth, (ty + 0.5f) * world.CurrentMap.TileHeight);
        return true;
    }

    public bool IsRailBrokenAt(int tx, int ty)
    {
        for (int i = 0; i < BrokenRailCount; i++)
            if (BrokenRails[i].Active != 0 && BrokenRails[i].TileX == tx && BrokenRails[i].TileY == ty)
                return true;
        return false;
    }

    public unsafe void Step(SimWorld world, float dt)
    {
        if (dt <= 0f) return;
        UnitStore store = world.Store;

        for (int i = 0; i < MaxTitans; i++)
        {
            ref var t = ref Titans[i];
            if (t.Active == 0) continue;

            if (!store.IsAlive(new UnitHandle(t.UnitSlot, t.UnitGen)))
            {
                HandleTitanDied(world, i);
                continue;
            }

            int s = t.UnitSlot;
            ref readonly TitanArchetypeSpec spec = ref TitanCatalogs.GetArchetype(t.Archetype);

            for (int m = 0; m < 12; m++)
                if (t.ModuleIcd[m] > 0) t.ModuleIcd[m]--;

            if (t.OverdriveActiveTicks > 0) t.OverdriveActiveTicks--;
            if (t.OverdriveCdTicks > 0) t.OverdriveCdTicks--;
            if (t.LowAltitudeStallIcdTicks > 0) t.LowAltitudeStallIcdTicks--;
            if (t.LowAltitudeStallTicksLeft > 0)
            {
                t.LowAltitudeStallTicksLeft--;
                store.Height[s] = 0f;
                store.GroundedActive[s] = 1;
                if (t.LowAltitudeStallTicksLeft == 0)
                {
                    store.Height[s] = 28f;
                    store.GroundedActive[s] = 0;
                }
            }

            if (t.EmergencyBrakeTicksLeft > 0)
            {
                t.EmergencyBrakeTicksLeft--;
                store.Flags[s] |= UnitFlags.CannotMove;
                store.MaxSpeed[s] = 0f;
                store.VelX[s] = 0f;
                store.VelY[s] = 0f;
            }

            if (t.TransitionTicksLeft > 0)
            {
                t.TransitionTicksLeft--;
                if (t.TransitionTicksLeft == 0)
                {
                    if (t.DeployState == TitanDeployState.Deploying)
                    {
                        t.DeployState = TitanDeployState.Deployed;
                        store.Flags[s] |= UnitFlags.CannotMove;
                        store.MaxSpeed[s] = 0f;
                    }
                    else if (t.DeployState == TitanDeployState.Packing)
                    {
                        t.DeployState = TitanDeployState.Transit;
                        store.Flags[s] &= ~UnitFlags.CannotMove;
                    }
                }
            }

            // Resupply stored resources when parked near friendly Citadel T3+ (36 tiles = 720px)
            ResupplyNearCitadel(world, ref t, store.PosX[s], store.PosY[s], dt);

            // Upkeep drain & Fuel Starvation check
            StepUpkeepAndFuel(world, ref t, in spec, dt);

            // Effective movement speed
            if (t.DeployState == TitanDeployState.Transit && t.EmergencyBrakeTicksLeft == 0)
            {
                store.Flags[s] &= ~UnitFlags.CannotMove;
                float spd = t.BaseSpeedPx;
                if (HasModule(ref t, TitanModuleId.TM_D02_OverdriveBoiler)) spd *= 1.20f;
                if (t.OverdriveActiveTicks > 0) spd *= 1.35f;
                if (t.FuelStarved != 0 && t.Archetype == TitanArchetypeId.Sky) spd *= 0.60f;
                if (t.LowAltitudeStallTicksLeft > 0) spd *= 0.55f;
                if (t.Archetype == TitanArchetypeId.Sky)
                    spd *= world.Naval.GetJetstreamSpeedMultiplier(store.PosX[s], store.PosY[s], store.Heading[s], isTitanSky: true);
                store.MaxSpeed[s] = spd;
            }

            // Crystal Rail spline history, broken-rail emergency brake & auto-repair
            if (t.Archetype == TitanArchetypeId.Rail)
                StepRailCarriageAndRepair(world, ref t, dt);

            // Right-of-Way & Crushable Props
            if (t.DeployState == TitanDeployState.Transit)
                StepCrushableProps(world, store.PosX[s], store.PosY[s], store.Radius[s]);

            // Deployed / Passive Module Auras (Kitchen Supply, Repair Mule, Reclaim Forge, Aegis Dome)
            StepActiveModules(world, ref t, in spec, dt);
        }

        StepWrecks(dt);
    }

    private void RecountActive()
    {
        int c = 0;
        for (int i = 0; i < MaxTitans; i++) if (Titans[i].Active != 0) c++;
        TitanCount = c;
    }
}
