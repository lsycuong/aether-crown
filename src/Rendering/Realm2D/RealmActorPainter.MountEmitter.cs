using System;
using System.Collections.Generic;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.Rendering.Realm2D;

public sealed partial class RealmActorPainter
{
    private struct ComputedMountOffsets
    {
        public bool IsMounted;
        public MountCategory Kind;
        public float BodyDx, BodyDy;
        public float HeadDx, HeadDy;
        public float HatDx, HatDy;
        public float CoatDx, CoatDy;
        public float WeaponDx, WeaponDy;
        public bool DrawBodyBeforeMount;

        public bool HasMountShadow;
        public float ShadowDestX, ShadowDestY;
        public int MountTexHandle;
        public int MountSrcX, MountSrcW, MountSrcH;
        public float MountDestX, MountDestY;
        public bool HasBoot;
        public int BootTexHandle;
        public float BootDestX, BootDestY;

        public int MountIndex;
        public int MountVariant;
        public int MountFrame;
    }

    private ComputedMountOffsets ComputeMountOffsets(
        in ActorProfileData actor,
        in ActorMotionState motion,
        int dir,
        float x,
        float groundY,
        float bodyY)
    {
        ComputedMountOffsets res = default;
        var kind = (MountCategory)actor.MountKind;
        if (kind == MountCategory.None || actor.MountIndex < 0)
            return res;

        if (kind == MountCategory.NormalMount)
        {
            MountDef? m = _catalog.GetMount(actor.MountIndex);
            if (m == null || (uint)dir >= (uint)m.OffsetsPerDir.Count)
                return res;

            MountsConfig mCfg = _catalog.MountsConfig;
            MountOffsetPerDir off = m.OffsetsPerDir[dir];
            int frame = off.FrameX.Length > 0 ? Math.Clamp((int)motion.MountFrameIndex, 0, off.FrameX.Length - 1) : 0;

            int bobBody = m.IsFlying && mCfg.FlyBobBody.Length > 0
                ? mCfg.FlyBobBody[frame % mCfg.FlyBobBody.Length]
                : 0;
            int bobWeapon = m.IsFlying && mCfg.FlyBobWeapon.Length > 0
                ? mCfg.FlyBobWeapon[frame % mCfg.FlyBobWeapon.Length]
                : 0;

            int upFlyShift = (dir == (int)CharacterDirection.Up && m.IsFlying) ? -5 : 0;
            int dxr = frame < off.Dxr.Length ? off.Dxr[frame] : 0;
            int dyr = frame < off.Dyr.Length ? off.Dyr[frame] : 0;

            res.IsMounted = true;
            res.Kind = MountCategory.NormalMount;
            res.BodyDx = dir > 1 ? dxr : 0f;
            res.BodyDy = off.Dyb + upFlyShift + dyr + bobBody;
            res.HeadDx = dxr;
            res.HeadDy = off.Dyb + upFlyShift + dyr + bobBody;
            res.HatDx = dxr;
            res.HatDy = off.Dyb + upFlyShift + dyr + bobBody;
            res.CoatDx = dxr;
            res.CoatDy = off.Dyb + upFlyShift + dyr + bobBody;
            res.WeaponDx = dxr;
            res.WeaponDy = off.Dyb + upFlyShift + bobWeapon;
            res.DrawBodyBeforeMount = dir < 2 && !m.IsFlying;

            float shadowY = groundY - (m.IsFlying ? -6f : 3f);
            res.HasMountShadow = _cache.MountShadowHandle >= 0;
            res.ShadowDestX = x + off.Dxs - 8f;
            res.ShadowDestY = shadowY - 4f;

            int[] varHandles = (uint)actor.MountIndex < (uint)_cache.MountVariantHandles.Length
                ? _cache.MountVariantHandles[actor.MountIndex]
                : Array.Empty<int>();
            if (varHandles.Length > 0 && frame < off.FrameX.Length && frame < off.FrameW.Length)
            {
                int vIdx = Math.Clamp((int)actor.MountVariant, 0, varHandles.Length - 1);
                res.MountTexHandle = varHandles[vIdx];
                res.MountSrcX = off.FrameX[frame];
                res.MountSrcW = off.FrameW[frame];
                res.MountSrcH = m.FrameHeight;
                res.MountDestX = x + off.Dxh - res.MountSrcW * 0.5f;
                res.MountDestY = bodyY + off.Dyh - res.MountSrcH;
            }
            else
            {
                res.MountTexHandle = -1;
            }

            if (dir > 1 && !m.IsFlying)
            {
                bool isLeft = dir == (int)CharacterDirection.Left;
                int bootHandle = isLeft ? _cache.MountBootLeftHandle : _cache.MountBootRightHandle;
                if (bootHandle >= 0)
                {
                    float bootAnchorAdjustX = isLeft ? 2f : -1f;
                    res.HasBoot = true;
                    res.BootTexHandle = bootHandle;
                    res.BootDestX = x + bootAnchorAdjustX + dxr - 4f;
                    res.BootDestY = bodyY - 10f + dyr - 4f;
                }
            }

            res.MountIndex = actor.MountIndex;
            res.MountVariant = actor.MountVariant;
            res.MountFrame = frame;
            return res;
        }

        if (kind == MountCategory.Dragon)
        {
            DragonDef? dragon = _catalog.GetDragon(actor.MountIndex);
            if (dragon == null) return res;

            float riderLiftY = dragon.AltitudeOffsetY + 26f;
            res.IsMounted = true;
            res.Kind = MountCategory.Dragon;
            res.BodyDy = riderLiftY;
            res.HeadDy = riderLiftY;
            res.HatDy = riderLiftY;
            res.CoatDy = riderLiftY;
            res.WeaponDy = riderLiftY;
            res.DrawBodyBeforeMount = false;
            res.MountIndex = actor.MountIndex;
            res.MountVariant = actor.MountVariant;
            res.MountFrame = motion.MountFrameIndex;
            return res;
        }

        if (kind == MountCategory.ThanThu)
        {
            ThanThuDef? tt = _catalog.GetThanThu(actor.MountIndex);
            if (tt == null || tt.Frames.Count == 0 || tt.Animations.Length == 0)
                return res;

            const float riderLiftY = -12f;
            res.IsMounted = true;
            res.Kind = MountCategory.ThanThu;
            res.BodyDy = riderLiftY;
            res.HeadDy = riderLiftY;
            res.HatDy = riderLiftY;
            res.CoatDy = riderLiftY;
            res.WeaponDy = riderLiftY;
            res.DrawBodyBeforeMount = false;
            res.MountIndex = actor.MountIndex;
            res.MountVariant = actor.MountVariant;
            res.MountFrame = motion.MountFrameIndex;
            return res;
        }

        return res;
    }

