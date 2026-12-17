using System;

namespace AetherCrown.Rendering.Rig;

public static partial class ProceduralBoneRigEvaluator
{
    private static int EvaluateMonsterOrBoss(
        in RigEvalInput inp,
        float r, float g, float b, float a,
        Span<RigPartDrawCmd> outParts)
    {
        float t = inp.AnimTimeSec;
        float ap = Math.Clamp(inp.ActionPhase01, 0f, 1f);
        float tp = Math.Clamp(inp.TelegraphPhase01, 0f, 1f);
        float phaseOff = (inp.SeedSalt & 31) * 0.27f;
        byte flip = inp.FlipX != 0 ? (byte)1 : (byte)0;
        float flipSign = flip != 0 ? -1f : 1f;

        bool isBoss = (int)inp.Archetype >= (int)RigArchetypeKind.BossIgnisVex;
        bool hasWings = inp.Archetype is RigArchetypeKind.MonsterDrake or RigArchetypeKind.MonsterWyrm
            or RigArchetypeKind.BossIgnisVex or RigArchetypeKind.BossGlacirath or RigArchetypeKind.BossThalassor
            or RigArchetypeKind.BossVaelNyx or RigArchetypeKind.BossSolAurex;
        bool isFourWinged = inp.Archetype == RigArchetypeKind.BossVaelNyx;
        bool hasCrown = inp.Archetype is RigArchetypeKind.BossVaelNyx or RigArchetypeKind.BossSolAurex;
        bool isFlyingNow = hasWings && inp.IsGrounded == 0 && inp.IsStaggered == 0 && inp.State != RigAnimState.DeathCollapse;

        float sz = inp.BaseSizePx > 1f ? inp.BaseSizePx : (isBoss ? 92f : 42f);
        float sc = sz / 64f;

        bool isStaggered = inp.IsStaggered != 0 || inp.State == RigAnimState.Staggered;
        bool isTelegraph = inp.State == RigAnimState.SkillTelegraph || tp > 0.02f;
        bool isAttack = inp.State == RigAnimState.AttackWorkFire || (ap > 0.001f && ap < 0.999f);
        bool isWounded = inp.State == RigAnimState.Wounded || (inp.HpRatio > 0f && inp.HpRatio < 0.30f);
        bool isDying = inp.State == RigAnimState.DeathCollapse;
        bool isRun = inp.State == RigAnimState.Run;
        bool isWalk = inp.State == RigAnimState.Walk;

        float hurtFlash = MathF.Max(inp.State == RigAnimState.Hurt ? 0.55f : 0f, inp.HurtFlash01 * 0.85f);
        float alpha = a;

        // Mutation visual tinting
        float tr = r, tg = g, tb = b;
        if ((inp.MutationMask & (1 << 0)) != 0) { tr *= 0.80f; tg *= 0.84f; tb *= 0.92f; } // Stonehide
        if ((inp.MutationMask & (1 << 1)) != 0) { tg = MathF.Min(1.2f, tg * 1.18f); }    // Corrosive
        if ((inp.MutationMask & (1 << 2)) != 0) { alpha *= 0.68f; }                       // UmbralCloak
        if ((inp.MutationMask & (1 << 5)) != 0 && inp.HpRatio < 0.5f) { tr = MathF.Min(1.35f, tr * 1.3f); hurtFlash = MathF.Max(hurtFlash, 0.22f); } // BloodFrenzy

        // Continuous 120+ FPS DragonBones Cubic Bezier curves
        float phaseOff01 = (inp.SeedSalt & 31) * 0.03125f;
        float breatheSpeed = isWounded ? 1.5f : 1.0f;
        float breatheY = DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.OffsetY, t, phaseOff01, breatheSpeed);
        float hoverY = isFlyingNow ? -10f + breatheY * 2.6f : 0f;
        float bodyY = hoverY + breatheY;
        float bodyRot = 0f;
        float bodyScaleX = DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.ScaleX, t, phaseOff01, breatheSpeed, 1f);
        float bodyScaleY = DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.ScaleY, t, phaseOff01, breatheSpeed, 1f);

        // Multi-segment DragonBones phase-delayed tail
        float tailSpeed = (isRun || isAttack || isTelegraph) ? 2.1f : 1.0f;

        // Wing flap & Jaw opening via DragonBones Cubic Bezier
        float wingFlap = isFlyingNow
            ? DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.WingLeft, DragonBonesCurveBank.DbTrackProp.RotRad, t, phaseOff01, (isRun || isTelegraph) ? 1.8f : 1.0f)
            : -0.65f;
        float jawOpenRad = 0.06f + MathF.Max(0f, -breatheY) * 0.035f;
        float neckOffX = 0f, neckOffY = 0f, neckRot = breatheY * 0.03f;
        float legStride = 0f;

        if (isWalk || isRun)
        {
            float mSpd = isRun ? 1.5f : 1.0f;
            legStride = DragonBonesCurveBank.SampleCycle(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.LegFront, DragonBonesCurveBank.DbTrackProp.RotRad, t, phaseOff01, mSpd) * (isRun ? 1.4f : 0.9f);
            bodyY += DragonBonesCurveBank.SampleCycle(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.OffsetY, t, phaseOff01, mSpd) * (isRun ? 1.4f : 0.85f);
            bodyRot = (isRun ? 0.14f : 0.06f) * flipSign;
        }

        if (isAttack)
        {
            neckOffX = DragonBonesCurveBank.SampleTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.NeckHead, DragonBonesCurveBank.DbTrackProp.OffsetX, ap) * flipSign;
            neckOffY = DragonBonesCurveBank.SampleTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.NeckHead, DragonBonesCurveBank.DbTrackProp.OffsetY, ap);
            neckRot = DragonBonesCurveBank.SampleTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.NeckHead, DragonBonesCurveBank.DbTrackProp.RotRad, ap) * flipSign;
            jawOpenRad = Math.Clamp(DragonBonesCurveBank.SampleTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.LowerJaw, DragonBonesCurveBank.DbTrackProp.RotRad, ap, 0.12f), 0.05f, 0.78f);
            bodyScaleX = DragonBonesCurveBank.SampleTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.ScaleX, ap, 1f);
            bodyScaleY = DragonBonesCurveBank.SampleTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.Torso, DragonBonesCurveBank.DbTrackProp.ScaleY, ap, 1f);
            bodyRot += neckRot * 0.55f;
        }

        if (isTelegraph)
        {
            float pulse = 0.5f + 0.5f * MathF.Sin(t * (10f + tp * 14f));
            bodyScaleX = 1.04f + tp * 0.12f;
            bodyScaleY = 1.04f + tp * 0.10f;
            neckOffY -= 3.5f * tp;
            neckRot = -0.18f * tp * flipSign;
            jawOpenRad = 0.22f + tp * 0.50f;
            wingFlap = 0.55f + pulse * 0.45f;
            hurtFlash = MathF.Max(hurtFlash, (0.20f + tp * 0.45f) * pulse);
        }

        if (isStaggered)
        {
            hoverY = 6f;
            bodyY = 6f + MathF.Sin(t * 7f) * 1.2f;
            bodyRot = 0.20f * flipSign;
            neckOffY += 5f;
            neckRot = 0.35f * flipSign + MathF.Sin(t * 8.5f) * 0.12f;
            wingFlap = -0.85f;
            jawOpenRad = 0.28f;
        }
        else if (isWounded)
        {
            bodyRot += 0.10f * flipSign;
        }

        if (inp.State == RigAnimState.Hurt)
        {
            float rec = ApplyEase(Math.Clamp(inp.HurtFlash01, 0f, 1f), EaseKind.EaseOutCubic);
            neckOffX -= rec * 4.5f * flipSign;
            bodyRot -= rec * 0.16f * flipSign;
        }

        if (isDying)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.85f, 0f, 1f);
            float fall = ApplyEase(d, EaseKind.EaseInQuad);
            hoverY = 0f;
            bodyY = fall * 10f;
            bodyRot = fall * 1.35f * flipSign;
            wingFlap = -0.95f;
            jawOpenRad = 0.45f * (1f - fall * 0.5f);
            alpha *= d > 0.72f ? Math.Clamp(1f - (d - 0.72f) / 0.28f, 0f, 1f) : 1f;
        }

        if (alpha <= 0.01f) return 0;

        // Resolve torso cell & wing cell by Boss/Monster archetype
        (byte torsoCol, byte torsoRow) = inp.Archetype switch
        {
            RigArchetypeKind.BossIgnisVex => ((byte)0, (byte)2),
            RigArchetypeKind.BossMyceliaKor => ((byte)2, (byte)2),
            RigArchetypeKind.BossKragThul or RigArchetypeKind.MonsterCrag => ((byte)3, (byte)2),
            RigArchetypeKind.MonsterImp or RigArchetypeKind.MonsterStalker or RigArchetypeKind.MonsterSpitter => ((byte)0, (byte)3),
            _ => ((byte)0, (byte)0)
        };
        if (inp.Archetype == RigArchetypeKind.BossGlacirath) { tr *= 0.80f; tg *= 1.05f; tb *= 1.35f; }
        else if (inp.Archetype == RigArchetypeKind.BossThalassor) { tr *= 0.72f; tg *= 0.98f; tb *= 1.30f; }
        else if (inp.Archetype == RigArchetypeKind.BossSolAurex) { tr *= 1.25f; tg *= 1.05f; tb *= 0.65f; }

        int n = 0;

        // 1. Ground Shadow (shrinks slightly when flying high)
        float shadowScale = isFlyingNow ? 0.78f : 1.0f;
        EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.MonsterParts, torsoCol, torsoRow, 4, 4,
            2f * sc, 18f * sc, 48f * shadowScale * sc, 20f * shadowScale * sc, 0f, 0f, 0f, 0f,
            alpha * (isFlyingNow ? 0.28f : 0.38f), 0f, -0.060f, flip, isShadow: 1);

        // 2. Multi-Segment Tail (3 overlapping chained segments with DragonBones phase-delayed curve)
        float tailDir = -flipSign;
        float prevTy = bodyY + 10f;
        float stepPx = isBoss ? 10f : 8f;
        for (int seg = 0; seg < 3; seg++)
        {
            float segAngle = DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.TailSeg0, DragonBonesCurveBank.DbTrackProp.RotRad, t, (phaseOff01 + seg * 0.14f) % 1f, tailSpeed) * (1f + seg * 0.25f);
            float tx = tailDir * (12f + seg * stepPx);
            float ty = prevTy + seg * 2.5f + segAngle * 9f;
            float segSz = (28f - seg * 4.5f) * sc;
            RigPartRole role = seg == 0 ? RigPartRole.TailSeg0 : (seg == 1 ? RigPartRole.TailSeg1 : RigPartRole.TailSeg2);
            EmitPart(outParts, ref n, role, PartAtlasSheet.MonsterParts, 3, 0, 4, 4,
                tx * sc, ty * sc, segSz, segSz, segAngle + (flipSign > 0 ? 0.35f : -0.35f),
                tr, tg, tb, alpha, hurtFlash, -0.025f - seg * 0.004f, flip);
        }

        // 3. Wings Left/Right (and 2nd pair for 4-winged Vael-Nyx!)
        if (hasWings)
        {
            (byte wlCol, byte wlRow, byte wrCol, byte wrRow) = inp.Archetype switch
            {
                RigArchetypeKind.BossGlacirath => ((byte)1, (byte)2, (byte)1, (byte)2),
                RigArchetypeKind.BossSolAurex => ((byte)1, (byte)3, (byte)1, (byte)3),
                _ => ((byte)0, (byte)1, (byte)1, (byte)1)
            };
            float wScaleY = 0.72f + 0.36f * MathF.Abs(wingFlap);
            float wRotL = -0.32f + wingFlap * 0.42f;
            float wRotR = 0.32f - wingFlap * 0.42f;
            float wOffY = (bodyY - 12f - wingFlap * 4f) * sc;

            EmitPart(outParts, ref n, RigPartRole.WingLeft, PartAtlasSheet.MonsterParts, wlCol, wlRow, 4, 4,
                -22f * sc, wOffY, 40f * sc, 36f * wScaleY * sc, wRotL, tr, tg, tb, alpha, hurtFlash, -0.015f, flipX: 0);
            EmitPart(outParts, ref n, RigPartRole.WingRight, PartAtlasSheet.MonsterParts, wrCol, wrRow, 4, 4,
                22f * sc, wOffY, 40f * sc, 36f * wScaleY * sc, wRotR, tr, tg, tb, alpha, hurtFlash, -0.014f, flipX: 0);

            if (isFourWinged)
            {
                float lowerFlap = MathF.Sin(t * 7.2f + phaseOff - 0.8f);
                EmitPart(outParts, ref n, RigPartRole.WingLeft, PartAtlasSheet.MonsterParts, wlCol, wlRow, 4, 4,
                    -18f * sc, (bodyY - 2f - lowerFlap * 3f) * sc, 28f * sc, 24f * sc, -0.55f + lowerFlap * 0.35f,
                    tr * 0.85f, tg * 0.75f, tb * 1.15f, alpha * 0.92f, hurtFlash, -0.020f, flipX: 0);
                EmitPart(outParts, ref n, RigPartRole.WingRight, PartAtlasSheet.MonsterParts, wrCol, wrRow, 4, 4,
                    18f * sc, (bodyY - 2f - lowerFlap * 3f) * sc, 28f * sc, 24f * sc, 0.55f - lowerFlap * 0.35f,
                    tr * 0.85f, tg * 0.75f, tb * 1.15f, alpha * 0.92f, hurtFlash, -0.019f, flipX: 0);
            }
        }

        // 4. Legs / Claws (2 articulated legs)
        EmitPart(outParts, ref n, RigPartRole.LegBack, PartAtlasSheet.MonsterParts, 2, 1, 4, 4,
            -9f * sc, (bodyY + 11f) * sc, 22f * sc, 22f * sc, -legStride, tr * 0.9f, tg * 0.9f, tb * 0.9f, alpha, hurtFlash, -0.008f, flip);
        EmitPart(outParts, ref n, RigPartRole.LegFront, PartAtlasSheet.MonsterParts, 2, 1, 4, 4,
            9f * sc, (bodyY + 12f) * sc, 22f * sc, 22f * sc, legStride, tr, tg, tb, alpha, hurtFlash, 0.006f, flip);

        // 5. Spine / Torso
        EmitPart(outParts, ref n, RigPartRole.Torso, PartAtlasSheet.MonsterParts, torsoCol, torsoRow, 4, 4,
            0f, bodyY * sc, 42f * bodyScaleX * sc, 42f * bodyScaleY * sc, bodyRot, tr, tg, tb, alpha, hurtFlash, 0.000f, flip);

        // 6. Neck/Head + Articulated Lower Jaw (drops down & rotates open on roar/attack/telegraph!)
        float headX = (10f * flipSign + neckOffX) * sc;
        float headY = (bodyY - 14f + neckOffY) * sc;
        EmitPart(outParts, ref n, RigPartRole.LowerJaw, PartAtlasSheet.MonsterParts, 2, 0, 4, 4,
            headX + (4f * flipSign) * sc, headY + (7f + jawOpenRad * 9f) * sc, 22f * sc, 16f * sc,
            neckRot + jawOpenRad * flipSign, tr, tg, tb, alpha, hurtFlash, 0.012f, flip);
        EmitPart(outParts, ref n, RigPartRole.NeckHead, PartAtlasSheet.MonsterParts, 1, 0, 4, 4,
            headX, headY, 34f * sc, 34f * sc, neckRot - jawOpenRad * 0.25f * flipSign, tr, tg, tb, alpha, hurtFlash, 0.015f, flip);

        // 7. Floating Crown Halo for Vael-Nyx & Sol-Aurex
        if (hasCrown && !isDying)
        {
            float crownBob = MathF.Sin(t * 3.8f + phaseOff) * 2.5f;
            float crGlow = isTelegraph ? 1.30f : 1.05f;
            EmitPart(outParts, ref n, RigPartRole.BossCrown, PartAtlasSheet.MonsterParts, 3, 1, 4, 4,
                headX, headY - (18f + crownBob) * sc, 30f * sc, 20f * sc, MathF.Sin(t * 2.1f) * 0.08f,
                tr * crGlow, tg * crGlow, tb * crGlow, alpha, hurtFlash, 0.022f, flip);
        }

        // 8. Wounded/Damaged Smoke on <30% HP
        if (isWounded && !isDying)
        {
            float cyc = (t * 1.1f + (inp.SeedSalt & 7) * 0.13f) % 1f;
            EmitPart(outParts, ref n, RigPartRole.DamageSmoke, PartAtlasSheet.DynamicFx, 2, 3, 4, 4,
                MathF.Sin(t * 3f) * 4f * sc, (bodyY - 14f - cyc * 20f) * sc, (16f + cyc * 14f) * sc, (16f + cyc * 14f) * sc,
                cyc * 0.5f, 0.85f, 0.80f, 0.85f, MathF.Sin(cyc * MathF.PI) * 0.75f * alpha, 0f, 0.030f);
        }

        return n;
    }

    private static int EvaluateMonsterHive(
        in RigEvalInput inp,
        float r, float g, float b, float a,
        Span<RigPartDrawCmd> outParts)
    {
        float t = inp.AnimTimeSec;
        float phase = (inp.SeedSalt & 31) * 0.41f;
        float sz = inp.BaseSizePx > 1f ? inp.BaseSizePx : 84f;
        float tierScale = 1.0f + Math.Clamp((int)inp.HiveTier - 1, 0, 4) * 0.08f;
        float sc = (sz / 72f) * tierScale;

        bool isDying = inp.State == RigAnimState.DeathCollapse;
        bool isDamaged = inp.HpRatio > 0f && inp.HpRatio < 0.50f;
        bool isWounded = inp.State == RigAnimState.Wounded || (inp.HpRatio > 0f && inp.HpRatio < 0.30f);
        float spawnCharge = Math.Clamp(inp.SpawnCharge01, 0f, 1f);
        float hurtFlash = MathF.Max(inp.State == RigAnimState.Hurt ? 0.5f : 0f, inp.HurtFlash01 * 0.8f);
        float alpha = a;

        // Arena Objective Pillar (Crystal Obelisk / Phoenix Egg)
        if (inp.Archetype == RigArchetypeKind.ArenaObjectivePillar)
        {
            float bob = MathF.Sin(t * 3.2f + phase) * 3.5f;
            float glow = 0.95f + 0.25f * MathF.Sin(t * 5.0f + phase);
            int m = 0;
            EmitPart(outParts, ref m, RigPartRole.Shadow, PartAtlasSheet.MonsterParts, 3, 3, 4, 4,
                0f, 14f * sc, 36f * sc, 16f * sc, 0f, 0f, 0f, 0f, alpha * 0.32f, 0f, -0.04f, isShadow: 1);
            EmitPart(outParts, ref m, RigPartRole.BuildingBase, PartAtlasSheet.MonsterParts, 3, 3, 4, 4,
                0f, (-6f + bob) * sc, 48f * sc, 54f * sc, MathF.Sin(t * 1.5f) * 0.04f,
                r * glow, g * glow, b * glow, alpha, hurtFlash, 0.000f);
            return m;
        }

        // Hive tremble right before spawning monsters!
        float shakeX = spawnCharge > 0.1f ? MathF.Sin(t * 44f + phase) * spawnCharge * 2.8f : 0f;
        float breatheRate = inp.EclipseActive != 0 ? 5.2f : 2.6f;
        float breathe = MathF.Sin(t * breatheRate + phase);
        float baseScaleX = 1f + breathe * 0.03f;
        float baseScaleY = 1f - breathe * 0.025f;
        float baseOffY = 0f;
        float baseRot = isWounded ? 0.04f : 0f;

        if (isDying)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.90f, 0f, 1f);
            float ease = ApplyEase(d, EaseKind.EaseInQuad);
            baseOffY = ease * 14f;
            baseScaleY = 1f - ease * 0.55f;
            alpha *= d > 0.72f ? Math.Clamp(1f - (d - 0.72f) / 0.28f, 0f, 1f) : 1f;
        }
        if (alpha <= 0.01f) return 0;

        (byte baseCol, byte baseRow) = inp.Archetype switch
        {
            RigArchetypeKind.HivePack => ((byte)0, (byte)0),
            RigArchetypeKind.HiveWarren => ((byte)1, (byte)0),
            RigArchetypeKind.HiveMycelium => ((byte)2, (byte)0),
            RigArchetypeKind.HiveLair => ((byte)3, (byte)0),
            _ => ((byte)0, (byte)1) // HiveRift
        };

        int n = 0;

        // 1. Evolution Spikes Ring for Tier >= 2
        if (inp.HiveTier >= 2 && !isDying)
        {
            float spikePulse = 1f + MathF.Max(0f, breathe) * 0.06f + spawnCharge * 0.10f;
            EmitPart(outParts, ref n, RigPartRole.HiveSpikes, PartAtlasSheet.HiveParts, 2, 1, 4, 4,
                shakeX * sc, -14f * sc, 64f * sc, 54f * spikePulse * sc, 0f, r, g, b, alpha * 0.92f, hurtFlash, -0.008f);
        }

        // 2. Base Hive Architecture
        EmitPart(outParts, ref n, RigPartRole.BuildingBase, PartAtlasSheet.HiveParts, baseCol, baseRow, 4, 4,
            shakeX * sc, baseOffY * sc, 68f * baseScaleX * sc, 66f * baseScaleY * sc, baseRot, r, g, b, alpha, hurtFlash, 0.000f);

        // 3. Living Breathing Hive Maw (purple-crimson pulse!)
        if (!isDying)
        {
            float mawPulse = 0.88f + 0.16f * MathF.Sin(t * breatheRate * 1.2f + phase) + spawnCharge * 0.22f;
            float eBoost = inp.EclipseActive != 0 ? 1.40f : 1.08f;
            EmitPart(outParts, ref n, RigPartRole.HiveMaw, PartAtlasSheet.HiveParts, 1, 1, 4, 4,
                shakeX * sc, 10f * sc, 34f * mawPulse * sc, 30f * mawPulse * sc, 0f,
                1.18f * eBoost, 0.76f, 1.15f * eBoost, alpha * 0.94f, hurtFlash, 0.012f);
        }

        // 4. Spawn Orb rising when Hive is about to birth a monster wave (or during Blood Eclipse)
        if ((spawnCharge > 0.25f || inp.EclipseActive != 0) && !isDying)
        {
            float orbAlpha = Math.Clamp(MathF.Max(spawnCharge, inp.EclipseActive != 0 ? 0.65f : 0f), 0f, 1f) * alpha;
            float orbSz = (18f + spawnCharge * 16f + MathF.Sin(t * 7f) * 2.5f) * sc;
            EmitPart(outParts, ref n, RigPartRole.HivePulseOrb, PartAtlasSheet.HiveParts, 3, 1, 4, 4,
                shakeX * sc, (-8f - spawnCharge * 12f) * sc, orbSz, orbSz, t * 1.8f,
                1.25f, 0.85f, 1.35f, orbAlpha, hurtFlash, 0.022f);
        }

        // 5. Cracks, Abyssal Flame & Smoke when < 50% HP
        if ((isDamaged || isDying))
        {
            EmitPart(outParts, ref n, RigPartRole.DamageFire, PartAtlasSheet.HiveParts, 0, 2, 4, 4,
                shakeX * sc, (2f + baseOffY * 0.4f) * sc, 48f * sc, 44f * sc, 0f,
                1.2f, 0.9f, 1.1f, alpha * 0.95f, hurtFlash, 0.026f);

            float flk = 0.85f + 0.25f * MathF.Sin(t * 14f + phase);
            EmitPart(outParts, ref n, RigPartRole.DamageFire, PartAtlasSheet.HiveParts, 2, 2, 4, 4,
                (shakeX - 6f) * sc, (-8f + baseOffY * 0.5f) * sc, 24f * flk * sc, 26f * flk * sc, MathF.Sin(t * 9f) * 0.08f,
                1.25f, 0.85f, 1.25f, alpha * 0.90f, hurtFlash, 0.030f);

            float smCyc = (t * 0.78f + phase) % 1f;
            EmitPart(outParts, ref n, RigPartRole.DamageSmoke, PartAtlasSheet.DynamicFx, 2, 3, 4, 4,
                (shakeX + smCyc * 8f) * sc, (-16f - smCyc * 28f) * sc, (18f + smCyc * 18f) * sc, (18f + smCyc * 18f) * sc,
                smCyc * 0.5f, 0.85f, 0.80f, 0.88f, MathF.Sin(smCyc * MathF.PI) * 0.82f * alpha, 0f, 0.035f);
        }

        if (isDying)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.90f, 0f, 1f);
            float spread = ApplyEase(d, EaseKind.EaseOutCubic);
            EmitPart(outParts, ref n, RigPartRole.CollapseDebris, PartAtlasSheet.HiveParts, 3, 2, 4, 4,
                0f, 6f * sc, (54f + spread * 18f) * sc, (42f + spread * 10f) * sc, 0f, r, g, b, alpha, 0f, 0.040f);
        }

        return n;
    }
}
