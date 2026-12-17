using System;
using System.Collections.Generic;

namespace AetherCrown.RealmData;

public sealed partial class RealmMasterCatalog
{
    public const int PartSlotCount = 4; // Leg=0, Body=1, Head=2, Hat=3
    public const int GenderCount = 3;   // Unisex=0, Male=1, Female=2

    public ClassesConfig ClassesConfig { get; private set; } = null!;
    public CharacterClassDef?[] ClassesById { get; private set; } = Array.Empty<CharacterClassDef?>();
    public CharacterClassDef[] AllClasses { get; private set; } = Array.Empty<CharacterClassDef>();

    public IReadOnlyDictionary<string, PartSlotIndexEntry> PartsIndex { get; private set; } = null!;

    /// <summary>O(1) flat lookup: <c>PartsBySlotAndId[(int)slot][partId]</c>.</summary>
    public CharPartData?[][] PartsBySlotAndId { get; private set; } = new CharPartData?[PartSlotCount][];

    /// <summary>O(1) flat lookup: <c>PartValidBySlotAndId[(int)slot][partId]</c>.</summary>
    public bool[][] PartValidBySlotAndId { get; private set; } = new bool[PartSlotCount][];

    /// <summary>O(1) flat lookup: <c>PartGenderBySlotAndId[(int)slot][partId]</c>.</summary>
    public CharacterGender[][] PartGenderBySlotAndId { get; private set; } = new CharacterGender[PartSlotCount][];

    /// <summary>O(1) flat lookup: counterpart part ID (<c>-1</c> if none) at <c>[(int)slot][partId]</c>.</summary>
    public int[][] PartCounterpartBySlotAndId { get; private set; } = new int[PartSlotCount][];

    /// <summary>O(1) flat lookup: display name at <c>[(int)slot][partId]</c>.</summary>
    public string?[][] PartNamesBySlotAndId { get; private set; } = new string?[PartSlotCount][];

    /// <summary>Precomputed valid part IDs per <c>[(int)slot][(int)gender]</c> (0-alloc iteration).</summary>
    public int[][][] PartIdsBySlotAndGender { get; private set; } = new int[PartSlotCount][][];

    /// <summary>Raw MaleIds / FemaleIds / UnisexIds per slot from <c>parts_index.json</c>.</summary>
    public int[][] PartMaleIdsBySlot { get; private set; } = new int[PartSlotCount][];
    public int[][] PartFemaleIdsBySlot { get; private set; } = new int[PartSlotCount][];
    public int[][] PartUnisexIdsBySlot { get; private set; } = new int[PartSlotCount][];
    public int[] PartCountsBySlot { get; private set; } = new int[PartSlotCount];

    public SkinDef[] AllSkins { get; private set; } = Array.Empty<SkinDef>();
    public CharPartData?[] SkinPartMetasByIndex { get; private set; } = Array.Empty<CharPartData?>();
    public int[][] SkinIndicesByGender { get; private set; } = new int[GenderCount][];
    public int[] SkinCounterpartByIndex { get; private set; } = Array.Empty<int>();
    private readonly Dictionary<string, int> _skinIndexById = new(StringComparer.Ordinal);

    public WeaponStyleDef[] AllWeapons { get; private set; } = Array.Empty<WeaponStyleDef>();
    public WeaponStyleDef?[,] WeaponsByClassAndStyle { get; private set; } = new WeaponStyleDef?[0, 0];
    public WeaponStyleDef[][] WeaponsByClass { get; private set; } = Array.Empty<WeaponStyleDef[]>();

    public SplashAnimDef[] AllSplashes { get; private set; } = Array.Empty<SplashAnimDef>();
    public SplashAnimDef?[] SplashesByClass { get; private set; } = Array.Empty<SplashAnimDef?>();

    public int LoadedSkinPartMetaCount { get; private set; }

