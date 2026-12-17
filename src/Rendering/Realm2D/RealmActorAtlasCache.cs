using System;
using System.Collections.Generic;
using AetherCrown.RealmData;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// Pre-resolved flat <c>int TexHandle</c> cache for 100% of character parts, skins, weapons,
/// splashes, mounts, dragons, spirit beasts, pets, auras, and effect sheets (0-alloc hot-path lookups).
/// </summary>
public sealed class RealmActorAtlasCache
{
    public const string EnhanceAuraRingFile = "skills/effects/eff_34.png";
    public const string EnhanceAuraMagicFile = "skills/effects/eff_36.png";
    public const string EnhanceAuraPhysicalFile = "skills/effects/eff_21.png";

    public int ShadowHandle = -1;
    public int DieHandle = -1;
    public int EyeHandle = -1;
    public int EnhanceLightHandle = -1;
    public int AuraRingHandle = -1;
    public int AuraMagicHandle = -1;
    public int AuraPhysicalHandle = -1;

    public int MountShadowHandle = -1;
    public int MountBootLeftHandle = -1;
    public int MountBootRightHandle = -1;
    public int PetShadowHandle = -1;

    public int[][] PartHandles = new int[RealmMasterCatalog.PartSlotCount][];
    public int[] SkinHandles = Array.Empty<int>();
    public int[] SkinMetaHandles = Array.Empty<int>();
    public int[]?[,] WeaponColorHandles = new int[0, 0][];
    public int[][] SplashVariantHandles = Array.Empty<int[]>();
    public int[][] MountVariantHandles = Array.Empty<int[]>();
    public int[][] DragonVariantHandles = Array.Empty<int[]>();
    public int[] DragonShadowHandles = Array.Empty<int>();
    public int[] ThanThuHandles = Array.Empty<int>();
    public int[] PetHandles = Array.Empty<int>();

    public bool IsBound { get; private set; }

