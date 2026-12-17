using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Actors;

/// <summary>
/// Boot-built, data-driven visual progression pools derived strictly from
/// <c>parts_index.json</c>, <c>skins.json</c>, <c>weapons.json</c>, <c>mounts.json</c>, and <c>pets.json</c>.
/// Zero hardcoded sprite/part IDs; O(1) 0-alloc lookups during simulation ticks.
/// </summary>
public sealed class ActorGearTierTable
{
    public const int TierCount = 6; // 0:Lv1-9, 1:Lv10-19, 2:Lv20-29, 3:Lv30-44, 4:Lv45-64, 5:Lv65+

    // [slot (0=Leg,1=Body,2=Head,3=Hat)][gender (1=Male,2=Female)][tier (0..5)] -> sorted valid IDs
    public readonly short[][][][] PartPoolsBySlotGenderTier;

    // [gender (1=Male,2=Female)] -> coat/flag skins (Tier 4) and phi_phong/rare skins (Tier 5)
    public readonly short[][] Tier4SkinsByGender;
    public readonly short[][] Tier5SkinsByGender;

    // Mount pools (indices into AllMounts)
    public readonly sbyte HorseMountIndex;
    public readonly sbyte[] CombatGroundMounts;
    public readonly sbyte[] FlyingMounts;
    public readonly int DragonCount;
    public readonly int ThanThuCount;

    // Pet pools (indices into AllPets)
    public readonly sbyte[] Tier1Pets; // Lv 30-44
    public readonly sbyte[] Tier2Pets; // Lv 45-64
    public readonly sbyte[] Tier3Pets; // Lv 65+

    private ActorGearTierTable(
        short[][][][] partPools,
        short[][] t4Skins,
        short[][] t5Skins,
        sbyte horseIdx,
        sbyte[] combatGroundMounts,
        sbyte[] flyingMounts,
        int dragonCount,
        int thanThuCount,
        sbyte[] t1Pets,
        sbyte[] t2Pets,
        sbyte[] t3Pets)
    {
        PartPoolsBySlotGenderTier = partPools;
        Tier4SkinsByGender = t4Skins;
        Tier5SkinsByGender = t5Skins;
        HorseMountIndex = horseIdx;
        CombatGroundMounts = combatGroundMounts;
        FlyingMounts = flyingMounts;
        DragonCount = dragonCount;
        ThanThuCount = thanThuCount;
        Tier1Pets = t1Pets;
        Tier2Pets = t2Pets;
        Tier3Pets = t3Pets;
    }

