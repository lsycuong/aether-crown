using System;
using System.Threading.Tasks;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    private SimWorld? _targWorld;
    private UnitStore? _targStore;
    private RwUnitRegistry? _targRegistry;
    private int _targActiveCount;
    private float _targDt;
    private long _targTick;
    private int _targScanMask;
    private Action<int>? _targChunkAction;

    private void RunTargetingChunkDispatch(int chunkIdx)
    {
        int start = chunkIdx * TargetChunkSize;
        int end = Math.Min(_targActiveCount, start + TargetChunkSize);
        RunTargetingChunk(chunkIdx, start, end);
    }

    private void RunTargetingChunk(int chunkIdx, int start, int end)
    {
        SimWorld world = _targWorld!;
        UnitStore store = _targStore!;
        RwUnitRegistry registry = _targRegistry!;
        float dt = _targDt;
        long tick = _targTick;
        int scanMask = _targScanMask;

        Span<int> candidates = stackalloc int[24];
        Span<int> multiTargets = stackalloc int[12];
        var localShots = _chunkShotIntents[chunkIdx];
        var localDefenses = _chunkDefenseSlots[chunkIdx];
        var localRipples = _chunkDiveRipples[chunkIdx];
        int[] teamAlliances = _teamAlliances;

        bool stasis = world.Dungeons.IsOverworldStasisActive;
        for (int i = start; i < end; i++)
        {
            int s = store.ActiveIndices[i];
            if (stasis && store.ArenaId[s] == 0)
                continue;
            if (store.ShieldHitTimer[s] > 0f)
                store.ShieldHitTimer[s] = MathF.Max(0f, store.ShieldHitTimer[s] - dt);

            UnitFlags flags = store.Flags[s];
            if ((flags & (UnitFlags.UnderConstruction | UnitFlags.CarriedInTransport)) != 0)
                continue;

            // Realm actors with an active SkillCombat catalog execute 100% through ActorSkillCombatSystem
            if (world.Actors.Catalog != null && world.Actors.UnitProfiles[s].Enabled != 0 && (flags & UnitFlags.Building) == 0)
                continue;

            RwUnitDef? def = registry.GetUnitById(store.TypeId[s]);
            if (def == null) continue;

            StepSubmarineDepth(store, s, def, dt, localRipples);

            UnitCombatCacheFlags cf = def.Attack.CachedFlags;
            bool isLaserDef = (cf & UnitCombatCacheFlags.LaserDefense) != 0 && store.Energy[s] >= 22f;
            bool isAntiNuke = (cf & UnitCombatCacheFlags.AntiNuke) != 0;

            if (isLaserDef || (isAntiNuke && store.Ammo[s] > 0))
                localDefenses.Add(s);

            if (def.Turrets.Count == 0) continue;

            if ((cf & (UnitCombatCacheFlags.NukeSilo | UnitCombatCacheFlags.AntiNuke)) != 0) continue;

            EnsureUnitTurretsInitialized(store, s, def);
            StepUnitTurretsAndTargeting(world, store, s, def, teamAlliances, dt, tick, scanMask, candidates, multiTargets, localShots);
        }
    }

    public void Step(SimWorld world, RwUnitRegistry registry, float dt)
    {
        UnitStore store = world.Store;
        int activeCount = store.ActiveCount;

        if (RecentVfx.Count > 2048)
            RecentVfx.RemoveRange(0, RecentVfx.Count - 1024);
        if (RecentSounds.Count > 256)
            RecentSounds.RemoveRange(0, RecentSounds.Count - 128);

        CombatIntensity = MathF.Max(0f, CombatIntensity - dt * 0.45f);

        world.Economy.FillTeamAlliances(_teamAlliances);
        StepMeleeRingAndRetarget(world, registry, dt);

        long tick = world.TickNumber;
        int scanMask = activeCount > 12000 ? 7 : (activeCount > 4096 ? 3 : 0);
        int numChunks = (activeCount + TargetChunkSize - 1) / TargetChunkSize;

        for (int c = 0; c < numChunks; c++)
        {
            _chunkShotIntents[c].Clear();
            _chunkDefenseSlots[c].Clear();
            _chunkDiveRipples[c].Clear();
        }

        // 1. Parallel submarine depth transitions, target acquisition, turret kinematics & fire intents
        // Pre-bind state to avoid per-tick local-function/lambda closure allocations
        _targWorld = world;
        _targStore = store;
        _targRegistry = registry;
        _targActiveCount = activeCount;
        _targDt = dt;
        _targTick = tick;
        _targScanMask = scanMask;

        if (numChunks <= 1)
        {
            if (activeCount > 0)
                RunTargetingChunk(0, 0, activeCount);
        }
        else
        {
            _targChunkAction ??= RunTargetingChunkDispatch;
            Parallel.For(0, numChunks, _targChunkAction);
        }

        bool anyDefenseQueued = false;
        for (int c = 0; c < numChunks; c++)
        {
            List<(int Slot, bool Submerged)> ripples = _chunkDiveRipples[c];
            for (int r = 0; r < ripples.Count; r++)
            {
                int slot = ripples[r].Slot;
                RecentVfx.Add(new VfxEvent(VfxKind.SubDiveRipple, store.PosX[slot], store.PosY[slot], store.PosX[slot], store.PosY[slot], store.Radius[slot] * 1.4f, store.TeamId[slot], 0.55f));
            }
            if (_chunkDefenseSlots[c].Count > 0)
                anyDefenseQueued = true;
        }

        Span<int> splashVictims = stackalloc int[96];

        // 2. Apply queued defense interceptions (laserDefence & AntiNuke)
        if (anyDefenseQueued && Projectiles.ActiveCount > 0)
        {
            bool useProjGrid = Projectiles.ActiveCount > 32 && world.CurrentMap != null;
            if (useProjGrid)
                BuildProjectileDefenseGrid(world.CurrentMap!);

            for (int c = 0; c < numChunks; c++)
            {
                List<int> defs = _chunkDefenseSlots[c];
                for (int d = 0; d < defs.Count; d++)
                {
                    int defSlot = defs[d];
                    RwUnitDef? def = registry.GetUnitById(store.TypeId[defSlot]);
                    if (def == null) continue;
                    UnitCombatCacheFlags dcf = def.Attack.CachedFlags;
                    if ((dcf & UnitCombatCacheFlags.LaserDefense) != 0 && store.Energy[defSlot] >= 22f)
                    {
                        float lRange = def.Core.NanoRange > 0 ? def.Core.NanoRange : MathF.Max(175f, def.Attack.MaxAttackRange);
                        if (useProjGrid)
                            TryInterceptNormalProjectileGrid(world, defSlot, lRange);
                        else
                            TryInterceptNormalProjectile(world, defSlot, lRange);
                    }
                    else if ((dcf & UnitCombatCacheFlags.AntiNuke) != 0 && store.Ammo[defSlot] > 0)
                    {
                        float aRange = def.Core.NanoRange > 0 ? def.Core.NanoRange : MathF.Max(540f, def.Attack.MaxAttackRange);
                        if (useProjGrid)
                            TryInterceptNukeFast(world, defSlot, aRange);
                        else
                            TryInterceptNuke(world, defSlot, aRange);
                    }
                }
            }
        }

        // 3. Emit projectile spawns & instant beams from parallel phase
        EmitShotIntentsSharded(world, registry, numChunks, splashVictims);

        // 4. Integrate active projectiles (parallelized above 256 active projectiles)
        StepProjectilesParallel(world, registry, dt, splashVictims);

        // 5. Tick 6 elemental statuses, terrain fire/tar hazards, Aegis regen, and SmartGate proximity locks
        StepStatusesAndHazards(world, registry, dt);
    }

    private void StepSubmarineDepth(UnitStore store, int s, RwUnitDef def, float dt, List<(int Slot, bool Submerged)> ripples)
    {
        if (store.MoveType[s] != MovementType.Water && def.Movement.TargetHeight >= 0f)
            return;

        float targetZ = store.TargetDepthHeight[s];
        float curZ = store.Height[s];
        if (MathF.Abs(curZ - targetZ) > 0.005f)
        {
            float maxRate = MathF.Abs(curZ - targetZ) > 2f ? 4.8f : 1.2f;
            float accel = 0.003f * 3600f * dt;
            store.DiveSpeed[s] = MathF.Min(maxRate, store.DiveSpeed[s] + accel);
            float step = store.DiveSpeed[s] * dt;
            if (MathF.Abs(targetZ - curZ) <= step)
                curZ = targetZ;
            else
                curZ += MathF.Sign(targetZ - curZ) * step;

            bool wasSub = (store.Flags[s] & UnitFlags.Submerged) != 0;
            bool nowSub = curZ <= -1.0f;
            store.Height[s] = curZ;
            if (nowSub) store.Flags[s] |= UnitFlags.Submerged;
            else store.Flags[s] &= ~UnitFlags.Submerged;

            if (wasSub != nowSub)
                ripples.Add((s, nowSub));
        }
        else
        {
            if (curZ <= -1.0f) store.Flags[s] |= UnitFlags.Submerged;
            else store.Flags[s] &= ~UnitFlags.Submerged;
        }
    }

    private void BuildProjectileDefenseGrid(RwTmxMap map)
    {
        int gw = Math.Max(1, (int)MathF.Ceiling(map.WorldWidth / ProjGridCellSize));
        int gh = Math.Max(1, (int)MathF.Ceiling(map.WorldHeight / ProjGridCellSize));
        _projGridW = gw;
        _projGridH = gh;
        int totalCells = gw * gh;
        if (_projCellCounts.Length < totalCells)
        {
            _projCellCounts = new int[totalCells];
            _projCellStart = new int[totalCells + 1];
            _projCellWrite = new int[totalCells];
        }
        else
        {
            Array.Clear(_projCellCounts, 0, totalCells);
        }

        _nukeProjSlots.Clear();
        int pCount = Projectiles.ActiveCount;
        float invCell = 1f / ProjGridCellSize;
        for (int i = 0; i < pCount; i++)
        {
            int p = Projectiles.ActiveIndices[i];
            if (!Projectiles.Active[p]) continue;
            if (Projectiles.Kind[p] == ProjectileKind.Nuke)
            {
                _nukeProjSlots.Add(p);
                continue;
            }
            int cx = Math.Clamp((int)(Projectiles.X[p] * invCell), 0, gw - 1);
            int cy = Math.Clamp((int)(Projectiles.Y[p] * invCell), 0, gh - 1);
            _projCellCounts[cy * gw + cx]++;
        }

        int sum = 0;
        for (int c = 0; c < totalCells; c++)
        {
            _projCellStart[c] = sum;
            _projCellWrite[c] = sum;
            sum += _projCellCounts[c];
        }
        _projCellStart[totalCells] = sum;

        for (int i = 0; i < pCount; i++)
        {
            int p = Projectiles.ActiveIndices[i];
            if (!Projectiles.Active[p] || Projectiles.Kind[p] == ProjectileKind.Nuke) continue;
            int cx = Math.Clamp((int)(Projectiles.X[p] * invCell), 0, gw - 1);
            int cy = Math.Clamp((int)(Projectiles.Y[p] * invCell), 0, gh - 1);
            int cIdx = cy * gw + cx;
            _projSortedSlots[_projCellWrite[cIdx]++] = p;
        }
    }

    public static bool IsSubmergedVisibleToAlliance(SimWorld world, int targetSlot, int viewerAlliance)
    {
        UnitStore store = world.Store;
        if ((store.Flags[targetSlot] & UnitFlags.Submerged) == 0 && store.Height[targetSlot] > -1.0f)
            return true;
        if (world.Economy.GetTeam(store.TeamId[targetSlot]).Alliance == viewerAlliance)
            return true;

        float tx = store.PosX[targetSlot];
        float ty = store.PosY[targetSlot];
        if (world.Naval.IsPositionRevealedBySonar(viewerAlliance, tx, ty))
            return true;
        Span<int> nearby = stackalloc int[32];
        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = world.SpatialGrid.QueryRadius(store, tx, ty, 300f, plane, nearby);
            for (int i = 0; i < n; i++)
            {
                int u = nearby[i];
                if (world.Economy.GetTeam(store.TeamId[u]).Alliance != viewerAlliance) continue;
                RwUnitDef? uDef = world.Registry?.GetUnitById(store.TypeId[u]);
                if (uDef == null || !CanUnitDetectUnderwater(uDef)) continue;
                float detectR = MathF.Max(180f, MathF.Max(store.AttackRange[u], store.SightRange[u] * 14f));
                float dx = store.PosX[u] - tx;
                float dy = store.PosY[u] - ty;
                if (dx * dx + dy * dy <= detectR * detectR)
                    return true;
            }
        }
        return false;
    }

    private static bool CanUnitDetectUnderwater(RwUnitDef def)
    {
        if (def.Attack.CanAttackUnderwaterUnits) return true;
        for (int i = 0; i < def.Turrets.Count; i++)
            if (def.Turrets[i].CanAttackUnderwaterUnits == true)
                return true;
        return false;
    }

    private static bool CanEngageTarget(
        SimWorld world,
        UnitStore store,
        RwUnitDef atkDef,
        TurretDef? turretDef,
        int targetSlot,
        bool attackerSubmerged)
    {
        UnitFlags tf = store.Flags[targetSlot];
        MovementType tm = store.MoveType[targetSlot];
        bool isAir = (tf & UnitFlags.Air) != 0 || tm == MovementType.Air;
        bool isSubmerged = (tf & UnitFlags.Submerged) != 0 || store.Height[targetSlot] <= -1.0f;

        bool canAir = turretDef?.CanAttackFlyingUnits ?? (attackerSubmerged ? false : atkDef.Attack.CanAttackFlyingUnits);
        bool canUnderwater = turretDef?.CanAttackUnderwaterUnits ?? (attackerSubmerged || atkDef.Attack.CanAttackUnderwaterUnits);
        bool canLand = turretDef?.CanAttackLandUnits ?? atkDef.Attack.CanAttackLandUnits;
        bool canNotTouchingWater = turretDef?.CanAttackNotTouchingWaterUnits ?? atkDef.Attack.CanAttackNotTouchingWaterUnits;

        if (isAir) return canAir;
        if (isSubmerged) return canUnderwater;
        if (!canLand) return false;

        // Java units.y.k(am): submerged attacker (ah() == false) or unit with canAttackNotTouchingWaterUnits=false
        // can only attack surface targets touching water (cH() == true).
        if (attackerSubmerged || !canNotTouchingWater)
            return IsTouchingWater(world, store, targetSlot, tm);

        return true;
    }

    private static bool IsTouchingWater(SimWorld world, UnitStore store, int slot, MovementType moveType)
    {
        if (moveType is MovementType.Water or MovementType.Hover or MovementType.OverCliffWater)
            return true;
        if (world.CurrentMap == null) return false;
        int tx = world.Pathing.WorldToTileX(store.PosX[slot]);
        int ty = world.Pathing.WorldToTileY(store.PosY[slot]);
        TileTerrainFlags flags = world.CurrentMap.GetTerrainFlags(tx, ty);
        return (flags & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.ShallowWater)) != 0;
    }
}
