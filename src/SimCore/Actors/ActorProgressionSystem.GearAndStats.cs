using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Actors;

public static partial class ActorProgressionSystem
{
    /// <summary>Maps any RTS unit archetype in <see cref="UnitStore"/> to the closest of the 5 elemental classes.</summary>
    public static ClassId ResolveClassForUnit(RwUnitDef? def, MovementType moveType, int matchSeed, int slot)
    {
        if (def != null && !string.IsNullOrEmpty(def.Core.Name))
        {
            string name = def.Core.Name;
            if (ContainsOrdinalIgnoreCase(name, "cleric") ||
                ContainsOrdinalIgnoreCase(name, "druid") ||
                ContainsOrdinalIgnoreCase(name, "shaman") ||
                ContainsOrdinalIgnoreCase(name, "mage") ||
                ContainsOrdinalIgnoreCase(name, "priest") ||
                ContainsOrdinalIgnoreCase(name, "solaris") ||
                ContainsOrdinalIgnoreCase(name, "runesmith"))
                return ClassId.PhapSu;

            if (ContainsOrdinalIgnoreCase(name, "arbalest") ||
                ContainsOrdinalIgnoreCase(name, "longbow") ||
                ContainsOrdinalIgnoreCase(name, "slinger") ||
                ContainsOrdinalIgnoreCase(name, "spitter") ||
                ContainsOrdinalIgnoreCase(name, "mortar") ||
                ContainsOrdinalIgnoreCase(name, "catapult") ||
                ContainsOrdinalIgnoreCase(name, "skyclipper") ||
                ContainsOrdinalIgnoreCase(name, "galleon") ||
                ContainsOrdinalIgnoreCase(name, "frigate") ||
                ContainsOrdinalIgnoreCase(name, "balloon") ||
                ContainsOrdinalIgnoreCase(name, "carrier") ||
                ContainsOrdinalIgnoreCase(name, "rail"))
                return ClassId.CungThu;

            if (ContainsOrdinalIgnoreCase(name, "ironbreaker") ||
                ContainsOrdinalIgnoreCase(name, "paladin") ||
                ContainsOrdinalIgnoreCase(name, "titan") ||
                ContainsOrdinalIgnoreCase(name, "crag") ||
                ContainsOrdinalIgnoreCase(name, "bear") ||
                ContainsOrdinalIgnoreCase(name, "ox") ||
                ContainsOrdinalIgnoreCase(name, "gatherer") ||
                ContainsOrdinalIgnoreCase(name, "steamwagon") ||
                ContainsOrdinalIgnoreCase(name, "barge") ||
                ContainsOrdinalIgnoreCase(name, "monitor"))
                return ClassId.DauSi;

            if (ContainsOrdinalIgnoreCase(name, "knight") ||
                ContainsOrdinalIgnoreCase(name, "lancer") ||
                ContainsOrdinalIgnoreCase(name, "spear") ||
                ContainsOrdinalIgnoreCase(name, "wolfrider") ||
                ContainsOrdinalIgnoreCase(name, "wyrm") ||
                ContainsOrdinalIgnoreCase(name, "sovereign"))
                return ClassId.ChienBinh;

            if (ContainsOrdinalIgnoreCase(name, "scout") ||
                ContainsOrdinalIgnoreCase(name, "stalker") ||
                ContainsOrdinalIgnoreCase(name, "imp") ||
                ContainsOrdinalIgnoreCase(name, "wolf") ||
                ContainsOrdinalIgnoreCase(name, "hawk"))
                return ClassId.KiemKhach;

            if (def.Attack.CanAttack && def.Attack.MaxAttackRange >= 120f)
                return ClassId.CungThu;
            if (def.Core.MaxHp >= 500f)
                return ClassId.DauSi;
        }

        if (moveType == MovementType.Air) return ClassId.CungThu;
        uint h = GenderGearResolver.DeterministicMix(matchSeed, slot, (int)moveType + 31);
        return (ClassId)(h % 5u);
    }

