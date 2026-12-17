using System;

namespace AetherCrown.Rendering.Rig;

public static partial class ProceduralBoneRigEvaluator
{
    private static int EvaluateBeastDragonOrEgg(
        in RigEvalInput inp,
        float r, float g, float b, float a,
        Span<RigPartDrawCmd> outParts)
    {
        float t = inp.AnimTimeSec;
        float ap = Math.Clamp(inp.ActionPhase01, 0f, 1f);
        float phaseOff = (inp.SeedSalt & 31) * 0.27f;
        byte flip = inp.FlipX != 0 ? (byte)1 : (byte)0;
        float flipSign = flip != 0 ? -1f : 1f;
        float sz = inp.BaseSizePx > 1f ? inp.BaseSizePx : 56f;
        float sc = sz / 48f;

        // 1. Hatchery Egg Nest: gentle wobble + thermal crack glow when near hatching
        if (inp.Archetype == RigArchetypeKind.HatcheryEggNest)
        {
            float prog = Math.Clamp(inp.EggProgress01, 0f, 1f);
            float wobbleAmp = prog >= 0.70f ? 0.19f : 0.06f;
            float wobbleFreq = prog >= 0.70f ? 9.5f : 3.2f;
            float wobbleRot = MathF.Sin(t * wobbleFreq + phaseOff) * wobbleAmp;
            float hopY = prog >= 0.70f ? -MathF.Abs(MathF.Sin(t * wobbleFreq * 0.5f + phaseOff)) * 2.5f : 0f;
            byte eggCol = prog >= 0.92f ? (byte)2 : (prog >= 0.50f ? (byte)1 : (byte)0);
            float glow = 1.0f + prog * 0.25f * (0.5f + 0.5f * MathF.Sin(t * 6f));

            int m = 0;
            EmitPart(outParts, ref m, RigPartRole.Shadow, PartAtlasSheet.BeastDragonParts, 0, 0, 4, 4,
                0f, 9f * sc, 26f * sc, 10f * sc, 0f, 0f, 0f, 0f, a * 0.34f, 0f, -0.04f, isShadow: 1);
            EmitPart(outParts, ref m, RigPartRole.BuildingBase, PartAtlasSheet.BeastDragonParts, eggCol, 0, 4, 4,
                0f, hopY * sc, 28f * sc, 28f * sc, wobbleRot, r * glow, g * glow, b * glow, a, 0f, 0.01f);
            return m;
        }

        // 2. Tamed Beasts & Dragons (60 FPS Rig: Wings flap, Tail waves, Wing-Break limps!)
        bool isDragon = inp.Archetype is RigArchetypeKind.TamedDragonFire or RigArchetypeKind.TamedDragonFrost
            or RigArchetypeKind.TamedDragonVerdant or RigArchetypeKind.TamedDragonStorm
            or RigArchetypeKind.TamedDragonVoid or RigArchetypeKind.TamedPhoenix;
        bool hasWings = isDragon || inp.Archetype == RigArchetypeKind.BeastHawk;
        bool isFlying = hasWings && inp.IsGrounded == 0 && inp.IsStaggered == 0 && inp.State != RigAnimState.DeathCollapse;
        bool isWingBroken = hasWings && inp.IsGrounded != 0; // SkyPiercer Wing-Break -> folded wings + limp!
        bool isWounded = isWingBroken || inp.State == RigAnimState.Wounded || (inp.HpRatio > 0f && inp.HpRatio < 0.30f);
        bool isDying = inp.State == RigAnimState.DeathCollapse;
        bool isMove = inp.State is RigAnimState.Walk or RigAnimState.Run || inp.SpeedPx > 3f;
        bool isAtk = inp.State == RigAnimState.AttackWorkFire || (ap > 0.001f && ap < 0.999f);
        float hurtFlash = MathF.Max(inp.State == RigAnimState.Hurt ? 0.5f : 0f, inp.HurtFlash01 * 0.85f);

        float phaseOff01 = (inp.SeedSalt & 31) * 0.03125f;
        float breatheY = DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.OffsetY, t, phaseOff01, isWounded ? 1.5f : 1.0f);
        float hoverY = isFlying ? -11f + breatheY * 2.8f : 0f;
        float bodyY = hoverY + breatheY * 0.85f;
        float bodyRot = isWounded ? 0.12f * flipSign + breatheY * 0.04f : 0f;
        float alpha = a;

