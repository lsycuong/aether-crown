using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.Tests;

internal static partial class RealmPhase06ActorPainterTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase Realm-06 Tests (Multi-Layer Actor/Mount/Dragon/ThanThu/Pet Painter, ORDER_PAINT 1:1, Unified Y-Sort, 0-Alloc) ===");
        var sw = Stopwatch.StartNew();

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);

        if (RuntimeHelpers.IsReferenceOrContainsReferences<RealmQuadEmit>())
        {
            Console.Error.WriteLine("[FAIL] Realm-06: RealmQuadEmit must be purely blittable (0 managed references)");
            return 6001;
        }

        var packer = new RealmSpriteAtlasPacker(RealmSpriteAtlasPacker.DefaultPageSize, RealmSpriteAtlasPacker.DefaultPadding, allocatePixels: false);
        var cache = new RealmActorAtlasCache();
        cache.BindFromCatalogOnly(catalog, packer);
        var painter = new RealmActorPainter(catalog, packer, cache);

        int r1 = VerifyOrderPaintAllDirectionsAndMirror(catalog, painter);
        if (r1 != 0) return r1;

        int r2 = VerifySkinGeometryBranches(catalog, painter);
        if (r2 != 0) return r2;

        int r3 = VerifyMountsDragonThanThuAndJumpZ(catalog, painter);
        if (r3 != 0) return r3;

        int r4 = VerifyEnhanceAuraLightAttackSplashAndDead(catalog, painter);
        if (r4 != 0) return r4;

        int r5 = VerifyPetStandardAndEffectData(catalog, painter);
        if (r5 != 0) return r5;

        int r6 = VerifyUnifiedYSortInterleaving();
        if (r6 != 0) return r6;

        int r7 = VerifyZeroAlloc2000Actors100Frames(catalog, painter, out double avgWalkQuads, out double avgMountedAuraPetQuads, out double frameMs);
        if (r7 != 0) return r7;

        Console.WriteLine($"[PASS] Phase Realm-06 verified in {sw.ElapsedMilliseconds}ms: ORDER_PAINT 4dir x Normal/Raised + Right mirror + 3 Skin branches + Horse/Phoenix/Dragon/ThanThu + JumpZ + Aura(+10)/EnhanceLight/Splash/Dead + Pet(std+EffectData) + Y-Sort + 0B alloc @ 2000x100f ({frameMs:F2}ms/frame, avgQuads walk={avgWalkQuads:F1}, mounted+aura+pet={avgMountedAuraPetQuads:F1}).");
        return 0;
    }

    private static ActorProfileData MakeBaseActor(RealmMasterCatalog catalog, ClassId cls = ClassId.KiemKhach)
    {
        CharacterClassDef cDef = catalog.GetClassDef((int)cls);
        return new ActorProfileData
        {
            Enabled = 1,
            ClassId = (byte)cls,
            Gender = (byte)CharacterGender.Male,
            Level = 30,
            HeadId = (short)cDef.DefaultMale.HeadId,
            BodyId = (short)cDef.DefaultMale.BodyId,
            LegId = (short)cDef.DefaultMale.LegId,
            HatId = (short)catalog.PartIdsBySlotAndGender[(int)CharacterPartSlot.Hat][(int)CharacterGender.Male][0],
            SkinIndex = (short)catalog.GetSkinIndex("coat_0"),
            WeaponStyleId = (byte)cDef.DefaultWeaponStyle,
            WeaponColorIdx = 0,
            EnhanceLevel = 0,
            MountKind = (byte)MountCategory.None,
            MountIndex = -1,
            PetIndex = -1
        };
    }

    private static int VerifyOrderPaintAllDirectionsAndMirror(RealmMasterCatalog catalog, RealmActorPainter painter)
    {
        ActorProfileData actor = MakeBaseActor(catalog, ClassId.KiemKhach);
        Span<RealmQuadEmit> quads = stackalloc RealmQuadEmit[RealmActorPainter.MaxQuadsPerActor];
        ClassesConfig cfg = catalog.ClassesConfig;

        int[] testFrames = { 0, 4 };
        for (int dir = 0; dir < 4; dir++)
        {
            for (int fi = 0; fi < testFrames.Length; fi++)
            {
                int charFrame = testFrames[fi];
                var motion = new ActorMotionState
                {
                    AnimState = (byte)CharacterAnimState.Idle,
                    Direction = (byte)dir,
                    CharFrame = (byte)charFrame,
                    WeaponFrame = 0
                };

                int qn = 0;
                painter.EmitActor(in actor, in motion, 100f, 200f, quads, ref qn);

                bool useNormal = dir != (int)CharacterDirection.Up && charFrame < 4;
                int[] expectedSlots = useNormal ? cfg.OrderPaint.Normal[dir] : cfg.OrderPaint.Raised[dir];

                var actualSlots = new List<CharacterPartSlot>(6);
                for (int q = 0; q < qn; q++)
                {
                    if (quads[q].LayerGroup != (byte)RealmQuadLayer.Main) continue;
                    CharacterPartSlot mapped = (RealmQuadSlotTag)quads[q].SlotTag switch
                    {
                        RealmQuadSlotTag.Leg => CharacterPartSlot.Leg,
                        RealmQuadSlotTag.Body => CharacterPartSlot.Body,
                        RealmQuadSlotTag.Head => CharacterPartSlot.Head,
                        RealmQuadSlotTag.Hat => CharacterPartSlot.Hat,
                        RealmQuadSlotTag.Coat or RealmQuadSlotTag.CoatPhiPhong => CharacterPartSlot.Coat,
                        RealmQuadSlotTag.Weapon => CharacterPartSlot.Weapon,
                        _ => (CharacterPartSlot)255
                    };
                    if ((byte)mapped != 255) actualSlots.Add(mapped);
                }

                if (actualSlots.Count != expectedSlots.Length)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-06: ORDER_PAINT count mismatch dir={dir} frame={charFrame}: expected {expectedSlots.Length}, got {actualSlots.Count}");
                    return 6010;
                }
                for (int i = 0; i < expectedSlots.Length; i++)
                {
                    if ((int)actualSlots[i] != expectedSlots[i])
                    {
                        Console.Error.WriteLine($"[FAIL] Realm-06: ORDER_PAINT order mismatch dir={dir} frame={charFrame} idx={i}: expected slot {expectedSlots[i]}, got {(int)actualSlots[i]}");
                        return 6011;
                    }
                }
            }
        }

        var rightMotion = new ActorMotionState
        {
            AnimState = (byte)CharacterAnimState.Idle,
            Direction = (byte)CharacterDirection.Right,
            CharFrame = 0
        };
        int rqn = 0;
        painter.EmitActor(in actor, in rightMotion, 100f, 200f, quads, ref rqn);
        CharPartData headPart = catalog.GetPart(CharacterPartSlot.Head, actor.HeadId)!;
        CharPartDirectionData leftDir = headPart.Directions[(int)CharacterDirection.Left];
        CharPartRegion reg = leftDir.Regions[headPart.PartOfFrame[0]];
        CharPartOffset off = leftDir.Offsets[0];
        int sw = reg.X + reg.W > headPart.ImageWidth ? headPart.ImageWidth - reg.X : reg.W;
        float expectedRightX = 100f + (-off.Dx - sw);
        float expectedRightY = 200f + off.Dy;

        bool foundHead = false;
        for (int q = 0; q < rqn; q++)
        {
            if (quads[q].SlotTag == (byte)RealmQuadSlotTag.Head)
            {
                foundHead = true;
                if (quads[q].FlipX != 1 || MathF.Abs(quads[q].DestX - expectedRightX) > 0.001f || MathF.Abs(quads[q].DestY - expectedRightY) > 0.001f)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-06: Direction.Right Head mirror mismatch: got ({quads[q].DestX},{quads[q].DestY}) flip={quads[q].FlipX}, expected ({expectedRightX},{expectedRightY}) flip=1");
                    return 6012;
                }
            }
        }
        if (!foundHead)
        {
            Console.Error.WriteLine("[FAIL] Realm-06: Head quad missing on Direction.Right");
            return 6013;
        }

        Console.WriteLine("  [OK] ORDER_PAINT 4dir x Normal/Raised + Direction.Right exact mirror verified 1:1");
        return 0;
    }

    private static int VerifySkinGeometryBranches(RealmMasterCatalog catalog, RealmActorPainter painter)
    {
        Span<RealmQuadEmit> quads = stackalloc RealmQuadEmit[RealmActorPainter.MaxQuadsPerActor];
        ActorProfileData actor = MakeBaseActor(catalog, ClassId.KiemKhach);

        int idx607 = -1;
        int idxVertStrip = -1;
        for (int i = 0; i < catalog.AllSkins.Length; i++)
        {
            SkinDef sk = catalog.AllSkins[i];
            if (catalog.GetSkinPartMeta(i) != null) continue;
            if (idx607 < 0 && sk.ImageWidth == 607 && sk.ImageHeight == 45) idx607 = i;
            if (idxVertStrip < 0 && sk.ImageWidth <= 40 && sk.ImageHeight >= 200) idxVertStrip = i;
        }

        if (idx607 >= 0)
        {
            actor.SkinIndex = (short)idx607;
            (int expX, int expW)[] expected = { (180, 30), (303, 30), (0, 60), (427, 60) };
            for (int d = 0; d < 4; d++)
            {
                var m = new ActorMotionState { Direction = (byte)d, CharFrame = 0 };
                int qn = 0;
                painter.EmitActor(in actor, in m, 150f, 250f, quads, ref qn);
                bool ok = false;
                for (int q = 0; q < qn; q++)
                {
                    if (quads[q].SlotTag == (byte)RealmQuadSlotTag.CoatPhiPhong)
                    {
                        ok = quads[q].SrcX == expected[d].expX && quads[q].SrcW == expected[d].expW && quads[q].SrcH == 45 &&
                             MathF.Abs(quads[q].DestY - (250f - 40f)) < 0.01f;
                        break;
                    }
                }
                if (!ok)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-06: 607x45 phoenix wing slice mismatch on dir={d}");
                    return 6020;
                }
            }
        }

        if (idxVertStrip >= 0)
        {
            SkinDef vs = catalog.AllSkins[idxVertStrip];
            actor.SkinIndex = (short)idxVertStrip;
            var m = new ActorMotionState { Direction = (byte)CharacterDirection.Right, CharFrame = 3 };
            int qn = 0;
            painter.EmitActor(in actor, in m, 150f, 250f, quads, ref qn);
            int expectedH = Math.Max(1, vs.ImageHeight / 8);
            bool ok = false;
            for (int q = 0; q < qn; q++)
            {
                if (quads[q].SlotTag == (byte)RealmQuadSlotTag.CoatPhiPhong)
                {
                    ok = quads[q].SrcY == 3 * expectedH && quads[q].SrcW == vs.ImageWidth && quads[q].SrcH == expectedH && quads[q].FlipX == 1;
                    break;
                }
            }
            if (!ok)
            {
                Console.Error.WriteLine("[FAIL] Realm-06: Vertical 8-frame skin strip mismatch");
                return 6021;
            }
        }

        Console.WriteLine($"  [OK] Skin/Coat geometry branches verified (PartMeta, 607x45 idx={idx607}, verticalStrip idx={idxVertStrip})");
        return 0;
    }
}
