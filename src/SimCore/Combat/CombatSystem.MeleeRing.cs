using System;
using System.Numerics;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    private const int MaxRingSlotsInner = 20;
    private const int MaxRingSlotsOuter = 28;
    private const float MeleeBlockedRetargetSec = 0.8f;

    private readonly uint[] _ringInnerMask = new uint[UnitStore.Capacity];
    private readonly uint[] _ringOuterMask = new uint[UnitStore.Capacity];
    private readonly int[] _touchedRingTargets = new int[UnitStore.Capacity];
    private int _touchedRingCount;

    private void ResetMeleeRingState()
    {
        for (int i = 0; i < _touchedRingCount; i++)
        {
            int t = _touchedRingTargets[i];
            _ringInnerMask[t] = 0u;
            _ringOuterMask[t] = 0u;
        }
        _touchedRingCount = 0;
    }

    private static float GetMeleeEffectiveRange(UnitStore store, int attackerSlot, int targetSlot, float baseRange)
    {
        float targetPad = MathF.Max(0f, store.Radius[targetSlot] - 10f);
        float minEdgeReach = store.Radius[attackerSlot] + store.Radius[targetSlot] + 12f;
        return MathF.Max(baseRange + targetPad, minEdgeReach);
    }

    private void MarkRingTargetTouched(int targetSlot)
    {
        if (_ringInnerMask[targetSlot] == 0u && _ringOuterMask[targetSlot] == 0u && _touchedRingCount < UnitStore.Capacity)
            _touchedRingTargets[_touchedRingCount++] = targetSlot;
    }

    /// <summary>
    /// Assigns deterministic inner/outer melee ring slots around targets so 200+ melee units
    /// surround enemies/gates cleanly without clumping, and switches targets after 0.8s blocked.
    /// Zero heap allocation.
    /// </summary>
    private void StepMeleeRingAndRetarget(SimWorld world, RwUnitRegistry registry, float dt)
    {
        ResetMeleeRingState();

        UnitStore store = world.Store;
        int activeCount = store.ActiveCount;
        if (activeCount == 0) return;

        world.Economy.FillTeamAlliances(_teamAlliances);
        Span<int> altCandidates = stackalloc int[24];

        for (int i = 0; i < activeCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.ChargeCooldownSec[s] > 0f)
                store.ChargeCooldownSec[s] = MathF.Max(0f, store.ChargeCooldownSec[s] - dt);

            UnitFlags flags = store.Flags[s];
            if ((flags & (UnitFlags.Building | UnitFlags.UnderConstruction | UnitFlags.CarriedInTransport | UnitFlags.Dead)) != 0)
            {
                store.MeleeRingTier[s] = 255;
                store.MeleeRingTargetSlot[s] = -1;
                continue;
            }

            RwUnitDef? def = registry.GetUnitById(store.TypeId[s]);
            if (def == null || !def.Attack.CanAttack || (def.Attack.CachedFlags & UnitCombatCacheFlags.IsMelee) == 0)
            {
                store.MeleeRingTier[s] = 255;
                store.MeleeRingTargetSlot[s] = -1;
                continue;
            }

            int ts = store.TargetSlot[s];
            if (ts < 0 || !store.IsAlive(new UnitHandle(ts, store.TargetGen[s])) ||
                (store.Flags[ts] & UnitFlags.CarriedInTransport) != 0 ||
                (store.Flags[ts] & UnitFlags.Air) != 0 && store.Height[ts] > 6f && !def.Attack.CanAttackFlyingUnits)
            {
                store.MeleeRingTier[s] = 255;
                store.MeleeRingTargetSlot[s] = -1;
                store.MeleeBlockedSec[s] = 0f;
                continue;
            }

            int myTeam = store.TeamId[s];
            int tTeam = store.TeamId[ts];
            int myAlly = (uint)myTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[myTeam] : world.Economy.GetTeam(myTeam).Alliance;
            int tAlly = (uint)tTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[tTeam] : world.Economy.GetTeam(tTeam).Alliance;
            if (tTeam == myTeam || tAlly == myAlly)
            {
                store.MeleeRingTier[s] = 255;
                store.MeleeRingTargetSlot[s] = -1;
                store.MeleeBlockedSec[s] = 0f;
                continue;
            }

            if (!TryAssignRingSlot(store, s, ts, def, out float slotX, out float slotY, out byte tier))
                continue;

            store.MeleeSlotX[s] = slotX;
            store.MeleeSlotY[s] = slotY;
            store.MeleeRingTier[s] = tier;
            store.MeleeRingTargetSlot[s] = ts;

            float dxT = store.PosX[ts] - store.PosX[s];
            float dyT = store.PosY[ts] - store.PosY[s];
            float distSqT = dxT * dxT + dyT * dyT;
            float baseRange = MathF.Max(28f, def.Attack.MaxAttackRange);
            float effRange = GetMeleeEffectiveRange(store, s, ts, baseRange);

            if (distSqT <= effRange * effRange)
            {
                store.MeleeBlockedSec[s] = 0f;
                continue;
            }

            float velSq = store.VelX[s] * store.VelX[s] + store.VelY[s] * store.VelY[s];
            float minMoveSpd = MathF.Max(8f, store.MaxSpeed[s] * 0.25f);
            bool blockedByCrowd = tier > 0 || store.StuckTimer[s] > 0.12f || velSq < minMoveSpd * minMoveSpd;

            if (blockedByCrowd)
            {
                store.MeleeBlockedSec[s] += dt;
                if (store.MeleeBlockedSec[s] >= MeleeBlockedRetargetSec)
                {
                    int altTarget = FindFreeSlotAlternativeTarget(world, store, s, ts, def, myTeam, myAlly, altCandidates);
                    if (altTarget >= 0)
                    {
                        store.TargetSlot[s] = altTarget;
                        store.TargetGen[s] = store.Gen[altTarget];
                        store.TargetX[s] = store.PosX[altTarget];
                        store.TargetY[s] = store.PosY[altTarget];
                        store.MeleeBlockedSec[s] = 0f;

                        if (TryAssignRingSlot(store, s, altTarget, def, out float ax, out float ay, out byte atier))
                        {
                            store.MeleeSlotX[s] = ax;
                            store.MeleeSlotY[s] = ay;
                            store.MeleeRingTier[s] = atier;
                            store.MeleeRingTargetSlot[s] = altTarget;
                        }
                    }
                    else
                    {
                        // Retry slightly later rather than spinning every tick when no alternative target has free slots
                        store.MeleeBlockedSec[s] = 0.4f;
                    }
                }
            }
            else
            {
                store.MeleeBlockedSec[s] = MathF.Max(0f, store.MeleeBlockedSec[s] - dt * 0.5f);
            }
        }
    }

    private bool TryAssignRingSlot(
        UnitStore store,
        int attackerSlot,
        int targetSlot,
        RwUnitDef attackerDef,
        out float slotX,
        out float slotY,
        out byte tier)
    {
        float tx = store.PosX[targetSlot];
        float ty = store.PosY[targetSlot];
        float ax = store.PosX[attackerSlot];
        float ay = store.PosY[attackerSlot];
        float aRad = MathF.Max(6f, store.Radius[attackerSlot]);
        float tRad = MathF.Max(8f, store.Radius[targetSlot]);

        float innerR = tRad + aRad + 4f;
        int cap0 = Math.Clamp((int)MathF.Floor(MathF.Tau * innerR / (aRad * 2f + 2f)), 6, MaxRingSlotsInner);

        float outerR = innerR + aRad * 2.15f + 5f;
        int cap1 = Math.Clamp((int)MathF.Floor(MathF.Tau * outerR / (aRad * 2f + 2f)), 10, MaxRingSlotsOuter);

        float ang = MathF.Atan2(ay - ty, ax - tx);
        if (ang < 0f) ang += MathF.Tau;

        MarkRingTargetTouched(targetSlot);

        int pref0 = (int)MathF.Round((ang / MathF.Tau) * cap0) % cap0;
        uint mask0 = _ringInnerMask[targetSlot];
        int chosen0 = FindNearestFreeRingBit(mask0, cap0, pref0);
        if (chosen0 >= 0)
        {
            _ringInnerMask[targetSlot] = mask0 | (1u << chosen0);
            float sAng = (chosen0 / (float)cap0) * MathF.Tau;
            slotX = tx + MathF.Cos(sAng) * innerR;
            slotY = ty + MathF.Sin(sAng) * innerR;
            tier = 0;
            return true;
        }

        float stagger = MathF.PI / cap1;
        int pref1 = (int)MathF.Round(((ang - stagger + MathF.Tau) % MathF.Tau) / MathF.Tau * cap1) % cap1;
        uint mask1 = _ringOuterMask[targetSlot];
        int chosen1 = FindNearestFreeRingBit(mask1, cap1, pref1);
        if (chosen1 >= 0)
        {
            _ringOuterMask[targetSlot] = mask1 | (1u << chosen1);
            float sAng = (chosen1 / (float)cap1) * MathF.Tau + stagger;
            slotX = tx + MathF.Cos(sAng) * outerR;
            slotY = ty + MathF.Sin(sAng) * outerR;
            tier = 1;
            return true;
        }

        // Fallback overflow waiting ring
        float ovR = outerR + aRad * 2.2f + 4f;
        slotX = tx + MathF.Cos(ang) * ovR;
        slotY = ty + MathF.Sin(ang) * ovR;
        tier = 2;
        return true;
    }

    private static int FindNearestFreeRingBit(uint mask, int cap, int pref)
    {
        uint fullMask = cap >= 32 ? uint.MaxValue : ((1u << cap) - 1u);
        if ((mask & fullMask) == fullMask)
            return -1;

        if ((mask & (1u << pref)) == 0u)
            return pref;

        int half = cap >> 1;
        for (int off = 1; off <= half; off++)
        {
            int right = (pref + off) % cap;
            if ((mask & (1u << right)) == 0u) return right;
            int left = (pref - off + cap) % cap;
            if ((mask & (1u << left)) == 0u) return left;
        }
        return -1;
    }

    private int FindFreeSlotAlternativeTarget(
        SimWorld world,
        UnitStore store,
        int attackerSlot,
        int currentTarget,
        RwUnitDef attackerDef,
        int myTeam,
        int myAlly,
        Span<int> candidates)
    {
        float ax = store.PosX[attackerSlot];
        float ay = store.PosY[attackerSlot];
        float aRad = MathF.Max(6f, store.Radius[attackerSlot]);
        float searchR = Math.Clamp(store.SightRange[attackerSlot] * 14f, 180f, 320f);
        bool attackerSubmerged = (store.Flags[attackerSlot] & UnitFlags.Submerged) != 0;

        int n = world.SpatialGrid.QueryRadius(store, ax, ay, searchR, SpatialHashGrid.PlaneGround, candidates);
        int bestCand = -1;
        float bestDistSq = float.MaxValue;

        for (int i = 0; i < n; i++)
        {
            int cand = candidates[i];
            if (cand == currentTarget || cand == attackerSlot) continue;
            if ((store.Flags[cand] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active)
                continue;
            int cTeam = store.TeamId[cand];
            int cAlly = (uint)cTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[cTeam] : world.Economy.GetTeam(cTeam).Alliance;
            if (cTeam == myTeam || cAlly == myAlly) continue;
            if (!CanEngageAnyTurret(world, store, attackerDef, cand, attackerSubmerged)) continue;

            float cRad = MathF.Max(8f, store.Radius[cand]);
            float innerR = cRad + aRad + 4f;
            int cap0 = Math.Clamp((int)MathF.Floor(MathF.Tau * innerR / (aRad * 2f + 2f)), 6, MaxRingSlotsInner);
            int used0 = BitOperations.PopCount(_ringInnerMask[cand]);
            if (used0 >= cap0) continue;

            float dx = store.PosX[cand] - ax;
            float dy = store.PosY[cand] - ay;
            float dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestCand = cand;
            }
        }

        return bestCand;
    }

    private void ExecuteMeleeCleaveAndCharge(
        SimWorld world,
        RwUnitRegistry registry,
        in ShotIntent si,
        Span<int> splashVictims)
    {
        UnitStore store = world.Store;
        int atkSlot = si.ShooterSlot;
        RwUnitDef? atkDef = registry.GetUnitById(si.ShooterTypeId);
        float dmg = si.DirectDamage;
        float sx = si.StartX;
        float sy = si.StartY;

        if ((uint)atkSlot < UnitStore.Capacity && (store.Flags[atkSlot] & UnitFlags.Active) != 0)
        {
            sx = store.PosX[atkSlot];
            sy = store.PosY[atkSlot];
            if (atkDef != null && atkDef.Attack.ChargeBonusMult > 0f && store.ChargeCooldownSec[atkSlot] <= 0f)
            {
                dmg *= (1f + atkDef.Attack.ChargeBonusMult);
                store.ChargeCooldownSec[atkSlot] = 6.0f;
                if (atkDef.Attack.KnockbackPx > 0f && (uint)si.TargetSlot < UnitStore.Capacity &&
                    (store.Flags[si.TargetSlot] & (UnitFlags.Active | UnitFlags.Building)) == UnitFlags.Active)
                {
                    ApplyKnockbackImpulse(world, si.TargetSlot, sx, sy, atkDef.Attack.KnockbackPx);
                }
            }
        }

        float ang = MathF.Atan2(si.TargetY - sy, si.TargetX - sx);
        float slashR = si.CleaveRadius > 0f ? si.CleaveRadius : 24f;
        RecentVfx.Add(new VfxEvent(VfxKind.MeleeSlash, sx, sy, sx + MathF.Cos(ang) * slashR, sy + MathF.Sin(ang) * slashR, slashR, si.TeamId, 0.22f, si.ColorRgba, si.ShooterTypeId, si.TurretIndex));

        if ((uint)si.TargetSlot < UnitStore.Capacity && (store.Flags[si.TargetSlot] & UnitFlags.Active) != 0)
        {
            ApplySingleHitWithSynergy(world, registry, si.TargetSlot, dmg, si.ShieldMult, si.BuildingMult, splashVictims,
                si.TeamId, atkSlot, si.ProjDamageType, si.StatusApply, si.StatusDurationSec, si.GroundsFlying, isDirectHit: true, impactX: sx, impactY: sy);
        }

        if (si.CleaveRadius <= 1f || si.CleaveDamageRatio <= 0f)
            return;

        float fwdX = MathF.Cos(ang);
        float fwdY = MathF.Sin(ang);
        float cosHalf = MathF.Cos(Math.Clamp(si.CleaveAngleDeg, 30f, 360f) * 0.5f * DegToRad);
        float cleaveDmg = dmg * si.CleaveDamageRatio;
        int myAlly = (uint)si.TeamId < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[si.TeamId] : world.Economy.GetTeam(si.TeamId).Alliance;

        int n = world.SpatialGrid.QueryRadius(store, sx, sy, si.CleaveRadius, SpatialHashGrid.PlaneGround, splashVictims);
        for (int i = 0; i < n; i++)
        {
            int victim = splashVictims[i];
            if (victim == si.TargetSlot || victim == atkSlot) continue;
            if ((store.Flags[victim] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active)
                continue;
            int vTeam = store.TeamId[victim];
            int vAlly = (uint)vTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[vTeam] : world.Economy.GetTeam(vTeam).Alliance;
            if (vTeam == si.TeamId || vAlly == myAlly) continue;

            float dx = store.PosX[victim] - sx;
            float dy = store.PosY[victim] - sy;
            float dSq = dx * dx + dy * dy;
            float reach = si.CleaveRadius + store.Radius[victim] * 0.5f;
            if (dSq > reach * reach) continue;

            if (dSq > 1f)
            {
                float invD = 1f / MathF.Sqrt(dSq);
                float dot = (dx * invD) * fwdX + (dy * invD) * fwdY;
                if (dot < cosHalf) continue;
            }

            ApplySingleHitWithSynergy(world, registry, victim, cleaveDmg, si.ShieldMult, si.BuildingMult, splashVictims,
                si.TeamId, atkSlot, si.ProjDamageType, si.StatusApply, si.StatusDurationSec, si.GroundsFlying, isDirectHit: false, impactX: sx, impactY: sy);
        }
    }

    private static void ApplyKnockbackImpulse(SimWorld world, int victimSlot, float fromX, float fromY, float knockPx)
    {
        if (world.CurrentMap == null) return;
        UnitStore store = world.Store;
        float dx = store.PosX[victimSlot] - fromX;
        float dy = store.PosY[victimSlot] - fromY;
        float dSq = dx * dx + dy * dy;
        if (dSq < 0.01f) return;
        float invD = 1f / MathF.Sqrt(dSq);
        float nx = Math.Clamp(store.PosX[victimSlot] + dx * invD * knockPx, 16f, world.CurrentMap.WorldWidth - 16f);
        float ny = Math.Clamp(store.PosY[victimSlot] + dy * invD * knockPx, 16f, world.CurrentMap.WorldHeight - 16f);
        if ((store.Flags[victimSlot] & UnitFlags.Air) != 0 || world.Pathing.IsWorldPassable(nx, ny, store.MoveType[victimSlot]))
        {
            store.PosX[victimSlot] = nx;
            store.PosY[victimSlot] = ny;
        }
    }
}
