using System;
using System.Diagnostics;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.Tests;

internal static partial class RealmPhase06ActorPainterTests
{
    private static int VerifyMountsDragonThanThuAndJumpZ(RealmMasterCatalog catalog, RealmActorPainter painter)
    {
        Span<RealmQuadEmit> quads = stackalloc RealmQuadEmit[RealmActorPainter.MaxQuadsPerActor];
        ActorProfileData actor = MakeBaseActor(catalog, ClassId.ChienBinh);

        int horseIdx = catalog.GetMountIndex("horse");
        int flyingIdx = -1;
        for (int i = 0; i < catalog.AllMounts.Length; i++)
            if (catalog.AllMounts[i].IsFlying) { flyingIdx = i; break; }

        if (horseIdx < 0 || flyingIdx < 0 || catalog.AllDragons.Length == 0 || catalog.AllThanThus.Length == 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-06: Missing mount/flying/dragon/thanthu entries in catalog");
            return 6030;
        }

        // 1. Horse Down: DrawBodyBeforeMount=true, Leg skipped, no Boot, Shadow stays on ground while JumpZ lifts Body+Mount
        actor.MountKind = (byte)MountCategory.NormalMount;
        actor.MountIndex = (sbyte)horseIdx;
        var mDown = new ActorMotionState { Direction = (byte)CharacterDirection.Down, CharFrame = 0, MountFrameIndex = 1, JumpZ = -10f };
        int qn = 0;
        painter.EmitActor(in actor, in mDown, 200f, 300f, quads, ref qn);
        int bodyPos = -1, mountPos = -1, legPos = -1, bootPos = -1;
        float shadowY = 0f, mountY = 0f;
        for (int q = 0; q < qn; q++)
        {
            switch ((RealmQuadSlotTag)quads[q].SlotTag)
            {
                case RealmQuadSlotTag.Body: bodyPos = q; break;
                case RealmQuadSlotTag.MountSprite: mountPos = q; mountY = quads[q].DestY; break;
                case RealmQuadSlotTag.Leg: legPos = q; break;
                case RealmQuadSlotTag.MountBoot: bootPos = q; break;
                case RealmQuadSlotTag.MountShadow: shadowY = quads[q].DestY; break;
            }
        }
        MountDef horseDef = catalog.GetMount(horseIdx)!;
        float expectedShadowY = (300f - 3f) - 4f;
        float expectedMountY = (300f - 10f) + horseDef.OffsetsPerDir[0].Dyh - horseDef.FrameHeight;
        if (legPos != -1 || bootPos != -1 || bodyPos < 0 || mountPos < 0 || bodyPos > mountPos ||
            MathF.Abs(shadowY - expectedShadowY) > 0.01f || MathF.Abs(mountY - expectedMountY) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: Horse Down / JumpZ verification failed (body={bodyPos}, mount={mountPos}, leg={legPos}, boot={bootPos}, shY={shadowY}, mY={mountY})");
            return 6031;
        }

        // 2. Horse Left: DrawBodyBeforeMount=false (Mount -> Boot -> Body)
        var mLeft = new ActorMotionState { Direction = (byte)CharacterDirection.Left, CharFrame = 0, MountFrameIndex = 1 };
        qn = 0;
        painter.EmitActor(in actor, in mLeft, 200f, 300f, quads, ref qn);
        bodyPos = mountPos = bootPos = -1;
        for (int q = 0; q < qn; q++)
        {
            switch ((RealmQuadSlotTag)quads[q].SlotTag)
            {
                case RealmQuadSlotTag.MountSprite: mountPos = q; break;
                case RealmQuadSlotTag.MountBoot: bootPos = q; break;
                case RealmQuadSlotTag.Body: bodyPos = q; break;
            }
        }
        if (!(mountPos >= 0 && bootPos > mountPos && bodyPos > bootPos))
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: Horse Left expected Mount -> Boot -> Body, got mount={mountPos}, boot={bootPos}, body={bodyPos}");
            return 6032;
        }

