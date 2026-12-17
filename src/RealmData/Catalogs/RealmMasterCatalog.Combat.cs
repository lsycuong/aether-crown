using System;
using System.Collections.Generic;

namespace AetherCrown.RealmData;

public sealed partial class RealmMasterCatalog
{
    public SkillsCatalog SkillsCatalog { get; private set; } = null!;
    public BuffCatalog BuffCatalog { get; private set; } = null!;
    public ArrowsCatalog ArrowsCatalog { get; private set; } = null!;
    public EffectsCatalog EffectsCatalog { get; private set; } = null!;

    public SkillDefinition[] AllClassSkills { get; private set; } = Array.Empty<SkillDefinition>();
    public SkillDefinition[] AllClanSkills { get; private set; } = Array.Empty<SkillDefinition>();

    /// <summary>O(1) flat lookup: <c>ClassSkillsByClassAndId[classId, skillId]</c>.</summary>
    public SkillDefinition?[,] ClassSkillsByClassAndId { get; private set; } = new SkillDefinition?[0, 0];
    public SkillDefinition[][] ClassSkillsByClass { get; private set; } = Array.Empty<SkillDefinition[]>();
    public SkillDefinition?[] ClanSkillsById { get; private set; } = Array.Empty<SkillDefinition?>();

    /// <summary>O(1) flat lookup: <c>BuffsById[buffId]</c>.</summary>
    public BuffDefinition[] AllBuffs { get; private set; } = Array.Empty<BuffDefinition>();
    public BuffDefinition?[] BuffsById { get; private set; } = Array.Empty<BuffDefinition?>();

    /// <summary>O(1) flat lookup: <c>ArrowsById[arrowId]</c>.</summary>
    public ArrowSpriteDef[] AllArrows { get; private set; } = Array.Empty<ArrowSpriteDef>();
    public ArrowSpriteDef?[] ArrowsById { get; private set; } = Array.Empty<ArrowSpriteDef?>();

    /// <summary>O(1) flat lookup: <c>ClassicEffectsById[effectId]</c>.</summary>
    public VfxSpriteData[] AllClassicEffects { get; private set; } = Array.Empty<VfxSpriteData>();
    public VfxSpriteData?[] ClassicEffectsById { get; private set; } = Array.Empty<VfxSpriteData?>();

    /// <summary>Preloaded 100% of <c>d_effect/*.json</c> and <c>hieuung/*.json</c>.</summary>
    public DEffectDescriptor[] AllDEffects { get; private set; } = Array.Empty<DEffectDescriptor>();
    public DEffectDescriptor?[] DEffectsByNumericId { get; private set; } = Array.Empty<DEffectDescriptor?>();
    public DEffectDescriptor[] AllHieuungs { get; private set; } = Array.Empty<DEffectDescriptor>();
    public DEffectDescriptor?[] HieuungsByNumericId { get; private set; } = Array.Empty<DEffectDescriptor?>();

    private readonly Dictionary<string, int> _dEffectIndexById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _hieuungIndexById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SkillDefinition> _skillByKey = new(StringComparer.Ordinal);