        if (isMove && !isFlying)
        {
            float mSpd = isWounded ? 0.6f : (inp.State == RigAnimState.Run ? 1.5f : 1.0f);
            bodyY += DragonBonesCurveBank.SampleCycle(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.OffsetY, t, phaseOff01, mSpd) * 1.2f;
        }

        if (isAtk)
        {
            bodyRot += DragonBonesCurveBank.SampleTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.NeckHead, DragonBonesCurveBank.DbTrackProp.RotRad, ap) * 0.75f * flipSign;
        }

        if (isDying)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.85f, 0f, 1f);
            float fall = ApplyEase(d, EaseKind.EaseInQuad);
            hoverY = 0f;
            bodyY = fall * 9f;
            bodyRot = fall * 1.3f * flipSign;
            alpha *= d > 0.72f ? Math.Clamp(1f - (d - 0.72f) / 0.28f, 0f, 1f) : 1f;
        }
        if (alpha <= 0.01f) return 0;

        // Tint by Dragon element
        float tr = r, tg = g, tb = b;
        switch (inp.Archetype)
        {
            case RigArchetypeKind.TamedDragonFrost: tr *= 0.78f; tg *= 1.05f; tb *= 1.32f; break;
            case RigArchetypeKind.TamedDragonVerdant: tr *= 0.75f; tg *= 1.25f; tb *= 0.82f; break;
            case RigArchetypeKind.TamedDragonStorm: tr *= 0.78f; tg *= 0.96f; tb *= 1.30f; break;
            case RigArchetypeKind.TamedDragonVoid: tr *= 0.95f; tg *= 0.65f; tb *= 1.28f; break;
            case RigArchetypeKind.TamedPhoenix: tr *= 1.30f; tg *= 1.05f; tb *= 0.68f; break;
        }

        (byte bodyCol, byte bodyRow) = inp.Archetype switch
        {
            RigArchetypeKind.BeastWolf => ((byte)3, (byte)0),
            RigArchetypeKind.BeastOx => ((byte)0, (byte)1),
            RigArchetypeKind.BeastIbex => ((byte)1, (byte)1),
            RigArchetypeKind.BeastGator => ((byte)2, (byte)1),
            RigArchetypeKind.BeastHawk => ((byte)3, (byte)1),
            RigArchetypeKind.BeastBear => ((byte)0, (byte)2),
            RigArchetypeKind.BeastScorpion => ((byte)1, (byte)2),
            RigArchetypeKind.BeastStag => ((byte)2, (byte)2),
            _ => ((byte)3, (byte)2) // Dragon Muscular Torso
        };

        int n = 0;
        EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.BeastDragonParts, bodyCol, bodyRow, 4, 4,
            2f * sc, 15f * sc, 38f * (isFlying ? 0.76f : 1f) * sc, 15f * sc, 0f, 0f, 0f, 0f,
            alpha * (isFlying ? 0.26f : 0.36f), 0f, -0.055f, flip, isShadow: 1);

        // Multi-segment DragonBones phase-delayed tail wag for Beasts & Dragons
        float tailSpeed = isAtk ? 2.0f : 1.0f;
        for (int seg = 0; seg < 2; seg++)
        {
            float sAng = DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.TailSeg0, DragonBonesCurveBank.DbTrackProp.RotRad, t, (phaseOff01 + seg * 0.16f) % 1f, tailSpeed);
            float tx = -flipSign * (13f + seg * 7f);
            float ty = bodyY + 5f + seg * 2f + sAng * 7f;
            float sSz = (20f - seg * 4f) * sc;
            EmitPart(outParts, ref n, seg == 0 ? RigPartRole.TailSeg0 : RigPartRole.TailSeg1,
                PartAtlasSheet.BeastDragonParts, 3, 3, 4, 4,
                tx * sc, ty * sc, sSz, sSz, sAng, tr, tg, tb, alpha, hurtFlash, -0.022f - seg * 0.004f, flip);
        }

        // Wings (DragonBones Bezier flap smoothly when flying; fold tight when Wing-Broken/Grounded!)
        if (hasWings)
        {
            float flap = isFlying ? DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.WingLeft, DragonBonesCurveBank.DbTrackProp.RotRad, t, phaseOff01, isAtk ? 1.65f : 1.0f) : -0.78f;
            byte wCol = inp.Archetype == RigArchetypeKind.TamedPhoenix ? (byte)1 : (inp.Archetype == RigArchetypeKind.BeastHawk ? (byte)3 : (byte)0);
            byte wRow = inp.Archetype == RigArchetypeKind.BeastHawk ? (byte)1 : (byte)3;
            float wRotL = -0.30f + flap * 0.44f;
            float wRotR = 0.30f - flap * 0.44f;
            float wScaleY = isWingBroken ? 0.55f : (0.74f + 0.34f * MathF.Abs(flap));
            float wOffY = (bodyY - 10f - flap * 3.5f) * sc;

            EmitPart(outParts, ref n, RigPartRole.WingLeft, PartAtlasSheet.BeastDragonParts, wCol, wRow, 4, 4,
                -19f * sc, wOffY, 34f * sc, 30f * wScaleY * sc, wRotL, tr, tg, tb, alpha, hurtFlash, -0.014f, 0);
            EmitPart(outParts, ref n, RigPartRole.WingRight, PartAtlasSheet.BeastDragonParts, wCol, wRow, 4, 4,
                19f * sc, wOffY, 34f * sc, 30f * wScaleY * sc, wRotR, tr, tg, tb, alpha, hurtFlash, -0.013f, 1);
        }

        // Main Torso
        EmitPart(outParts, ref n, RigPartRole.Torso, PartAtlasSheet.BeastDragonParts, bodyCol, bodyRow, 4, 4,
            0f, bodyY * sc, 38f * sc, 38f * sc, bodyRot, tr, tg, tb, alpha, hurtFlash, 0.000f, flip);

        // Dragon snapping head/neck
        if (isDragon)
        {
            float jawSnap = isAtk ? MathF.Abs(DragonBonesCurveBank.SampleTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.LowerJaw, DragonBonesCurveBank.DbTrackProp.RotRad, ap)) * 0.55f : MathF.Max(0f, -breatheY) * 0.05f;
            EmitPart(outParts, ref n, RigPartRole.NeckHead, PartAtlasSheet.BeastDragonParts, 2, 3, 4, 4,
                11f * flipSign * sc, (bodyY - 11f) * sc, 28f * sc, 28f * sc,
                bodyRot - jawSnap * flipSign, tr, tg, tb, alpha, hurtFlash, 0.014f, flip);
        }

        if (isWounded && !isDying)
        {
            float smCyc = (t * 1.1f + (inp.SeedSalt & 7) * 0.13f) % 1f;
            EmitPart(outParts, ref n, RigPartRole.DamageSmoke, PartAtlasSheet.DynamicFx, 2, 3, 4, 4,
                MathF.Sin(t * 3f) * 3f * sc, (bodyY - 12f - smCyc * 18f) * sc, (14f + smCyc * 12f) * sc, (14f + smCyc * 12f) * sc,
                smCyc * 0.5f, 0.85f, 0.80f, 0.85f, MathF.Sin(smCyc * MathF.PI) * 0.72f * alpha, 0f, 0.028f);
        }
        return n;
    }
}