        // 3. Flying Mount Up: DrawBodyBeforeMount=false, no boots, upFlyShift=-5, shadowY = y + 6 - 4
        actor.MountIndex = (sbyte)flyingIdx;
        var mFlyUp = new ActorMotionState { Direction = (byte)CharacterDirection.Up, CharFrame = 0, MountFrameIndex = 2 };
        qn = 0;
        painter.EmitActor(in actor, in mFlyUp, 200f, 300f, quads, ref qn);
        bodyPos = mountPos = bootPos = -1;
        shadowY = 0f;
        for (int q = 0; q < qn; q++)
        {
            switch ((RealmQuadSlotTag)quads[q].SlotTag)
            {
                case RealmQuadSlotTag.MountSprite: mountPos = q; break;
                case RealmQuadSlotTag.MountBoot: bootPos = q; break;
                case RealmQuadSlotTag.Body: bodyPos = q; break;
                case RealmQuadSlotTag.MountShadow: shadowY = quads[q].DestY; break;
            }
        }
        if (bootPos != -1 || mountPos < 0 || bodyPos < mountPos || MathF.Abs(shadowY - (300f + 6f - 4f)) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: Flying Mount Up verification failed (mount={mountPos}, body={bodyPos}, boot={bootPos}, shY={shadowY})");
            return 6033;
        }