    public static ActorGearTierTable Build(RealmMasterCatalog catalog)
    {
        var partPools = new short[RealmMasterCatalog.PartSlotCount][][][];
        for (int s = 0; s < RealmMasterCatalog.PartSlotCount; s++)
        {
            partPools[s] = new short[RealmMasterCatalog.GenderCount][][];
            for (int g = 0; g < RealmMasterCatalog.GenderCount; g++)
            {
                int[] allowed = catalog.GetPartIdsForGender((CharacterPartSlot)s, (CharacterGender)g);
                var sorted = new short[allowed.Length];
                for (int i = 0; i < allowed.Length; i++) sorted[i] = (short)allowed[i];
                Array.Sort(sorted);

                partPools[s][g] = new short[TierCount][];
                for (int t = 0; t < TierCount; t++)
                {
                    partPools[s][g][t] = SliceTier(sorted, t, TierCount);
                }
            }
        }

        // Skins grouped by category & gender
        var t4Skins = new short[RealmMasterCatalog.GenderCount][];
        var t5Skins = new short[RealmMasterCatalog.GenderCount][];
        for (int g = 0; g < RealmMasterCatalog.GenderCount; g++)
        {
            var cg = (CharacterGender)g;
            int[] allowedSkins = catalog.GetSkinIndicesForGender(cg);
            var coatFlag = new List<short>(allowedSkins.Length);
            var rarePhiPhong = new List<short>(allowedSkins.Length);

            for (int i = 0; i < allowedSkins.Length; i++)
            {
                int idx = allowedSkins[i];
                SkinDef? def = catalog.GetSkin(idx);
                if (def == null) continue;
                if (string.Equals(def.Category, "phi_phong", StringComparison.OrdinalIgnoreCase))
                    rarePhiPhong.Add((short)idx);
                else
                    coatFlag.Add((short)idx);
            }
            if (coatFlag.Count == 0 && rarePhiPhong.Count > 0)
                coatFlag.AddRange(rarePhiPhong);
            if (rarePhiPhong.Count == 0 && coatFlag.Count > 0)
                rarePhiPhong.AddRange(coatFlag);

            t4Skins[g] = coatFlag.ToArray();
            t5Skins[g] = rarePhiPhong.ToArray();
        }

        // Mounts classified purely from mounts.json fields
        sbyte horseIdx = -1;
        var combatGround = new List<sbyte>(8);
        var flying = new List<sbyte>(4);
        for (int i = 0; i < catalog.AllMounts.Length; i++)
        {
            MountDef m = catalog.AllMounts[i];
            if (string.Equals(m.MountId, "horse", StringComparison.OrdinalIgnoreCase))
            {
                horseIdx = (sbyte)i;
            }
            else if (m.IsFlying)
            {
                flying.Add((sbyte)i);
            }
            else
            {
                combatGround.Add((sbyte)i);
            }
        }
        if (horseIdx < 0 && catalog.AllMounts.Length > 0)
            horseIdx = 0;
        if (combatGround.Count == 0 && horseIdx >= 0)
            combatGround.Add(horseIdx);
        if (flying.Count == 0 && combatGround.Count > 0)
            flying.AddRange(combatGround);

        // Pets classified purely from pets.json fields (EffectData / MoveType / Name)
        var t1Pets = new List<sbyte>(28);
        var t2Pets = new List<sbyte>(16);
        var t3Pets = new List<sbyte>(12);
        for (int i = 0; i < catalog.AllPets.Length; i++)
        {
            PetDef p = catalog.AllPets[i];
            if (p.EffectData == null)
            {
                t1Pets.Add((sbyte)i);
            }
            else if (p.EffectData.IsFly && p.Name.Contains("Cao", StringComparison.OrdinalIgnoreCase))
            {
                t3Pets.Add((sbyte)i);
            }
            else if (p.EffectData.IsFly && p.MoveType == 1 && !p.Name.Contains("Cấp 1", StringComparison.OrdinalIgnoreCase))
            {
                t3Pets.Add((sbyte)i);
            }
            else
            {
                t2Pets.Add((sbyte)i);
            }
        }
        if (t1Pets.Count == 0)
            for (int i = 0; i < catalog.AllPets.Length; i++) t1Pets.Add((sbyte)i);
        if (t2Pets.Count == 0) t2Pets.AddRange(t1Pets);
        if (t3Pets.Count == 0) t3Pets.AddRange(t2Pets);

        return new ActorGearTierTable(
            partPools,
            t4Skins,
            t5Skins,
            horseIdx,
            combatGround.ToArray(),
            flying.ToArray(),
            catalog.AllDragons.Length,
            catalog.AllThanThus.Length,
            t1Pets.ToArray(),
            t2Pets.ToArray(),
            t3Pets.ToArray());
    }