    private void LoadCharacterDomain(RealmVfsBridge bridge)
    {
        ClassesConfig = bridge.ReadCharacterJson<ClassesConfig>("char/classes.json");
        PartsIndex = bridge.ReadCharacterJson<Dictionary<string, PartSlotIndexEntry>>("char/parts_index.json");
        SkinCatalog skinCatalog = bridge.ReadCharacterJson<SkinCatalog>("char/skins/skins.json");
        WeaponCatalog weaponCatalog = bridge.ReadCharacterJson<WeaponCatalog>("weapons/weapons.json");
        SplashCatalog splashCatalog = bridge.ReadCharacterJson<SplashCatalog>("weapons/splashes.json");

        // 1. Classes flat table
        int maxClassId = 0;
        AllClasses = new CharacterClassDef[ClassesConfig.Classes.Count];
        for (int i = 0; i < ClassesConfig.Classes.Count; i++)
        {
            CharacterClassDef c = ClassesConfig.Classes[i];
            AllClasses[i] = c;
            if (c.Id > maxClassId) maxClassId = c.Id;
        }
        ClassesById = new CharacterClassDef?[maxClassId + 1];
        for (int i = 0; i < AllClasses.Length; i++)
            ClassesById[AllClasses[i].Id] = AllClasses[i];

        // 2. Parts (leg/body/head/hat) — preload 100% of JSON files
        for (int s = 0; s < PartSlotCount; s++)
        {
            PartsBySlotAndId[s] = Array.Empty<CharPartData?>();
            PartValidBySlotAndId[s] = Array.Empty<bool>();
            PartGenderBySlotAndId[s] = Array.Empty<CharacterGender>();
            PartCounterpartBySlotAndId[s] = Array.Empty<int>();
            PartNamesBySlotAndId[s] = Array.Empty<string?>();
            PartIdsBySlotAndGender[s] = new int[GenderCount][];
            PartMaleIdsBySlot[s] = Array.Empty<int>();
            PartFemaleIdsBySlot[s] = Array.Empty<int>();
            PartUnisexIdsBySlot[s] = Array.Empty<int>();
            for (int g = 0; g < GenderCount; g++)
                PartIdsBySlotAndGender[s][g] = Array.Empty<int>();
        }

        foreach (PartSlotIndexEntry entry in PartsIndex.Values)
        {
            int slot = entry.TypeId;
            if ((uint)slot >= PartSlotCount) continue;

            int maxId = -1;
            for (int i = 0; i < entry.Ids.Length; i++)
                if (entry.Ids[i] > maxId) maxId = entry.Ids[i];

            int len = maxId + 1;
            var partsArr = new CharPartData?[len];
            var validArr = new bool[len];
            var genderArr = new CharacterGender[len];
            var counterpartArr = new int[len];
            var namesArr = new string?[len];
            Array.Fill(counterpartArr, -1);

            string folder = SlotToFolder((CharacterPartSlot)slot);
            for (int i = 0; i < entry.Ids.Length; i++)
            {
                int id = entry.Ids[i];
                if ((uint)id >= (uint)len) continue;
                validArr[id] = true;
                partsArr[id] = bridge.ReadCharacterJson<CharPartData>($"char/{folder}/{id}.json");
            }

            if (entry.UnisexIds != null)
            {
                PartUnisexIdsBySlot[slot] = (int[])entry.UnisexIds.Clone();
                for (int i = 0; i < entry.UnisexIds.Length; i++)
                    if ((uint)entry.UnisexIds[i] < (uint)len) genderArr[entry.UnisexIds[i]] = CharacterGender.Unisex;
            }
            if (entry.MaleIds != null)
            {
                PartMaleIdsBySlot[slot] = (int[])entry.MaleIds.Clone();
                for (int i = 0; i < entry.MaleIds.Length; i++)
                    if ((uint)entry.MaleIds[i] < (uint)len) genderArr[entry.MaleIds[i]] = CharacterGender.Male;
            }
            if (entry.FemaleIds != null)
            {
                PartFemaleIdsBySlot[slot] = (int[])entry.FemaleIds.Clone();
                for (int i = 0; i < entry.FemaleIds.Length; i++)
                    if ((uint)entry.FemaleIds[i] < (uint)len) genderArr[entry.FemaleIds[i]] = CharacterGender.Female;
            }
            if (entry.GenderById != null)
            {
                foreach ((string k, int rawG) in entry.GenderById)
                    if (int.TryParse(k, out int id) && (uint)id < (uint)len)
                        genderArr[id] = ParseGender(rawG);
            }
            if (entry.Counterparts != null)
            {
                foreach ((string k, int targetId) in entry.Counterparts)
                    if (int.TryParse(k, out int id) && (uint)id < (uint)len)
                        counterpartArr[id] = targetId;
            }
            if (entry.Names != null)
            {
                foreach ((string k, string name) in entry.Names)
                    if (int.TryParse(k, out int id) && (uint)id < (uint)len && !string.IsNullOrWhiteSpace(name))
                        namesArr[id] = name;
            }

            PartsBySlotAndId[slot] = partsArr;
            PartValidBySlotAndId[slot] = validArr;
            PartGenderBySlotAndId[slot] = genderArr;
            PartCounterpartBySlotAndId[slot] = counterpartArr;
            PartNamesBySlotAndId[slot] = namesArr;
            PartCountsBySlot[slot] = entry.Ids.Length;

            for (int g = 0; g < GenderCount; g++)
            {
                var allowed = new List<int>(entry.Ids.Length);
                var cg = (CharacterGender)g;
                for (int i = 0; i < entry.Ids.Length; i++)
                {
                    int id = entry.Ids[i];
                    if (IsPartAllowedForGender((CharacterPartSlot)slot, id, cg))
                        allowed.Add(id);
                }
                PartIdsBySlotAndGender[slot][g] = allowed.ToArray();
            }
        }

        // 3. Skins + preload 100% of PartMetaFile
        int skinCount = skinCatalog.Skins.Count;
        AllSkins = new SkinDef[skinCount];
        SkinPartMetasByIndex = new CharPartData?[skinCount];
        SkinCounterpartByIndex = new int[skinCount];
        Array.Fill(SkinCounterpartByIndex, -1);
        _skinIndexById.Clear();
        LoadedSkinPartMetaCount = 0;

        for (int i = 0; i < skinCount; i++)
        {
            SkinDef s = skinCatalog.Skins[i];
            AllSkins[i] = s;
            _skinIndexById[s.SkinId] = i;
            if (!string.IsNullOrEmpty(s.PartMetaFile))
            {
                SkinPartMetasByIndex[i] = bridge.ReadCharacterJson<CharPartData>(s.PartMetaFile);
                LoadedSkinPartMetaCount++;
            }
        }

        for (int i = 0; i < skinCount; i++)
        {
            SkinDef s = AllSkins[i];
            if (string.Equals(s.Category, "coat", StringComparison.Ordinal))
            {
                string pairedId = $"coat_{s.StyleId ^ 1}";
                if (_skinIndexById.TryGetValue(pairedId, out int pairedIdx))
                    SkinCounterpartByIndex[i] = pairedIdx;
            }
        }

        for (int g = 0; g < GenderCount; g++)
        {
            var cg = (CharacterGender)g;
            var list = new List<int>(skinCount);
            for (int i = 0; i < skinCount; i++)
            {
                if (cg == CharacterGender.Unisex || AllSkins[i].GenderKind == CharacterGender.Unisex || AllSkins[i].GenderKind == cg)
                    list.Add(i);
            }
            SkinIndicesByGender[g] = list.ToArray();
        }

        // 4. Weapons flat 2D table [classId, styleId]
        int wCount = weaponCatalog.Weapons.Count;
        AllWeapons = new WeaponStyleDef[wCount];
        int maxWClass = maxClassId;
        int maxStyleId = 0;
        for (int i = 0; i < wCount; i++)
        {
            WeaponStyleDef w = weaponCatalog.Weapons[i];
            AllWeapons[i] = w;
            if (w.ClassId > maxWClass) maxWClass = w.ClassId;
            if (w.StyleId > maxStyleId) maxStyleId = w.StyleId;
        }
        WeaponsByClassAndStyle = new WeaponStyleDef?[maxWClass + 1, maxStyleId + 1];
        var perClassLists = new List<WeaponStyleDef>[maxWClass + 1];
        for (int c = 0; c <= maxWClass; c++) perClassLists[c] = new List<WeaponStyleDef>(10);
        for (int i = 0; i < wCount; i++)
        {
            WeaponStyleDef w = AllWeapons[i];
            if (w.ClassId >= 0 && w.StyleId >= 0)
            {
                WeaponsByClassAndStyle[w.ClassId, w.StyleId] = w;
                perClassLists[w.ClassId].Add(w);
            }
        }
        WeaponsByClass = new WeaponStyleDef[maxWClass + 1][];
        for (int c = 0; c <= maxWClass; c++)
        {
            perClassLists[c].Sort(static (a, b) => a.StyleId.CompareTo(b.StyleId));
            WeaponsByClass[c] = perClassLists[c].ToArray();
        }

        // 5. Splashes flat table [classId]
        AllSplashes = new SplashAnimDef[splashCatalog.Splashes.Count];
        int maxSpClass = maxClassId;
        for (int i = 0; i < splashCatalog.Splashes.Count; i++)
        {
            SplashAnimDef sp = splashCatalog.Splashes[i];
            AllSplashes[i] = sp;
            if (sp.ClassId > maxSpClass) maxSpClass = sp.ClassId;
        }
        SplashesByClass = new SplashAnimDef?[maxSpClass + 1];
        for (int i = 0; i < AllSplashes.Length; i++)
            if (AllSplashes[i].ClassId >= 0)
                SplashesByClass[AllSplashes[i].ClassId] = AllSplashes[i];
    }