    private void LoadCombatDomain(RealmVfsBridge bridge)
    {
        SkillsCatalog = bridge.ReadCharacterJson<SkillsCatalog>("skills/skills.json");
        BuffCatalog = bridge.ReadCharacterJson<BuffCatalog>("skills/buffs.json");
        ArrowsCatalog = bridge.ReadCharacterJson<ArrowsCatalog>("skills/arrows/arrows.json");
        EffectsCatalog = bridge.ReadCharacterJson<EffectsCatalog>("skills/effects/effects.json");

        // 1. Class skills flat 2D table [classId, skillId]
        int csCount = SkillsCatalog.ClassSkills.Count;
        AllClassSkills = new SkillDefinition[csCount];
        int maxClass = 4;
        int maxSkillId = 0;
        _skillByKey.Clear();
        for (int i = 0; i < csCount; i++)
        {
            SkillDefinition s = SkillsCatalog.ClassSkills[i];
            AllClassSkills[i] = s;
            _skillByKey[s.Key] = s;
            if (s.ClassId > maxClass) maxClass = s.ClassId;
            if (s.SkillId > maxSkillId) maxSkillId = s.SkillId;
        }

        ClassSkillsByClassAndId = new SkillDefinition?[maxClass + 1, maxSkillId + 1];
        var perClass = new List<SkillDefinition>[maxClass + 1];
        for (int c = 0; c <= maxClass; c++) perClass[c] = new List<SkillDefinition>(12);
        for (int i = 0; i < csCount; i++)
        {
            SkillDefinition s = AllClassSkills[i];
            if (s.ClassId >= 0 && s.SkillId >= 0)
            {
                ClassSkillsByClassAndId[s.ClassId, s.SkillId] = s;
                perClass[s.ClassId].Add(s);
            }
        }
        ClassSkillsByClass = new SkillDefinition[maxClass + 1][];
        for (int c = 0; c <= maxClass; c++)
        {
            perClass[c].Sort(static (a, b) => a.SkillId.CompareTo(b.SkillId));
            ClassSkillsByClass[c] = perClass[c].ToArray();
        }

        // 2. Clan skills flat table [skillId]
        int clanCount = SkillsCatalog.ClanSkills.Count;
        AllClanSkills = new SkillDefinition[clanCount];
        int maxClanId = 0;
        for (int i = 0; i < clanCount; i++)
        {
            SkillDefinition cs = SkillsCatalog.ClanSkills[i];
            AllClanSkills[i] = cs;
            _skillByKey[cs.Key] = cs;
            if (cs.SkillId > maxClanId) maxClanId = cs.SkillId;
        }
        ClanSkillsById = new SkillDefinition?[maxClanId + 1];
        for (int i = 0; i < clanCount; i++)
            if (AllClanSkills[i].SkillId >= 0)
                ClanSkillsById[AllClanSkills[i].SkillId] = AllClanSkills[i];

        // 3. Buffs flat table [buffId]
        int bCount = BuffCatalog.Buffs.Count;
        AllBuffs = new BuffDefinition[bCount];
        int maxBuffId = 0;
        for (int i = 0; i < bCount; i++)
        {
            BuffDefinition b = BuffCatalog.Buffs[i];
            AllBuffs[i] = b;
            if (b.Id > maxBuffId) maxBuffId = b.Id;
        }
        BuffsById = new BuffDefinition?[maxBuffId + 1];
        for (int i = 0; i < bCount; i++)
            if (AllBuffs[i].Id >= 0)
                BuffsById[AllBuffs[i].Id] = AllBuffs[i];

        // 4. Arrows flat table [arrowId]
        int aCount = ArrowsCatalog.Arrows.Count;
        AllArrows = new ArrowSpriteDef[aCount];
        int maxArrowId = 0;
        for (int i = 0; i < aCount; i++)
        {
            ArrowSpriteDef a = ArrowsCatalog.Arrows[i];
            AllArrows[i] = a;
            if (a.Id > maxArrowId) maxArrowId = a.Id;
        }
        ArrowsById = new ArrowSpriteDef?[maxArrowId + 1];
        for (int i = 0; i < aCount; i++)
            if (AllArrows[i].Id >= 0)
                ArrowsById[AllArrows[i].Id] = AllArrows[i];

        // 5. Classic effects flat table [effectId]
        int eCount = EffectsCatalog.ClassicEffects.Count;
        AllClassicEffects = new VfxSpriteData[eCount];
        int maxEffId = 0;
        for (int i = 0; i < eCount; i++)
        {
            VfxSpriteData e = EffectsCatalog.ClassicEffects[i];
            AllClassicEffects[i] = e;
            if (e.Id > maxEffId) maxEffId = e.Id;
        }
        ClassicEffectsById = new VfxSpriteData?[maxEffId + 1];
        for (int i = 0; i < eCount; i++)
            if (AllClassicEffects[i].Id >= 0)
                ClassicEffectsById[AllClassicEffects[i].Id] = AllClassicEffects[i];

        // 6. Preload 100% of d_effect/*.json
        int dCount = EffectsCatalog.DEffectIds.Count;
        AllDEffects = new DEffectDescriptor[dCount];
        _dEffectIndexById.Clear();
        int maxDEffNum = -1;
        for (int i = 0; i < dCount; i++)
        {
            string key = EffectsCatalog.DEffectIds[i];
            DEffectDescriptor desc = bridge.ReadCharacterJson<DEffectDescriptor>($"skills/effects/d_effect/{key}.json");
            AllDEffects[i] = desc;
            _dEffectIndexById[key] = i;
            if (int.TryParse(key, out int numId) && numId >= 0 && numId > maxDEffNum)
                maxDEffNum = numId;
        }
        DEffectsByNumericId = maxDEffNum >= 0 ? new DEffectDescriptor?[maxDEffNum + 1] : Array.Empty<DEffectDescriptor?>();
        for (int i = 0; i < dCount; i++)
        {
            string key = EffectsCatalog.DEffectIds[i];
            if (int.TryParse(key, out int numId) && (uint)numId < (uint)DEffectsByNumericId.Length)
                DEffectsByNumericId[numId] = AllDEffects[i];
        }

        // 7. Preload 100% of hieuung/*.json
        int hCount = EffectsCatalog.HieuungIds.Count;
        AllHieuungs = new DEffectDescriptor[hCount];
        _hieuungIndexById.Clear();
        int maxHNum = -1;
        for (int i = 0; i < hCount; i++)
        {
            string key = EffectsCatalog.HieuungIds[i];
            DEffectDescriptor desc = bridge.ReadCharacterJson<DEffectDescriptor>($"skills/effects/hieuung/{key}.json");
            AllHieuungs[i] = desc;
            _hieuungIndexById[key] = i;
            if (int.TryParse(key, out int numId) && numId >= 0 && numId > maxHNum)
                maxHNum = numId;
        }
        HieuungsByNumericId = maxHNum >= 0 ? new DEffectDescriptor?[maxHNum + 1] : Array.Empty<DEffectDescriptor?>();
        for (int i = 0; i < hCount; i++)
        {
            string key = EffectsCatalog.HieuungIds[i];
            if (int.TryParse(key, out int numId) && (uint)numId < (uint)HieuungsByNumericId.Length)
                HieuungsByNumericId[numId] = AllHieuungs[i];
        }
    }

