using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherCrown.RealmData;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>Target MultiMesh layer for an emitted sprite quad.</summary>
public enum RealmQuadLayer : byte
{
    Shadow = 0,
    Main = 1
}

/// <summary>Semantic slot tag matching exact painter draw order for diagnostics and unit verification.</summary>
public enum RealmQuadSlotTag : byte
{
    None = 0,
    FootShadow = 1,
    DeadBody = 2,
    DeadEye = 3,
    EnhanceAuraRing = 4,
    EnhanceAuraPhap = 5,
    Leg = 6,
    Body = 7,
    Head = 8,
    Hat = 9,
    Coat = 10,
    CoatPhiPhong = 11,
    MountShadow = 12,
    MountSprite = 13,
    MountBoot = 14,
    DragonShadow = 15,
    DragonRear = 16,
    DragonBodySegment = 17,
    DragonHead = 18,
    ThanThuBottom = 19,
    ThanThuTop = 20,
    Weapon = 21,
    WeaponLight = 22,
    WeaponLightHi = 23,
    WeaponSplash = 24,
    PetShadow = 25,
    PetSprite = 26,
    PetPart = 27,
    WorldMonsterShadow = 28,
    WorldMonsterSprite = 29,
    WorldMonsterAttachedEffect = 30,
    WorldNpcShadow = 31,
    WorldNpcSprite = 32,
    WorldCarcassShadow = 33,
    WorldCarcassSprite = 34
}

/// <summary>Entity categories participating in the single Unified Y-Sort pass.</summary>
public enum UnifiedYSortEntityKind : byte
{
    WorldProp = 0,
    ColonyBuilding = 1,
    CitizenActor = 2,
    UnitActor = 3,
    CompanionPet = 4,
    WorldMonster = 5, // Reserved for Phase 08
    WorldNpc = 6,     // Reserved for Phase 08
    WorldCarcass = 7
}

/// <summary>
/// Pure blittable sprite quad produced by <see cref="RealmActorPainter"/> (0-alloc, testable without Godot).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RealmQuadEmit
{
    public float DestX;
    public float DestY;
    public float Width;
    public float Height;
    public float AtlasPage;
    public float U0;
    public float V0;
    public float Du;
    public float Dv;
    public float TintR;
    public float TintG;
    public float TintB;
    public float Alpha;
    public int TexHandle;
    public short SrcX;
    public short SrcY;
    public short SrcW;
    public short SrcH;
    public byte FlipX;
    public byte HitFlash;
    public byte LayerGroup; // RealmQuadLayer
    public byte SlotTag;    // RealmQuadSlotTag
}

/// <summary>
/// Pure-C#, 0-allocation multi-layer painter for 5-class characters, mounts (ground/flying/dragon/spirit beast),
/// weapons + enhancement glow + slash frames, foot aura, and 42 companion pets.
/// </summary>
public sealed partial class RealmActorPainter
{
    public const int MaxQuadsPerActor = 40;
    public const int MaxQuadsPerPet = 24;

    private readonly RealmMasterCatalog _catalog;
    private readonly RealmSpriteAtlasPacker _packer;
    private readonly RealmActorAtlasCache _cache;

    public RealmMasterCatalog Catalog => _catalog;
    public RealmSpriteAtlasPacker Packer => _packer;
    public RealmActorAtlasCache Cache => _cache;

    public RealmActorPainter(RealmMasterCatalog catalog, RealmSpriteAtlasPacker packer, RealmActorAtlasCache cache)
    {
        _catalog = catalog;
        _packer = packer;
        _cache = cache;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryEmitQuad(
        Span<RealmQuadEmit> output,
        ref int count,
        int texHandle,
        int srcX,
        int srcY,
        int srcW,
        int srcH,
        float destX,
        float destY,
        bool flipX,
        bool hitFlash,
        RealmQuadLayer layerGroup,
        RealmQuadSlotTag slotTag,
        float alpha = 1f)
    {
        if (count >= output.Length || texHandle < 0 || srcW <= 0 || srcH <= 0)
            return false;

        if (!_packer.ResolveSubRegion(texHandle, srcX, srcY, srcW, srcH,
                out float page, out float u0, out float v0, out float du, out float dv))
            return false;

        output[count++] = new RealmQuadEmit
        {
            DestX = destX,
            DestY = destY,
            Width = srcW,
            Height = srcH,
            AtlasPage = page,
            U0 = u0,
            V0 = v0,
            Du = du,
            Dv = dv,
            TintR = 1f,
            TintG = 1f,
            TintB = 1f,
            Alpha = alpha,
            TexHandle = texHandle,
            SrcX = (short)srcX,
            SrcY = (short)srcY,
            SrcW = (short)srcW,
            SrcH = (short)srcH,
            FlipX = flipX ? (byte)1 : (byte)0,
            HitFlash = hitFlash ? (byte)1 : (byte)0,
            LayerGroup = (byte)layerGroup,
            SlotTag = (byte)slotTag
        };
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int ResolveWeaponColorIndex(int enhanceLevel, int colorFileCount)
    {
        if (colorFileCount <= 1) return 0;
        int colorIdx = enhanceLevel switch
        {
            <= 1 => 0,
            2 or 3 => 1,
            4 or 5 => 2,
            6 or 7 => 3,
            8 or 9 => 4,
            10 or 11 => 5,
            _ => 6
        };
        return Math.Clamp(colorIdx, 0, colorFileCount - 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ThanThuSmallImage? ResolveSmallImage(IReadOnlyList<ThanThuSmallImage> images, int smallId)
    {
        if ((uint)smallId < (uint)images.Count && images[smallId].Id == smallId)
            return images[smallId];
        for (int i = 0; i < images.Count; i++)
        {
            if (images[i].Id == smallId)
                return images[i];
        }
        return (uint)smallId < (uint)images.Count ? images[smallId] : null;
    }

    /// <summary>
    /// Computes deterministic 64-bit sort key matching <c>YSortPipeline</c>:
    /// ascending <c>SortY</c> (1/4 px precision), tie-break by <c>Kind</c> (Props draw before Entities), then <c>Order</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long PackYSortKey(float sortY, UnifiedYSortEntityKind kind, int order)
    {
        long qy = Math.Clamp((long)MathF.Round(sortY * 4f) + 0x1000_0000L, 0L, 0x0FFF_FFFF_FL);
        return (qy << 28) | ((long)((int)kind & 0x0F) << 24) | ((uint)order & 0x00FF_FFFFu);
    }
}
