using System;

namespace AetherCrown.Rendering.Rig;

public static partial class ProceduralBoneRigEvaluator
{
    private static int EvaluateTitanCitadel(
        in RigEvalInput inp,
        float r, float g, float b, float a,
        Span<RigPartDrawCmd> outParts)
    {
        float t = inp.AnimTimeSec;
        float ap = Math.Clamp(inp.ActionPhase01, 0f, 1f);
        float sz = inp.BaseSizePx > 1f ? inp.BaseSizePx : 128f;
        float sc = sz / 128f;
        byte flip = inp.FlipX != 0 ? (byte)1 : (byte)0;
        float flipSign = flip != 0 ? -1f : 1f;
        bool moving = inp.SpeedPx > 2f;
        bool deployed = inp.TitanDeployState == 2 || inp.IsWorkingActive != 0;
        bool transitioning = inp.TitanDeployState is 1 or 3;
        float hurtFlash = MathF.Max(inp.State == RigAnimState.Hurt ? 0.55f : 0f, inp.HurtFlash01 * 0.85f);

        float alpha = a;
        if (inp.State == RigAnimState.DeathCollapse)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 1.1f, 0f, 1f);
            alpha *= d > 0.72f ? Math.Clamp(1f - (d - 0.72f) / 0.28f, 0f, 1f) : 1f;
        }
        if (alpha <= 0.01f) return 0;

        float phaseOff01 = (inp.SeedSalt & 31) * 0.03125f;
        float recoil = 0f;
        if (inp.State == RigAnimState.AttackWorkFire || (ap > 0.001f && ap < 0.999f))
        {
            recoil = DragonBonesCurveBank.SampleTrack(RigGroupKind.Vehicle, RigAnimState.AttackWorkFire, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.OffsetX, ap) * 1.8f;
        }

        int n = 0;
        if (inp.Archetype == RigArchetypeKind.TitanStrider)
        {
            // 1. Ground Shadow
            EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.TitanParts, 0, 0, 4, 4,
                0f, 20f * sc, 118f * sc, 44f * sc, 0f, 0f, 0f, 0f, alpha * 0.36f, 0f, -0.050f, 0, isShadow: 1);

            // 2. 6 Articulated Mechanical Legs (3 left, 3 right with alternating tripod gait)
            float strideCycle = moving ? t * 7.5f : t * 1.4f;
            float legAmp = moving ? 9.5f : (transitioning ? 4.0f : 0.6f);
            float deployDrop = deployed ? 7f : (transitioning ? 4f : 0f);
            for (int leg = 0; leg < 6 && n + 2 < outParts.Length; leg++)
            {
                bool isLeft = (leg & 1) == 0;
                int pairIdx = leg / 2; // 0=front, 1=mid, 2=back
                float phase = strideCycle + ((leg % 2 == 0) ^ (pairIdx == 1) ? 0f : MathF.PI);
                float lift = moving ? MathF.Max(0f, MathF.Sin(phase)) * 5.5f : 0f;
                float swing = MathF.Cos(phase) * legAmp;

                float lx = (isLeft ? -38f : 38f) * (pairIdx == 1 ? 1.18f : 0.92f) * sc + swing * 0.45f * sc;
                float ly = (-16f + pairIdx * 18f) * sc - lift * sc + deployDrop * sc;
                float zBias = pairIdx < 2 ? -0.018f : 0.012f;
                RigPartRole role = pairIdx < 2 ? RigPartRole.LegBack : RigPartRole.LegFront;
                float legRot = (isLeft ? -0.22f : 0.22f) + MathF.Sin(phase) * (moving ? 0.20f : 0.02f);

                // Upper leg segment + lower hydraulic claw foot
                EmitPart(outParts, ref n, role, PartAtlasSheet.TitanParts, 1, 0, 4, 4,
                    lx * 0.72f, ly - 8f * sc, 34f * sc, 34f * sc, legRot * 0.7f, r, g, b, alpha, hurtFlash, zBias, (byte)(isLeft ? 1 : 0));
                EmitPart(outParts, ref n, role, PartAtlasSheet.TitanParts, 2, 0, 4, 4,
                    lx, ly + 8f * sc, 34f * sc, 34f * sc, legRot * 0.4f, r, g, b, alpha, hurtFlash, zBias + 0.002f, (byte)(isLeft ? 1 : 0));
            }

            // 3. Heavy Strider Citadel Hull
            float hullBob = (moving ? MathF.Sin(t * 7.5f) * 2.4f : MathF.Sin(t * 2.2f) * 0.9f) + deployDrop * 0.6f;
            EmitPart(outParts, ref n, RigPartRole.Chassis, PartAtlasSheet.TitanParts, 0, 0, 4, 4,
                0f, (hullBob - 8f) * sc, 108f * sc, 108f * sc, 0f, r, g, b, alpha, hurtFlash, 0.000f, flip);

            // 4. Crystal Lance Cannon Turret
            float aimRot = inp.TurretAngleRad + MathF.PI * 0.25f;
            float rx = MathF.Cos(inp.TurretAngleRad) * recoil;
            float ry = MathF.Sin(inp.TurretAngleRad) * recoil;
            EmitPart(outParts, ref n, RigPartRole.TurretOrArm, PartAtlasSheet.TitanParts, 3, 0, 4, 4,
                rx * sc, (hullBob - 22f + ry) * sc, 54f * sc, 54f * sc, aimRot, r, g, b, alpha, hurtFlash, 0.022f, flip);

            // 5. Deploy Anchor Clamp & Aegis Dome
            if (deployed || transitioning)
            {
                EmitPart(outParts, ref n, RigPartRole.Scaffolding, PartAtlasSheet.TitanParts, 0, 3, 4, 4,
                    0f, 18f * sc, 40f * sc, 40f * sc, 0f, r, g, b, alpha, hurtFlash, 0.018f);
            }
            if (deployed && inp.HasAetherCrystal != 0)
            {
                float pulse = 0.38f + 0.12f * MathF.Sin(t * 4.0f);
                EmitPart(outParts, ref n, RigPartRole.WindmillOrCrystal, PartAtlasSheet.TitanParts, 2, 2, 4, 4,
                    0f, -10f * sc, 118f * sc, 118f * sc, 0f, 0.65f, 0.95f, 1f, alpha * pulse, 0f, 0.032f);
            }
        }
        else if (inp.Archetype == RigArchetypeKind.TitanRail)
        {
            float bob = moving ? MathF.Sin(t * 16f) * 1.1f : MathF.Sin(t * 3.0f) * 0.4f;
            float wRot = inp.WheelAngleRad * flipSign;
            EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.TitanParts, 0, 1, 4, 4,
                0f, 18f * sc, 132f * sc, 40f * sc, 0f, 0f, 0f, 0f, alpha * 0.35f, 0f, -0.050f, 0, isShadow: 1);

            // Trailing armored war-carriages (3 cars behind locomotive along heading)
            float hx = MathF.Cos(inp.TurretAngleRad);
            float hy = MathF.Sin(inp.TurretAngleRad);
            for (int car = 3; car >= 1; car--)
            {
                float back = car * 32f * sc;
                EmitPart(outParts, ref n, RigPartRole.LegBack, PartAtlasSheet.TitanParts, 1, 1, 4, 4,
                    -hx * back, -hy * back + bob * sc, 72f * sc, 72f * sc, 0f, r, g, b, alpha, hurtFlash, -0.010f - car * 0.002f, flip);
            }

            // Front Locomotive Car
            EmitPart(outParts, ref n, RigPartRole.Chassis, PartAtlasSheet.TitanParts, 0, 1, 4, 4,
                0f, (bob - 4f) * sc, 96f * sc, 96f * sc, 0f, r, g, b, alpha, hurtFlash, 0.000f, flip);

            // Spinning Spoked Iron Rail Wheels
            EmitPart(outParts, ref n, RigPartRole.WheelBack, PartAtlasSheet.TitanParts, 2, 1, 4, 4,
                -22f * sc, 14f * sc, 28f * sc, 28f * sc, wRot, r, g, b, alpha, hurtFlash, 0.012f);
            EmitPart(outParts, ref n, RigPartRole.WheelFront, PartAtlasSheet.TitanParts, 2, 1, 4, 4,
                20f * sc, 14f * sc, 28f * sc, 28f * sc, wRot, r, g, b, alpha, hurtFlash, 0.014f);

            // Siege Mortar Turret
            EmitPart(outParts, ref n, RigPartRole.TurretOrArm, PartAtlasSheet.TitanParts, 3, 1, 4, 4,
                0f, (bob - 16f) * sc, 48f * sc, 48f * sc, inp.TurretAngleRad * 0.3f, r, g, b, alpha, hurtFlash, 0.022f, flip);

            if (deployed)
            {
                EmitPart(outParts, ref n, RigPartRole.Scaffolding, PartAtlasSheet.TitanParts, 0, 3, 4, 4,
                    0f, 14f * sc, 36f * sc, 36f * sc, 0f, r, g, b, alpha, hurtFlash, 0.019f);
            }
        }
        else // TitanSky
        {
            bool stalled = inp.IsGrounded != 0;
            float hoverY = stalled ? 6f : (-12f + MathF.Sin(t * 2.4f) * 5.0f);
            float tilt = stalled ? 0.14f * flipSign : MathF.Sin(t * 1.5f) * 0.03f;

            EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.TitanParts, 0, 2, 4, 4,
                0f, 28f * sc, 114f * sc, 42f * sc, 0f, 0f, 0f, 0f, alpha * (stalled ? 0.38f : 0.25f), 0f, -0.050f, 0, isShadow: 1);

            // 4 Counter-Rotating Airship Propellers
            float propSpeed = stalled ? 2.5f : 16f;
            for (int p = 0; p < 4; p++)
            {
                float px = ((p & 1) == 0 ? -38f : 38f) * sc;
                float py = ((p < 2) ? -20f : 6f) * sc + hoverY * sc;
                float pRot = t * ((p & 1) == 0 ? propSpeed : -propSpeed);
                EmitPart(outParts, ref n, RigPartRole.ExhaustOrProp, PartAtlasSheet.TitanParts, 1, 2, 4, 4,
                    px, py, 34f * sc, 34f * sc, pRot, r, g, b, alpha, hurtFlash, p < 2 ? -0.012f : 0.016f);
            }

            // Floating Sky-Citadel Hull
            EmitPart(outParts, ref n, RigPartRole.Chassis, PartAtlasSheet.TitanParts, 0, 2, 4, 4,
                0f, hoverY * sc, 116f * sc, 116f * sc, tilt, r, g, b, alpha, hurtFlash, 0.000f, flip);

            // Twin Sky-Spear Flak Battery
            EmitPart(outParts, ref n, RigPartRole.TurretOrArm, PartAtlasSheet.TitanParts, 3, 2, 4, 4,
                0f, (hoverY - 14f) * sc, 44f * sc, 44f * sc, inp.TurretAngleRad * 0.35f, r, g, b, alpha, hurtFlash, 0.022f, flip);

            if (deployed)
            {
                float pulse = 0.42f + 0.14f * MathF.Sin(t * 4.5f);
                EmitPart(outParts, ref n, RigPartRole.WindmillOrCrystal, PartAtlasSheet.TitanParts, 2, 2, 4, 4,
                    0f, (hoverY - 4f) * sc, 124f * sc, 124f * sc, 0f, 0.65f, 0.95f, 1f, alpha * pulse, 0f, 0.030f);
            }
        }

        return n;
    }

    private static int EvaluateNavalSkyVessel(
        in RigEvalInput inp,
        float r, float g, float b, float a,
        Span<RigPartDrawCmd> outParts)
    {
        float t = inp.AnimTimeSec;
        float sz = inp.BaseSizePx > 1f ? inp.BaseSizePx : 64f;
        float sc = sz / 64f;
        byte flip = inp.FlipX != 0 ? (byte)1 : (byte)0;
        float flipSign = flip != 0 ? -1f : 1f;
        float hurtFlash = MathF.Max(inp.State == RigAnimState.Hurt ? 0.5f : 0f, inp.HurtFlash01 * 0.8f);
        float alpha = a;

        if (inp.IsSubmerged != 0)
            alpha *= 0.55f;

        if (inp.State == RigAnimState.DeathCollapse)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.9f, 0f, 1f);
            alpha *= d > 0.70f ? Math.Clamp(1f - (d - 0.70f) / 0.30f, 0f, 1f) : 1f;
        }
        if (alpha <= 0.01f) return 0;

        (byte col, byte row, bool isAir, bool hasProp) = inp.Archetype switch
        {
            RigArchetypeKind.NavalLandingBarge => ((byte)0, (byte)0, false, false),
            RigArchetypeKind.NavalSonarCutter  => ((byte)1, (byte)0, false, false),
            RigArchetypeKind.NavalMineSkiff    => ((byte)2, (byte)0, false, false),
            RigArchetypeKind.NavalSubmarine    => ((byte)3, (byte)0, false, false),
            RigArchetypeKind.SkyScoutBalloon   => ((byte)0, (byte)1, true, false),
            RigArchetypeKind.SkyGalleon        => ((byte)1, (byte)1, true, true),
            RigArchetypeKind.OrcSkyKrak        => ((byte)2, (byte)1, true, true),
            RigArchetypeKind.ElfWindFrigate    => ((byte)3, (byte)1, false, false),
            RigArchetypeKind.NavalDreadMonitor => ((byte)0, (byte)2, false, false),
            RigArchetypeKind.SkyCarrierArk     => ((byte)1, (byte)2, true, true),
            RigArchetypeKind.CorsairMoonBrig   => ((byte)2, (byte)2, false, false),
            _                                  => ((byte)3, (byte)2, true, true)
        };

        float phase = (inp.SeedSalt & 31) * 0.31f;
        float bobY = isAir ? (-8f + MathF.Sin(t * 2.8f + phase) * 3.5f) : (MathF.Sin(t * 3.2f + phase) * 1.4f);
        float pitch = MathF.Sin(t * 2.4f + phase) * 0.045f * flipSign;
        if (inp.IsSubmerged != 0) bobY += 5f;

        int n = 0;
        EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.NavalSkyParts, col, row, 4, 4,
            2f * sc, (isAir ? 20f : 8f) * sc, 56f * sc, 24f * sc, 0f, 0f, 0f, 0f, alpha * (isAir ? 0.24f : 0.34f), 0f, -0.050f, flip, isShadow: 1);

        float tr = inp.IsSubmerged != 0 ? r * 0.55f : r;
        float tg = inp.IsSubmerged != 0 ? g * 0.85f : g;
        float tb = inp.IsSubmerged != 0 ? MathF.Min(1f, b * 1.15f) : b;
        EmitPart(outParts, ref n, RigPartRole.Chassis, PartAtlasSheet.NavalSkyParts, col, row, 4, 4,
            0f, bobY * sc, 62f * sc, 62f * sc, pitch, tr, tg, tb, alpha, hurtFlash, 0.000f, flip);

        if (hasProp)
        {
            EmitPart(outParts, ref n, RigPartRole.ExhaustOrProp, PartAtlasSheet.TitanParts, 1, 2, 4, 4,
                -18f * flipSign * sc, (bobY - 4f) * sc, 22f * sc, 22f * sc, t * 14f, r, g, b, alpha, hurtFlash, 0.015f);
        }

        if (inp.HpRatio > 0f && inp.HpRatio < 0.45f)
        {
            float smCyc = (t * 1.1f + phase) % 1f;
            float smA = MathF.Sin(smCyc * MathF.PI) * 0.72f * alpha;
            EmitPart(outParts, ref n, RigPartRole.DamageSmoke, PartAtlasSheet.DynamicFx, 2, 3, 4, 4,
                MathF.Sin(t * 2f) * 3f * sc, (bobY - 12f - smCyc * 18f) * sc,
                16f * sc, 16f * sc, smCyc * 0.5f, 0.85f, 0.85f, 0.85f, smA, hurtFlash, 0.032f);
        }

        return n;
    }
}
