using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Naval;

public sealed partial class NavalAndCorsairSystem
{
    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f || world.CurrentMap == null) return;
        StepTideCycle(world, dt);
        StepSubmarineStamina(world);
        StepSeaMinesAndSalvageCrates(world);
        StepOffshoreSpires(world, dt);
        StepCorsairs(world, dt);
    }

    public void ForceSetTidalPhaseForTest(SimWorld world, TidalPhase phase)
    {
        if (CurrentTide != phase)
        {
            CurrentTide = phase;
            ApplyTidalTerrainFlip(world, phase);
        }
        TideTicksLeft = TidalCycleTicks;
    }

    private void StepTideCycle(SimWorld world, float dt)
    {
        if (TidalShoalCount == 0) return;
        TideTicksLeft--;
        if (CurrentTide == TidalPhase.LowTide && TideTicksLeft <= 1800 && TidalWarningSent == 0)
        {
            TidalWarningSent = 1;
            CheckAndEmitTidalWarning(world);
        }
        if (TideTicksLeft <= 0)
        {
            CurrentTide = CurrentTide == TidalPhase.LowTide ? TidalPhase.HighTide : TidalPhase.LowTide;
            TideTicksLeft = TidalCycleTicks;
            TidalWarningSent = 0;
            ApplyTidalTerrainFlip(world, CurrentTide);
        }

        if (CurrentTide == TidalPhase.HighTide && (world.TickNumber & 15) == 0)
        {
            float scaledDt = dt * 16f;
            UnitStore store = world.Store;
            RwTmxMap map = world.CurrentMap!;
            for (int i = 0; i < store.ActiveCount; i++)
            {
                int s = store.ActiveIndices[i];
                if (store.MoveType[s] != MovementType.Land || (store.Flags[s] & (UnitFlags.Building | UnitFlags.Air)) != 0)
                    continue;
                int tx = world.Pathing.WorldToTileX(store.PosX[s]);
                int ty = world.Pathing.WorldToTileY(store.PosY[s]);
                if (TileDynamicFlagsHelper.GetSurfaceState(map.GetDynamicFlags(tx, ty)) == TileSurfaceState.TidalWater)
                {
                    store.Hp[s] = MathF.Max(1f, store.Hp[s] - store.MaxHp[s] * 0.03f * scaledDt);
                    store.StatusMask[s] |= (byte)UnitStatusFlags.Chill;
                    if (store.StatusChillTicks[s] < 20) store.StatusChillTicks[s] = 20;
                }
            }
        }
    }

    private void CheckAndEmitTidalWarning(SimWorld world)
    {
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.MoveType[s] != MovementType.Land || (store.Flags[s] & UnitFlags.Building) != 0) continue;
            int tx = world.Pathing.WorldToTileX(store.PosX[s]);
            int ty = world.Pathing.WorldToTileY(store.PosY[s]);
            for (int j = 0; j < TidalShoalCount; j++)
            {
                if (Math.Abs(TidalShoalX[j] - tx) <= 3 && Math.Abs(TidalShoalY[j] - ty) <= 3)
                {
                    PushDispatch(PendingNavalDispatchKind.TidalFloodWarning, (byte)store.TeamId[s], (short)j, store.PosX[s], store.PosY[s]);
                    return;
                }
            }
        }
    }

    private void ApplyTidalTerrainFlip(SimWorld world, TidalPhase phase)
    {
        RwTmxMap map = world.CurrentMap!;
        bool high = phase == TidalPhase.HighTide;
        byte landBit = 1 << (int)MovementType.Land;
        byte waterBit = 1 << (int)MovementType.Water;

        for (int i = 0; i < TidalShoalCount; i++)
        {
            int tx = TidalShoalX[i], ty = TidalShoalY[i];
            int idx = ty * map.Width + tx;
            byte dyn = map.TerrainDynamicGrid[idx];
            if (high)
            {
                map.PassabilityGrid[idx] = (byte)((map.PassabilityGrid[idx] & ~landBit) | waterBit);
                map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.TidalWater, false, TileDynamicFlagsHelper.HasRail(dyn), false);
            }
            else
            {
                map.PassabilityGrid[idx] = (byte)((map.PassabilityGrid[idx] & ~waterBit) | landBit);
                map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Dry, false, TileDynamicFlagsHelper.HasRail(dyn), false);
            }
            world.Pathing.RefreshTilePassabilityFromMask(tx, ty, map.PassabilityGrid[idx]);
        }
    }

    private void StepSubmarineStamina(SimWorld world)
    {
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            ref var st = ref SubStamina[s];
            if (st.Active == 0) continue;

            bool isSub = (store.Flags[s] & UnitFlags.Submerged) != 0 || store.TargetDepthHeight[s] <= -1f;
            if (isSub)
            {
                if (st.StaminaTicks > 0) st.StaminaTicks--;
                if (st.StaminaTicks == 0)
                {
                    st.IsRecharging = 1;
                    store.TargetDepthHeight[s] = 0f;
                }
            }
            else
            {
                ushort regenStep = (ushort)(MaxDiveStaminaTicks / DiveRechargeTicks + 1);
                st.StaminaTicks = (ushort)Math.Min(MaxDiveStaminaTicks, st.StaminaTicks + regenStep);
                if (st.IsRecharging != 0 && st.StaminaTicks >= MaxDiveStaminaTicks)
                    st.IsRecharging = 0;
            }
        }
    }

    private void StepSeaMinesAndSalvageCrates(SimWorld world)
    {
        UnitStore store = world.Store;
        Span<int> candidates = stackalloc int[12];
        for (int i = 0; i < SeaMineCount; i++)
        {
            ref var mine = ref SeaMines[i];
            if (mine.Active == 0) continue;
            int n = world.SpatialGrid.QueryRadius(store, mine.WorldX, mine.WorldY, mine.TriggerRadiusPx, SpatialHashGrid.PlaneGround, candidates);
            for (int k = 0; k < n; k++)
            {
                int u = candidates[k];
                if ((store.Flags[u] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.Air)) != UnitFlags.Active) continue;
                // Strictly ignore allies (IFF) and Hover units (PHASE_15 §3.1)
                if (world.Economy.GetTeam(store.TeamId[u]).Alliance == mine.Alliance) continue;
                MovementType mt = store.MoveType[u];
                if (mt != MovementType.Water && (store.Flags[u] & UnitFlags.Submerged) == 0) continue;

                mine.Active = 0;
                world.Combat.ApplySingleHitWithSynergyForTest(world, world.Registry!, u, mine.Damage, 1f, 1f, mine.TeamId, -1, DamageType.Siege);
                world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, mine.WorldX, mine.WorldY, mine.WorldX, mine.WorldY, 64f, mine.TeamId, 0.55f));
                world.Combat.RecentSounds.Add(new SoundEvent("sea_mine_detonate", mine.WorldX, mine.WorldY));
                break;
            }
        }

        for (int i = 0; i < SalvageCrateCount; i++)
        {
            ref var cr = ref SalvageCrates[i];
            if (cr.Active == 0) continue;
            if (cr.RemainingTicks > 0) cr.RemainingTicks--;
            if (cr.RemainingTicks == 0) { cr.Active = 0; continue; }

            int n = world.SpatialGrid.QueryRadius(store, cr.WorldX, cr.WorldY, 44f, SpatialHashGrid.PlaneGround, candidates);
            if (n > 0)
            {
                int pickerTeam = store.TeamId[candidates[0]];
                world.Economy.GetTeam(pickerTeam).Credits += cr.Amount;
                cr.Active = 0;
            }
        }
    }

    private void StepOffshoreSpires(SimWorld world, float dt)
    {
        if (OffshoreSpireCount == 0) return;
        bool checkCapture = (world.TickNumber & 15) == 0;
        UnitStore store = world.Store;
        Span<int> nearby = stackalloc int[8];
        for (int i = 0; i < OffshoreSpireCount; i++)
        {
            ref var sp = ref OffshoreSpires[i];
            if (sp.Active == 0) continue;
            if (checkCapture)
            {
                int n = world.SpatialGrid.QueryRadius(store, sp.WorldX, sp.WorldY, 120f, SpatialHashGrid.PlaneGround, nearby);
                if (n > 0)
                {
                    sbyte newOwner = (sbyte)store.TeamId[nearby[0]];
                    if (sp.OwnerTeam != newOwner && newOwner >= 0)
                    {
                        sp.OwnerTeam = newOwner;
                        PushDispatch(PendingNavalDispatchKind.OffshoreSpireOpened, (byte)newOwner, (short)i, sp.WorldX, sp.WorldY);
                    }
                }
            }
            if (sp.OwnerTeam >= 0)
            {
                sp.IncomeAccumSec += dt;
                if (sp.IncomeAccumSec >= 1f)
                {
                    sp.IncomeAccumSec -= 1f;
                    world.Economy.GetTeam(sp.OwnerTeam).Credits += 3.75f; // +225/min equivalent
                }
            }
        }
    }

    private static bool FindNearestWaterTile(RwTmxMap map, int sx, int sy, int radius, out int outX, out int outY)
    {
        for (int r = 0; r <= radius; r += 2)
        {
            for (int dy = -r; dy <= r; dy += 2)
            {
                for (int dx = -r; dx <= r; dx += 2)
                {
                    int nx = Math.Clamp(sx + dx, 4, map.Width - 5);
                    int ny = Math.Clamp(sy + dy, 4, map.Height - 5);
                    if (map.IsPassable(nx, ny, MovementType.Water)) { outX = nx; outY = ny; return true; }
                }
            }
        }
        outX = sx; outY = sy;
        return false;
    }
}
