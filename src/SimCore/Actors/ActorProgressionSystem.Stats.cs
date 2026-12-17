using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Actors;

public static partial class ActorProgressionSystem
{
    // Base Lv1 attributes [Strength, Agility, Spirit, Health, Luck] per ClassId
    private static readonly ushort[,] BaseClassAttributes =
    {
        { 25, 20, 10, 25, 10 }, // 0 = KiemKhach
        { 30, 20, 10, 20, 10 }, // 1 = ChienBinh
        { 10, 25, 35, 10, 10 }, // 2 = PhapSu
        { 20, 20, 10, 25, 10 }, // 3 = DauSi
        { 20, 35, 10, 10, 15 }, // 4 = CungThu
    };

    // Class affinity bonus (%) applied to equipped armor physical/magic defense, dodge & accuracy
    private static readonly int[] ClassGearDefenseMultiplierPct = { 20, 50, 10, 70, 20 };

    // Per-level auto-allocation distribution of the +5 potential points [Str, Agi, Spi, Hlt, Luck] per ClassId
    private static readonly byte[,] ClassPotentialPerLevel =
    {
        { 3, 1, 0, 1, 0 }, // KiemKhach: Str focus + Agi/Hlt
        { 2, 1, 0, 2, 0 }, // ChienBinh: Str + Hlt frontline
        { 0, 1, 3, 1, 0 }, // PhapSu:    Spi focus + Agi/Hlt
        { 2, 1, 0, 2, 0 }, // DauSi:     Hlt/Str bruiser
        { 0, 3, 0, 1, 1 }, // CungThu:   Agi focus + Luck/Hlt
    };

    private static readonly int[] WeaponBaseAttackLv1 = { 45, 71, 99, 128, 35 };
    private static readonly int[] WeaponAttackPerTier = { 24, 25, 25, 24, 20 };

    /// <summary>Initializes Lv 1 primary attributes for <paramref name="actor"/>'s current ClassId (0-alloc).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void InitDefaultAttributes(ref ActorProfileData actor)
    {
        int cls = Math.Clamp((int)actor.ClassId, 0, 4);
        actor.Strength = BaseClassAttributes[cls, 0];
        actor.Agility = BaseClassAttributes[cls, 1];
        actor.Spirit = BaseClassAttributes[cls, 2];
        actor.Health = BaseClassAttributes[cls, 3];
        actor.Luck = BaseClassAttributes[cls, 4];
        actor.UnspentStatPts = 0;
    }

    /// <summary>
    /// Applies +1 to all 5 base attributes and +5 potential points per level gained,
    /// then automatically distributes unspent potential points into class-appropriate attributes (0-alloc).
    /// </summary>
    public static void AdvanceAttributesForLevelGain(ref ActorProfileData actor, int levelsGained)
    {
        if (levelsGained <= 0) return;

        actor.Strength = ClampAddUShort(actor.Strength, levelsGained);
        actor.Agility = ClampAddUShort(actor.Agility, levelsGained);
        actor.Spirit = ClampAddUShort(actor.Spirit, levelsGained);
        actor.Health = ClampAddUShort(actor.Health, levelsGained);
        actor.Luck = ClampAddUShort(actor.Luck, levelsGained);

        int ptsToAdd = levelsGained * 5;
        int totalUnspent = Math.Min(ushort.MaxValue, actor.UnspentStatPts + ptsToAdd);
        actor.UnspentStatPts = (ushort)totalUnspent;

        AutoAllocatePotentialPoints(ref actor);
    }

