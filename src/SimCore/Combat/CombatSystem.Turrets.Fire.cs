using System;
using System.Collections.Generic;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    private void FireTurretShot(
        UnitStore store, int s, int t, TurretDef td, ProjectileDef? pd, RwUnitDef def,
        int chosenSlot, float mx, float my, float tx, float ty, List<ShotIntent> localShots)
    {
        store.LastAttackTime[s] = store.TimeAlive[s];
        int idx = s * MaxTurretsPerUnit + t;
        float tAng = TurretHeadings[idx];
        float barrelLat = td.BarrelX;
        if (td.BarrelOffsetXOnOddShots != 0f && _turretOddShot[idx] != 0)
            barrelLat += td.BarrelOffsetXOnOddShots;
        _turretOddShot[idx] ^= 1;

        float cos = MathF.Cos(tAng);
        float sin = MathF.Sin(tAng);
        float startX = mx + cos * td.BarrelY - sin * barrelLat;
        float startY = my + sin * td.BarrelY + cos * barrelLat;

        float dmg = pd?.DirectDamage ?? 30f;
        float areaDmg = pd?.AreaDamage ?? 0f;
        byte offTierDmg = (byte)((store.BuffTierPacked[s] >> 4) & 0xF);
        float dmgMult = 1f + MathF.Min(0.45f, (offTierDmg / 15f) * 0.30f + store.VeterancyRank[s] * 0.044f);
        dmg *= dmgMult;
        areaDmg *= dmgMult;
        float areaRad = pd?.AreaRadius ?? 0f;
        float speedPx = (pd?.Speed ?? 7.5f) * 60f;
        float targetSpeedPx = pd != null && pd.TargetSpeed >= 0f ? pd.TargetSpeed * 60f : -1f;
        float targetAccelPx = (pd?.TargetSpeedAcceleration ?? 0.1f) * 3600f;
        float turnRad = (pd?.TurnSpeed ?? 0f) * DegToRad * 60f;
        float turnNearRad = (pd?.TurnSpeedWhenNear ?? 0f) * DegToRad * 60f;

        UnitCombatCacheFlags cf = def.Attack.CachedFlags;
        bool isLightning = pd != null && (pd.LightingEffect || td.IsArcName || (cf & UnitCombatCacheFlags.LightningUnit) != 0);
        bool instant = pd != null && (pd.Instant || pd.LaserEffect || pd.LightingEffect);
        bool isTorp = (pd != null && pd.DeflectionPower < 0f && (td.CanAttackUnderwaterUnits == true || def.Attack.CanAttackUnderwaterUnits))
                      || (pd?.IsTorpedoName ?? false);
        ProjectileKind kind = instant
            ? (isLightning ? ProjectileKind.LightningArc : ProjectileKind.InstantBeam)
            : (isTorp ? ProjectileKind.Torpedo : (turnRad > 0f || targetSpeedPx > 0f ? ProjectileKind.HomingMissile : ProjectileKind.Ballistic));

        float grav = pd != null ? pd.Gravity * 3600f : 0f;
        float initVz = pd != null ? pd.InitialUnguidedSpeedHeight * 60f : 0f;
        uint fallbackCol = isLightning ? 0xFFAACCFFu : (instant ? 0xFFFF55EEu : 0xFFFFEE88u);
        uint colRgba = pd != null && pd.HasCachedColorRgba
            ? pd.CachedColorRgba
            : ParseHexColorRgba(pd?.Color, fallbackCol);
        bool hitsUnder = isTorp || (td.CanAttackUnderwaterUnits ?? def.Attack.CanAttackUnderwaterUnits);
        bool hitsAir = td.CanAttackFlyingUnits ?? def.Attack.CanAttackFlyingUnits;
        string sfx = ResolveFireSfx(def, td, isLightning, instant, kind, dmg);

        DamageType pDmgType = pd?.DamageTypeOverride ?? def.Core.DamageType;
        UnitStatusFlags pStatus = pd?.StatusApply ?? UnitStatusFlags.None;
        float pStatusDur = pd?.StatusDurationSec ?? 0f;
        bool pCrater = pd?.CreatesCrater ?? (pDmgType == DamageType.Siege && areaRad >= 40f);
        float pCraterRad = pd != null && pd.CraterRadius > 0f ? pd.CraterRadius : areaRad;
        bool pGrounds = pd?.GroundsFlying ?? def.Attack.IsSkySpear;
        float pHeal = pd?.HealAmount ?? 0f;
        bool pSanctifies = pd?.SanctifiesAllies ?? false;
        bool isMeleeStrike = (cf & UnitCombatCacheFlags.IsMelee) != 0 && instant;

        // Combo #6: Zero-Scatter Barrage (Stagger/Root + Siege Mortar -> +15% AoE radius, tighter spread)
        if (pDmgType == DamageType.Siege && (store.StatusMask[chosenSlot] & (byte)UnitStatusFlags.Stagger) != 0 && areaRad > 0f)
            areaRad *= 1.15f;

        localShots.Add(new ShotIntent(
            s, def.RuntimeTypeId, (byte)t, chosenSlot, store.Gen[chosenSlot], store.TeamId[s],
            startX, startY, store.Height[s] + td.Height, tx, ty, store.Height[chosenSlot],
            kind, speedPx, targetSpeedPx, targetAccelPx, turnRad, turnNearRad,
            grav, initVz, pd?.LifeSeconds ?? 3.0f, dmg, areaDmg, areaRad,
            pd?.ShieldDamageMultiplier ?? 1f, pd?.BuildingDamageMultiplier ?? 1f,
            pd?.DeflectionPower ?? 1f, pd?.DrawSize ?? 1f, pd?.Frame ?? -1, colRgba,
            instant, hitsUnder, hitsAir, pd?.LargeHitEffect ?? false,
            pd?.TrailEffect ?? false, (pd?.TrailEffectRate ?? 1f) / 30f, pd?.HitSound ?? true,
            pd?.WobbleAmplitude ?? 0f, pd?.WobbleFrequencySeconds ?? 1f,
            pd?.AreaHitUnderwaterAlways ?? false, pd?.AreaHitAirAndLandAtSameTime ?? false, pd?.Invisible ?? false,
            isLightning ? VfxKind.Lightning : VfxKind.Beam, sfx,
            pDmgType, pStatus, pStatusDur, pCrater, pCraterRad, pGrounds, pHeal, pSanctifies,
            isMeleeStrike, def.Attack.CleaveRadius, def.Attack.CleaveAngleDeg, def.Attack.CleaveDamageRatio, def.Attack.KnockbackPx));
    }
}