    private static short[] SliceTier(short[] sorted, int tier, int tierCount)
    {
        if (sorted.Length == 0) return Array.Empty<short>();
        int start = (sorted.Length * tier) / tierCount;
        int end = (sorted.Length * (tier + 1)) / tierCount;
        if (end <= start) end = Math.Min(sorted.Length, start + 1);
        int len = end - start;
        var slice = new short[len];
        Array.Copy(sorted, start, slice, 0, len);
        return slice;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public short PickPart(CharacterPartSlot slot, CharacterGender gender, int tier, uint variantHash)
    {
        int s = (int)slot;
        int g = gender == CharacterGender.Female ? (int)CharacterGender.Female : (int)CharacterGender.Male;
        int t = Math.Clamp(tier, 0, TierCount - 1);
        short[] pool = PartPoolsBySlotGenderTier[s][g][t];
        if (pool.Length == 0) return -1;
        return pool[variantHash % (uint)pool.Length];
    }
}

/// <summary>
/// 0-alloc O(1) gender rules:
/// deterministic 50/50 gender roll, strict <c>parts_index.json</c> + <c>skins.json</c> gender locking,
/// and counterpart part/skin conversion on gender switch.
/// </summary>
public static class GenderGearResolver
{
    /// <summary>
    /// Deterministic 50/50 gender roll from <c>(MatchSeed, TickNumber, EntitySerial)</c>
    /// using Murmur3/SplitMix32 avalanche mixing (0-alloc, no <c>Random.Shared</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CharacterGender RollDeterministicGender(int matchSeed, long tickNumber, int entitySerial)
    {
        uint h = DeterministicMix(matchSeed, tickNumber, entitySerial);
        // Use a well-mixed upper bit for balanced 50/50 distribution across sequential serials
        return ((h >> 17) & 1u) == 0u ? CharacterGender.Male : CharacterGender.Female;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CitizenGender ToCitizenGender(byte actorGender)
        => actorGender == (byte)CharacterGender.Female ? CitizenGender.Female : CitizenGender.Male;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte FromCitizenGender(CitizenGender citizenGender)
        => citizenGender == CitizenGender.Female ? (byte)CharacterGender.Female : (byte)CharacterGender.Male;

    /// <summary>
    /// Applies class Lv1 defaults strictly filtered by <paramref name="gender"/>.
    /// </summary>
    public static void ApplyClassDefaults(
        RealmMasterCatalog? catalog,
        ref ActorProfileData actor,
        ClassId classId,
        CharacterGender gender)
    {
        CharacterGender resolved = gender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;
        bool isFemale = resolved == CharacterGender.Female;

        actor.ClassId = (byte)classId;
        actor.Gender = (byte)resolved;
        actor.HatId = -1;
        actor.SkinIndex = -1;
        actor.EnhanceLevel = 0;
        actor.MountIndex = -1;
        actor.MountKind = (byte)MountCategory.None;
        actor.MountVariant = 0;
        actor.PetIndex = -1;

        if (catalog == null || !catalog.IsLoaded)
        {
            short fallbackId = (short)(isFemale ? 3 : 2);
            actor.HeadId = fallbackId;
            actor.BodyId = fallbackId;
            actor.LegId = fallbackId;
            actor.WeaponStyleId = 0;
            actor.WeaponColorIdx = 0;
            return;
        }

        CharacterClassDef def = catalog.GetClassDef((int)classId);
        ClassDefaults defaults = isFemale ? def.DefaultFemale : def.DefaultMale;
        int fb = isFemale ? 1 : 0;

        actor.HeadId = (short)(catalog.IsPartAllowedForGender(CharacterPartSlot.Head, defaults.HeadId, resolved)
            ? defaults.HeadId
            : catalog.ResolveCounterpartPartId(CharacterPartSlot.Head, defaults.HeadId, resolved, fb));
        actor.BodyId = (short)(catalog.IsPartAllowedForGender(CharacterPartSlot.Body, defaults.BodyId, resolved)
            ? defaults.BodyId
            : catalog.ResolveCounterpartPartId(CharacterPartSlot.Body, defaults.BodyId, resolved, fb));
        actor.LegId = (short)(catalog.IsPartAllowedForGender(CharacterPartSlot.Leg, defaults.LegId, resolved)
            ? defaults.LegId
            : catalog.ResolveCounterpartPartId(CharacterPartSlot.Leg, defaults.LegId, resolved, fb));
        actor.HatId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Hat, actor.HatId, resolved, -1);
        actor.SkinIndex = (short)catalog.ResolveCounterpartSkinIndex(actor.SkinIndex, resolved);
        actor.WeaponStyleId = (byte)Math.Clamp(def.DefaultWeaponStyle, 0, 255);
        actor.WeaponColorIdx = ResolveWeaponColorIndex(catalog, actor.ClassId, actor.WeaponStyleId, actor.EnhanceLevel);
    }