    public void BindFromAtlas(RealmMasterCatalog catalog, Func<string, int> resolveCharacterHandle)
    {
        ClassesConfig cfg = catalog.ClassesConfig;
        ShadowHandle = resolveCharacterHandle(cfg.ShadowFile);
        DieHandle = resolveCharacterHandle(cfg.DieFile);
        EyeHandle = resolveCharacterHandle(cfg.EyeFile);
        EnhanceLightHandle = resolveCharacterHandle(cfg.EnhanceLightFile);
        AuraRingHandle = resolveCharacterHandle(EnhanceAuraRingFile);
        AuraMagicHandle = resolveCharacterHandle(EnhanceAuraMagicFile);
        AuraPhysicalHandle = resolveCharacterHandle(EnhanceAuraPhysicalFile);

        MountsConfig mountsCfg = catalog.MountsConfig;
        MountShadowHandle = resolveCharacterHandle(mountsCfg.ShadowFile);
        MountBootLeftHandle = resolveCharacterHandle(mountsCfg.MountBootLeftFile);
        MountBootRightHandle = resolveCharacterHandle(mountsCfg.MountBootRightFile);
        PetShadowHandle = resolveCharacterHandle(catalog.PetsConfig.ShadowFile);

        for (int s = 0; s < RealmMasterCatalog.PartSlotCount; s++)
        {
            CharPartData?[] parts = catalog.PartsBySlotAndId[s];
            var handles = new int[parts.Length];
            for (int id = 0; id < parts.Length; id++)
                handles[id] = parts[id] != null ? resolveCharacterHandle(parts[id]!.ImageFile) : -1;
            PartHandles[s] = handles;
        }

        int skinCount = catalog.AllSkins.Length;
        SkinHandles = new int[skinCount];
        SkinMetaHandles = new int[skinCount];
        for (int i = 0; i < skinCount; i++)
        {
            SkinHandles[i] = resolveCharacterHandle(catalog.AllSkins[i].ImageFile);
            CharPartData? meta = catalog.SkinPartMetasByIndex[i];
            SkinMetaHandles[i] = meta != null ? resolveCharacterHandle(meta.ImageFile) : -1;
        }

        int wClasses = catalog.WeaponsByClassAndStyle.GetLength(0);
        int wStyles = catalog.WeaponsByClassAndStyle.GetLength(1);
        WeaponColorHandles = new int[wClasses, wStyles][];
        for (int c = 0; c < wClasses; c++)
        {
            for (int st = 0; st < wStyles; st++)
            {
                WeaponStyleDef? w = catalog.WeaponsByClassAndStyle[c, st];
                if (w == null || w.ColorFiles.Count == 0) continue;
                var arr = new int[w.ColorFiles.Count];
                for (int k = 0; k < w.ColorFiles.Count; k++)
                    arr[k] = resolveCharacterHandle(w.ColorFiles[k]);
                WeaponColorHandles[c, st] = arr;
            }
        }

        int spLen = catalog.SplashesByClass.Length;
        SplashVariantHandles = new int[spLen][];
        for (int c = 0; c < spLen; c++)
        {
            SplashAnimDef? sp = catalog.SplashesByClass[c];
            if (sp == null) { SplashVariantHandles[c] = Array.Empty<int>(); continue; }
            var arr = new int[sp.Variants.Count];
            for (int v = 0; v < sp.Variants.Count; v++)
                arr[v] = resolveCharacterHandle(sp.Variants[v].ImageFile);
            SplashVariantHandles[c] = arr;
        }

        int mCount = catalog.AllMounts.Length;
        MountVariantHandles = new int[mCount][];
        for (int i = 0; i < mCount; i++)
        {
            MountDef m = catalog.AllMounts[i];
            var arr = new int[m.ImageFiles.Count];
            for (int v = 0; v < m.ImageFiles.Count; v++)
                arr[v] = resolveCharacterHandle(m.ImageFiles[v]);
            MountVariantHandles[i] = arr;
        }

        int dCount = catalog.AllDragons.Length;
        DragonVariantHandles = new int[dCount][];
        DragonShadowHandles = new int[dCount];
        for (int i = 0; i < dCount; i++)
        {
            DragonDef d = catalog.AllDragons[i];
            var arr = new int[1 + d.AltVariantFiles.Count];
            arr[0] = resolveCharacterHandle(d.ImageFile);
            for (int v = 0; v < d.AltVariantFiles.Count; v++)
                arr[1 + v] = resolveCharacterHandle(d.AltVariantFiles[v]);
            DragonVariantHandles[i] = arr;
            DragonShadowHandles[i] = resolveCharacterHandle(d.ShadowFile);
        }

        int ttCount = catalog.AllThanThus.Length;
        ThanThuHandles = new int[ttCount];
        for (int i = 0; i < ttCount; i++)
            ThanThuHandles[i] = resolveCharacterHandle(catalog.AllThanThus[i].ImageFile);

        int pCount = catalog.AllPets.Length;
        PetHandles = new int[pCount];
        for (int i = 0; i < pCount; i++)
            PetHandles[i] = resolveCharacterHandle(catalog.AllPets[i].SpriteFile);

        IsBound = true;
    }