    /// <summary>
    /// Auto-allocates all unspent potential points (+5 per level) into the actor's class primary attributes (0-alloc).
    /// </summary>
    public static void AutoAllocatePotentialPoints(ref ActorProfileData actor)
    {
        int pts = actor.UnspentStatPts;
        if (pts <= 0) return;

        int cls = Math.Clamp((int)actor.ClassId, 0, 4);
        int chunks = pts / 5;
        int rem = pts % 5;

        if (chunks > 0)
        {
            actor.Strength = ClampAddUShort(actor.Strength, chunks * ClassPotentialPerLevel[cls, 0]);
            actor.Agility = ClampAddUShort(actor.Agility, chunks * ClassPotentialPerLevel[cls, 1]);
            actor.Spirit = ClampAddUShort(actor.Spirit, chunks * ClassPotentialPerLevel[cls, 2]);
            actor.Health = ClampAddUShort(actor.Health, chunks * ClassPotentialPerLevel[cls, 3]);
            actor.Luck = ClampAddUShort(actor.Luck, chunks * ClassPotentialPerLevel[cls, 4]);
        }

        // Remainder (0..4) distributed according to class priority order
        for (int i = 0; i < rem; i++)
        {
            switch (cls)
            {
                case 0:
                    if (i < 3) actor.Strength = ClampAddUShort(actor.Strength, 1);
                    else if (i == 3) actor.Health = ClampAddUShort(actor.Health, 1);
                    else actor.Agility = ClampAddUShort(actor.Agility, 1);
                    break;
                case 1:
                    if (i < 2) actor.Strength = ClampAddUShort(actor.Strength, 1);
                    else if (i < 4) actor.Health = ClampAddUShort(actor.Health, 1);
                    else actor.Agility = ClampAddUShort(actor.Agility, 1);
                    break;
                case 2:
                    if (i < 3) actor.Spirit = ClampAddUShort(actor.Spirit, 1);
                    else if (i == 3) actor.Health = ClampAddUShort(actor.Health, 1);
                    else actor.Agility = ClampAddUShort(actor.Agility, 1);
                    break;
                case 3:
                    if (i < 2) actor.Health = ClampAddUShort(actor.Health, 1);
                    else if (i < 4) actor.Strength = ClampAddUShort(actor.Strength, 1);
                    else actor.Agility = ClampAddUShort(actor.Agility, 1);
                    break;
                default:
                    if (i < 3) actor.Agility = ClampAddUShort(actor.Agility, 1);
                    else if (i == 3) actor.Luck = ClampAddUShort(actor.Luck, 1);
                    else actor.Health = ClampAddUShort(actor.Health, 1);
                    break;
            }
        }

        actor.UnspentStatPts = 0;
    }

    /// <summary>Rebuilds primary attributes deterministically for <paramref name="actor"/>'s exact ClassId and Level (0-alloc).</summary>
    public static void SyncAttributesToCurrentLevel(ref ActorProfileData actor)
    {
        InitDefaultAttributes(ref actor);
        int extraLevels = Math.Max(0, actor.Level - 1);
        if (extraLevels > 0)
            AdvanceAttributesForLevelGain(ref actor, extraLevels);
    }

    /// <summary>
    /// Computes target MaxHp for a Citizen matching humanoid Soldier scale at the same level &amp; gear.
    /// Adults match Soldiers 1:1; Children scale at 50% of adult HP.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeCitizenTargetMaxHp(in VisualCitizenSlot citizen, int derivedMaxHp)
        => citizen.AgeGroup == CitizenAgeGroup.Child
            ? MathF.Max(150f, derivedMaxHp * 0.5f)
            : MathF.Max(200f, derivedMaxHp);

