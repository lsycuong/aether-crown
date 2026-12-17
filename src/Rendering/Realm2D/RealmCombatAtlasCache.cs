using System;
using System.Collections.Generic;
using AetherCrown.RealmData;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// Pre-resolved flat <c>int TexHandle</c> cache for 100% of combat arrows, classic effects,
/// special sky/nova sprites, <c>d_effect</c>, and <c>hieuung</c> sheets (0-alloc hot-path lookups).
/// </summary>
public sealed class RealmCombatAtlasCache
{
    public const string ShadowFile = "char/effects/shadow.png";
    public const string ExplosionFile = "skills/effects/pack_explosion.png";

    public int ShadowHandle = -1;
    public int ExplosionHandle = -1;
    public int[] ArrowHandles = Array.Empty<int>();
    public int[] ClassicEffectHandles = Array.Empty<int>();
    public int[,] ClassSkillSkyHandles = new int[0, 0];
    public int[,] ClassSkillNovaHandles = new int[0, 0];
    public int[] DEffectHandles = Array.Empty<int>();
    public int[] HieuungHandles = Array.Empty<int>();

    public bool IsBound { get; private set; }

    public void BindFromAtlas(RealmMasterCatalog catalog, Func<string, int> resolveCharacterHandle)
    {
        ShadowHandle = resolveCharacterHandle(ShadowFile);
        ExplosionHandle = resolveCharacterHandle(ExplosionFile);

        int aLen = catalog.ArrowsById.Length;
        ArrowHandles = new int[aLen];
        for (int i = 0; i < aLen; i++)
            ArrowHandles[i] = catalog.ArrowsById[i] != null ? resolveCharacterHandle(catalog.ArrowsById[i]!.ImageFile) : -1;

        int eLen = catalog.ClassicEffectsById.Length;
        ClassicEffectHandles = new int[eLen];
        for (int i = 0; i < eLen; i++)
            ClassicEffectHandles[i] = catalog.ClassicEffectsById[i] != null ? resolveCharacterHandle(catalog.ClassicEffectsById[i]!.ImageFile) : -1;

        int cCount = catalog.ClassSkillsByClassAndId.GetLength(0);
        int sCount = catalog.ClassSkillsByClassAndId.GetLength(1);
        ClassSkillSkyHandles = new int[cCount, sCount];
        ClassSkillNovaHandles = new int[cCount, sCount];
        for (int c = 0; c < cCount; c++)
        {
            for (int s = 0; s < sCount; s++)
            {
                SkillDefinition? sk = catalog.ClassSkillsByClassAndId[c, s];
                ClassSkillSkyHandles[c, s] = sk != null && !string.IsNullOrEmpty(sk.SkySpriteFile)
                    ? resolveCharacterHandle(sk.SkySpriteFile)
                    : -1;
                ClassSkillNovaHandles[c, s] = sk != null && !string.IsNullOrEmpty(sk.NovaSpriteFile)
                    ? resolveCharacterHandle(sk.NovaSpriteFile)
                    : -1;
            }
        }

        int dLen = catalog.AllDEffects.Length;
        DEffectHandles = new int[dLen];
        for (int i = 0; i < dLen; i++)
            DEffectHandles[i] = resolveCharacterHandle(catalog.AllDEffects[i].ImageFile);

        int hLen = catalog.AllHieuungs.Length;
        HieuungHandles = new int[hLen];
        for (int i = 0; i < hLen; i++)
            HieuungHandles[i] = resolveCharacterHandle(catalog.AllHieuungs[i].ImageFile);

        IsBound = true;
    }

    public int GetArrowHandle(int arrowId)
        => (uint)arrowId < (uint)ArrowHandles.Length ? ArrowHandles[arrowId] : -1;

    public int GetClassicEffectHandle(int effectId)
        => (uint)effectId < (uint)ClassicEffectHandles.Length ? ClassicEffectHandles[effectId] : -1;

    public int GetSkillSkyHandle(int classId, int skillId)
        => (uint)classId < (uint)ClassSkillSkyHandles.GetLength(0) && (uint)skillId < (uint)ClassSkillSkyHandles.GetLength(1)
            ? ClassSkillSkyHandles[classId, skillId]
            : -1;

    public int GetSkillNovaHandle(int classId, int skillId)
        => (uint)classId < (uint)ClassSkillNovaHandles.GetLength(0) && (uint)skillId < (uint)ClassSkillNovaHandles.GetLength(1)
            ? ClassSkillNovaHandles[classId, skillId]
            : -1;

    public void BindFromCatalogOnly(RealmMasterCatalog catalog, RealmSpriteAtlasPacker packer)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int Pack(string? path, int w, int h)
        {
            if (string.IsNullOrEmpty(path)) return -1;
            if (map.TryGetValue(path, out int existing)) return existing;
            int cw = Math.Clamp(w, 1, packer.PageSize - packer.Padding * 2);
            int ch = Math.Clamp(h, 1, packer.PageSize - packer.Padding * 2);
            if (packer.TryPack(ReadOnlySpan<byte>.Empty, cw, ch, out int handle, out _))
            {
                map[path] = handle;
                return handle;
            }
            return -1;
        }

        Pack(ShadowFile, 16, 8);
        Pack(ExplosionFile, 24, 120);
        for (int i = 0; i < catalog.AllArrows.Length; i++)
            Pack(catalog.AllArrows[i].ImageFile, Math.Max(8, catalog.AllArrows[i].ImageWidth), Math.Max(8, catalog.AllArrows[i].ImageHeight));
        for (int i = 0; i < catalog.AllClassicEffects.Length; i++)
            Pack(catalog.AllClassicEffects[i].ImageFile, Math.Max(8, catalog.AllClassicEffects[i].ImageWidth), Math.Max(8, catalog.AllClassicEffects[i].ImageHeight));
        for (int i = 0; i < catalog.AllClassSkills.Length; i++)
        {
            SkillDefinition sk = catalog.AllClassSkills[i];
            if (!string.IsNullOrEmpty(sk.SkySpriteFile)) Pack(sk.SkySpriteFile, 50, 80);
            if (!string.IsNullOrEmpty(sk.NovaSpriteFile)) Pack(sk.NovaSpriteFile, 24, 32);
        }
        for (int i = 0; i < catalog.AllDEffects.Length; i++)
            Pack(catalog.AllDEffects[i].ImageFile, Math.Max(16, catalog.AllDEffects[i].ImageWidth), Math.Max(16, catalog.AllDEffects[i].ImageHeight));
        for (int i = 0; i < catalog.AllHieuungs.Length; i++)
            Pack(catalog.AllHieuungs[i].ImageFile, Math.Max(16, catalog.AllHieuungs[i].ImageWidth), Math.Max(16, catalog.AllHieuungs[i].ImageHeight));

        BindFromAtlas(catalog, path => !string.IsNullOrEmpty(path) && map.TryGetValue(path, out int h) ? h : -1);
    }
}