    public CharacterClassDef GetClassDef(int classId)
        => (uint)classId < (uint)ClassesById.Length && ClassesById[classId] != null
            ? ClassesById[classId]!
            : AllClasses[0];

    public CharPartData? GetPart(CharacterPartSlot slot, int partId)
    {
        int s = (int)slot;
        if ((uint)s >= PartSlotCount) return null;
        CharPartData?[] arr = PartsBySlotAndId[s];
        return (uint)partId < (uint)arr.Length ? arr[partId] : null;
    }

    public CharacterGender GetPartGender(CharacterPartSlot slot, int partId)
    {
        int s = (int)slot;
        if ((uint)s >= PartSlotCount) return CharacterGender.Unisex;
        CharacterGender[] arr = PartGenderBySlotAndId[s];
        return (uint)partId < (uint)arr.Length ? arr[partId] : CharacterGender.Unisex;
    }

    public bool IsPartAllowedForGender(CharacterPartSlot slot, int partId, CharacterGender gender)
    {
        if (slot == CharacterPartSlot.Hat && partId < 0) return true;
        int s = (int)slot;
        if ((uint)s >= PartSlotCount || partId < 0) return false;
        bool[] valid = PartValidBySlotAndId[s];
        if ((uint)partId >= (uint)valid.Length || !valid[partId]) return false;
        if (gender == CharacterGender.Unisex) return true;
        CharacterGender pg = PartGenderBySlotAndId[s][partId];
        return pg == CharacterGender.Unisex || pg == gender;
    }