    private void EmitMountedBodyAndMount(
        in ActorProfileData actor,
        in ActorMotionState motion,
        in ComputedMountOffsets mount,
        int dir,
        int charFrame,
        float x,
        float groundY,
        float bodyY,
        bool hitFlash,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        CharPartData? bodyPart = actor.BodyId >= 0 ? _catalog.GetPart(CharacterPartSlot.Body, actor.BodyId) : null;
        int bodyHandle = -1;
        if (bodyPart != null)
        {
            int[] bh = _cache.PartHandles[(int)CharacterPartSlot.Body];
            if ((uint)actor.BodyId < (uint)bh.Length) bodyHandle = bh[actor.BodyId];
        }

        if (mount.Kind == MountCategory.NormalMount)
        {
            if (mount.DrawBodyBeforeMount && bodyPart != null && bodyHandle >= 0)
                EmitCharPart(bodyPart, bodyHandle, dir, charFrame, x, bodyY, mount.BodyDx, mount.BodyDy, hitFlash, RealmQuadSlotTag.Body, output, ref count);

            if (mount.HasMountShadow)
            {
                TryEmitQuad(output, ref count, _cache.MountShadowHandle, 0, 0, 16, 8,
                    mount.ShadowDestX, mount.ShadowDestY, false, false, RealmQuadLayer.Shadow, RealmQuadSlotTag.MountShadow);
            }

            if (mount.MountTexHandle >= 0 && mount.MountSrcW > 0 && mount.MountSrcH > 0)
            {
                TryEmitQuad(output, ref count, mount.MountTexHandle, mount.MountSrcX, 0, mount.MountSrcW, mount.MountSrcH,
                    mount.MountDestX, mount.MountDestY, false, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.MountSprite);
            }

            if (mount.HasBoot)
            {
                TryEmitQuad(output, ref count, mount.BootTexHandle, 0, 0, 8, 8,
                    mount.BootDestX, mount.BootDestY, false, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.MountBoot);
            }

            if (!mount.DrawBodyBeforeMount && bodyPart != null && bodyHandle >= 0)
                EmitCharPart(bodyPart, bodyHandle, dir, charFrame, x, bodyY, mount.BodyDx, mount.BodyDy, hitFlash, RealmQuadSlotTag.Body, output, ref count);
            return;
        }

        if (mount.Kind == MountCategory.Dragon)
        {
            EmitDragonMount(in motion, mount.MountIndex, mount.MountVariant, dir, x, groundY, bodyY, hitFlash, output, ref count);
            if (bodyPart != null && bodyHandle >= 0)
                EmitCharPart(bodyPart, bodyHandle, dir, charFrame, x, bodyY, mount.BodyDx, mount.BodyDy, hitFlash, RealmQuadSlotTag.Body, output, ref count);
            return;
        }

        if (mount.Kind == MountCategory.ThanThu)
        {
            EmitThanThuMount(in motion, mount.MountIndex, dir, x, groundY, bodyY, hitFlash,
                bodyPart, bodyHandle, charFrame, mount.BodyDx, mount.BodyDy, output, ref count);
        }
    }