    public SkillDefinition[] GetClassSkills(int classId)
        => (uint)classId < (uint)ClassSkillsByClass.Length
            ? ClassSkillsByClass[classId]
            : Array.Empty<SkillDefinition>();

    public SkillDefinition? GetClassSkill(int classId, int skillId)
        => (uint)classId < (uint)ClassSkillsByClassAndId.GetLength(0) &&
           (uint)skillId < (uint)ClassSkillsByClassAndId.GetLength(1)
            ? ClassSkillsByClassAndId[classId, skillId]
            : null;

    public SkillDefinition? GetClanSkill(int skillId)
        => (uint)skillId < (uint)ClanSkillsById.Length ? ClanSkillsById[skillId] : null;

    public SkillDefinition? GetSkillByKey(string key)
        => _skillByKey.TryGetValue(key, out SkillDefinition? s) ? s : null;

    public BuffDefinition? GetBuff(int buffId)
        => (uint)buffId < (uint)BuffsById.Length ? BuffsById[buffId] : null;

    public ArrowSpriteDef? GetArrow(int arrowId)
        => (uint)arrowId < (uint)ArrowsById.Length ? ArrowsById[arrowId] : null;

    public VfxSpriteData? GetClassicEffect(int effectId)
        => (uint)effectId < (uint)ClassicEffectsById.Length ? ClassicEffectsById[effectId] : null;

    public DEffectDescriptor? GetDEffect(int numericId)
        => (uint)numericId < (uint)DEffectsByNumericId.Length ? DEffectsByNumericId[numericId] : null;

    public DEffectDescriptor? GetDEffectByKey(string key)
        => _dEffectIndexById.TryGetValue(key, out int idx) ? AllDEffects[idx] : null;

    public DEffectDescriptor? GetHieuung(int numericId)
        => (uint)numericId < (uint)HieuungsByNumericId.Length ? HieuungsByNumericId[numericId] : null;

    public DEffectDescriptor? GetHieuungByKey(string key)
        => _hieuungIndexById.TryGetValue(key, out int idx) ? AllHieuungs[idx] : null;
}
