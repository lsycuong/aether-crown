using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.Rendering.Realm2D;

public sealed partial class RealmActorPainter
{
    /// <summary>
    /// Emits all sprite quads for one actor in exact 1:1 painter order into <paramref name="output"/> (0-alloc).
    /// Shadows stay on ground <c>(x, y)</c> while actor, mount, aura, and weapon elevate by <c>+ motion.JumpZ</c>.
    /// </summary>
    public int EmitActor(
        in ActorProfileData actor,
        in ActorMotionState motion,
        float x,
        float y,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        int startCount = count;
        ClassesConfig cfg = _catalog.ClassesConfig;
        bool hitFlash = motion.IsHitFlashing;

        // 1. Dead state (exact CharacterRig.cs:51-78)
        if (motion.AnimState == (byte)CharacterAnimState.Dead)
        {
            TryEmitQuad(output, ref count, _cache.ShadowHandle, 0, 0, 16, 8,
                x - 8f, y - 5f, false, false, RealmQuadLayer.Shadow, RealmQuadSlotTag.FootShadow);
            TryEmitQuad(output, ref count, _cache.DieHandle, 0, 0, 15, 25,
                x - 10f, y - 27f, false, false, RealmQuadLayer.Main, RealmQuadSlotTag.DeadBody);
            TryEmitQuad(output, ref count, _cache.EyeHandle, 0, 0, 7, 6,
                x - 4f, y - 19f, false, false, RealmQuadLayer.Main, RealmQuadSlotTag.DeadEye);
            return count - startCount;
        }

        int dir = Math.Clamp((int)motion.Direction, 0, 3);
        int charFrame = Math.Clamp((int)motion.CharFrame, 0, 5);
        float bodyY = y + motion.JumpZ;

        // 2. Resolve mount state & exact per-part rider offsets
        ComputedMountOffsets mount = ComputeMountOffsets(in actor, in motion, dir, x, y, bodyY);
        bool isMounted = mount.IsMounted;

        if (!isMounted)
        {
            TryEmitQuad(output, ref count, _cache.ShadowHandle, 0, 0, 16, 8,
                x - 8f, y - 5f, false, false, RealmQuadLayer.Shadow, RealmQuadSlotTag.FootShadow);
        }

        // 3. Foot Enhance Aura (EnhanceLevel >= 9; CharacterRig.cs:93-96, 470-506)
        if (actor.EnhanceLevel >= 9)
        {
            EmitEnhanceFootAura(in actor, in motion, x, bodyY, isMounted, output, ref count);
        }

        // 4. ORDER_PAINT (Normal vs Raised; CharacterRig.cs:87-134)
        bool useNormalOrder = dir != (int)CharacterDirection.Up && charFrame < 4;
        int[] order = useNormalOrder ? cfg.OrderPaint.Normal[dir] : cfg.OrderPaint.Raised[dir];

        for (int i = 0; i < order.Length; i++)
        {
            var slot = (CharacterPartSlot)order[i];

            if (slot == CharacterPartSlot.Weapon)
            {
                EmitWeapon(in actor, in motion, dir, x, bodyY, mount.WeaponDx, mount.WeaponDy, isMounted, hitFlash, output, ref count);
                continue;
            }

            if (slot == CharacterPartSlot.Leg && isMounted)
                continue;

            if (slot == CharacterPartSlot.Coat)
            {
                EmitSkin(in actor, dir, charFrame, x, bodyY, mount.CoatDx, mount.CoatDy, hitFlash, output, ref count);
                continue;
            }

            if (slot == CharacterPartSlot.Body && isMounted)
            {
                EmitMountedBodyAndMount(in actor, in motion, in mount, dir, charFrame, x, y, bodyY, hitFlash, output, ref count);
                continue;
            }

            int partId = slot switch
            {
                CharacterPartSlot.Leg => actor.LegId,
                CharacterPartSlot.Body => actor.BodyId,
                CharacterPartSlot.Head => actor.HeadId,
                CharacterPartSlot.Hat => actor.HatId,
                _ => -1
            };
            if (partId < 0) continue;

            CharPartData? part = _catalog.GetPart(slot, partId);
            if (part == null) continue;

            int sIdx = (int)slot;
            int[] slotHandles = _cache.PartHandles[sIdx];
            int texHandle = (uint)partId < (uint)slotHandles.Length ? slotHandles[partId] : -1;
            if (texHandle < 0) continue;

            float ox, oy;
            RealmQuadSlotTag tag;
            switch (slot)
            {
                case CharacterPartSlot.Leg:
                    ox = 0f; oy = 0f; tag = RealmQuadSlotTag.Leg; break;
                case CharacterPartSlot.Body:
                    ox = mount.BodyDx; oy = mount.BodyDy; tag = RealmQuadSlotTag.Body; break;
                case CharacterPartSlot.Head:
                    ox = mount.HeadDx; oy = mount.HeadDy; tag = RealmQuadSlotTag.Head; break;
                case CharacterPartSlot.Hat:
                    ox = mount.HatDx; oy = mount.HatDy; tag = RealmQuadSlotTag.Hat; break;
                default:
                    ox = mount.CoatDx; oy = mount.CoatDy; tag = RealmQuadSlotTag.Coat; break;
            }

            EmitCharPart(part, texHandle, dir, charFrame, x, bodyY, ox, oy, hitFlash, tag, output, ref count);
        }

        return count - startCount;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EmitCharPart(
        CharPartData part,
        int texHandle,
        int dir,
        int charFrame,
        float x,
        float bodyY,
        float offsetX,
        float offsetY,
        bool hitFlash,
        RealmQuadSlotTag tag,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        bool flipX = dir > 2;
        int dIdx = flipX ? (int)CharacterDirection.Left : dir;
        if ((uint)dIdx >= (uint)part.Directions.Count) return;

        int partFrameIdx = (uint)charFrame < (uint)part.PartOfFrame.Length
            ? part.PartOfFrame[charFrame]
            : 0;
        CharPartDirectionData dirData = part.Directions[dIdx];
        if (dirData.Regions.Count == 0 || dirData.Offsets.Count == 0) return;

        CharPartRegion reg = dirData.Regions[Math.Clamp(partFrameIdx, 0, dirData.Regions.Count - 1)];
        CharPartOffset off = dirData.Offsets[Math.Clamp(charFrame, 0, dirData.Offsets.Count - 1)];

        int sx = reg.X > part.ImageWidth ? 0 : reg.X;
        int sy = reg.Y > part.ImageHeight ? 0 : reg.Y;
        int sw = sx + reg.W > part.ImageWidth ? Math.Max(0, part.ImageWidth - sx) : reg.W;
        int sh = sy + reg.H > part.ImageHeight ? Math.Max(0, part.ImageHeight - sy) : reg.H;
        if (sw <= 0 || sh <= 0) return;

        int dx = flipX ? -off.Dx - sw : off.Dx;
        int dy = off.Dy;

        TryEmitQuad(output, ref count, texHandle, sx, sy, sw, sh,
            x + dx + offsetX, bodyY + dy + offsetY, flipX, hitFlash, RealmQuadLayer.Main, tag);
    }

    private void EmitSkin(
        in ActorProfileData actor,
        int dir,
        int charFrame,
        float x,
        float bodyY,
        float mountOffsetX,
        float mountOffsetY,
        bool hitFlash,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        int skinIdx = actor.SkinIndex;
        if (skinIdx < 0) return;
        SkinDef? skin = _catalog.GetSkin(skinIdx);
        if (skin == null) return;

        CharPartData? skinPart = _catalog.GetSkinPartMeta(skinIdx);
        if (skinPart != null)
        {
            int metaHandle = (uint)skinIdx < (uint)_cache.SkinMetaHandles.Length ? _cache.SkinMetaHandles[skinIdx] : -1;
            if (metaHandle >= 0)
                EmitCharPart(skinPart, metaHandle, dir, charFrame, x, bodyY, mountOffsetX, mountOffsetY, hitFlash, RealmQuadSlotTag.Coat, output, ref count);
            return;
        }

        int skinHandle = (uint)skinIdx < (uint)_cache.SkinHandles.Length ? _cache.SkinHandles[skinIdx] : -1;
        if (skinHandle < 0) return;

        if (skin.ImageWidth == 607 && skin.ImageHeight == 45)
        {
            int srcX, srcW;
            switch (dir)
            {
                case 0: srcX = 180; srcW = 30; break;
                case 1: srcX = 303; srcW = 30; break;
                case 2: srcX = 0; srcW = 60; break;
                default: srcX = 427; srcW = 60; break;
            }
            TryEmitQuad(output, ref count, skinHandle, srcX, 0, srcW, 45,
                x - srcW * 0.5f + mountOffsetX, bodyY - 40f + mountOffsetY,
                false, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.CoatPhiPhong);
            return;
        }

        if (skin.ImageWidth <= 40 && skin.ImageHeight >= 200)
        {
            int frameW = skin.ImageWidth;
            int frameH = Math.Max(1, skin.ImageHeight / 8);
            int row = (charFrame % 8) * frameH;
            TryEmitQuad(output, ref count, skinHandle, 0, row, frameW, frameH,
                x - frameW * 0.5f + mountOffsetX, bodyY - frameH + 2f + mountOffsetY,
                dir == (int)CharacterDirection.Right, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.CoatPhiPhong);
            return;
        }

        int fallbackW = Math.Min(45, skin.ImageWidth);
        int fallbackH = Math.Min(45, skin.ImageHeight);
        int col = skin.ImageWidth > fallbackW ? (charFrame % Math.Max(1, skin.ImageWidth / fallbackW)) * fallbackW : 0;
        TryEmitQuad(output, ref count, skinHandle, col, 0, fallbackW, fallbackH,
            x - fallbackW * 0.5f + mountOffsetX, bodyY - fallbackH + 2f + mountOffsetY,
            dir == (int)CharacterDirection.Right, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.CoatPhiPhong);
    }

    private void EmitWeapon(
        in ActorProfileData actor,
        in ActorMotionState motion,
        int dir,
        float x,
        float bodyY,
        float mountOffsetX,
        float mountOffsetY,
        bool isMounted,
        bool hitFlash,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        WeaponStyleDef? weapon = _catalog.GetWeapon(actor.ClassId, actor.WeaponStyleId);
        SplashAnimDef? splash = _catalog.GetSplash(actor.ClassId);
        if (weapon == null || splash == null || splash.Variants.Count == 0)
            return;

        SplashVariantDef baseSplash = splash.Variants[0];

        if (motion.AnimState != (byte)CharacterAnimState.Attack)
        {
            int wf = motion.WeaponFrame == 1 ? 1 : 0;
            if ((uint)dir >= (uint)weapon.OffsetsPerDir.Count || (uint)dir >= (uint)baseSplash.Directions.Count)
                return;

            WeaponDirMetrics m = weapon.OffsetsPerDir[dir];
            IReadOnlyList<SplashFrameRect> baseDirFrames = baseSplash.Directions[dir].Frames;
            if (baseDirFrames.Count == 0) return;
            SplashFrameRect grip = baseDirFrames[Math.Clamp(wf, 0, baseDirFrames.Count - 1)];

            int colorIdx = ResolveWeaponColorIndex(actor.EnhanceLevel, weapon.ColorFiles.Count);
            int weaponTexHandle = ResolveWeaponTexHandle(weapon.ClassId, weapon.StyleId, colorIdx);
            if (weaponTexHandle >= 0)
            {
                bool flipX = m.FlipMode != 0;
                int fixY = (dir == (int)CharacterDirection.Left && wf == 1) ? m.FixY : 0;
                TryEmitQuad(output, ref count, weaponTexHandle, m.SrcX, 0, m.SrcW, m.SrcH,
                    x + m.Dx + grip.Dx + mountOffsetX, bodyY + m.Dy + grip.Dy + fixY + mountOffsetY,
                    flipX, hitFlash, RealmQuadLayer.Main, RealmQuadSlotTag.Weapon);
            }

            if (actor.EnhanceLevel > 1 && _cache.EnhanceLightHandle >= 0 && (uint)dir < (uint)weapon.EnhancePointPerDir.Count)
            {
                int[] lightFrames = _catalog.ClassesConfig.LightFrames;
                if (lightFrames.Length > 0)
                {
                    int lightTier = actor.EnhanceLevel switch { <= 4 => 0, <= 7 => 1, <= 10 => 2, _ => 3 };
                    int lf = lightFrames[motion.LightFrameIndex % lightFrames.Length];
                    WeaponEnhanceAnchor anchor = weapon.EnhancePointPerDir[dir];
                    float onFootY = isMounted ? 0f : 9f;
                    float lx = x + anchor.Dx + mountOffsetX;
                    float ly = 5f + bodyY + onFootY + grip.Dy + anchor.Dy + mountOffsetY;

                    TryEmitQuad(output, ref count, _cache.EnhanceLightHandle, 0, lightTier * 28 + lf * 7, 7, 7,
                        lx, ly, false, false, RealmQuadLayer.Main, RealmQuadSlotTag.WeaponLight);

                    if (actor.EnhanceLevel >= 9)
                    {
                        int lf2 = lightFrames[(motion.LightFrameIndex + 2) % lightFrames.Length];
                        int tier2 = actor.EnhanceLevel >= 10 ? 3 : lightTier;
                        TryEmitQuad(output, ref count, _cache.EnhanceLightHandle, 0, tier2 * 28 + lf2 * 7, 7, 7,
                            lx + 3f, ly - 4f, false, false, RealmQuadLayer.Main, RealmQuadSlotTag.WeaponLightHi);
                    }
                }
            }
            return;
        }

        int requestedVariant = motion.ActiveSplashType;
        var cls = (ClassId)actor.ClassId;
        if (cls == ClassId.DauSi || cls == ClassId.CungThu) requestedVariant = 0;
        else if (cls == ClassId.PhapSu) requestedVariant = requestedVariant == 2 ? 2 : 0;
        else if ((cls == ClassId.KiemKhach || cls == ClassId.ChienBinh) && requestedVariant == 2) requestedVariant = 1;

        int activeVarListIdx = 0;
        for (int v = 0; v < splash.Variants.Count; v++)
        {
            if (splash.Variants[v].VariantId == requestedVariant) { activeVarListIdx = v; break; }
        }

        SplashVariantDef activeVariant = splash.Variants[activeVarListIdx];
        if (activeVariant.Directions.Count == 0) return;

        SplashDirectionFrames dirFrames = activeVariant.Directions[Math.Clamp(dir, 0, activeVariant.Directions.Count - 1)];
        if (dirFrames.Frames.Count == 0) return;

        int splashFrameIdx = Math.Clamp((int)motion.WeaponFrame, 0, dirFrames.Frames.Count - 1);
        SplashFrameRect sf = dirFrames.Frames[splashFrameIdx];
        if (sf.SrcW <= 0 || sf.SrcH <= 0) return;

        int splashHandle = -1;
        if ((uint)actor.ClassId < (uint)_cache.SplashVariantHandles.Length)
        {
            int[] classSplashHandles = _cache.SplashVariantHandles[actor.ClassId];
            if ((uint)activeVarListIdx < (uint)classSplashHandles.Length)
                splashHandle = classSplashHandles[activeVarListIdx];
        }

        TryEmitQuad(output, ref count, splashHandle, sf.SrcX, sf.SrcY, sf.SrcW, sf.SrcH,
            x + sf.Dx + mountOffsetX, bodyY + sf.Dy + mountOffsetY,
            false, false, RealmQuadLayer.Main, RealmQuadSlotTag.WeaponSplash);
    }

    private void EmitEnhanceFootAura(
        in ActorProfileData actor,
        in ActorMotionState motion,
        float x,
        float bodyY,
        bool isMounted,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        float yOff = isMounted ? -3f : 0f;

        if (actor.EnhanceLevel >= 10 && _cache.AuraRingHandle >= 0)
        {
            int ringFrame = (motion.AuraFrameIndex / 2) % 2;
            TryEmitQuad(output, ref count, _cache.AuraRingHandle, 0, ringFrame * 15, 24, 15,
                x - 12f, bodyY - 7f + yOff, false, false, RealmQuadLayer.Main, RealmQuadSlotTag.EnhanceAuraRing);
        }

        bool isMagic = actor.ClassId == (byte)ClassId.PhapSu;
        int auraHandle = isMagic ? _cache.AuraMagicHandle : _cache.AuraPhysicalHandle;
        int auraW = 25;
        int auraH = isMagic ? 16 : 15;
        int auraFrame = motion.AuraFrameIndex % 5;

        TryEmitQuad(output, ref count, auraHandle, 0, auraFrame * auraH, auraW, auraH,
            x - auraW * 0.5f, bodyY - auraH * 0.5f + yOff,
            false, false, RealmQuadLayer.Main, RealmQuadSlotTag.EnhanceAuraPhap);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ResolveWeaponTexHandle(int classId, int styleId, int colorIdx)
    {
        if ((uint)classId >= (uint)_cache.WeaponColorHandles.GetLength(0) ||
            (uint)styleId >= (uint)_cache.WeaponColorHandles.GetLength(1))
            return -1;
        int[]? handles = _cache.WeaponColorHandles[classId, styleId];
        if (handles == null || handles.Length == 0) return -1;
        return handles[Math.Clamp(colorIdx, 0, handles.Length - 1)];
    }
}