    /// <summary>
    /// Computes visual progression tier (0..5) from actor level and role:
    /// 0: Lv 1-9 | 1: Lv 10-19 | 2: Lv 20-29 | 3: Lv 30-44 | 4: Lv 45-64 | 5: Lv 65+ (or Hero Commander Lv 50+).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ComputeGearTierForLevel(byte level, bool isCommanderOrSeniorOfficer)
    {
        if (level >= 65 || (isCommanderOrSeniorOfficer && level >= 50)) return 5;
        if (level >= 45) return 4;
        if (level >= 30) return 3;
        if (level >= 20) return 2;
        if (level >= 10) return 1;
        return 0;
    }

    /// <summary>
    /// Automatically upgrades Head/Body/Leg/Hat/Skin, WeaponStyle+EnhanceLevel, Mount (Horse/Combat/Flying/Dragon/ThanThu),
    /// and Pet according to Level, RTS role, and Gender — strictly respecting <c>parts_index.json</c> + <c>skins.json</c>
    /// gender locks and <see cref="ActorProfileFlags.ManualGearLock"/> (0-alloc).
    /// </summary>
    public static void ApplyEquipmentProgressionForLevel(
        RealmMasterCatalog? catalog,
        ActorGearTierTable? tiers,
        ref ActorProfileData actor,
        int entityVariantSeed,
        bool isCitizen)
    {
        if (actor.Enabled == 0 || actor.ManualGearLock)
            return;

        CharacterGender gender = actor.GenderEnum;
        bool isCommander = (actor.Flags & (byte)ActorProfileFlags.IsCommander) != 0;
        bool isOfficer = (actor.Flags & (byte)ActorProfileFlags.IsOfficer) != 0;
        int tier = ComputeGearTierForLevel(actor.Level, isCommander || (isOfficer && actor.Level >= 55));

        uint h0 = GenderGearResolver.DeterministicMix(entityVariantSeed, actor.ClassId, tier * 13 + 5);
        uint h1 = GenderGearResolver.DeterministicMix(entityVariantSeed, tier * 29 + 7, actor.Gender);

        // 1. Enhance level milestones: 0 -> 3 -> 6 -> 9 (aura!) -> 12 -> 15
        actor.EnhanceLevel = tier switch
        {
            0 => 0,
            1 => 3,
            2 => 6,
            3 => 9,
            4 => 12,
            _ => 15
        };

        if (catalog == null || !catalog.IsLoaded || tiers == null)
        {
            actor.WeaponColorIdx = GenderGearResolver.ResolveWeaponColorIndex(null, actor.ClassId, actor.WeaponStyleId, actor.EnhanceLevel);
            return;
        }

        // 2. Head / Body / Leg / Hat / Skin (100% gender-locked via catalog + tier pools)
        if (tier == 0)
        {
            CharacterClassDef cDef = catalog.GetClassDef(actor.ClassId);
            ClassDefaults def = gender == CharacterGender.Female ? cDef.DefaultFemale : cDef.DefaultMale;
            actor.HeadId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Head, def.HeadId, gender, def.HeadId);
            actor.BodyId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Body, def.BodyId, gender, def.BodyId);
            actor.LegId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Leg, def.LegId, gender, def.LegId);
            actor.HatId = -1;
            actor.SkinIndex = -1;
        }
        else
        {
            short head = tiers.PickPart(CharacterPartSlot.Head, gender, tier, h0);
            // Coordinate Body & Leg from matching tier index when both pools are aligned
            short body = tiers.PickPart(CharacterPartSlot.Body, gender, tier, h1);
            short leg = tiers.PickPart(CharacterPartSlot.Leg, gender, tier, h1);
            short hat = tiers.PickPart(CharacterPartSlot.Hat, gender, tier, h0 ^ 0x5Au);

            if (head >= 0 && catalog.IsPartAllowedForGender(CharacterPartSlot.Head, head, gender))
                actor.HeadId = head;
            if (body >= 0 && catalog.IsPartAllowedForGender(CharacterPartSlot.Body, body, gender))
                actor.BodyId = body;
            if (leg >= 0 && catalog.IsPartAllowedForGender(CharacterPartSlot.Leg, leg, gender))
                actor.LegId = leg;
            actor.HatId = hat >= 0 && catalog.IsPartAllowedForGender(CharacterPartSlot.Hat, hat, gender) ? hat : (short)-1;

            int gIdx = (int)gender;
            if (tier == 4)
            {
                short[] pool = tiers.Tier4SkinsByGender[gIdx];
                actor.SkinIndex = pool.Length > 0 ? pool[h0 % (uint)pool.Length] : (short)-1;
            }
            else if (tier >= 5)
            {
                short[] pool = tiers.Tier5SkinsByGender[gIdx];
                actor.SkinIndex = pool.Length > 0 ? pool[h0 % (uint)pool.Length] : (short)-1;
            }
            else
            {
                actor.SkinIndex = -1;
            }
        }

        // 3. Weapon style progression from class's real weapons.json entries
        if ((uint)actor.ClassId < (uint)catalog.WeaponsByClass.Length)
        {
            WeaponStyleDef[] classWeapons = catalog.WeaponsByClass[actor.ClassId];
            if (classWeapons.Length > 0)
            {
                int wIdx = tier == 0
                    ? 0
                    : Math.Clamp((classWeapons.Length - 1) * tier / (ActorGearTierTable.TierCount - 1), 0, classWeapons.Length - 1);
                actor.WeaponStyleId = (byte)Math.Clamp(classWeapons[wIdx].StyleId, 0, 255);
            }
        }
        actor.WeaponColorIdx = GenderGearResolver.ResolveWeaponColorIndex(catalog, actor.ClassId, actor.WeaponStyleId, actor.EnhanceLevel);

        // 4. Mount progression: Lv1-19 on foot -> Lv20-29 horse -> Lv30-44 combat mount -> Lv45-64 elite mount -> Lv65+ flying/Dragon/ThanThu
        ApplyMountProgression(catalog, tiers, ref actor, tier, h0, h1, isCitizen, isCommander || isOfficer);

        // 5. Pet progression: Lv1-29 none -> Lv30-44 Tier1 -> Lv45-64 Tier2 -> Lv65+ Tier3 rare pet
        ApplyPetProgression(tiers, ref actor, tier, h1);

        // Final invariant guard: never leave an out-of-gender part or skin equipped
        GenderGearResolver.ValidateAndSanitizeActorGear(catalog, ref actor);
    }

    private static void ApplyMountProgression(
        RealmMasterCatalog catalog,
        ActorGearTierTable tiers,
        ref ActorProfileData actor,
        int tier,
        uint h0,
        uint h1,
        bool isCitizen,
        bool isLeader)
    {
        if (tier < 2)
        {
            actor.MountKind = (byte)MountCategory.None;
            actor.MountIndex = -1;
            actor.MountVariant = 0;
            return;
        }

        if (tier == 2)
        {
            actor.MountKind = (byte)MountCategory.NormalMount;
            actor.MountIndex = tiers.HorseMountIndex;
            MountDef? m = catalog.GetMount(actor.MountIndex);
            actor.MountVariant = m != null && m.ImageFiles.Count > 1 ? (byte)(h1 % (uint)m.ImageFiles.Count) : (byte)0;
            return;
        }

        if (tier == 3)
        {
            actor.MountKind = (byte)MountCategory.NormalMount;
            actor.MountIndex = tiers.CombatGroundMounts.Length > 0
                ? tiers.CombatGroundMounts[h0 % (uint)tiers.CombatGroundMounts.Length]
                : tiers.HorseMountIndex;
            MountDef? m = catalog.GetMount(actor.MountIndex);
            actor.MountVariant = m != null && m.ImageFiles.Count > 1 ? (byte)(h1 % (uint)m.ImageFiles.Count) : (byte)0;
            return;
        }

        if (tier == 4)
        {
            actor.MountKind = (byte)MountCategory.NormalMount;
            bool useEarlyFly = (isLeader || (h0 & 3u) == 0u) && tiers.FlyingMounts.Length > 0;
            if (useEarlyFly)
            {
                actor.MountIndex = tiers.FlyingMounts[h1 % (uint)tiers.FlyingMounts.Length];
            }
            else
            {
                actor.MountIndex = tiers.CombatGroundMounts.Length > 0
                    ? tiers.CombatGroundMounts[h1 % (uint)tiers.CombatGroundMounts.Length]
                    : tiers.HorseMountIndex;
            }
            MountDef? m = catalog.GetMount(actor.MountIndex);
            actor.MountVariant = m != null && m.ImageFiles.Count > 1 ? (byte)(h0 % (uint)m.ImageFiles.Count) : (byte)0;
            return;
        }

        // Tier 5 (Lv 65+ / Legend / High Commander): Flying Phoenix/Crane, Dragon, or ThanThu
        uint roll = h0 % 6u;
        if (roll == 0 && tiers.DragonCount > 0 && (!isCitizen || actor.Level >= 80))
        {
            actor.MountKind = (byte)MountCategory.Dragon;
            actor.MountIndex = (sbyte)(h1 % (uint)tiers.DragonCount);
            DragonDef? d = catalog.GetDragon(actor.MountIndex);
            int variants = d != null ? 1 + d.AltVariantFiles.Count : 1;
            actor.MountVariant = (byte)(h1 % (uint)Math.Max(1, variants));
        }
        else if ((roll is 1 or 2) && tiers.ThanThuCount > 0)
        {
            actor.MountKind = (byte)MountCategory.ThanThu;
            actor.MountIndex = (sbyte)(h1 % (uint)tiers.ThanThuCount);
            actor.MountVariant = 0;
        }
        else
        {
            actor.MountKind = (byte)MountCategory.NormalMount;
            actor.MountIndex = tiers.FlyingMounts.Length > 0
                ? tiers.FlyingMounts[h1 % (uint)tiers.FlyingMounts.Length]
                : tiers.HorseMountIndex;
            MountDef? m = catalog.GetMount(actor.MountIndex);
            actor.MountVariant = m != null && m.ImageFiles.Count > 1 ? (byte)(h0 % (uint)m.ImageFiles.Count) : (byte)0;
        }
    }

    private static void ApplyPetProgression(ActorGearTierTable tiers, ref ActorProfileData actor, int tier, uint h1)
    {
        if (tier < 3)
        {
            actor.PetIndex = -1;
            return;
        }

        sbyte[] pool = tier switch
        {
            3 => tiers.Tier1Pets,
            4 => tiers.Tier2Pets,
            _ => tiers.Tier3Pets
        };
        actor.PetIndex = pool.Length > 0 ? pool[h1 % (uint)pool.Length] : (sbyte)-1;
    }

    /// <summary>
    /// Computes exact mount movement speed: <c>80 + SpeedBonus * 20 px/s</c> (walk=80, mounts=120..180).
    /// </summary>
    public static float ComputeMountMoveSpeed(RealmMasterCatalog? catalog, in ActorProfileData actor)
    {
        if (actor.MountKind == (byte)MountCategory.None || actor.MountIndex < 0)
            return DefaultBaseWalkSpeedPxPerSec;

        if (actor.MountKind == (byte)MountCategory.Dragon)
            return DefaultBaseWalkSpeedPxPerSec + 5f * MountSpeedBonusPxPerLevel; // 180 px/s
        if (actor.MountKind == (byte)MountCategory.ThanThu)
            return DefaultBaseWalkSpeedPxPerSec + 5f * MountSpeedBonusPxPerLevel; // 180 px/s

        MountDef? m = catalog?.GetMount(actor.MountIndex);
        int speedBonus = m?.SpeedBonus ?? 2;
        return DefaultBaseWalkSpeedPxPerSec + speedBonus * MountSpeedBonusPxPerLevel;
    }
}