    public void BindFromCatalogOnly(RealmMasterCatalog catalog, RealmSpriteAtlasPacker packer)
    {
        var pathToHandle = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        int PackSynthetic(string? path, int w, int h)
        {
            if (string.IsNullOrEmpty(path)) return -1;
            if (pathToHandle.TryGetValue(path, out int existing)) return existing;
            int cw = Math.Clamp(w, 1, packer.PageSize - packer.Padding * 2);
            int ch = Math.Clamp(h, 1, packer.PageSize - packer.Padding * 2);
            if (packer.TryPack(ReadOnlySpan<byte>.Empty, cw, ch, out int handle, out _))
            {
                pathToHandle[path] = handle;
                return handle;
            }
            return -1;
        }

        ClassesConfig cfg = catalog.ClassesConfig;
        PackSynthetic(cfg.ShadowFile, 16, 8);
        PackSynthetic(cfg.DieFile, 15, 25);
        PackSynthetic(cfg.EyeFile, 7, 6);
        PackSynthetic(cfg.EnhanceLightFile, 7, 112);
        PackSynthetic(EnhanceAuraRingFile, 24, 30);
        PackSynthetic(EnhanceAuraMagicFile, 25, 80);
        PackSynthetic(EnhanceAuraPhysicalFile, 25, 75);

        MountsConfig mCfg = catalog.MountsConfig;
        PackSynthetic(mCfg.ShadowFile, 16, 8);
        PackSynthetic(mCfg.MountBootLeftFile, 8, 8);
        PackSynthetic(mCfg.MountBootRightFile, 8, 8);
        PackSynthetic(catalog.PetsConfig.ShadowFile, Math.Max(12, catalog.PetsConfig.ShadowWidth), Math.Max(6, catalog.PetsConfig.ShadowHeight));

        for (int s = 0; s < RealmMasterCatalog.PartSlotCount; s++)
        {
            CharPartData?[] parts = catalog.PartsBySlotAndId[s];
            for (int id = 0; id < parts.Length; id++)
                if (parts[id] is { } p) PackSynthetic(p.ImageFile, p.ImageWidth, p.ImageHeight);
        }

        for (int i = 0; i < catalog.AllSkins.Length; i++)
        {
            SkinDef sk = catalog.AllSkins[i];
            PackSynthetic(sk.ImageFile, Math.Max(1, sk.ImageWidth), Math.Max(1, sk.ImageHeight));
            if (catalog.SkinPartMetasByIndex[i] is { } meta)
                PackSynthetic(meta.ImageFile, Math.Max(1, meta.ImageWidth), Math.Max(1, meta.ImageHeight));
        }

        for (int i = 0; i < catalog.AllWeapons.Length; i++)
        {
            WeaponStyleDef w = catalog.AllWeapons[i];
            int maxW = 16, maxH = 16;
            for (int d = 0; d < w.OffsetsPerDir.Count; d++)
            {
                WeaponDirMetrics dm = w.OffsetsPerDir[d];
                if (dm.SrcX + dm.SrcW > maxW) maxW = dm.SrcX + dm.SrcW;
                if (dm.SrcH > maxH) maxH = dm.SrcH;
            }
            for (int c = 0; c < w.ColorFiles.Count; c++)
                PackSynthetic(w.ColorFiles[c], maxW, maxH);
        }

        for (int i = 0; i < catalog.AllSplashes.Length; i++)
        {
            SplashAnimDef sp = catalog.AllSplashes[i];
            for (int v = 0; v < sp.Variants.Count; v++)
                PackSynthetic(sp.Variants[v].ImageFile, Math.Max(16, sp.Variants[v].ImageWidth), Math.Max(16, sp.Variants[v].ImageHeight));
        }

        for (int i = 0; i < catalog.AllMounts.Length; i++)
        {
            MountDef m = catalog.AllMounts[i];
            int maxW = 64;
            for (int d = 0; d < m.OffsetsPerDir.Count; d++)
            {
                MountOffsetPerDir od = m.OffsetsPerDir[d];
                for (int f = 0; f < od.FrameX.Length && f < od.FrameW.Length; f++)
                    if (od.FrameX[f] + od.FrameW[f] > maxW) maxW = od.FrameX[f] + od.FrameW[f];
            }
            int h = Math.Max(16, m.FrameHeight);
            for (int v = 0; v < m.ImageFiles.Count; v++)
                PackSynthetic(m.ImageFiles[v], maxW, h);
        }

        for (int i = 0; i < catalog.AllDragons.Length; i++)
        {
            DragonDef d = catalog.AllDragons[i];
            PackSynthetic(d.ImageFile, Math.Max(16, d.ImageWidth), Math.Max(16, d.ImageHeight));
            PackSynthetic(d.ShadowFile, 16, 8);
            for (int v = 0; v < d.AltVariantFiles.Count; v++)
            {
                int aw = v < d.AltVariantSizes.Count ? d.AltVariantSizes[v].Width : d.ImageWidth;
                int ah = v < d.AltVariantSizes.Count ? d.AltVariantSizes[v].Height : d.ImageHeight;
                PackSynthetic(d.AltVariantFiles[v], Math.Max(16, aw), Math.Max(16, ah));
            }
        }

        for (int i = 0; i < catalog.AllThanThus.Length; i++)
            PackSynthetic(catalog.AllThanThus[i].ImageFile, Math.Max(16, catalog.AllThanThus[i].ImageWidth), Math.Max(16, catalog.AllThanThus[i].ImageHeight));

        for (int i = 0; i < catalog.AllPets.Length; i++)
            PackSynthetic(catalog.AllPets[i].SpriteFile, Math.Max(16, catalog.AllPets[i].ImageWidth), Math.Max(16, catalog.AllPets[i].ImageHeight));

        BindFromAtlas(catalog, path => !string.IsNullOrEmpty(path) && pathToHandle.TryGetValue(path, out int h) ? h : -1);
    }
}