        // 4. Dragon (MountKind=2): Rear + BodySegmentCount segments + Head + Shadow
        actor.MountKind = (byte)MountCategory.Dragon;
        actor.MountIndex = 0;
        var mDragon = new ActorMotionState { Direction = (byte)CharacterDirection.Right, CharFrame = 0, MountFrameIndex = 3 };
        qn = 0;
        painter.EmitActor(in actor, in mDragon, 200f, 300f, quads, ref qn);
        int segCount = 0, rearCount = 0, headCount = 0, dShadow = 0;
        for (int q = 0; q < qn; q++)
        {
            switch ((RealmQuadSlotTag)quads[q].SlotTag)
            {
                case RealmQuadSlotTag.DragonShadow: dShadow++; break;
                case RealmQuadSlotTag.DragonRear: rearCount++; break;
                case RealmQuadSlotTag.DragonBodySegment: segCount++; break;
                case RealmQuadSlotTag.DragonHead: headCount++; break;
            }
        }
        int expectedSegs = catalog.GetDragon(0)!.BodySegmentCount;
        if (dShadow != 1 || rearCount != 1 || headCount != 1 || segCount != expectedSegs)
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: Dragon emission mismatch (sh={dShadow}, rear={rearCount}, segs={segCount}/{expectedSegs}, head={headCount})");
            return 6034;
        }

        // 5. ThanThu (MountKind=3): BottomParts -> Body -> TopParts
        actor.MountKind = (byte)MountCategory.ThanThu;
        actor.MountIndex = 0;
        var mTT = new ActorMotionState { Direction = (byte)CharacterDirection.Right, CharFrame = 0, MountFrameIndex = 0 };
        qn = 0;
        painter.EmitActor(in actor, in mTT, 200f, 300f, quads, ref qn);
        int lastBottom = -1, ttBody = -1, firstTop = int.MaxValue;
        for (int q = 0; q < qn; q++)
        {
            if (quads[q].SlotTag == (byte)RealmQuadSlotTag.ThanThuBottom) lastBottom = q;
            else if (quads[q].SlotTag == (byte)RealmQuadSlotTag.Body) ttBody = q;
            else if (quads[q].SlotTag == (byte)RealmQuadSlotTag.ThanThuTop && q < firstTop) firstTop = q;
        }
        if (ttBody < 0 || (lastBottom >= 0 && lastBottom > ttBody) || (firstTop < int.MaxValue && firstTop < ttBody))
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: ThanThu layer order mismatch (lastBottom={lastBottom}, body={ttBody}, firstTop={firstTop})");
            return 6035;
        }

        Console.WriteLine("  [OK] Mounts (Horse/Phoenix/Dragon/ThanThu) + JumpZ ground-shadow separation verified");
        return 0;
    }

    private static int VerifyEnhanceAuraLightAttackSplashAndDead(RealmMasterCatalog catalog, RealmActorPainter painter)
    {
        Span<RealmQuadEmit> quads = stackalloc RealmQuadEmit[RealmActorPainter.MaxQuadsPerActor];

        ActorProfileData mage = MakeBaseActor(catalog, ClassId.PhapSu);
        mage.EnhanceLevel = 10;
        var mIdle = new ActorMotionState { AnimState = (byte)CharacterAnimState.Idle, Direction = (byte)CharacterDirection.Down, CharFrame = 0, LightFrameIndex = 1, AuraFrameIndex = 2 };
        int qn = 0;
        painter.EmitActor(in mage, in mIdle, 100f, 200f, quads, ref qn);

        bool hasRing = false, hasPhap = false, hasLight = false, hasLightHi = false;
        for (int q = 0; q < qn; q++)
        {
            switch ((RealmQuadSlotTag)quads[q].SlotTag)
            {
                case RealmQuadSlotTag.EnhanceAuraRing:
                    hasRing = quads[q].SrcW == 24 && quads[q].SrcH == 15 && quads[q].SrcY == ((2 / 2) % 2) * 15;
                    break;
                case RealmQuadSlotTag.EnhanceAuraPhap:
                    hasPhap = quads[q].SrcW == 25 && quads[q].SrcH == 16 && quads[q].SrcY == (2 % 5) * 16;
                    break;
                case RealmQuadSlotTag.WeaponLight:
                    hasLight = quads[q].SrcW == 7 && quads[q].SrcH == 7;
                    break;
                case RealmQuadSlotTag.WeaponLightHi:
                    hasLightHi = quads[q].SrcW == 7 && quads[q].SrcH == 7;
                    break;
            }
        }
        if (!hasRing || !hasPhap || !hasLight || !hasLightHi)
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: Enhance +10 aura/light missing (ring={hasRing}, phap={hasPhap}, light={hasLight}, lightHi={hasLightHi})");
            return 6040;
        }

        for (int c = 0; c < 5; c++)
        {
            ActorProfileData attacker = MakeBaseActor(catalog, (ClassId)c);
            var mAtk = new ActorMotionState
            {
                AnimState = (byte)CharacterAnimState.Attack,
                Direction = (byte)CharacterDirection.Right,
                CharFrame = 4,
                WeaponFrame = 4,
                ActiveSplashType = 2
            };
            qn = 0;
            painter.EmitActor(in attacker, in mAtk, 100f, 200f, quads, ref qn);
            bool hasSplash = false, hasIdleWp = false;
            for (int q = 0; q < qn; q++)
            {
                if (quads[q].SlotTag == (byte)RealmQuadSlotTag.WeaponSplash) hasSplash = true;
                if (quads[q].SlotTag == (byte)RealmQuadSlotTag.Weapon) hasIdleWp = true;
            }
            if (!hasSplash || hasIdleWp)
            {
                Console.Error.WriteLine($"[FAIL] Realm-06: Attack splash mismatch for class {c} (splash={hasSplash}, idleWp={hasIdleWp})");
                return 6041;
            }
        }

        var mDead = new ActorMotionState { AnimState = (byte)CharacterAnimState.Dead };
        qn = 0;
        painter.EmitActor(in mage, in mDead, 100f, 200f, quads, ref qn);
        if (qn != 3 ||
            quads[0].SlotTag != (byte)RealmQuadSlotTag.FootShadow ||
            quads[1].SlotTag != (byte)RealmQuadSlotTag.DeadBody ||
            quads[1].SrcW != 15 || quads[1].SrcH != 25 ||
            MathF.Abs(quads[1].DestX - 90f) > 0.01f || MathF.Abs(quads[1].DestY - 173f) > 0.01f ||
            quads[2].SlotTag != (byte)RealmQuadSlotTag.DeadEye ||
            quads[2].SrcW != 7 || quads[2].SrcH != 6 ||
            MathF.Abs(quads[2].DestX - 96f) > 0.01f || MathF.Abs(quads[2].DestY - 181f) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: Dead state emission mismatch (qn={qn})");
            return 6042;
        }

        Console.WriteLine("  [OK] Enhance(+10 Aura + WeaponLight/Hi), Attack wpsplash (5 classes), and Dead(Die+Eye) verified");
        return 0;
    }

    private static int VerifyPetStandardAndEffectData(RealmMasterCatalog catalog, RealmActorPainter painter)
    {
        Span<RealmQuadEmit> quads = stackalloc RealmQuadEmit[RealmActorPainter.MaxQuadsPerPet];

        int stdPetIdx = -1, effPetIdx = -1;
        for (int i = 0; i < catalog.AllPets.Length; i++)
        {
            if (stdPetIdx < 0 && catalog.AllPets[i].EffectData == null) stdPetIdx = i;
            if (effPetIdx < 0 && catalog.AllPets[i].EffectData != null) effPetIdx = i;
        }
        if (stdPetIdx < 0 || effPetIdx < 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-06: Missing standard or EffectData pet in catalog");
            return 6050;
        }

        ActorProfileData owner = MakeBaseActor(catalog, ClassId.KiemKhach);
        owner.PetIndex = (sbyte)stdPetIdx;
        var mStd = new ActorMotionState { PetDirection = (byte)CharacterDirection.Left, PetFrameIndex = 1, PetBobOffsetY = -1.5f };
        int qn = 0;
        painter.EmitPet(in owner, in mStd, 120f, 220f, ownerMounted: false, quads, ref qn);
        if (qn != 2 || quads[0].SlotTag != (byte)RealmQuadSlotTag.PetShadow || quads[1].SlotTag != (byte)RealmQuadSlotTag.PetSprite)
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: Standard pet emission mismatch (qn={qn})");
            return 6051;
        }

        owner.PetIndex = (sbyte)effPetIdx;
        var mEff = new ActorMotionState { PetDirection = (byte)CharacterDirection.Right, PetFrameIndex = 0, PetSineTime = 0.25f };
        qn = 0;
        painter.EmitPet(in owner, in mEff, 120f, 220f, ownerMounted: true, quads, ref qn);
        bool hasShadow = false, hasParts = false;
        for (int q = 0; q < qn; q++)
        {
            if (quads[q].SlotTag == (byte)RealmQuadSlotTag.PetShadow) hasShadow = true;
            if (quads[q].SlotTag == (byte)RealmQuadSlotTag.PetPart) hasParts = true;
        }
        if (!hasShadow || !hasParts)
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: EffectData pet emission mismatch (shadow={hasShadow}, parts={hasParts})");
            return 6052;
        }

        Console.WriteLine($"  [OK] Companion Pets verified (standard idx={stdPetIdx}, EffectData idx={effPetIdx} emitted {qn} quads)");
        return 0;
    }

    private static int VerifyUnifiedYSortInterleaving()
    {
        long[] keys =
        {
            RealmActorPainter.PackYSortKey(300f, UnifiedYSortEntityKind.UnitActor, 0),
            RealmActorPainter.PackYSortKey(200f, UnifiedYSortEntityKind.CompanionPet, 1),
            RealmActorPainter.PackYSortKey(200f, UnifiedYSortEntityKind.WorldProp, 2),
            RealmActorPainter.PackYSortKey(200f, UnifiedYSortEntityKind.CitizenActor, 3),
            RealmActorPainter.PackYSortKey(150f, UnifiedYSortEntityKind.WorldProp, 4)
        };
        int[] refs = { 0, 1, 2, 3, 4 };
        Array.Sort(keys, refs, 0, keys.Length);

        int[] expected = { 4, 2, 3, 1, 0 };
        for (int i = 0; i < expected.Length; i++)
        {
            if (refs[i] != expected[i])
            {
                Console.Error.WriteLine($"[FAIL] Realm-06: Unified Y-Sort order mismatch at {i}: expected {expected[i]}, got {refs[i]}");
                return 6060;
            }
        }
        return 0;
    }

    private static int VerifyZeroAlloc2000Actors100Frames(
        RealmMasterCatalog catalog,
        RealmActorPainter painter,
        out double avgWalkQuads,
        out double avgMountedAuraPetQuads,
        out double msPerFrame)
    {
        const int actorCount = 2000;
        const int frames = 100;

        var walkProfiles = new ActorProfileData[actorCount];
        var fullProfiles = new ActorProfileData[actorCount];
        var motions = new ActorMotionState[actorCount];
        var scratch = new RealmQuadEmit[RealmActorPainter.MaxQuadsPerActor + RealmActorPainter.MaxQuadsPerPet];
        int petCount = Math.Max(1, catalog.AllPets.Length);

        for (int i = 0; i < actorCount; i++)
        {
            var cls = (ClassId)(i % 5);
            ActorProfileData w = MakeBaseActor(catalog, cls);
            w.SkinIndex = -1;
            w.EnhanceLevel = 0;
            walkProfiles[i] = w;

            ActorProfileData f = MakeBaseActor(catalog, cls);
            f.EnhanceLevel = 10;
            f.MountKind = (i % 10 == 0 && catalog.AllDragons.Length > 0)
                ? (byte)MountCategory.Dragon
                : (i % 5 == 0 && catalog.AllThanThus.Length > 0 ? (byte)MountCategory.ThanThu : (byte)MountCategory.NormalMount);
            f.MountIndex = f.MountKind == (byte)MountCategory.NormalMount ? (sbyte)(i % catalog.AllMounts.Length) : (sbyte)0;
            f.PetIndex = (sbyte)(i % petCount);
            fullProfiles[i] = f;

            motions[i] = new ActorMotionState
            {
                AnimState = (byte)((i % 7 == 0) ? CharacterAnimState.Attack : CharacterAnimState.Ride),
                Direction = (byte)(i & 3),
                CharFrame = (byte)(i % 6),
                WeaponFrame = (byte)(i % 4),
                MountFrameIndex = (byte)(i % 3),
                LightFrameIndex = (byte)(i % 6),
                AuraFrameIndex = (byte)(i % 10),
                PetDirection = (byte)(i & 3),
                PetFrameIndex = (byte)(i % 3),
                PetInitialized = 1
            };
        }

        long walkTotal = 0;
        for (int i = 0; i < actorCount; i++)
        {
            int qn = 0;
            var wm = motions[i];
            wm.AnimState = (byte)CharacterAnimState.Walk;
            painter.EmitActor(in walkProfiles[i], in wm, 100f + i, 200f, scratch, ref qn);
            walkTotal += qn;
        }
        avgWalkQuads = (double)walkTotal / actorCount;

        for (int i = 0; i < 64; i++)
        {
            int qn = 0;
            painter.EmitActor(in fullProfiles[i], in motions[i], 100f + i, 200f, scratch, ref qn);
            painter.EmitPet(in fullProfiles[i], in motions[i], 80f + i, 200f, true, scratch, ref qn);
        }

        long fullTotal = 0;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long startTs = Stopwatch.GetTimestamp();
        for (int f = 0; f < frames; f++)
        {
            for (int i = 0; i < actorCount; i++)
            {
                int qn = 0;
                painter.EmitActor(in fullProfiles[i], in motions[i], 100f + i, 200f + f, scratch, ref qn);
                painter.EmitPet(in fullProfiles[i], in motions[i], 80f + i, 200f + f, true, scratch, ref qn);
                fullTotal += qn;
            }
        }
        long elapsedTicks = Stopwatch.GetTimestamp() - startTs;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        avgMountedAuraPetQuads = (double)fullTotal / (actorCount * frames);
        msPerFrame = (elapsedTicks * 1000.0 / Stopwatch.Frequency) / frames;

        if (allocated != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-06: Expected 0 bytes allocated across 2000 actors x 100 frames, got {allocated} bytes");
            return 6070;
        }

        return 0;
    }
}
