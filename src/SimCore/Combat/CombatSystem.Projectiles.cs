using System;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    private UnitStore? _projStore;
    private int _projCount;
    private float _projDt;
    private Action<int>? _projChunkAction;

    private void RunProjectileChunkDispatch(int chunkIdx)
    {
        int start = chunkIdx * ProjChunkSize;
        int end = Math.Min(_projCount, start + ProjChunkSize);
        IntegrateProjectileChunk(chunkIdx, start, end, _projStore!, _projDt);
    }

    private void EmitShotIntentsSharded(SimWorld world, RwUnitRegistry registry, int numChunks, Span<int> splashVictims)
    {
        for (int c = 0; c < numChunks; c++)
        {
            var shots = _chunkShotIntents[c];
            for (int i = 0; i < shots.Count; i++)
            {
                ShotIntent si = shots[i];
                if (!string.IsNullOrEmpty(si.SfxName))
                    RecentSounds.Add(new SoundEvent(si.SfxName, si.StartX, si.StartY));

                if (!si.Instant)
                {
                    RwUnitDef? sDef = registry.GetUnitById(si.ShooterTypeId);
                    float turScale = sDef != null ? Math.Clamp(sDef.Attack.TurretSize / 16f, 0.7f, 2.0f) : 1f;
                    float ddx = si.TargetX - si.StartX, ddy = si.TargetY - si.StartY;
                    float dLen = MathF.Sqrt(ddx * ddx + ddy * ddy);
                    float nx = dLen > 0.01f ? ddx / dLen : 1f;
                    float ny = dLen > 0.01f ? ddy / dLen : 0f;
                    float muzzleRadius = Math.Clamp(si.DrawSize, 0.65f, 2.5f) * turScale * (si.LargeHitEffect ? 12f : 7.5f);
                    RecentVfx.Add(new VfxEvent(VfxKind.MuzzleFlash, si.StartX, si.StartY, si.StartX + nx * muzzleRadius, si.StartY + ny * muzzleRadius, muzzleRadius, si.TeamId, 0.14f, si.ColorRgba, si.ShooterTypeId, si.TurretIndex));
                    if (sDef != null && si.TurretIndex < sDef.Turrets.Count && sDef.Turrets[si.TurretIndex].HasCustomShootFlame)
                    {
                        world.Economy.SpawnCustomEffects(world, si.ShooterSlot, sDef, sDef.Turrets[si.TurretIndex].ShootFlame);
                    }
                    Projectiles.Spawn(
                        si.ShooterSlot, si.TeamId, si.Kind, si.StartX, si.StartY, si.TargetX, si.TargetY,
                        si.TargetSlot, si.TargetGen, si.Speed, si.MaxLife, si.DirectDamage, si.AreaDamage, si.AreaRadius,
                        si.ShieldMult, si.TargetSpeed, si.TargetSpeedAccel, si.TurnSpeedRadPerSec, si.TurnSpeedNearRadPerSec,
                        si.StartZ, si.InitialVz, si.Gravity, si.DrawSize, si.Frame, si.ColorRgba, si.ShooterTypeId, si.TurretIndex,
                        si.HitsUnderwater, si.HitsAir, si.LargeHitEffect, si.TrailEffect, si.TrailRateSec, si.HitSound,
                        si.DeflectionPower, si.BuildingMult, si.WobbleAmp, si.WobbleFreqSec,
                        si.AreaHitUnderwaterAlways, si.AreaHitAirAndLandSameTime, si.Invisible,
                        si.ProjDamageType, si.StatusApply, si.StatusDurationSec, si.CreatesCrater, si.CraterRadius,
                        si.GroundsFlying, si.HealAmount, si.SanctifiesAllies);
                }
                else if (si.IsMeleeStrike)
                {
                    ExecuteMeleeCleaveAndCharge(world, registry, in si, splashVictims);
                }
                else
                {
                    RecentVfx.Add(new VfxEvent(si.InstantVfx, si.StartX, si.StartY, si.TargetX, si.TargetY, si.AreaRadius > 0f ? 5f : 3f, si.TeamId, si.InstantVfx == VfxKind.Lightning ? 0.28f : 0.22f, si.ColorRgba, si.ShooterTypeId, si.TurretIndex));
                    ApplyDamageWithSynergy(world, registry, si.TargetSlot, si.DirectDamage, si.AreaDamage, si.AreaRadius,
                        si.ShieldMult, si.BuildingMult, si.HitsUnderwater, si.HitsAir, si.AreaHitUnderwaterAlways, si.AreaHitAirAndLandSameTime,
                        splashVictims, impactX: si.TargetX, impactY: si.TargetY, attackerTeam: si.TeamId, attackerSlot: si.ShooterSlot,
                        si.ProjDamageType, si.StatusApply, si.StatusDurationSec, si.GroundsFlying);
                    if (si.LargeHitEffect && (si.DirectDamage + si.AreaDamage >= 120f || si.AreaRadius >= 45f))
                    {
                        RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, si.TargetX, si.TargetY, si.TargetX, si.TargetY, MathF.Max(75f, si.AreaRadius * 1.4f), si.TeamId, 0.45f, si.ColorRgba));
                    }
                }
            }
        }
    }

    private void StepProjectilesParallel(SimWorld world, RwUnitRegistry registry, float dt, Span<int> splashVictims)
    {
        UnitStore store = world.Store;
        int pCount = Projectiles.ActiveCount;
        if (pCount == 0) return;

        int numChunks = (pCount + ProjChunkSize - 1) / ProjChunkSize;
        for (int c = 0; c < numChunks; c++)
        {
            _projDetonateShards[c].Clear();
            _projDespawnShards[c].Clear();
            _projTrailShards[c].Clear();
        }

        if (numChunks <= 1)
        {
            IntegrateProjectileChunk(0, 0, pCount, store, dt);
        }
        else
        {
            _projStore = store;
            _projCount = pCount;
            _projDt = dt;
            _projChunkAction ??= RunProjectileChunkDispatch;
            System.Threading.Tasks.Parallel.For(0, numChunks, _projChunkAction);
        }

        for (int c = 0; c < numChunks; c++)
        {
            var trails = _projTrailShards[c];
            for (int t = 0; t < trails.Count; t++)
                RecentVfx.Add(trails[t]);

            var dets = _projDetonateShards[c];
            for (int d = 0; d < dets.Count; d++)
            {
                int p = dets[d];
                if (!Projectiles.Active[p]) continue;
                DetonateProjectile(world, registry, p, splashVictims);
                Projectiles.Despawn(p);
            }

            var exps = _projDespawnShards[c];
            for (int e = 0; e < exps.Count; e++)
            {
                int p = exps[e];
                if (Projectiles.Active[p])
                    Projectiles.Despawn(p);
            }
        }
    }

    private void IntegrateProjectileChunk(int chunkIdx, int start, int end, UnitStore store, float dt)
    {
        var dets = _projDetonateShards[chunkIdx];
        var exps = _projDespawnShards[chunkIdx];
        var trails = _projTrailShards[chunkIdx];

        for (int i = start; i < end; i++)
        {
            int p = Projectiles.ActiveIndices[i];
            if (!Projectiles.Active[p]) continue;

            Projectiles.Life[p] += dt;
            if (Projectiles.Life[p] >= Projectiles.MaxLife[p])
            {
                exps.Add(p);
                continue;
            }

            if (Projectiles.TargetSpeed[p] >= 0f)
                Projectiles.Speed[p] = MoveTowards(Projectiles.Speed[p], Projectiles.TargetSpeed[p], Projectiles.TargetSpeedAccel[p] * dt);

            if (Projectiles.Gravity[p] > 0f || Projectiles.Vz[p] != 0f)
            {
                Projectiles.Vz[p] -= Projectiles.Gravity[p] * dt;
                Projectiles.Z[p] = MathF.Max(0f, Projectiles.Z[p] + Projectiles.Vz[p] * dt);
            }

            int ts = Projectiles.TargetSlot[p];
            if (ts >= 0 && store.IsAlive(new UnitHandle(ts, Projectiles.TargetGen[p])))
            {
                float tx = store.PosX[ts];
                float ty = store.PosY[ts];
                Projectiles.TargetX[p] = tx;
                Projectiles.TargetY[p] = ty;

                if (Projectiles.TurnSpeedRadPerSec[p] > 0f)
                {
                    float dx = tx - Projectiles.X[p];
                    float dy = ty - Projectiles.Y[p];
                    float dSq = dx * dx + dy * dy;
                    if (dSq > 0.001f)
                    {
                        float curAng = MathF.Atan2(Projectiles.Vy[p], Projectiles.Vx[p]);
                        float targetAng = MathF.Atan2(dy, dx);
                        float turnRate = (dSq < 225f && Projectiles.TurnSpeedNearRadPerSec[p] > 0f)
                            ? Projectiles.TurnSpeedNearRadPerSec[p]
                            : Projectiles.TurnSpeedRadPerSec[p];
                        float diff = WrapAngle(targetAng - curAng);
                        float step = turnRate * dt;
                        float nextAng = MathF.Abs(diff) <= step ? targetAng : curAng + MathF.Sign(diff) * step;
                        Projectiles.Vx[p] = MathF.Cos(nextAng) * Projectiles.Speed[p];
                        Projectiles.Vy[p] = MathF.Sin(nextAng) * Projectiles.Speed[p];
                    }
                }
                else
                {
                    float d = MathF.Sqrt((tx - Projectiles.X[p]) * (tx - Projectiles.X[p]) + (ty - Projectiles.Y[p]) * (ty - Projectiles.Y[p]));
                    if (d > 0.001f)
                    {
                        Projectiles.Vx[p] = ((tx - Projectiles.X[p]) / d) * Projectiles.Speed[p];
                        Projectiles.Vy[p] = ((ty - Projectiles.Y[p]) / d) * Projectiles.Speed[p];
                    }
                }
            }
            else if (Projectiles.TargetSpeed[p] >= 0f)
            {
                float curSpeedSq = Projectiles.Vx[p] * Projectiles.Vx[p] + Projectiles.Vy[p] * Projectiles.Vy[p];
                if (curSpeedSq > 0.001f)
                {
                    float inv = Projectiles.Speed[p] / MathF.Sqrt(curSpeedSq);
                    Projectiles.Vx[p] *= inv;
                    Projectiles.Vy[p] *= inv;
                }
            }

            Projectiles.X[p] += Projectiles.Vx[p] * dt;
            Projectiles.Y[p] += Projectiles.Vy[p] * dt;
            if (Projectiles.WobbleAmp[p] > 0f)
            {
                Projectiles.WobblePhase[p] += (MathF.Tau / Projectiles.WobbleFreq[p]) * dt;
                float spd = MathF.Max(1f, Projectiles.Speed[p]);
                float wobble = MathF.Cos(Projectiles.WobblePhase[p]) * Projectiles.WobbleAmp[p] * 40f * dt;
                Projectiles.X[p] += (-Projectiles.Vy[p] / spd) * wobble;
                Projectiles.Y[p] += (Projectiles.Vx[p] / spd) * wobble;
            }

            if (Projectiles.TrailEffect[p])
            {
                Projectiles.TrailTimer[p] += dt;
                if (Projectiles.TrailTimer[p] >= Projectiles.TrailRateSec[p])
                {
                    Projectiles.TrailTimer[p] = 0f;
                    VfxKind trailKind = Projectiles.Kind[p] == ProjectileKind.Torpedo ? VfxKind.WaterSplash : VfxKind.SmokeTrail;
                    trails.Add(new VfxEvent(trailKind, Projectiles.X[p], Projectiles.Y[p], Projectiles.X[p], Projectiles.Y[p],
                        Projectiles.Kind[p] == ProjectileKind.Nuke ? 12f : 5.5f, Projectiles.TeamId[p], 0.35f, Projectiles.ColorRgba[p]));
                }
            }

            float rx = Projectiles.TargetX[p] - Projectiles.X[p];
            float ry = Projectiles.TargetY[p] - Projectiles.Y[p];
            float hitStep = Projectiles.Speed[p] * dt + 10f;
            if (rx * rx + ry * ry <= hitStep * hitStep)
                dets.Add(p);
        }
    }

    private void DetonateProjectile(SimWorld world, RwUnitRegistry registry, int p, Span<int> splashVictims)
    {
        float x = Projectiles.TargetX[p];
        float y = Projectiles.TargetY[p];
        bool isNuke = Projectiles.Kind[p] == ProjectileKind.Nuke;

        RecentVfx.Add(new VfxEvent(
            isNuke ? VfxKind.NukeExplosion : VfxKind.Explosion,
            x, y, x, y,
            MathF.Max(Projectiles.LargeHitEffect[p] ? 26f : 14f, Projectiles.AreaRadius[p]),
            Projectiles.TeamId[p],
            isNuke ? 1.4f : (Projectiles.LargeHitEffect[p] ? 0.5f : 0.32f),
            Projectiles.ColorRgba[p],
            Projectiles.OwnerTypeId[p],
            Projectiles.TurretIdx[p]));

        if (isNuke)
        {
            RecentSounds.Add(new SoundEvent("nuke_explode", x, y, AlwaysPlay: true));
            RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, x, y, x, y, MathF.Max(240f, Projectiles.AreaRadius[p] * 1.35f), Projectiles.TeamId[p], 1.0f));
        }
        else
        {
            if (Projectiles.HitSound[p] && (Projectiles.Kind[p] == ProjectileKind.HomingMissile || Projectiles.LargeHitEffect[p]))
                RecentSounds.Add(new SoundEvent("missile_hit", x, y));
            if (Projectiles.LargeHitEffect[p] && (Projectiles.DirectDamage[p] + Projectiles.AreaDamage[p] >= 120f || Projectiles.AreaRadius[p] >= 45f))
                RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, x, y, x, y, MathF.Max(75f, Projectiles.AreaRadius[p] * 1.45f), Projectiles.TeamId[p], 0.45f));
        }

        bool overWater = false;
        if (world.CurrentMap != null)
        {
            int itx = world.Pathing.WorldToTileX(x);
            int ity = world.Pathing.WorldToTileY(y);
            overWater = (world.CurrentMap.GetTerrainFlags(itx, ity) & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.ShallowWater)) != 0;
        }
        if (overWater)
        {
            RecentVfx.Add(new VfxEvent(VfxKind.WaterSplash, x, y, x, y, MathF.Max(16f, Projectiles.AreaRadius[p] * 0.8f), Projectiles.TeamId[p], 0.45f));
        }
        else if (MaxScorchMarks == 0 || ScorchMarks.Count < MaxScorchMarks)
        {
            ScorchMarks.Add(new VfxEvent(VfxKind.ScorchMark, x, y, x, y, isNuke ? 240f : (Projectiles.LargeHitEffect[p] ? 30f : 20f), Projectiles.TeamId[p], 9999f));
        }

        RwUnitDef? ownerDef = registry.GetUnitById(Projectiles.OwnerTypeId[p]);
        if (ownerDef != null && Projectiles.TurretIdx[p] < ownerDef.Turrets.Count)
        {
            TurretDef tdExp = ownerDef.Turrets[Projectiles.TurretIdx[p]];
            ProjectileDef? pdExp = tdExp.CachedProjectile ??
                (!string.IsNullOrEmpty(tdExp.ProjectileName) && ownerDef.ProjectilesByName.TryGetValue(tdExp.ProjectileName, out var foundPd) ? foundPd : null);
            if (pdExp != null && pdExp.HasCustomExplodeEffect)
            {
                int ownerSlot = Projectiles.OwnerSlot[p];
                if (ownerSlot >= 0 && (uint)ownerSlot < UnitStore.Capacity)
                    world.Economy.SpawnCustomEffects(world, ownerSlot, ownerDef, pdExp.ExplodeEffect, overrideX: x, overrideY: y);
            }
        }

        ApplyDamageWithSynergy(
            world, registry, Projectiles.TargetSlot[p], Projectiles.DirectDamage[p], Projectiles.AreaDamage[p],
            Projectiles.AreaRadius[p], Projectiles.ShieldMultiplier[p], Projectiles.BuildingDamageMult[p],
            Projectiles.HitsUnderwater[p], Projectiles.HitsAir[p], Projectiles.AreaHitUnderwaterAlways[p],
            Projectiles.AreaHitAirAndLandSameTime[p], splashVictims, impactX: x, impactY: y,
            attackerTeam: Projectiles.TeamId[p], attackerSlot: Projectiles.OwnerSlot[p],
            Projectiles.ProjDamageType[p], Projectiles.StatusApply[p], Projectiles.StatusDurationSec[p],
            Projectiles.GroundsFlying[p]);

        ApplyTerrainScarOnImpact(
            world, x, y, Projectiles.ProjDamageType[p], Projectiles.StatusApply[p],
            Projectiles.CreatesCrater[p], Projectiles.CraterRadius[p],
            Projectiles.DirectDamage[p] + Projectiles.AreaDamage[p], Projectiles.TeamId[p]);

        if (isNuke || Projectiles.AreaRadius[p] >= 18f || Projectiles.AreaDamage[p] >= 20f)
            world.Economy.DamageTreesInRadius(world, x, y, MathF.Max(22f, Projectiles.AreaRadius[p]), MathF.Max(30f, Projectiles.AreaDamage[p] + Projectiles.DirectDamage[p] * 0.5f));
    }

    private void ApplyDamageWithSynergy(
        SimWorld world, RwUnitRegistry registry, int directTargetSlot, float directDamage, float areaDamage,
        float areaRadius, float shieldMult, float buildingMult, bool hitsUnderwater, bool hitsAir,
        bool areaHitUnderwaterAlways, bool areaHitAirAndLandSameTime, Span<int> splashVictims,
        float impactX, float impactY, int attackerTeam, int attackerSlot,
        DamageType dmgType, UnitStatusFlags statusApply, float statusDurationSec, bool groundsFlying)
    {
        UnitStore store = world.Store;
        if (directTargetSlot >= 0 && (uint)directTargetSlot < UnitStore.Capacity &&
            (store.Flags[directTargetSlot] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active &&
            directDamage > 0f &&
            CanProjectileHitUnit(store, directTargetSlot, hitsUnderwater, hitsAir))
        {
            ApplySingleHitWithSynergy(world, registry, directTargetSlot, directDamage, shieldMult, buildingMult, splashVictims,
                attackerTeam, attackerSlot, dmgType, statusApply, statusDurationSec, groundsFlying, isDirectHit: true, impactX, impactY);

            // Combo #10: Prism Refraction (Arcane hits split secondary 65% beam to nearby enemy)
            if (dmgType == DamageType.Arcane && CanTriggerCombo(store, directTargetSlot, ComboKind.PrismRefraction, (int)world.TickNumber, 2))
            {
                int n = world.SpatialGrid.QueryRadius(store, store.PosX[directTargetSlot], store.PosY[directTargetSlot], 110f, SpatialHashGrid.PlaneGround, splashVictims);
                for (int i = 0; i < n; i++)
                {
                    int sec = splashVictims[i];
                    if (sec == directTargetSlot || store.TeamId[sec] == attackerTeam) continue;
                    RecentVfx.Add(new VfxEvent(VfxKind.Beam, store.PosX[directTargetSlot], store.PosY[directTargetSlot], store.PosX[sec], store.PosY[sec], 3f, attackerTeam, 0.22f, 0xCC88FFFFu));
                    ApplySingleHit(world, registry, sec, directDamage * 0.65f, shieldMult, buildingMult, splashVictims, attackerTeam, attackerSlot);
                    break;
                }
            }
        }

        if (areaDamage > 0f && areaRadius > 1f)
        {
            int groundCount = world.SpatialGrid.QueryRadius(store, impactX, impactY, areaRadius, SpatialHashGrid.PlaneGround, splashVictims);
            for (int i = 0; i < groundCount; i++)
            {
                int victim = splashVictims[i];
                if (victim == directTargetSlot) continue;
                if (!CanProjectileHitUnit(store, victim, hitsUnderwater || areaHitUnderwaterAlways, hitsAir)) continue;
                float d = MathF.Sqrt((store.PosX[victim] - impactX) * (store.PosX[victim] - impactX) + (store.PosY[victim] - impactY) * (store.PosY[victim] - impactY));
                if (d <= areaRadius)
                {
                    float falloff = MathF.Max(0.15f, 1f - (d / areaRadius));
                    ApplySingleHitWithSynergy(world, registry, victim, areaDamage * falloff, shieldMult, buildingMult, splashVictims,
                        attackerTeam, attackerSlot, dmgType, statusApply, statusDurationSec, groundsFlying, isDirectHit: false, impactX, impactY);
                }
            }

            if (hitsAir || areaHitAirAndLandSameTime)
            {
                int airCount = world.SpatialGrid.QueryRadius(store, impactX, impactY, areaRadius, SpatialHashGrid.PlaneAir, splashVictims);
                for (int i = 0; i < airCount; i++)
                {
                    int victim = splashVictims[i];
                    if (victim == directTargetSlot) continue;
                    float d = MathF.Sqrt((store.PosX[victim] - impactX) * (store.PosX[victim] - impactX) + (store.PosY[victim] - impactY) * (store.PosY[victim] - impactY));
                    if (d <= areaRadius)
                    {
                        float falloff = MathF.Max(0.15f, 1f - (d / areaRadius));
                        ApplySingleHitWithSynergy(world, registry, victim, areaDamage * falloff, shieldMult, buildingMult, splashVictims,
                            attackerTeam, attackerSlot, dmgType, statusApply, statusDurationSec, groundsFlying, isDirectHit: false, impactX, impactY);
                    }
                }
            }
        }
    }
}
