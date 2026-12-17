using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.Rendering.Realm2D;

public sealed partial class RealmActorPainter
{
    /// <summary>
    /// Emits all sprite quads for one companion pet (both standard spritesheet pets and multi-part
    /// <see cref="PetEffectData"/> pets) in exact 1:1 parity with <c>PetFollower.BuildDrawCommands</c> (0-alloc).
    /// </summary>
    public int EmitPet(
        in ActorProfileData actor,
        in ActorMotionState motion,
        float petX,
        float petY,
        bool ownerMounted,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        int startCount = count;
        int petIdx = actor.PetIndex;
        if (petIdx < 0) return 0;

        PetDef? pet = _catalog.GetPet(petIdx);
        if (pet == null) return 0;

        int petTexHandle = (uint)petIdx < (uint)_cache.PetHandles.Length ? _cache.PetHandles[petIdx] : -1;
        if (petTexHandle < 0) return 0;

        PetsConfig petsCfg = _catalog.PetsConfig;

        // Branch 1: Multi-part EffectData pet (exact PetFollower.cs:172-227)
        if (pet.EffectData is PetEffectData eff)
        {
            if (eff.Frames.Count == 0 || eff.SmallImages.Count == 0)
                return 0;

            bool flipped = motion.PetDirection == (byte)CharacterDirection.Right;
            int frameIdx = Math.Clamp((int)motion.PetFrameIndex, 0, eff.Frames.Count - 1);
            PetEffectFrameDef frame = eff.Frames[frameIdx];

            // Shadow at (petX + frame.XShadow, petY + frame.YShadow)
            if (_cache.PetShadowHandle >= 0)
            {
                TryEmitQuad(
                    output, ref count,
                    _cache.PetShadowHandle,
                    0, 0, petsCfg.ShadowWidth, petsCfg.ShadowHeight,
                    petX + frame.XShadow,
                    petY + frame.YShadow,
                    flipX: false, hitFlash: false,
                    RealmQuadLayer.Shadow, RealmQuadSlotTag.PetShadow);
            }

            // Exact PetFollower.cs:198: gentle hover bob for flying mDataEffect pets (1.8 Hz * 2.5 px)
            float hoverBob = eff.IsFly ? MathF.Sin(motion.PetSineTime * MathF.Tau * 1.8f) * 2.5f : 0f;

            for (int i = 0; i < frame.Parts.Count; i++)
            {
                ThanThuPartFrame pf = frame.Parts[i];
                ThanThuSmallImage? sm = ResolveSmallImage(eff.SmallImages, pf.SmallId);
                if (sm == null) continue;

                int sx = sm.X > pet.ImageWidth ? 0 : sm.X;
                int sy = sm.Y > pet.ImageHeight ? 0 : sm.Y;
                int sw = sx + sm.W > pet.ImageWidth ? Math.Max(0, pet.ImageWidth - sx) : sm.W;
                int sh = sy + sm.H > pet.ImageHeight ? Math.Max(0, pet.ImageHeight - sy) : sm.H;
                if (sw <= 0 || sh <= 0) continue;

                int dx = flipped ? -pf.Dx - sw : pf.Dx;
                bool partFlipX = pf.Flip == 1 ? !flipped : flipped;

                TryEmitQuad(
                    output, ref count,
                    petTexHandle,
                    sx, sy, sw, sh,
                    petX + dx,
                    petY + pf.Dy + hoverBob,
                    partFlipX, hitFlash: false,
                    RealmQuadLayer.Main, RealmQuadSlotTag.PetPart);
            }

            return count - startCount;
        }

        // Branch 2: Standard vertical-strip spritesheet pet (exact PetFollower.cs:136-170)
        PetFollowBehavior? beh = _catalog.GetPetBehavior(pet.MoveType);
        int moveType = beh?.MoveType ?? pet.MoveType;
        float baseOffsetY = beh?.BaseOffsetY ?? -2f;
        bool flipOnLeft = beh?.FlipOnLeft ?? true;

        int mountLift = (!ownerMounted && moveType != 1) ? 3 : 0;
        float shadowX = petX - petsCfg.ShadowWidth * 0.5f;
        float shadowY = petY + mountLift - petsCfg.ShadowHeight * 0.5f;

        if (_cache.PetShadowHandle >= 0)
        {
            TryEmitQuad(
                output, ref count,
                _cache.PetShadowHandle,
                0, 0, petsCfg.ShadowWidth, petsCfg.ShadowHeight,
                shadowX, shadowY,
                flipX: false, hitFlash: false,
                RealmQuadLayer.Shadow, RealmQuadSlotTag.PetShadow);
        }

        bool flipX = flipOnLeft && motion.PetDirection == (byte)CharacterDirection.Left;
        int clampedFrame = Math.Clamp((int)motion.PetFrameIndex, 0, Math.Max(0, pet.FrameCount - 1));
        int srcY = clampedFrame * pet.FrameHeight;

        float drawX = petX - pet.FrameWidth * 0.5f;
        float drawY = petY + baseOffsetY + motion.PetBobOffsetY + mountLift - pet.FrameHeight;

        TryEmitQuad(
            output, ref count,
            petTexHandle,
            0, srcY, pet.FrameWidth, pet.FrameHeight,
            drawX, drawY,
            flipX, hitFlash: false,
            RealmQuadLayer.Main, RealmQuadSlotTag.PetSprite);

        return count - startCount;
    }
}