    public int ResolveCounterpartPartId(CharacterPartSlot slot, int currentPartId, CharacterGender targetGender, int fallbackDefaultId)
    {
        if (slot == CharacterPartSlot.Hat && currentPartId < 0) return -1;
        if (IsPartAllowedForGender(slot, currentPartId, targetGender)) return currentPartId;

        int s = (int)slot;
        if ((uint)s < PartSlotCount && (uint)currentPartId < (uint)PartCounterpartBySlotAndId[s].Length)
        {
            int mapped = PartCounterpartBySlotAndId[s][currentPartId];
            if (mapped >= 0 && IsPartAllowedForGender(slot, mapped, targetGender))
                return mapped;
        }

        if (slot == CharacterPartSlot.Hat) return -1;
        if (IsPartAllowedForGender(slot, fallbackDefaultId, targetGender)) return fallbackDefaultId;
        int[] allowed = PartIdsBySlotAndGender[s][(int)targetGender];
        return allowed.Length > 0 ? allowed[0] : (targetGender == CharacterGender.Female ? 1 : 0);
    }

    public int[] GetPartIdsForGender(CharacterPartSlot slot, CharacterGender gender)
    {
        int s = (int)slot;
        int g = (int)gender;
        if ((uint)s >= PartSlotCount || (uint)g >= GenderCount)
            return Array.Empty<int>();
        return PartIdsBySlotAndGender[s][g];
    }

