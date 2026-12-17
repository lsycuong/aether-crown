using System;
using AetherCrown.SimCore.WarForge;

namespace AetherCrown.Rendering.Rig;

public static partial class ProceduralBoneRigEvaluator
{
    /// <summary>
    /// Evaluates custom Arcane War-Forge units using DragonBones Keyframe Curves (120+ FPS, 0-alloc)
    /// and PartAtlasSheet.WarForgeChassis + WarForgeWeapons with TurretAnchor[Dir5, Slot] offsets (0 extra VRAM).
    /// </summary>
    private static int EvaluateWarForge(
        in RigEvalInput inp,
        float r, float g, float b, float a,
        Span<RigPartDrawCmd> outParts)
    {
        float t = inp.AnimTimeSec;
        float ap = Math.Clamp(inp.ActionPhase01, 0f, 1f);
        byte dir5 = (byte)Math.Clamp((int)inp.Dir5, 0, 4);
        byte flip = inp.FlipX != 0 ? (byte)1 : (byte)0;
        float flipSign = flip != 0 ? -1f : 1f;
        byte chId = Math.Clamp(inp.WarForgeChassisId, (byte)1, (byte)WarForgeCatalogs.MaxChassis);
        ref readonly var chSpec = ref WarForgeCatalogs.GetChassis(chId);
        float sz = chSpec.CellSizePx >= 96 ? 68f : 52f;
        float sc = sz / 56f;

        bool isMoving = inp.SpeedPx > 2f;
        bool isWounded = inp.State == RigAnimState.Wounded || (inp.HpRatio > 0f && inp.HpRatio < 0.30f);
        bool isDying = inp.State == RigAnimState.DeathCollapse;
        float hurtFlash = MathF.Max(inp.State == RigAnimState.Hurt ? 0.55f : 0f, inp.HurtFlash01 * 0.85f);
        float phaseOff01 = (inp.SeedSalt & 31) * 0.03125f;

        float bobY = isMoving
            ? DragonBonesCurveBank.SampleCycle(RigGroupKind.Vehicle, RigAnimState.Walk, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.OffsetY, t, phaseOff01)
            : DragonBonesCurveBank.SampleCycle(RigGroupKind.Vehicle, RigAnimState.IdleBreathe, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.OffsetY, t, phaseOff01);
        float chassisRot = isMoving
            ? DragonBonesCurveBank.SampleCycle(RigGroupKind.Vehicle, RigAnimState.Walk, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.RotRad, t, phaseOff01) * flipSign
            : 0f;
        if (chSpec.MoveType == Map.MovementType.Air || chSpec.MoveType == Map.MovementType.Hover)
            bobY += MathF.Sin(t * 2.8f + phaseOff01 * MathF.Tau) * 2.4f - 5f;
        if (isWounded) chassisRot += 0.08f * flipSign;

        float chassisOffX = 0f;
        float turretRecoil = 0f;
        float alpha = inp.IsSubmerged != 0 ? a * 0.52f : a;
        if (inp.WarForgeCoreId == (byte)WarForgeCoreId.CR_04_MirageVeilShroud) alpha *= 0.62f;

        if (inp.State == RigAnimState.AttackWorkFire || (ap > 0.001f && ap < 0.999f))
        {
            float rec = DragonBonesCurveBank.SampleTrack(RigGroupKind.Vehicle, RigAnimState.AttackWorkFire, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.OffsetX, ap);
            chassisOffX = rec * flipSign;
            chassisRot += DragonBonesCurveBank.SampleTrack(RigGroupKind.Vehicle, RigAnimState.AttackWorkFire, RigPartRole.Chassis, DragonBonesCurveBank.DbTrackProp.RotRad, ap) * flipSign;
            turretRecoil = rec * 1.15f;
        }
        if (inp.State == RigAnimState.Hurt)
        {
            float rec = ApplyEase(Math.Clamp(inp.HurtFlash01, 0f, 1f), EaseKind.EaseOutCubic);
            chassisOffX -= rec * 3.2f * flipSign;
            chassisRot -= rec * 0.11f * flipSign;
        }
        if (isDying)
        {
            float d = Math.Clamp(inp.DeathTimeSec / 0.85f, 0f, 1f);
            float fall = ApplyEase(d, EaseKind.EaseInQuad);
            chassisRot = fall * 0.62f * flipSign;
            bobY += fall * 7f;
            alpha *= d > 0.72f ? Math.Clamp(1f - (d - 0.72f) / 0.28f, 0f, 1f) : 1f;
        }
        if (alpha <= 0.01f) return 0;

        int n = 0;
        // 1. Ground shadow
        EmitPart(outParts, ref n, RigPartRole.Shadow, PartAtlasSheet.WarForgeChassis, chSpec.AtlasCellCol, chSpec.AtlasCellRow, 4, 4,
            2f * sc, 8f * sc, 44f * sc, 20f * sc, 0f, 0f, 0f, 0f, alpha * 0.34f, hurtFlash, -0.050f, flip, isShadow: 1);

        // 2. Wheels / Legs kinetic motion under chassis
        if (chSpec.MoveType == Map.MovementType.Land)
        {
            float wRot = inp.WheelAngleRad * flipSign;
            EmitPart(outParts, ref n, RigPartRole.WheelBack, PartAtlasSheet.DynamicFx, 1, 0, 4, 4,
                (chassisOffX - 12f) * sc, 7f * sc, 14f * sc, 14f * sc, wRot, r, g, b, alpha, hurtFlash, -0.006f);
            EmitPart(outParts, ref n, RigPartRole.WheelFront, PartAtlasSheet.DynamicFx, 1, 0, 4, 4,
                (chassisOffX + 12f) * sc, 7f * sc, 14f * sc, 14f * sc, wRot, r, g, b, alpha, hurtFlash, 0.012f);
        }
        else if (chSpec.MoveType == Map.MovementType.OverCliff)
        {
            float legSwing = isMoving ? MathF.Sin(t * 10f + phaseOff01 * MathF.Tau) * 0.28f : 0f;
            EmitPart(outParts, ref n, RigPartRole.LegBack, PartAtlasSheet.WarForgeChassis, chSpec.AtlasCellCol, chSpec.AtlasCellRow, 4, 4,
                (chassisOffX - 10f) * sc, 10f * sc, 14f * sc, 12f * sc, legSwing, r, g, b, alpha, hurtFlash, -0.008f, flip);
            EmitPart(outParts, ref n, RigPartRole.LegFront, PartAtlasSheet.WarForgeChassis, chSpec.AtlasCellCol, chSpec.AtlasCellRow, 4, 4,
                (chassisOffX + 10f) * sc, 10f * sc, 14f * sc, 12f * sc, -legSwing, r, g, b, alpha, hurtFlash, 0.012f, flip);
        }

        // 3. Chassis Base (PartAtlasSheet.WarForgeChassis)
        EmitPart(outParts, ref n, RigPartRole.Chassis, PartAtlasSheet.WarForgeChassis, chSpec.AtlasCellCol, chSpec.AtlasCellRow, 4, 4,
            chassisOffX * sc, (bobY - 4f) * sc, sz, sz, chassisRot, r, g, b, alpha, hurtFlash, 0.000f, flip);

        // 4. Core / Boss-Core Visual Overlay (rows 2..3 of WarForgeChassis)
        if (inp.WarForgeCoreId is 2 or 3 or 4 || inp.WarForgeAugmentId >= 12)
        {
            (byte cCol, byte cRow) = inp.WarForgeAugmentId >= 12
                ? ((byte)1, (byte)3)
                : (inp.WarForgeCoreId == 2 ? ((byte)2, (byte)2) : (inp.WarForgeCoreId == 3 ? ((byte)3, (byte)2) : ((byte)0, (byte)3)));
            float auraPulse = 1f + MathF.Sin(t * 4.2f) * 0.06f;
            EmitPart(outParts, ref n, RigPartRole.Canopy, PartAtlasSheet.WarForgeChassis, cCol, cRow, 4, 4,
                chassisOffX * sc, (bobY - 6f) * sc, sz * 0.86f * auraPulse, sz * 0.86f * auraPulse, chassisRot, 1f, 1f, 1f, alpha * 0.88f, hurtFlash, 0.009f, flip);
        }

        // 5. Mounted Modular Weapons (1..3 slots anchored via TurretAnchors[dir5, slot])
        Span<byte> wIds = stackalloc byte[3] { inp.WarForgeWeapon0, inp.WarForgeWeapon1, inp.WarForgeWeapon2 };
        float aimRot = inp.TurretAngleRad + MathF.PI * 0.5f;
        float rx = MathF.Cos(inp.TurretAngleRad) * turretRecoil;
        float ry = MathF.Sin(inp.TurretAngleRad) * turretRecoil;
        for (int s = 0; s < 3; s++)
        {
            byte wid = wIds[s];
            if (wid < 1 || wid > WarForgeCatalogs.MaxWeapons) continue;
            ref readonly var wp = ref WarForgeCatalogs.GetWeapon(wid);
            WarForgeAnchorOffset anch = WarForgeCatalogs.TurretAnchors[dir5, s];
            float ax = anch.X * flipSign;
            float ay = anch.Y;
            float wSize = wp.Size == HardpointSize.Heavy ? 30f : (wp.Size == HardpointSize.Medium ? 25f : 21f);
            EmitPart(outParts, ref n, RigPartRole.TurretOrArm, PartAtlasSheet.WarForgeWeapons, wp.AtlasCol, wp.AtlasRow, 4, 4,
                (chassisOffX + ax + rx) * sc, (bobY + ay + ry) * sc,
                wSize * sc, wSize * sc, aimRot, 1f, 1f, 1f, alpha, hurtFlash, 0.020f + s * 0.002f, flip);
        }

        if (isWounded || isDying || (inp.HpRatio > 0f && inp.HpRatio < 0.50f))
        {
            float smCyc = (t * 1.1f + (inp.SeedSalt & 15) * 0.1f) % 1f;
            float smA = MathF.Sin(smCyc * MathF.PI) * 0.78f * alpha;
            EmitPart(outParts, ref n, RigPartRole.DamageSmoke, PartAtlasSheet.DynamicFx, 2, 3, 4, 4,
                chassisOffX * sc, (bobY - 14f - smCyc * 20f) * sc, (15f + smCyc * 12f) * sc, (15f + smCyc * 12f) * sc, smCyc * 0.5f, 0.85f, 0.82f, 0.80f, smA, hurtFlash, 0.035f);
        }

        return n;
    }
}