    private void EmitDragonMount(
        in ActorMotionState motion,
        int dragonIdx,
        int variant,
        int dir,
        float x,
        float groundY,
        float bodyY,
        bool hitFlash,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        DragonDef? def = _catalog.GetDragon(dragonIdx);
        if (def == null || def.Parts.Count == 0 || def.HeadOctants.Count == 0 || def.RearOctants.Count == 0)
            return;

        int shadowHandle = (uint)dragonIdx < (uint)_cache.DragonShadowHandles.Length ? _cache.DragonShadowHandles[dragonIdx] : _cache.MountShadowHandle;
        if (shadowHandle >= 0)
        {
            TryEmitQuad(output, ref count, shadowHandle, 0, 0, 16, 8,
                x - 8f, groundY - 4f, false, false, RealmQuadLayer.Shadow, RealmQuadSlotTag.DragonShadow);
        }

        int[] varHandles = (uint)dragonIdx < (uint)_cache.DragonVariantHandles.Length
            ? _cache.DragonVariantHandles[dragonIdx]
            : Array.Empty<int>();
        if (varHandles.Length == 0) return;
        int texHandle = varHandles[Math.Clamp(variant, 0, varHandles.Length - 1)];
        if (texHandle < 0) return;

        int octant = dir switch
        {
            (int)CharacterDirection.Right => 0,
            (int)CharacterDirection.Up => 2,
            (int)CharacterDirection.Left => 4,
            _ => 6
        };
        float fx, fy;
        switch (dir)
        {
            case (int)CharacterDirection.Right: fx = 1f; fy = 0f; break;
            case (int)CharacterDirection.Up: fx = 0f; fy = -1f; break;
            case (int)CharacterDirection.Left: fx = -1f; fy = 0f; break;
            default: fx = 0f; fy = 1f; break;
        }
        float px = -fy, py = fx;

        int segCount = Math.Clamp(def.BodySegmentCount, 1, 16);
        const float segSpacing = 5.5f;
        float headX = x + fx * 12f;
        float headY = bodyY + fy * 10f;
        float rearX = headX - fx * (segCount * segSpacing);
        float rearY = headY - fy * (segCount * segSpacing);
        float phaseBase = motion.MountFrameIndex * 0.7853982f;

        DragonOctantOffset rear = def.RearOctants[Math.Clamp(octant, 0, def.RearOctants.Count - 1)];
        DragonPartRegion rearPart = def.Parts[Math.Clamp(rear.PartIndex, 0, def.Parts.Count - 1)];
        float rearWave = MathF.Sin(phaseBase + segCount * 0.55f) * 3.5f;
        TryEmitQuad(output, ref count, texHandle, rearPart.X, rearPart.Y, rearPart.W, rearPart.H,
            rearX + px * rearWave + rear.Dx - rearPart.W * 0.5f,
            rearY + py * rearWave + rear.Dy + def.AltitudeOffsetY - rearPart.H * 0.5f,
            rear.Transform == 2, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.DragonRear);

        DragonPartRegion bodySegPart = def.Parts[Math.Clamp(def.BodyPartIndex, 0, def.Parts.Count - 1)];
        for (int s = segCount; s >= 1; s--)
        {
            float wave = MathF.Sin(phaseBase + s * 0.55f) * 3.5f;
            float sx = headX - fx * (s * segSpacing) + px * wave;
            float sy = headY - fy * (s * segSpacing) + py * wave;
            TryEmitQuad(output, ref count, texHandle, bodySegPart.X, bodySegPart.Y, bodySegPart.W, bodySegPart.H,
                sx - bodySegPart.W * 0.5f, sy + def.AltitudeOffsetY - bodySegPart.H * 0.5f,
                false, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.DragonBodySegment);
        }

        DragonOctantOffset head = def.HeadOctants[Math.Clamp(octant, 0, def.HeadOctants.Count - 1)];
        DragonPartRegion headPart = def.Parts[Math.Clamp(head.PartIndex, 0, def.Parts.Count - 1)];
        TryEmitQuad(output, ref count, texHandle, headPart.X, headPart.Y, headPart.W, headPart.H,
            headX + head.Dx - headPart.W * 0.5f,
            headY + head.Dy + def.AltitudeOffsetY - headPart.H * 0.5f,
            head.Transform == 2, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.DragonHead);
    }