    public bool IsSkinAllowedForGender(int skinIndex, CharacterGender gender)
    {
        if (skinIndex < 0) return true;
        if ((uint)skinIndex >= (uint)AllSkins.Length) return false;
        if (gender == CharacterGender.Unisex) return true;
        CharacterGender sg = AllSkins[skinIndex].GenderKind;
        return sg == CharacterGender.Unisex || sg == gender;
    }

    public int ResolveCounterpartSkinIndex(int currentSkinIndex, CharacterGender targetGender)
    {
        if (currentSkinIndex < 0) return -1;
        if (IsSkinAllowedForGender(currentSkinIndex, targetGender)) return currentSkinIndex;
        if ((uint)currentSkinIndex < (uint)SkinCounterpartByIndex.Length)
        {
            int paired = SkinCounterpartByIndex[currentSkinIndex];
            if (paired >= 0 && IsSkinAllowedForGender(paired, targetGender))
                return paired;
        }
        return -1;
    }

    public int[] GetSkinIndicesForGender(CharacterGender gender)
    {
        int g = (int)gender;
        return (uint)g < GenderCount ? SkinIndicesByGender[g] : Array.Empty<int>();
    }

    public int GetSkinIndex(string? skinId)
        => !string.IsNullOrEmpty(skinId) && _skinIndexById.TryGetValue(skinId, out int idx) ? idx : -1;

    public SkinDef? GetSkin(int skinIndex)
        => (uint)skinIndex < (uint)AllSkins.Length ? AllSkins[skinIndex] : null;

    public CharPartData? GetSkinPartMeta(int skinIndex)
        => (uint)skinIndex < (uint)SkinPartMetasByIndex.Length ? SkinPartMetasByIndex[skinIndex] : null;

    public WeaponStyleDef? GetWeapon(int classId, int styleId)
    {
        if ((uint)classId >= (uint)WeaponsByClassAndStyle.GetLength(0)) return null;
        if ((uint)styleId < (uint)WeaponsByClassAndStyle.GetLength(1))
        {
            WeaponStyleDef? exact = WeaponsByClassAndStyle[classId, styleId];
            if (exact != null) return exact;
        }
        return WeaponsByClassAndStyle.GetLength(1) > 0 ? WeaponsByClassAndStyle[classId, 0] : null;
    }

    public SplashAnimDef? GetSplash(int classId)
        => (uint)classId < (uint)SplashesByClass.Length ? SplashesByClass[classId] : null;

    private static CharacterGender ParseGender(int value) => value switch
    {
        1 => CharacterGender.Male,
        2 => CharacterGender.Female,
        _ => CharacterGender.Unisex
    };

    private static string SlotToFolder(CharacterPartSlot slot) => slot switch
    {
        CharacterPartSlot.Leg => "leg",
        CharacterPartSlot.Body => "body",
        CharacterPartSlot.Head => "head",
        CharacterPartSlot.Hat => "hat",
        CharacterPartSlot.Coat => "skins",
        _ => "body"
    };
}
