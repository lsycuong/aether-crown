using System;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    private void EnsureUnitTurretsInitialized(UnitStore store, int s, RwUnitDef def)
    {
        if (_initUnitGen[s] == store.Gen[s] && _initUnitType[s] == store.TypeId[s])
            return;

        _initUnitGen[s] = store.Gen[s];
        _initUnitType[s] = store.TypeId[s];
        int count = Math.Min(def.Turrets.Count, MaxTurretsPerUnit);
        int b = s * MaxTurretsPerUnit;
        float bodyHeading = def.Core.IsBuilding ? 0f : store.Heading[s];
        for (int t = 0; t < count; t++)
        {
            TurretDef td = def.Turrets[t];
            TurretHeadings[b + t] = WrapAngle(bodyHeading + td.IdleDir * DegToRad);
            TurretTurnVelocities[b + t] = 0f;
            TurretWarmups[b + t] = 0f;
            TurretRecoilElapsed[b + t] = 999f;
            TurretTargetSlots[b + t] = -1;
            TurretTargetGens[b + t] = 0u;
            TurretCooldowns[b + t] = td.LinkDelayTurretIndex >= 0 ? LinkedBlockedCooldown : 0f;
            _turretOddShot[b + t] = 0;
            _turretIdleHold[b + t] = 0f;
        }
        store.TurretHeading[s] = count > 0 ? TurretHeadings[b] : bodyHeading;
    }

    private void StepUnitTurretsAndTargeting(
        SimWorld world,
        UnitStore store,
        int s,
        RwUnitDef def,
        int[] teamAlliances,
        float dt,
        long tick,
        int scanMask,
        Span<int> candidates,
        Span<int> multiTargets,
        List<ShotIntent> localShots)
    {
        int turretCount = Math.Min(def.Turrets.Count, MaxTurretsPerUnit);
        int cdBase = s * MaxTurretsPerUnit;
        UnitFlags flags = store.Flags[s];
        bool attackerSubmerged = (flags & UnitFlags.Submerged) != 0 || store.Height[s] <= -1.0f;
        UnitCombatCacheFlags cf = def.Attack.CachedFlags;

        for (int t = 0; t < turretCount; t++)
        {
            if (TurretCooldowns[cdBase + t] > 0f && TurretCooldowns[cdBase + t] < 8000f)
                TurretCooldowns[cdBase + t] = MathF.Max(0f, TurretCooldowns[cdBase + t] - dt);
            if (TurretRecoilElapsed[cdBase + t] < 10f)
                TurretRecoilElapsed[cdBase + t] += dt;
            if (_turretIdleHold[cdBase + t] > 0f)
                _turretIdleHold[cdBase + t] = MathF.Max(0f, _turretIdleHold[cdBase + t] - dt);
        }

        float maxRange = MathF.Max(28f, def.Attack.MaxAttackRange);
        float acquireRange = (store.Order[s] == OrderType.None && (flags & UnitFlags.Building) == 0)
            ? MathF.Max(maxRange, MathF.Min(maxRange + 75f, store.SightRange[s] * 14f))
            : maxRange;
        if (attackerSubmerged && (cf & UnitCombatCacheFlags.SubName) != 0)
            acquireRange = MathF.Min(acquireRange, 195f);

        // Wall Bastion Pylon +15% range bonus for nearby watchtowers/turrets
        if ((flags & UnitFlags.Building) != 0 && def.Core.IsWallPylon)
            acquireRange *= 1.15f;

        int myTeam = store.TeamId[s];
        int myAlliance = (uint)myTeam < EconomyAndBuildSystem.MaxTeams ? teamAlliances[myTeam] : world.Economy.GetTeam(myTeam).Alliance;
        float myX = store.PrevPosX[s];
        float myY = store.PrevPosY[s];
        float bestDistSq = acquireRange * acquireRange;
        int targetSlot = -1;
        int multiCount = 0;
        bool multiTarget = def.Attack.TurretMultiTargeting || turretCount > 1;
        bool lockExplicitTarget = store.Order[s] == OrderType.AttackTarget;

        int curTs = store.TargetSlot[s];
        bool curTsAlive = curTs >= 0 && store.IsAlive(new UnitHandle(curTs, store.TargetGen[s])) &&
            store.ArenaId[curTs] == store.ArenaId[s] &&
            (store.Flags[curTs] & UnitFlags.CarriedInTransport) == 0;
        if (curTsAlive && def.Attack.CanAttack)
        {
            int tTeam = store.TeamId[curTs];
            int tAlly = (uint)tTeam < EconomyAndBuildSystem.MaxTeams ? teamAlliances[tTeam] : world.Economy.GetTeam(tTeam).Alliance;
            bool hostile = world.DiplomacyMaskActive ? world.AreTeamsHostile(myTeam, tTeam) : (tAlly != myAlliance);
            if (tTeam != myTeam && hostile &&
                CanEngageAnyTurret(world, store, def, curTs, attackerSubmerged))
            {
                float dx = store.PrevPosX[curTs] - myX;
                float dy = store.PrevPosY[curTs] - myY;
                float dSq = dx * dx + dy * dy;
                float effAcquire = (cf & UnitCombatCacheFlags.IsMelee) != 0
                    ? GetMeleeEffectiveRange(store, s, curTs, acquireRange)
                    : acquireRange + MathF.Max(0f, store.Radius[curTs] - 10f);
                if (dSq <= effAcquire * effAcquire)
                {
                    targetSlot = curTs;
                    bestDistSq = dSq;
                    multiTargets[multiCount++] = curTs;
                }
            }
            else
            {
                curTsAlive = false;
            }
        }
        else curTsAlive = false;

        if (lockExplicitTarget && !curTsAlive)
        {
            store.TargetSlot[s] = -1;
            store.Order[s] = OrderType.None;
            targetSlot = -1;
        }

        bool needScan = def.Attack.CanAttack && ((!lockExplicitTarget && targetSlot < 0) || multiTarget);
        if (needScan && (scanMask == 0 || ((s + tick) & scanMask) == 0))
        {
            if ((cf & (UnitCombatCacheFlags.CanAttackLand | UnitCombatCacheFlags.CanAttackUnderwater)) != 0 || !def.Attack.CachesBuilt)
                ScanPlaneTargets(world, store, s, def, teamAlliances, myX, myY, myTeam, myAlliance, acquireRange, SpatialHashGrid.PlaneGround, attackerSubmerged, candidates, multiTargets, ref multiCount, ref targetSlot, ref bestDistSq);
            if ((cf & UnitCombatCacheFlags.CanAttackAir) != 0 || !def.Attack.CachesBuilt)
                ScanPlaneTargets(world, store, s, def, teamAlliances, myX, myY, myTeam, myAlliance, acquireRange, SpatialHashGrid.PlaneAir, attackerSubmerged, candidates, multiTargets, ref multiCount, ref targetSlot, ref bestDistSq);
        }

        if (targetSlot >= 0 &&
            store.Order[s] != OrderType.Guard &&
            store.Order[s] != OrderType.Build &&
            store.Order[s] != OrderType.Repair &&
            store.Order[s] != OrderType.Reclaim &&
            store.Order[s] != OrderType.LoadCargo)
        {
            store.TargetSlot[s] = targetSlot;
            store.TargetGen[s] = store.Gen[targetSlot];
        }
        if (targetSlot >= 0 && multiCount == 0) multiTargets[multiCount++] = targetSlot;

        float bodyHeading = def.Core.IsBuilding ? 0f : store.Heading[s];
        bool reversing = (flags & UnitFlags.Reversing) != 0;

        for (int t = 0; t < turretCount; t++)
        {
            int idx = cdBase + t;
            TurretDef td = def.Turrets[t];
            if (td.Slave && td.AttachedToTurretIndex >= 0 && td.AttachedToTurretIndex < turretCount)
            {
                int pIdx = cdBase + td.AttachedToTurretIndex;
                TurretHeadings[idx] = TurretHeadings[pIdx];
                TurretTargetSlots[idx] = TurretTargetSlots[pIdx];
                TurretTargetGens[idx] = TurretTargetGens[pIdx];
                if (!td.CanShoot) continue;
            }

            if (!def.Attack.CanAttack || !td.CanShoot || multiCount == 0)
            {
                StepIdleTurret(td, idx, bodyHeading, reversing, dt, def.Attack);
                continue;
            }

            // Pick best valid target for THIS turret (multi-turrets split across targets when in range)
            int chosen = -1;
            if (multiTarget && multiCount > 0)
            {
                int startPick = t % multiCount;
                for (int p = 0; p < multiCount; p++)
                {
                    int cand = multiTargets[(startPick + p) % multiCount];
                    if (IsTargetValidForTurret(world, store, s, def, td, cand, bodyHeading, attackerSubmerged))
                    {
                        chosen = cand;
                        break;
                    }
                }
            }
            if (chosen < 0 && targetSlot >= 0 && IsTargetValidForTurret(world, store, s, def, td, targetSlot, bodyHeading, attackerSubmerged))
                chosen = targetSlot;

            if (chosen < 0)
            {
                StepIdleTurret(td, idx, bodyHeading, reversing, dt, def.Attack);
                continue;
            }

            TurretTargetSlots[idx] = chosen;
            TurretTargetGens[idx] = store.Gen[chosen];
            _turretIdleHold[idx] = 0.35f;

            ProjectileDef? pd = td.CachedProjectile ??
                (!string.IsNullOrEmpty(td.ProjectileName) && def.ProjectilesByName.TryGetValue(td.ProjectileName, out var foundPd)
                    ? foundPd
                    : (def.Projectiles.Count > 0 ? def.Projectiles[0] : null));

            ComputeTurretMountBase(store, def, s, t, out float mx, out float my, out _);
            float tx = store.PrevPosX[chosen];
            float ty = store.PrevPosY[chosen];
            bool instant = pd != null && (pd.Instant || pd.LaserEffect || pd.LightingEffect);
            float projSpeed = (pd?.Speed ?? 7.5f) * 60f;
            float leadSpeed = pd != null && pd.LeadTargetingSpeedCalculation >= 0f
                ? pd.LeadTargetingSpeedCalculation * 60f
                : (pd != null && pd.TargetSpeed >= 0f ? pd.TargetSpeed * 60f : projSpeed);

            if (!instant && !def.Ai.DisableLeadTargeting && (pd == null || !pd.DisableLeadTargeting))
                ComputeLeadPoint(mx, my, tx, ty, store.VelX[chosen], store.VelY[chosen], leadSpeed, pd?.LifeSeconds ?? 3f, out tx, out ty);

            float desiredAng = def.Attack.IsFixedFiring ? bodyHeading : MathF.Atan2(ty - my, tx - mx);
            if (!td.Slave && !def.Attack.IsFixedFiring)
                StepTurretRotation(td, def.Attack, idx, desiredAng, dt);

            float angleErrDeg = MathF.Abs(WrapAngle(desiredAng - TurretHeadings[idx])) * RadToDeg;
            bool inAimCone = angleErrDeg <= MathF.Max(1f, td.CanAttackMaxAngle);
            if (!inAimCone && td.WarmupSeconds > 0f && !td.WarmupNoReset)
                TurretWarmups[idx] = MathF.Max(0f, TurretWarmups[idx] - td.WarmupCallDownRate * dt);

            if (!inAimCone || TurretCooldowns[idx] > 0f)
                continue;

            if (td.WarmupSeconds > 0f && TurretWarmups[idx] < td.WarmupSeconds)
            {
                TurretWarmups[idx] += dt;
                if (TurretWarmups[idx] < td.WarmupSeconds)
                    continue;
            }

            if (!td.WarmupNoReset) TurretWarmups[idx] = 0f;
            float delay = td.DelaySeconds > 0.01f ? td.DelaySeconds : MathF.Max(0.15f, def.Attack.ShootDelaySeconds);
            byte offTierCd = (byte)((store.BuffTierPacked[s] >> 4) & 0xF);
            if (offTierCd > 0)
                delay /= (1f + MathF.Min(0.35f, (offTierCd / 15f) * 0.35f));
            byte myStatus = store.StatusMask[s];
            if ((myStatus & (byte)UnitStatusFlags.Chill) != 0)
                delay /= 0.80f; // Chill -20% attack speed
            if ((myStatus & (byte)UnitStatusFlags.Shock) != 0 &&
                (def.Core.ArmorClass == ArmorClass.Heavy || def.Core.IsBuilding))
                delay /= 0.65f; // Shock -35% fire rate on Heavy/Golem/Towers
            TurretCooldowns[idx] = td.LinkDelayTurretIndex >= 0 ? LinkedBlockedCooldown : delay;
            TurretRecoilElapsed[idx] = 0f;

            // Master turret unlocks linkedDelayWithTurret followers
            for (int fIdx = 0; fIdx < turretCount; fIdx++)
            {
                if (fIdx == t) continue;
                TurretDef follower = def.Turrets[fIdx];
                if (follower.LinkDelayTurretIndex == t)
                {
                    if (TurretCooldowns[cdBase + fIdx] >= LinkedBlockedCooldown - (delay * 0.5f))
                        TurretCooldowns[cdBase + fIdx] = 0f;
                }
            }

            FireTurretShot(store, s, t, td, pd, def, chosen, mx, my, tx, ty, localShots);
            if (world.Actors.UnitProfiles[s].Enabled != 0)
            {
                ref Actors.ActorMotionState am = ref world.ActorMotions.UnitMotions[s];
                am.Direction = Actors.ActorMotionSystem.DirectionFromDelta(tx - myX, ty - myY, am.Direction);
                if (am.AnimState != (byte)RealmData.CharacterAnimState.Attack)
                {
                    Actors.ActorMotionSystem.StartAttack(
                        ref am, in world.Actors.UnitProfiles[s], world.Actors.Catalog, splashType: (byte)(t & 0xFF));
                    world.ActorMotions.AttackTrigger?.OnUnitAttackTriggered(world, s, chosen, (byte)(t & 0xFF), t);
                }
            }
        }

        // Keep UnitStore.TurretHeading[s] synchronized with primary turret
        int primaryIdx = 0;
        for (int t = 0; t < turretCount; t++)
        {
            if (def.Turrets[t].CanShoot && !def.Turrets[t].Invisible) { primaryIdx = t; break; }
            if (def.Turrets[t].AttachedToTurretIndex >= 0 && t == 0 && !def.Turrets[0].Invisible) { primaryIdx = 0; break; }
        }
        store.TurretHeading[s] = TurretHeadings[cdBase + primaryIdx];
    }

    private void StepIdleTurret(TurretDef td, int idx, float bodyHeading, bool reversing, float dt, AttackDef atk)
    {
        if (td.WarmupSeconds > 0f && !td.WarmupNoReset && TurretWarmups[idx] > 0f)
            TurretWarmups[idx] = MathF.Max(0f, TurretWarmups[idx] - td.WarmupCallDownRate * dt);
        if (td.Slave) return;

        if (MathF.Abs(td.IdleSpin) > 0.0001f)
        {
            TurretHeadings[idx] = WrapAngle(TurretHeadings[idx] + td.IdleSpin * DegToRad * 60f * dt);
            return;
        }
        if (td.ShouldResetTurret && _turretIdleHold[idx] <= 0f)
        {
            float idleTarget = WrapAngle(bodyHeading + (reversing ? td.IdleDirReversing : td.IdleDir) * DegToRad);
            StepTurretRotation(td, atk, idx, idleTarget, dt);
        }
    }

    private void StepTurretRotation(TurretDef td, AttackDef atk, int idx, float desiredAng, float dt)
    {
        float maxTurn = (td.TurnSpeed >= 0f ? td.TurnSpeed : atk.TurretTurnSpeed) * DegToRad * 60f;
        if (maxTurn <= 0f) return;

        float diff = WrapAngle(desiredAng - TurretHeadings[idx]);
        if (td.TurnSpeedAcceleration <= 0f)
        {
            float step = maxTurn * dt;
            TurretHeadings[idx] = MathF.Abs(diff) <= step
                ? desiredAng
                : WrapAngle(TurretHeadings[idx] + MathF.Sign(diff) * step);
            TurretTurnVelocities[idx] = 0f;
            return;
        }

        float accel = td.TurnSpeedAcceleration * DegToRad * 3600f;
        float decel = (td.TurnSpeedDeceleration >= 0f ? td.TurnSpeedDeceleration : td.TurnSpeedAcceleration) * DegToRad * 3600f;
        float vel = TurretTurnVelocities[idx];
        float dir = MathF.Sign(diff);
        float stopDist = decel > 0.0001f ? (vel * vel) / (2f * decel) : 0f;
        if (MathF.Abs(diff) < stopDist && MathF.Sign(vel) == dir)
            vel = MoveTowards(vel, 0f, decel * dt);
        else
            vel = MoveTowards(vel, dir * maxTurn, accel * dt);

        float deltaAng = vel * dt;
        if (MathF.Abs(deltaAng) >= MathF.Abs(diff) && MathF.Sign(deltaAng) == dir)
        {
            TurretHeadings[idx] = desiredAng;
            TurretTurnVelocities[idx] = 0f;
        }
        else
        {
            TurretHeadings[idx] = WrapAngle(TurretHeadings[idx] + deltaAng);
            TurretTurnVelocities[idx] = vel;
        }
    }

    public static void ComputeLeadPoint(
        float sx, float sy,
        float tx, float ty,
        float tvx, float tvy,
        float projSpeedPxPerSec,
        float maxLifeSec,
        out float outX, out float outY)
    {
        if (projSpeedPxPerSec <= 1f || (tvx * tvx + tvy * tvy) < 1f)
        {
            outX = tx;
            outY = ty;
            return;
        }
        float dx = tx - sx;
        float dy = ty - sy;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        float tHit = Math.Clamp(dist / projSpeedPxPerSec, 0f, MathF.Min(2.5f, maxLifeSec * 0.8f));
        outX = tx + tvx * tHit;
        outY = ty + tvy * tHit;
        float dist2 = MathF.Sqrt((outX - sx) * (outX - sx) + (outY - sy) * (outY - sy));
        tHit = Math.Clamp(dist2 / projSpeedPxPerSec, 0f, MathF.Min(2.5f, maxLifeSec * 0.8f));
        outX = tx + tvx * tHit;
        outY = ty + tvy * tHit;
    }

    private void ScanPlaneTargets(
        SimWorld world, UnitStore store, int s, RwUnitDef def, int[] teamAlliances,
        float myX, float myY, int myTeam, int myAlliance, float range, int plane, bool attackerSubmerged,
        Span<int> candidates, Span<int> multiTargets, ref int multiCount, ref int targetSlot, ref float bestDistSq)
    {
        bool isMelee = (def.Attack.CachedFlags & UnitCombatCacheFlags.IsMelee) != 0;
        float queryR = isMelee ? MathF.Max(range + 48f, 96f) : range + 32f;
        int n = world.SpatialGrid.QueryRadius(store, myX, myY, queryR, plane, candidates);
        for (int k = 0; k < n; k++)
        {
            int cand = candidates[k];
            if (cand == s || store.ArenaId[cand] != store.ArenaId[s] || (store.Flags[cand] & UnitFlags.CarriedInTransport) != 0) continue;
            int tTeam = store.TeamId[cand];
            int tAlly = (uint)tTeam < EconomyAndBuildSystem.MaxTeams ? teamAlliances[tTeam] : world.Economy.GetTeam(tTeam).Alliance;
            bool hostile = world.DiplomacyMaskActive ? world.AreTeamsHostile(myTeam, tTeam) : (tAlly != myAlliance);
            if (tTeam == myTeam || !hostile) continue;
            if (!CanEngageAnyTurret(world, store, def, cand, attackerSubmerged)) continue;

            float dx = store.PrevPosX[cand] - myX;
            float dy = store.PrevPosY[cand] - myY;
            float dSq = dx * dx + dy * dy;
            float effR = isMelee ? GetMeleeEffectiveRange(store, s, cand, range) : (range + MathF.Max(0f, store.Radius[cand] - 10f));
            if (dSq > effR * effR) continue;
            if (dSq < bestDistSq) { bestDistSq = dSq; targetSlot = cand; }
            if (cand != store.TargetSlot[s] && multiCount < multiTargets.Length)
                multiTargets[multiCount++] = cand;
        }
    }

    private static bool CanEngageAnyTurret(SimWorld world, UnitStore store, RwUnitDef def, int targetSlot, bool attackerSubmerged)
    {
        for (int t = 0; t < def.Turrets.Count; t++)
            if (def.Turrets[t].CanShoot && CanEngageTarget(world, store, def, def.Turrets[t], targetSlot, attackerSubmerged))
                return true;
        return CanEngageTarget(world, store, def, null, targetSlot, attackerSubmerged);
    }

    private static bool IsTargetValidForTurret(
        SimWorld world, UnitStore store, int s, RwUnitDef def, TurretDef td, int cand, float bodyHeading, bool attackerSubmerged)
    {
        if (!CanEngageTarget(world, store, def, td, cand, attackerSubmerged)) return false;
        float dx = store.PrevPosX[cand] - store.PrevPosX[s];
        float dy = store.PrevPosY[cand] - store.PrevPosY[s];
        float dSq = dx * dx + dy * dy;
        float baseR = td.LimitingRange > 0f ? td.LimitingRange : MathF.Max(28f, def.Attack.MaxAttackRange);
        if ((store.Flags[s] & UnitFlags.Building) != 0 && def.Core.IsWallPylon)
            baseR *= 1.15f;
        float maxR = (def.Attack.CachedFlags & UnitCombatCacheFlags.IsMelee) != 0
            ? GetMeleeEffectiveRange(store, s, cand, baseR)
            : baseR + MathF.Max(0f, store.Radius[cand] - 10f);
        if (dSq > maxR * maxR) return false;
        if (td.LimitingMinRange > 0f && dSq < td.LimitingMinRange * td.LimitingMinRange) return false;
        if (td.LimitingAngle > 0f && dSq > 4f)
        {
            float baseDir = bodyHeading + td.IdleDir * DegToRad;
            float diffDeg = MathF.Abs(WrapAngle(MathF.Atan2(dy, dx) - baseDir)) * RadToDeg;
            if (diffDeg > td.LimitingAngle) return false;
        }
        return true;
    }
}