    /// <summary>
    /// Returns true if <paramref name="def"/> represents a humanoid combatant/soldier whose stats &amp; HP
    /// follow character progression identically to Citizens. Vehicles, siege engines, ships, and beasts keep their def HP.
    /// </summary>
    public static bool IsHumanoidSoldierDef(RwUnitDef? def)
    {
        if (def == null || def.Core.IsBuilding || def.Core.IsExperimental || def.Core.IsBug)
            return false;

        string name = def.Core.Name;
        if (string.IsNullOrEmpty(name)) return false;

        if (name.StartsWith("hum_catapult", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("hum_frigate", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("hum_steamwagon", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("hum_mortar", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("hum_skyclipper", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("hum_paladin_mech", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("hum_solaris", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("dwf_nautilus", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("elf_wind_frigate", StringComparison.OrdinalIgnoreCase))
            return false;

        return name.StartsWith("hum_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("dwf_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("elf_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("orc_", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Recomputes derived combat stats (Attack, Defense, MagicDefense, MaxMp, Crit/BaoKich/ArmorPierce/Dodge)
    /// and <paramref name="derivedMaxHp"/> from the 5 primary attributes, Level, EnhanceLevel, ClassId gear tables,
    /// passive class skills, Mount, and Pet (0-alloc).
    /// </summary>
    public static void RecomputeStats(ref ActorProfileData actor, out int derivedMaxHp)
    {
        if (actor.Level < 1) actor.Level = 1;
        int expectedMinSum = 85 + Math.Max(0, actor.Level - 1) * 10;
        if (actor.Strength + actor.Agility + actor.Spirit + actor.Health + actor.Luck < expectedMinSum)
            SyncAttributesToCurrentLevel(ref actor);

        int cls = Math.Clamp((int)actor.ClassId, 0, 4);
        int lv = actor.Level;
        int enh = actor.EnhanceLevel;

        int mountStr = 0, mountAgi = 0, mountSpi = 0, mountHlt = 0;
        int mountHp = 0, mountMp = 0, mountAtkPct = 0, mountDefPct = 0, mountMDefPct = 0, mountHpPct = 0, mountCrit = 0;
        switch (actor.MountKind)
        {
            case (byte)MountCategory.NormalMount:
                bool armoredSteed = actor.MountVariant > 0;
                mountHp = armoredSteed ? 1000 : 700;
                mountMp = armoredSteed ? 1000 : 700;
                if (armoredSteed) { mountStr = 3; mountAgi = 3; mountSpi = 3; mountHlt = 3; }
                break;
            case (byte)MountCategory.Dragon:
                mountHp = 1800; mountMp = 1800;
                mountAtkPct = 12; mountDefPct = 12; mountMDefPct = 12; mountHpPct = 10; mountCrit = 4;
                mountStr = 6; mountAgi = 6; mountSpi = 6; mountHlt = 6;
                break;
            case (byte)MountCategory.ThanThu:
                mountHp = 2600; mountMp = 2600;
                mountAtkPct = 18; mountDefPct = 16; mountMDefPct = 16; mountHpPct = 15; mountCrit = 6;
                mountStr = 10; mountAgi = 10; mountSpi = 10; mountHlt = 10;
                break;
        }

        // Gear tier derived from level progression (1 tier per ~6 levels) + explicit weapon style upgrade
        int eqTier = Math.Max(0, (lv - 1) / 6);
        eqTier = Math.Max(eqTier, Math.Min(12, (int)actor.WeaponStyleId));
        float enhMult = 1f + enh * 0.06f;

        // Jewelry & armor secondary attribute bonuses (+Str/+Agi/+Spi/+Hlt on upgraded gear)
        int gearAttrAdd = eqTier / 2 + enh / 3;
        int effStr = actor.Strength + gearAttrAdd + mountStr;
        int effAgi = actor.Agility + gearAttrAdd + mountAgi;
        int effSpi = actor.Spirit + gearAttrAdd + mountSpi;
        int effHlt = actor.Health + gearAttrAdd + mountHlt;
        int effLuck = actor.Luck;

        // Weapon raw attack + ring attack
        int weaponAtk = (int)MathF.Round((WeaponBaseAttackLv1[cls] + eqTier * WeaponAttackPerTier[cls]) * enhMult);
        int jewelryAtk = eqTier * 8 + enh * 4;
        int petAtk = actor.PetIndex >= 0 ? 25 + eqTier * 4 : 0;

        // Armor piece defenses (Coat + Pants + optional Hat) scaling cleanly from starter cloth (10/8/6) to high tier
        int bodyDef = (int)MathF.Round((10 + eqTier * 12) * enhMult);
        int legDef = (int)MathF.Round((8 + eqTier * 11) * enhMult);
        int hatDef = actor.HatId >= 0 ? (int)MathF.Round((6 + eqTier * 9) * enhMult) : 0;
        int armorTotal = bodyDef + legDef + hatDef;
        int classPct = 100 + ClassGearDefenseMultiplierPct[cls];
        int scaledArmorTotal = armorTotal * classPct / 100;

        // Mage gear emphasizes magic defense; physical classes emphasize physical defense with balanced split
        int gearPhysDef = cls == (int)ClassId.PhapSu ? scaledArmorTotal * 45 / 100 : scaledArmorTotal;
        int gearMagicDef = cls == (int)ClassId.PhapSu ? scaledArmorTotal : scaledArmorTotal * 60 / 100;
        int petDef = actor.PetIndex >= 0 ? 18 + eqTier * 3 : 0;

        int jewelryHp = eqTier * 65 + enh * 40;
        int jewelryMp = eqTier * 45 + enh * 25;
        int petHp = actor.PetIndex >= 0 ? 350 + eqTier * 20 : 0;
        int petMp = actor.PetIndex >= 0 ? 300 + eqTier * 15 : 0;

        // Derived MaxHp (Health * class multiplier + Skill 5 DauSi passive + Mount + Gear + Pet)
        int hpMultPerHlt = cls switch
        {
            0 => 75, // KiemKhach
            1 => 70, // ChienBinh
            2 => 60, // PhapSu
            3 => 80, // DauSi
            _ => 50, // CungThu
        };
        long baseHp = (long)effHlt * hpMultPerHlt;
        if (cls == (int)ClassId.DauSi && actor.SkillLv5 > 0)
        {
            int sk5Pct = 10 + (actor.SkillLv5 - 1) * 5;
            baseHp += baseHp * sk5Pct / 100;
        }
        baseHp += baseHp * mountHpPct / 100;
        baseHp += jewelryHp + mountHp + petHp;
        derivedMaxHp = (int)Math.Clamp(baseHp, 100L, int.MaxValue);

        // Derived MaxMp (Spirit * class multiplier + Mount + Gear + Pet)
        int mpMultPerSpi = cls == (int)ClassId.PhapSu ? 52 : cls == (int)ClassId.CungThu ? 16 : 20;
        long baseMp = (long)effSpi * mpMultPerSpi + jewelryMp + mountMp + petMp;
        actor.MaxMp = (int)Math.Clamp(baseMp, 50L, int.MaxValue);
        if (actor.CurrentMp > actor.MaxMp || actor.CurrentMp <= 0)
            actor.CurrentMp = actor.MaxMp;

        // Derived Attack
        int statAtk = cls switch
        {
            2 => effSpi * 2,                 // PhapSu: Spi * 2
            4 => (int)(effAgi * 2.2f),       // CungThu: Agi * 2.2
            _ => effStr,                     // KiemKhach / ChienBinh / DauSi: Str
        };
        int atk = statAtk + weaponAtk + jewelryAtk + petAtk;
        if (cls == (int)ClassId.ChienBinh && actor.SkillLv5 > 0)
            atk += atk * (5 + (actor.SkillLv5 - 1) * 3) / 100;
        if (mountAtkPct > 0)
            atk += atk * mountAtkPct / 100;
        actor.Attack = atk;

        // Derived Physical & Magic Defense
        int def = effAgi + gearPhysDef + petDef;
        if (mountDefPct > 0) def += def * mountDefPct / 100;
        actor.Defense = def;

        int mdef = effAgi + gearMagicDef + petDef / 2;
        if (mountMDefPct > 0) mdef += mdef * mountMDefPct / 100;
        actor.MagicDefense = mdef;

        // Crit, BaoKich, ArmorPierce, Dodge
        float baseCrit = cls == (int)ClassId.CungThu
            ? (effLuck / 15f) + 5f + (actor.SkillLv5 > 0 ? 5f + (actor.SkillLv5 - 1) * 2f : 0f)
            : effLuck / 20f;
        float gearCrit = eqTier * 0.6f + enh * 0.35f + (actor.PetIndex >= 0 ? 2f : 0f) + mountCrit;
        actor.CritChancePct = MathF.Min(60f, baseCrit + gearCrit);

        actor.BaoKichChancePct = MathF.Min(45f, 2f + eqTier * 0.5f + enh * 0.45f);

        float classPierce = cls == (int)ClassId.KiemKhach && actor.SkillLv4 > 0 ? 4f + (actor.SkillLv4 - 1) * 2f : 0f;
        actor.ArmorPiercePct = MathF.Min(50f, 3f + eqTier * 0.6f + enh * 0.45f + classPierce);

        float classDodge = cls == (int)ClassId.CungThu ? MathF.Min(25f, effAgi * 0.14f) : 0f;
        actor.DodgeChancePct = MathF.Min(45f, classDodge + eqTier * 0.4f + enh * 0.2f + (actor.MountKind != 0 ? 2.5f : 0f));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort ClampAddUShort(ushort value, int add)
        => (ushort)Math.Clamp(value + add, 0, ushort.MaxValue);
}