    private void EmitThanThuMount(
        in ActorMotionState motion,
        int thanThuIdx,
        int dir,
        float x,
        float groundY,
        float bodyY,
        bool hitFlash,
        CharPartData? bodyPart,
        int bodyHandle,
        int charFrame,
        float bodyDx,
        float bodyDy,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        ThanThuDef? def = _catalog.GetThanThu(thanThuIdx);
        if (def == null || def.Frames.Count == 0 || def.Animations.Length == 0 || def.IndexAction.Length == 0)
            return;

        int texHandle = (uint)thanThuIdx < (uint)_cache.ThanThuHandles.Length ? _cache.ThanThuHandles[thanThuIdx] : -1;
        if (texHandle < 0) return;

        bool facingUp = dir == (int)CharacterDirection.Up;
        bool facingRight = dir == (int)CharacterDirection.Right;
        int wayIdx = facingUp && def.IndexAction.Length > 1 ? 1 : 0;
        int action = motion.AnimState == (byte)CharacterAnimState.Attack ? 3 : (motion.WasMoving != 0 ? 2 : 0);
        int[] wayRow = def.IndexAction[wayIdx];
        int actClamped = wayRow.Length > 0 ? Math.Clamp(action, 0, wayRow.Length - 1) : 0;
        int animIdx = wayRow.Length > 0 ? Math.Clamp(wayRow[actClamped], 0, def.Animations.Length - 1) : 0;
        int[] anim = def.Animations[animIdx];
        int frameIdx = anim.Length > 0 ? anim[motion.MountFrameIndex % anim.Length] : 0;
        if ((uint)frameIdx >= (uint)def.Frames.Count) frameIdx = 0;

        ThanThuFrameDef frame = def.Frames[frameIdx];

        if (_cache.MountShadowHandle >= 0)
        {
            TryEmitQuad(output, ref count, _cache.MountShadowHandle, 0, 0, 16, 8,
                x + frame.XShadow - 8f, groundY + frame.YShadow - 4f,
                false, false, RealmQuadLayer.Shadow, RealmQuadSlotTag.MountShadow);
        }

        EmitThanThuPartList(def, texHandle, frame.BottomParts, x, bodyY, facingRight, hitFlash, RealmQuadSlotTag.ThanThuBottom, output, ref count);
        if (bodyPart != null && bodyHandle >= 0)
            EmitCharPart(bodyPart, bodyHandle, dir, charFrame, x, bodyY, bodyDx, bodyDy, hitFlash, RealmQuadSlotTag.Body, output, ref count);
        EmitThanThuPartList(def, texHandle, frame.TopParts, x, bodyY, facingRight, hitFlash, RealmQuadSlotTag.ThanThuTop, output, ref count);
    }

    private void EmitThanThuPartList(
        ThanThuDef def,
        int texHandle,
        IReadOnlyList<ThanThuPartFrame> parts,
        float x,
        float bodyY,
        bool facingRight,
        bool hitFlash,
        RealmQuadSlotTag tag,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            ThanThuPartFrame pf = parts[i];
            ThanThuSmallImage? sm = ResolveSmallImage(def.SmallImages, pf.SmallId);
            if (sm == null) continue;

            int sx = sm.X > def.ImageWidth ? 0 : sm.X;
            int sy = sm.Y > def.ImageHeight ? 0 : sm.Y;
            int sw = sx + sm.W > def.ImageWidth ? Math.Max(0, def.ImageWidth - sx) : sm.W;
            int sh = sy + sm.H > def.ImageHeight ? Math.Max(0, def.ImageHeight - sy) : sm.H;
            if (sw <= 0 || sh <= 0) continue;

            int dx = facingRight ? -pf.Dx - sw : pf.Dx;
            bool flipX = pf.Flip == 1 ? !facingRight : facingRight;

            TryEmitQuad(output, ref count, texHandle, sx, sy, sw, sh,
                x + dx, bodyY + pf.Dy, flipX, hitFlash, RealmQuadLayer.Main, tag);
        }
    }
}