    /// <summary>
    /// Switches actor gender and converts all equipped parts &amp; skin via <c>parts_index.json</c> counterparts
    /// with fallback to <c>DefaultMale</c>/<c>DefaultFemale</c>.
    /// </summary>
    public static void SetGender(RealmMasterCatalog? catalog, ref ActorProfileData actor, CharacterGender targetGender)
    {
        CharacterGender resolved = targetGender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;
        bool isFemale = resolved == CharacterGender.Female;
        actor.Gender = (byte)resolved;

        if (catalog == null || !catalog.IsLoaded)
            return;

        CharacterClassDef def = catalog.GetClassDef(actor.ClassId);
        ClassDefaults defaults = isFemale ? def.DefaultFemale : def.DefaultMale;

        actor.HeadId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Head, actor.HeadId, resolved, defaults.HeadId);
        actor.HatId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Hat, actor.HatId, resolved, -1);
        actor.BodyId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Body, actor.BodyId, resolved, defaults.BodyId);
        actor.LegId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Leg, actor.LegId, resolved, defaults.LegId);
        actor.SkinIndex = (short)catalog.ResolveCounterpartSkinIndex(actor.SkinIndex, resolved);
    }

    public static bool TrySetPart(RealmMasterCatalog? catalog, ref ActorProfileData actor, CharacterPartSlot slot, short partId)
    {
        CharacterGender gender = actor.GenderEnum;
        if (catalog != null && catalog.IsLoaded && !catalog.IsPartAllowedForGender(slot, partId, gender))
            return false;

        switch (slot)
        {
            case CharacterPartSlot.Head: actor.HeadId = partId; return true;
            case CharacterPartSlot.Hat: actor.HatId = partId; return true;
            case CharacterPartSlot.Body: actor.BodyId = partId; return true;
            case CharacterPartSlot.Leg: actor.LegId = partId; return true;
            default: return false;
        }
    }

    public static bool TrySetSkin(RealmMasterCatalog? catalog, ref ActorProfileData actor, short skinIndex)
    {
        if (skinIndex < 0)
        {
            actor.SkinIndex = -1;
            return true;
        }
        CharacterGender gender = actor.GenderEnum;
        if (catalog != null && catalog.IsLoaded && !catalog.IsSkinAllowedForGender(skinIndex, gender))
            return false;

        actor.SkinIndex = skinIndex;
        return true;
    }

    public static void ValidateAndSanitizeActorGear(RealmMasterCatalog? catalog, ref ActorProfileData actor)
    {
        if (catalog == null || !catalog.IsLoaded) return;
        CharacterGender g = actor.GenderEnum;
        CharacterClassDef def = catalog.GetClassDef(actor.ClassId);
        ClassDefaults defaults = g == CharacterGender.Female ? def.DefaultFemale : def.DefaultMale;

        if (!catalog.IsPartAllowedForGender(CharacterPartSlot.Head, actor.HeadId, g))
            actor.HeadId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Head, actor.HeadId, g, defaults.HeadId);
        if (!catalog.IsPartAllowedForGender(CharacterPartSlot.Body, actor.BodyId, g))
            actor.BodyId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Body, actor.BodyId, g, defaults.BodyId);
        if (!catalog.IsPartAllowedForGender(CharacterPartSlot.Leg, actor.LegId, g))
            actor.LegId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Leg, actor.LegId, g, defaults.LegId);
        if (!catalog.IsPartAllowedForGender(CharacterPartSlot.Hat, actor.HatId, g))
            actor.HatId = (short)catalog.ResolveCounterpartPartId(CharacterPartSlot.Hat, actor.HatId, g, -1);
        if (!catalog.IsSkinAllowedForGender(actor.SkinIndex, g))
            actor.SkinIndex = (short)catalog.ResolveCounterpartSkinIndex(actor.SkinIndex, g);
    }

    /// <summary>Resolves weapon color sheet index from enhance level.</summary>
    public static byte ResolveWeaponColorIndex(RealmMasterCatalog? catalog, byte classId, byte weaponStyleId, byte enhanceLevel)
    {
        int raw = enhanceLevel switch
        {
            <= 1 => 0,
            2 or 3 => 1,
            4 or 5 => 2,
            6 or 7 => 3,
            8 or 9 => 4,
            10 or 11 => 5,
            _ => 6
        };
        if (catalog == null || !catalog.IsLoaded)
            return (byte)raw;

        WeaponStyleDef? weapon = catalog.GetWeapon(classId, weaponStyleId);
        if (weapon == null || weapon.ColorFiles.Count <= 1)
            return 0;
        return (byte)Math.Clamp(raw, 0, weapon.ColorFiles.Count - 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint DeterministicMix(int seed, long a, int b)
    {
        unchecked
        {
            uint x = (uint)seed * 0x9E3779B1u + 0x85EBCA77u;
            x ^= (uint)a * 0xC2B2AE3Du;
            x ^= (uint)(a >> 32) * 0x27D4EB2Fu;
            x ^= (uint)b * 0x165667B1u;
            x ^= x >> 16;
            x *= 0x7FEB352Du;
            x ^= x >> 15;
            x *= 0x846CA68Bu;
            x ^= x >> 16;
            return x;
        }
    }
}
