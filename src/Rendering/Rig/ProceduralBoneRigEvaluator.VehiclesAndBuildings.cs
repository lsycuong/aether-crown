using System;

namespace AetherCrown.Rendering.Rig;

public static partial class ProceduralBoneRigEvaluator
{
    private static int EvaluateVehicle(
        in RigEvalInput inp,
        float r, float g, float b, float a,
        Span<RigPartDrawCmd> outParts)
    {
        float t = inp.AnimTimeSec;
        float ap = Math.Clamp(inp.ActionPhase01, 0f, 1f);
        byte dir5 = (byte)Math.Clamp((int)inp.Dir5, 0, 4);
        byte flip = inp.FlipX != 0 ? (byte)1 : (byte)0;
        float flipSign = flip != 0 ? -1f : 1f;
        float sz = inp.BaseSizePx > 1f ? inp.BaseSizePx : 56f;
        float sc = sz / 56f;

        bool isRolling = inp.SpeedPx > 2f;
        bool isWounded = inp.State == RigAnimState.Wounded || (inp.HpRatio > 0f && inp.HpRatio < 0.30f);
        bool isDying = inp.State == RigAnimState.DeathCollapse;
        float hurtFlash = MathF.Max(inp.State == RigAnimState.Hurt ? 0.55f : 0f, inp.HurtFlash01 * 0.85f);

        float phaseOff01 = (inp.SeedSalt & 31) * 0.03125f;

        // Chassis pose from DragonBones Cubic Bezier curves (Idle hum, Move suspension bob, Fire recoil, Hurt jolt, Wounded tilt, Collapse)
        float chassisBobY = isRolling
            ? DragonBonesCurveBank.SampleCycle(RigGroupKind.Vehicle, RigAnimState.Walk, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.OffsetY, t, phaseOff01)
            : DragonBonesCurveBank.SampleCycle(RigGroupKind.Vehicle, RigAnimState.IdleBreathe, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.OffsetY, t, phaseOff01);
        float chassisRot = isRolling
            ? DragonBonesCurveBank.SampleCycle(RigGroupKind.Vehicle, RigAnimState.Walk, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.RotRad, t, phaseOff01) * flipSign
            : 0f;
        if (isWounded) chassisRot += 0.08f * flipSign;
        float chassisOffX = 0f;
        float alpha = a;

        // Fire recoil curve via DragonBones Cubic Bezier
        float turretRecoil = 0f;
        float catapultArmRot = -0.35f;
        if (inp.State == RigAnimState.AttackWorkFire || (ap > 0.001f && ap < 0.999f))
        {
            catapultArmRot = DragonBonesCurveBank.SampleTrack(RigGroupKind.Vehicle, RigAnimState.AttackWorkFire, RigPartRole.TurretOrArm, DragonBonesCurveBank.DbTrackProp.RotRad, ap, fallbackValue: -0.35f);
            float rec = DragonBonesCurveBank.SampleTrack(RigGroupKind.Vehicle, RigAnimState.AttackWorkFire, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.OffsetX, ap);
            chassisOffX = rec * flipSign;
            chassisRot += DragonBonesCurveBank.SampleTrack(RigGroupKind.Vehicle, RigAnimState.AttackWorkFire, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.RotRad, ap) * flipSign;
            turretRecoil = rec * 1.15f;
        }
        if (inp.State == RigAnimState.Hurt)
        {
            float rec = ApplyEase(Math.Clamp(inp.HurtFlash01, 0f, 1f), EaseKind.EaseOutCubic);
            chassisOffX -= rec * 3.5f * flipSign;
            chassisRot -= rec * 0.12f * flipSign;
        }
        if (isDying)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.85f, 0f, 1f);
            float fall = ApplyEase(d, EaseKind.EaseInQuad);
            chassisRot = fall * 0.65f * flipSign;
            chassisBobY += fall * 7f;
            alpha *= d > 0.72f ? Math.Clamp(1f - (d - 0.72f) / 0.28f, 0f, 1f) : 1f;
        }
        if (alpha <= 0.01f) return 0;

        byte chassisCol = inp.Archetype switch
        {
            RigArchetypeKind.VehicleCatapult => (byte)1,
            RigArchetypeKind.VehicleSteamWagon or RigArchetypeKind.VehicleMortar => (byte)2,
            _ => (byte)0
        };

        int n = 0;

        // 1. Ground Shadow
        if (inp.Archetype is RigArchetypeKind.VehicleFrigate or RigArchetypeKind.VehicleRaft)
        {
            EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.BaseUnitHull, 0, 0, 1, 1,
                2f * sc, 7f * sc, sz, sz, chassisRot, 0f, 0f, 0f, alpha * 0.32f, 0f, -0.050f, flip, isShadow: 1);
            EmitPart(outParts, ref n, RigPartRole.Chassis, PartAtlasSheet.BaseUnitHull, 0, 0, 1, 1,
                chassisOffX * sc, chassisBobY * sc, sz, sz, chassisRot, r, g, b, alpha, hurtFlash, 0.000f, flip);
            if (inp.Archetype == RigArchetypeKind.VehicleFrigate)
            {
                float wave = DragonBonesCurveBank.SampleCycle(RigGroupKind.Building, RigAnimState.IdleBreathe, RigPartRole.BannerFlag, DragonBonesCurveBank.DbTrackProp.RotRad, t, phaseOff01);
                EmitPart(outParts, ref n, RigPartRole.BannerFlag, PartAtlasSheet.DynamicFx, 1, 2, 4, 4,
                    (chassisOffX - 2f * flipSign) * sc, (chassisBobY - 22f) * sc, 16f * sc, 16f * sc, wave, r, g, b, alpha, hurtFlash, 0.022f);
            }
            if (isWounded || isDying || (inp.HpRatio > 0f && inp.HpRatio < 0.50f))
            {
                float smCyc = (t * 1.1f + (inp.SeedSalt & 15) * 0.1f) % 1f;
                float smA = DragonBonesCurveBank.EvaluateCubicBezier(smCyc < 0.5f ? smCyc * 2f : (1f - smCyc) * 2f, 0.42f, 0f, 0.58f, 1f) * 0.78f * alpha;
                EmitPart(outParts, ref n, RigPartRole.DamageSmoke, PartAtlasSheet.DynamicFx, 2, 3, 4, 4,
                    chassisOffX * sc, (chassisBobY - 14f - smCyc * 22f) * sc, (16f + smCyc * 14f) * sc, (16f + smCyc * 14f) * sc, smCyc * 0.5f, 0.85f, 0.82f, 0.80f, smA, hurtFlash, 0.035f);
            }
            return n;
        }

        EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.VehicleParts, chassisCol, dir5, 4, 5,
            2f * sc, 8f * sc, 44f * sc, 20f * sc, 0f, 0f, 0f, 0f, alpha * 0.34f, hurtFlash, -0.050f, flip, isShadow: 1);

        // 2. Chassis
        EmitPart(outParts, ref n, RigPartRole.Chassis, PartAtlasSheet.VehicleParts, chassisCol, dir5, 4, 5,
            chassisOffX * sc, (chassisBobY - 4f) * sc, 46f * sc, 44f * sc, chassisRot, r, g, b, alpha, hurtFlash, 0.000f, flip);

        // 3. Canopy for Supply Convoy
        if (inp.Archetype == RigArchetypeKind.VehicleConvoy)
        {
            EmitPart(outParts, ref n, RigPartRole.Canopy, PartAtlasSheet.VehicleParts, 3, dir5, 4, 5,
                chassisOffX * sc, (chassisBobY - 10f) * sc, 40f * sc, 36f * sc, chassisRot * 0.9f, r, g, b, alpha, hurtFlash, 0.008f, flip);
        }

        // 4. Wheels rotating smoothly by WheelAngleRad (or Propeller for SkyClipper)
        if (inp.Archetype == RigArchetypeKind.VehicleSkyClipper)
        {
            float propRot = t * 14f;
            EmitPart(outParts, ref n, RigPartRole.ExhaustOrProp, PartAtlasSheet.DynamicFx, 1, 1, 4, 4,
                (chassisOffX - 10f * flipSign) * sc, (chassisBobY - 8f) * sc, 18f * sc, 18f * sc, propRot, r, g, b, alpha, hurtFlash, 0.015f);
            EmitPart(outParts, ref n, RigPartRole.ExhaustOrProp, PartAtlasSheet.DynamicFx, 1, 1, 4, 4,
                (chassisOffX + 10f * flipSign) * sc, (chassisBobY - 8f) * sc, 18f * sc, 18f * sc, -propRot, r, g, b, alpha, hurtFlash, 0.015f);
        }
        else if (inp.Archetype is RigArchetypeKind.VehicleConvoy or RigArchetypeKind.VehicleCatapult or RigArchetypeKind.VehicleSteamWagon or RigArchetypeKind.VehicleMortar)
        {
            byte wheelCol = inp.Archetype is RigArchetypeKind.VehicleSteamWagon or RigArchetypeKind.VehicleMortar ? (byte)1 : (byte)0;
            float wRot = inp.WheelAngleRad * flipSign;
            EmitPart(outParts, ref n, RigPartRole.WheelBack, PartAtlasSheet.DynamicFx, wheelCol, 0, 4, 4,
                (chassisOffX - 12f) * sc, 6f * sc, 15f * sc, 15f * sc, wRot, r, g, b, alpha, hurtFlash, 0.012f);
            EmitPart(outParts, ref n, RigPartRole.WheelFront, PartAtlasSheet.DynamicFx, wheelCol, 0, 4, 4,
                (chassisOffX + 12f) * sc, 6f * sc, 15f * sc, 15f * sc, wRot, r, g, b, alpha, hurtFlash, 0.014f);
        }

        // 5. Turret / Catapult Arm / Mortar Barrel
        if (inp.Archetype == RigArchetypeKind.VehicleCatapult)
        {
            EmitPart(outParts, ref n, RigPartRole.TurretOrArm, PartAtlasSheet.DynamicFx, 2, 0, 4, 4,
                (chassisOffX - 2f * flipSign) * sc, (chassisBobY - 12f) * sc, 28f * sc, 28f * sc, catapultArmRot * flipSign,
                r, g, b, alpha, hurtFlash, 0.020f, flip);
        }
        else if (inp.Archetype == RigArchetypeKind.VehicleSteamWagon)
        {
            float aimRot = inp.TurretAngleRad + MathF.PI * 0.5f;
            float rx = MathF.Cos(inp.TurretAngleRad) * turretRecoil;
            float ry = MathF.Sin(inp.TurretAngleRad) * turretRecoil;
            EmitPart(outParts, ref n, RigPartRole.TurretOrArm, PartAtlasSheet.DynamicFx, 3, 0, 4, 4,
                (chassisOffX + rx) * sc, (chassisBobY - 10f + ry) * sc, 28f * sc, 28f * sc, aimRot, r, g, b, alpha, hurtFlash, 0.020f);
        }
        else if (inp.Archetype == RigArchetypeKind.VehicleMortar)
        {
            float aimRot = inp.TurretAngleRad + MathF.PI * 0.5f;
            float rx = MathF.Cos(inp.TurretAngleRad) * turretRecoil;
            float ry = MathF.Sin(inp.TurretAngleRad) * turretRecoil;
            EmitPart(outParts, ref n, RigPartRole.TurretOrArm, PartAtlasSheet.DynamicFx, 0, 1, 4, 4,
                (chassisOffX + rx) * sc, (chassisBobY - 10f + ry) * sc, 26f * sc, 26f * sc, aimRot, r, g, b, alpha, hurtFlash, 0.020f);
        }

        // 6. Steam Exhaust puffs & Wounded/Damaged Smoke
        if (inp.Archetype is RigArchetypeKind.VehicleSteamWagon or RigArchetypeKind.VehicleMortar)
        {
            float cyc = (t * 1.35f + (inp.SeedSalt & 7) * 0.13f) % 1f;
            float puffAlpha = MathF.Sin(cyc * MathF.PI) * 0.65f * alpha;
            float puffSz = (10f + cyc * 12f) * sc;
            EmitPart(outParts, ref n, RigPartRole.ExhaustOrProp, PartAtlasSheet.DynamicFx, 2, 1, 4, 4,
                (chassisOffX - 6f * flipSign - cyc * 6f) * sc, (chassisBobY - 18f - cyc * 16f) * sc,
                puffSz, puffSz, cyc * 0.6f, 1f, 1f, 1f, puffAlpha, hurtFlash, 0.030f);
        }

        if (isWounded || isDying || (inp.HpRatio > 0f && inp.HpRatio < 0.50f))
        {
            float smCyc = (t * 1.1f + (inp.SeedSalt & 15) * 0.1f) % 1f;
            float smA = MathF.Sin(smCyc * MathF.PI) * 0.78f * alpha;
            float smSz = (16f + smCyc * 14f) * sc;
            EmitPart(outParts, ref n, RigPartRole.DamageSmoke, PartAtlasSheet.DynamicFx, 2, 3, 4, 4,
                (chassisOffX + MathF.Sin(t * 2f) * 3f) * sc, (chassisBobY - 14f - smCyc * 22f) * sc,
                smSz, smSz, smCyc * 0.5f, 0.85f, 0.82f, 0.80f, smA, hurtFlash, 0.035f);
        }

        return n;
    }

    private static int EvaluateBuilding(
        in RigEvalInput inp,
        float r, float g, float b, float a,
        Span<RigPartDrawCmd> outParts)
    {
        float t = inp.AnimTimeSec;
        float sz = inp.BaseSizePx > 1f ? inp.BaseSizePx : 80f;
        float sc = sz / 80f;
        float phase = (inp.SeedSalt & 31) * 0.37f;

        bool isUnderConst = inp.State == RigAnimState.UnderConstruction || (inp.BuildProgress01 > 0f && inp.BuildProgress01 < 0.99f);
        bool isDamaged = inp.HpRatio > 0f && inp.HpRatio < 0.50f;
        bool isWounded = inp.State == RigAnimState.Wounded || (inp.HpRatio > 0f && inp.HpRatio < 0.30f);
        bool isCollapsing = inp.State == RigAnimState.DeathCollapse;
        float hurtFlash = MathF.Max(inp.State == RigAnimState.Hurt ? 0.5f : 0f, inp.HurtFlash01 * 0.8f);

        float alpha = a;
        float baseRot = 0f;
        float baseOffY = 0f;
        float baseScaleY = 1f;

        if (isUnderConst)
        {
            float beat = MathF.Abs(MathF.Sin(t * 6.0f + phase));
            baseScaleY = 0.85f + 0.15f * inp.BuildProgress01 - beat * 0.025f;
        }
        else if (isCollapsing)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.90f, 0f, 1f);
            float ease = ApplyEase(d, EaseKind.EaseInQuad);
            baseRot = ease * 0.24f * ((inp.SeedSalt & 1) == 0 ? 1f : -1f);
            baseOffY = ease * 14f;
            baseScaleY = 1f - ease * 0.45f;
            alpha *= d > 0.70f ? Math.Clamp(1f - (d - 0.70f) / 0.30f, 0f, 1f) : 1f;
        }
        else if (isWounded)
        {
            baseRot = 0.045f * ((inp.SeedSalt & 1) == 0 ? 1f : -1f);
        }

        if (alpha <= 0.01f) return 0;

        float eraR = inp.EraTier >= 4 ? 1.08f : (inp.EraTier == 3 ? 0.96f : 1f);
        float eraG = inp.EraTier >= 4 ? 1.06f : (inp.EraTier == 3 ? 1.04f : 1f);
        float eraB = inp.EraTier >= 3 ? 1.14f : 1f;
        float br = (isDamaged ? r * 0.88f : r) * eraR;
        float bg = (isDamaged ? g * 0.80f : g) * eraG;
        float bb = (isDamaged ? b * 0.76f : b) * eraB;

        int n = 0;

        EmitPart(outParts, ref n, RigPartRole.BuildingBase, PartAtlasSheet.BaseUnitHull, 0, 0, 1, 1,
            0f, baseOffY * sc, 80f * sc, 80f * baseScaleY * sc, baseRot, br, bg, bb, alpha, hurtFlash, 0.000f);

        if (isUnderConst && !isCollapsing)
        {
            float pulse = MathF.Sin(t * 7.5f + phase) * 1.5f;
            EmitPart(outParts, ref n, RigPartRole.Scaffolding, PartAtlasSheet.DynamicFx, 0, 3, 4, 4,
                0f, (4f + pulse * 0.4f) * sc, 68f * sc, 64f * sc, 0f, 1f, 1f, 1f, alpha * 0.92f, hurtFlash, 0.015f);
        }

        if ((inp.IsWindmill != 0 || inp.EraTier >= 4) && !isUnderConst && !isCollapsing)
        {
            float spinSpeed = inp.IsWorkingActive != 0 ? 2.4f : 1.25f;
            EmitPart(outParts, ref n, RigPartRole.WindmillOrCrystal, PartAtlasSheet.DynamicFx, 2, 2, 4, 4,
                -10f * sc, -22f * sc, 34f * sc, 34f * sc, t * spinSpeed + phase, r, g, b, alpha, hurtFlash, 0.020f);
        }

        if ((inp.HasAetherCrystal != 0 || inp.EraTier >= 3) && !isUnderConst && !isCollapsing)
        {
            float p01 = (inp.SeedSalt & 31) * 0.03125f;
            float bob = DragonBonesCurveBank.SampleCycle(RigGroupKind.Building, RigAnimState.IdleBreathe, RigPartRole.WindmillOrCrystal, DragonBonesCurveBank.DbTrackProp.OffsetY, t, p01);
            float glow = 1.0f + (-bob / 4.5f) * 0.22f;
            EmitPart(outParts, ref n, RigPartRole.WindmillOrCrystal, PartAtlasSheet.DynamicFx, 3, 2, 4, 4,
                0f, (-34f + bob) * sc, 22f * sc, 24f * sc, bob * 0.012f, 0.85f * glow, 1.05f * glow, 1.25f * glow, alpha, hurtFlash, 0.024f);
        }

        if (inp.HasBanner != 0 && !isUnderConst && !isCollapsing)
        {
            float p01 = (inp.SeedSalt & 31) * 0.03125f;
            float wave = DragonBonesCurveBank.SampleCycle(RigGroupKind.Building, RigAnimState.IdleBreathe, RigPartRole.BannerFlag, DragonBonesCurveBank.DbTrackProp.RotRad, t, p01);
            float stretch = DragonBonesCurveBank.SampleCycle(RigGroupKind.Building, RigAnimState.IdleBreathe, RigPartRole.BannerFlag, DragonBonesCurveBank.DbTrackProp.ScaleX, t, p01, fallbackValue: 1f);
            byte flagCol = (inp.SeedSalt & 1) == 0 ? (byte)0 : (byte)1;
            EmitPart(outParts, ref n, RigPartRole.BannerFlag, PartAtlasSheet.DynamicFx, flagCol, 2, 4, 4,
                16f * sc, -32f * sc, 18f * stretch * sc, 18f * sc, wave, r, g, b, alpha, hurtFlash, 0.022f);
        }

        if (inp.IsWorkingActive != 0 && !isUnderConst && !isCollapsing)
        {
            for (int p = 0; p < 2; p++)
            {
                float cyc = ((t * 0.55f + phase + p * 0.5f) % 1f);
                float smAlpha = MathF.Sin(cyc * MathF.PI) * 0.62f * alpha;
                float smSz = (13f + cyc * 16f) * sc;
                EmitPart(outParts, ref n, RigPartRole.ChimneySmoke, PartAtlasSheet.DynamicFx, 3, 1, 4, 4,
                    (14f + cyc * 10f) * sc, (-30f - cyc * 28f) * sc, smSz, smSz, cyc * 0.4f, 1f, 1f, 1f, smAlpha, hurtFlash, 0.028f + p * 0.001f);
            }
        }

        if ((isDamaged || isCollapsing) && !isUnderConst)
        {
            float flicker = 0.85f + 0.25f * MathF.Sin(t * 16f + phase);
            EmitPart(outParts, ref n, RigPartRole.DamageFire, PartAtlasSheet.DynamicFx, 1, 3, 4, 4,
                -10f * sc, (-10f + baseOffY * 0.5f) * sc, 22f * flicker * sc, 24f * flicker * sc, MathF.Sin(t * 11f) * 0.10f,
                1.15f, 1.0f, 0.9f, alpha * 0.92f, hurtFlash, 0.032f);

            for (int k = 0; k < 2; k++)
            {
                float cyc = ((t * 0.72f + phase + k * 0.5f) % 1f);
                float dAlpha = MathF.Sin(cyc * MathF.PI) * 0.80f * alpha;
                float dSz = (18f + cyc * 20f) * sc;
                EmitPart(outParts, ref n, RigPartRole.DamageSmoke, PartAtlasSheet.DynamicFx, 2, 3, 4, 4,
                    (-6f + cyc * 12f) * sc, (-18f - cyc * 34f) * sc, dSz, dSz, cyc * 0.6f, 0.9f, 0.85f, 0.85f, dAlpha, hurtFlash, 0.036f + k * 0.001f);
            }
        }

        if (isCollapsing)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.90f, 0f, 1f);
            float spread = ApplyEase(d, EaseKind.EaseOutCubic);
            EmitPart(outParts, ref n, RigPartRole.CollapseDebris, PartAtlasSheet.DynamicFx, 3, 3, 4, 4,
                0f, 8f * sc, (46f + spread * 20f) * sc, (34f + spread * 10f) * sc, 0f, r, g, b, alpha, hurtFlash, 0.040f);
        }

        return n;
    }
}
