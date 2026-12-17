using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Actors;

/// <summary>
/// Zero-allocation actor progression system (Lv 1 -&gt; Lv 150):
/// role-to-class mapping, deterministic XP curve, auto-unlock &amp; auto-allocate skills
/// against <c>skills.json</c> <c>RequiredLevelsByLevel</c>, and automatic gear/weapon/mount/pet upgrades.
/// </summary>
public static partial class ActorProgressionSystem
{
    public const float DefaultBaseWalkSpeedPxPerSec = ActorMotionSystem.DefaultBaseWalkSpeedPxPerSec;
    public const float MountSpeedBonusPxPerLevel = ActorMotionSystem.MountSpeedBonusPxPerLevel;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ComputeExpToNext(byte level)
    {
        uint lv = level < 1 ? 1u : level;
        return 80u + lv * lv * 28u;
    }

    /// <summary>Maps a VisualCitizen's current job or highest innate Potential[6] to one of the 5 Ngu Hanh classes.</summary>
    public static ClassId ResolveClassForCitizen(in VisualCitizenSlot citizen, int matchSeed, int entitySerial)
    {
        CitizenJobKind job = citizen.JobId != CitizenJobKind.None
            ? citizen.JobId
            : citizen.GetHighestPotentialJob();
        uint h = GenderGearResolver.DeterministicMix(matchSeed, entitySerial, (int)job + 11);

        return job switch
        {
            CitizenJobKind.FarmerGatherer or CitizenJobKind.BuilderForester
                => (h & 1u) == 0u ? ClassId.ChienBinh : ClassId.DauSi,
            CitizenJobKind.MilitiaSoldier
                => (h & 1u) == 0u ? ClassId.KiemKhach : ClassId.ChienBinh,
            CitizenJobKind.HealerMage => ClassId.PhapSu,
            CitizenJobKind.MerchantCaravan => ClassId.CungThu,
            CitizenJobKind.BlacksmithCrafter => ClassId.DauSi,
            _ => (ClassId)(h % 5u)
        };
    }

    /// <summary>Maps hero commanders (Vaelen/Lyra/Mira) and field officers to elemental classes.</summary>
    public static ClassId ResolveClassForCommander(CommanderArchetype archetype, int matchSeed, int entitySerial)
    {
        return archetype switch
        {
            CommanderArchetype.Vaelen => ClassId.KiemKhach,
            CommanderArchetype.Lyra => ClassId.PhapSu,
            CommanderArchetype.Mira => ClassId.CungThu,
            _ => (ClassId)(GenderGearResolver.DeterministicMix(matchSeed, entitySerial, 73) % 5u)
        };
    }

    /// <summary>
    /// Initializes a newborn or novice <see cref="VisualCitizenSlot"/> at Lv 1 with deterministic gender,
    /// class, Lv 1 gender-locked gear, and basic Lv 1 skill.
    /// </summary>
    public static void InitNewbornOrNovice(
        ActorProfileStore? store,
        ref VisualCitizenSlot citizen,
        int citizenIdx,
        int matchSeed,
        long tickNumber,
        bool rollRandomGender = false)
    {
        CharacterGender gender;
        if (rollRandomGender)
        {
            gender = GenderGearResolver.RollDeterministicGender(matchSeed, tickNumber, citizenIdx + 1);
            citizen.Gender = GenderGearResolver.ToCitizenGender((byte)gender);
        }
        else
        {
            gender = (CharacterGender)GenderGearResolver.FromCitizenGender(citizen.Gender);
        }

        ClassId cls = ResolveClassForCitizen(in citizen, matchSeed, citizenIdx);
        RealmMasterCatalog? catalog = store?.Catalog;
        ActorGearTierTable? tiers = store?.GearTiers;

        ref ActorProfileData actor = ref citizen.Profile;
        actor = default;
        actor.Enabled = 1;
        actor.Level = 1;
        actor.Exp = 0;
        actor.ExpToNext = ComputeExpToNext(1);
        actor.ClanSkillId = ActorProfileData.NoClanSkill;
        actor.ClanSkillLv = 0;
        actor.UnspentSkillPts = 1;
        actor.Flags = (byte)ActorProfileFlags.IsCitizen;

        int variantSeed = unchecked((int)GenderGearResolver.DeterministicMix(matchSeed, tickNumber, citizenIdx + 101));
        GenderGearResolver.ApplyClassDefaults(catalog, ref actor, cls, gender);
        InitDefaultAttributes(ref actor);
        AutoAllocateSkills(catalog, ref actor, variantSeed);
        ApplyEquipmentProgressionForLevel(catalog, tiers, ref actor, variantSeed, isCitizen: true);
        RecomputeStats(ref actor, out _);
        actor.CurrentMp = actor.MaxMp;
    }

    /// <summary>
    /// Initializes a military <see cref="UnitStore"/> slot with gender, class, level (by tier/price),
    /// auto-allocated skills, and tier-appropriate gender-locked gear.
    /// </summary>
    public static void InitUnit(
        ActorProfileStore store,
        UnitStore units,
        int unitSlot,
        RwUnitDef? def,
        int matchSeed,
        long tickNumber,
        byte overrideStartLevel = 0)
    {
        if ((uint)unitSlot >= UnitStore.Capacity) return;
        if ((units.Flags[unitSlot] & UnitFlags.Building) != 0)
        {
            store.UnitProfiles[unitSlot] = default;
            return;
        }

        int entitySalt = (units.ActiveCount + 1) * 73 + units.TeamId[unitSlot] * 19 + units.TypeId[unitSlot];
        uint h = GenderGearResolver.DeterministicMix(matchSeed, tickNumber, entitySalt);
        CharacterGender gender = GenderGearResolver.RollDeterministicGender(matchSeed, tickNumber, entitySalt);
        ClassId cls = ResolveClassForUnit(def, units.MoveType[unitSlot], matchSeed, entitySalt);

        byte startLv = overrideStartLevel;
        if (startLv == 0)
        {
            float price = def?.Core.Price ?? 250f;
            if (def?.Core.IsExperimental == true || price >= 1200f)
                startLv = (byte)(20 + (h % 11u)); // 20..30
            else if (price >= 450f)
                startLv = (byte)(10 + (h % 9u));  // 10..18
            else
                startLv = (byte)(1 + (h % 5u));   // 1..5
        }
        startLv = Math.Clamp(startLv, (byte)1, ActorProfileData.MaxLevel);

        ref ActorProfileData actor = ref store.UnitProfiles[unitSlot];
        actor = default;
        actor.Enabled = 1;
        actor.Level = startLv;
        actor.Exp = 0;
        actor.ExpToNext = ComputeExpToNext(startLv);
        actor.ClanSkillId = ActorProfileData.NoClanSkill;
        actor.ClanSkillLv = 0;
        actor.UnspentSkillPts = startLv;
        actor.Flags = (byte)ActorProfileFlags.None;

        RealmMasterCatalog? catalog = store.Catalog;
        ActorGearTierTable? tiers = store.GearTiers;
        int variantSeed = unchecked((int)h);

        GenderGearResolver.ApplyClassDefaults(catalog, ref actor, cls, gender);
        SyncAttributesToCurrentLevel(ref actor);
        AutoAllocateSkills(catalog, ref actor, variantSeed);
        ApplyEquipmentProgressionForLevel(catalog, tiers, ref actor, variantSeed, isCitizen: false);
        RecomputeStats(ref actor, out int derivedMaxHp);
        actor.CurrentMp = actor.MaxMp;
        if (catalog != null && IsHumanoidSoldierDef(def) && derivedMaxHp > 0)
        {
            units.MaxHp[unitSlot] = derivedMaxHp;
            units.Hp[unitSlot] = derivedMaxHp;
        }
    }

    /// <summary>
    /// Initializes a Hero Commander (Vaelen/Lyra/Mira) or Field Officer on their backing <see cref="UnitStore"/> slot.
    /// Heroes start at Lv 10+ so they enter battle with iconic gear/skills while scaling to Lv 100+.
    /// </summary>
    public static void InitCommander(
        ActorProfileStore store,
        UnitStore units,
        int unitSlot,
        CommanderArchetype archetype,
        byte commanderLevel,
        int matchSeed,
        long tickNumber,
        int deterministicSalt = -1)
    {
        if ((uint)unitSlot >= UnitStore.Capacity) return;
        int cmdSalt = deterministicSalt >= 0 ? deterministicSalt : ((int)archetype * 37 + commanderLevel * 13);
        bool isHero = archetype != CommanderArchetype.FieldOfficer;
        ClassId cls = ResolveClassForCommander(archetype, matchSeed, cmdSalt);
        CharacterGender gender = archetype switch
        {
            CommanderArchetype.Vaelen => CharacterGender.Male,
            CommanderArchetype.Lyra => CharacterGender.Female,
            CommanderArchetype.Mira => CharacterGender.Female,
            _ => GenderGearResolver.RollDeterministicGender(matchSeed, tickNumber, cmdSalt + 503)
        };

        byte startLv = isHero ? Math.Max((byte)10, commanderLevel) : Math.Max((byte)1, commanderLevel);
        startLv = Math.Clamp(startLv, (byte)1, ActorProfileData.MaxLevel);

        ref ActorProfileData actor = ref store.UnitProfiles[unitSlot];
        actor = default;
        actor.Enabled = 1;
        actor.Level = startLv;
        actor.Exp = 0;
        actor.ExpToNext = ComputeExpToNext(startLv);
        actor.ClanSkillId = ActorProfileData.NoClanSkill;
        actor.ClanSkillLv = 0;
        actor.UnspentSkillPts = startLv;
        actor.Flags = (byte)(isHero ? ActorProfileFlags.IsCommander : ActorProfileFlags.IsOfficer);

        uint h = GenderGearResolver.DeterministicMix(matchSeed, tickNumber, cmdSalt + 709);
        int variantSeed = unchecked((int)h);

        GenderGearResolver.ApplyClassDefaults(store.Catalog, ref actor, cls, gender);
        SyncAttributesToCurrentLevel(ref actor);
        AutoAllocateSkills(store.Catalog, ref actor, variantSeed);
        ApplyEquipmentProgressionForLevel(store.Catalog, store.GearTiers, ref actor, variantSeed, isCitizen: false);
        RecomputeStats(ref actor, out _);
        actor.CurrentMp = actor.MaxMp;
    }

    /// <summary>
    /// Core 0-alloc XP &amp; level-up processor for any <see cref="ActorProfileData"/>.
    /// Advances Level 1 -&gt; 150, triggers auto-skill allocation, gear/mount/pet tier upgrades,
    /// stat recalculation, full MP restore, and level-up event emission.
    /// </summary>
    public static bool GrantExp(
        ActorProfileStore? store,
        ref ActorProfileData actor,
        uint xpAmount,
        int entityVariantSeed,
        bool isCitizen,
        int slotIndex,
        byte teamId,
        float wx,
        float wy,
        out int levelsGained)
    {
        levelsGained = 0;
        if (actor.Enabled == 0 || xpAmount == 0)
            return false;

        if (actor.Level < 1) actor.Level = 1;
        if (actor.ExpToNext == 0) actor.ExpToNext = ComputeExpToNext(actor.Level);

        ulong acc = (ulong)actor.Exp + xpAmount;
        while (actor.Level < ActorProfileData.MaxLevel && acc >= actor.ExpToNext)
        {
            acc -= actor.ExpToNext;
            actor.Level++;
            actor.ExpToNext = ComputeExpToNext(actor.Level);
            if (actor.UnspentSkillPts < 255)
                actor.UnspentSkillPts++;
            levelsGained++;
        }
        actor.Exp = actor.Level >= ActorProfileData.MaxLevel
            ? 0u
            : (uint)Math.Min(acc, uint.MaxValue);

        if (levelsGained <= 0)
            return false;

        RealmMasterCatalog? catalog = store?.Catalog;
        ActorGearTierTable? tiers = store?.GearTiers;

        AdvanceAttributesForLevelGain(ref actor, levelsGained);
        AutoAllocateSkills(catalog, ref actor, entityVariantSeed);
        ApplyEquipmentProgressionForLevel(catalog, tiers, ref actor, entityVariantSeed, isCitizen);
        RecomputeStats(ref actor, out _);
        actor.CurrentMp = actor.MaxMp;

        store?.PushLevelUpEvent(isCitizen, slotIndex, actor.Level, actor.ClassId, teamId, wx, wy);
        return true;
    }

    /// <summary>Grants XP to a <see cref="VisualCitizenSlot"/> and syncs HP/MaxHp/MoveSpeed on level-up (0-alloc).</summary>
    public static bool GrantCitizenExp(SimWorld world, int citizenIdx, uint xpAmount)
    {
        ColonySimulationSystem col = world.Colony;
        if ((uint)citizenIdx >= (uint)col.VisualCitizenCount) return false;
        ref VisualCitizenSlot c = ref col.Citizens[citizenIdx];
        if (c.Alive == 0 || c.Profile.Enabled == 0) return false;

        int variantSeed = unchecked((int)GenderGearResolver.DeterministicMix(world.MatchSeed, c.HomeSettlementId, citizenIdx + 17));
        if (!GrantExp(world.Actors, ref c.Profile, xpAmount, variantSeed, isCitizen: true, citizenIdx, c.TeamId, c.PosX, c.PosY, out int gained))
            return false;

        RecomputeStats(ref c.Profile, out int derivedMaxHp);
        float targetHp = ComputeCitizenTargetMaxHp(in c, derivedMaxHp);
        if (targetHp > c.MaxHp) c.MaxHp = targetHp;
        c.Hp = c.MaxHp;

        if (c.AgeGroup != CitizenAgeGroup.Child && c.Profile.MountKind != (byte)MountCategory.None && c.Profile.MountIndex >= 0)
        {
            float mountSpd = ComputeMountMoveSpeed(world.Actors.Catalog, in c.Profile);
            // Mounted villagers move at full soldier speed while respecting Elder scale
            float citCap = c.AgeGroup == CitizenAgeGroup.Elder ? MathF.Min(mountSpd, 72f) : mountSpd;
            if (citCap > c.MoveSpeed) c.MoveSpeed = citCap;
        }
        _ = gained;
        return true;
    }

    /// <summary>Grants XP to a <see cref="UnitStore"/> soldier or commander and syncs MaxHp/Hp/MaxSpeed on level-up (0-alloc).</summary>
    public static bool GrantUnitExp(SimWorld world, int unitSlot, uint xpAmount)
    {
        UnitStore store = world.Store;
        if ((uint)unitSlot >= UnitStore.Capacity || (store.Flags[unitSlot] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active)
            return false;
        ref ActorProfileData actor = ref world.Actors.UnitProfiles[unitSlot];
        if (actor.Enabled == 0) return false;

        int variantSeed = unchecked((int)GenderGearResolver.DeterministicMix(world.MatchSeed, store.Gen[unitSlot], unitSlot + 29));
        if (!GrantExp(world.Actors, ref actor, xpAmount, variantSeed, isCitizen: false, unitSlot, (byte)store.TeamId[unitSlot], store.PosX[unitSlot], store.PosY[unitSlot], out int gained))
            return false;

        RecomputeStats(ref actor, out int derivedMaxHp);
        RwUnitDef? unitDef = world.Registry?.GetUnitById(store.TypeId[unitSlot]);
        if (world.Actors.Catalog != null && IsHumanoidSoldierDef(unitDef) &&
            (store.CustomFlags[unitSlot] & UnitStore.CustomFlagCommander) == 0 && derivedMaxHp > 0)
        {
            store.MaxHp[unitSlot] = derivedMaxHp;
        }
        else
        {
            float hpMult = 1f + gained * 0.025f;
            store.MaxHp[unitSlot] *= hpMult;
        }
        store.Hp[unitSlot] = store.MaxHp[unitSlot];

        if (actor.MountKind != (byte)MountCategory.None && actor.MountIndex >= 0 && store.MaxSpeed[unitSlot] > 1f)
        {
            float mountSpd = ComputeMountMoveSpeed(world.Actors.Catalog, in actor);
            if (mountSpd > store.MaxSpeed[unitSlot])
                store.MaxSpeed[unitSlot] = mountSpd;
        }
        return true;
    }

    /// <summary>
    /// Automatically unlocks newly eligible skills and allocates unspent skill points strictly
    /// obeying <c>skills.json</c> <c>RequiredLevelsByLevel</c> (0-alloc).
    /// </summary>
    public static void AutoAllocateSkills(RealmMasterCatalog? catalog, ref ActorProfileData actor, int entityVariantSeed)
    {
        if (actor.Enabled == 0 || actor.Level < 1) return;

        if (catalog == null || !catalog.IsLoaded)
        {
            if (actor.SkillLv0 == 0) actor.SkillLv0 = 1;
            return;
        }

        SkillDefinition[] classSkills = catalog.GetClassSkills(actor.ClassId);
        int count = classSkills.Length;
        if (count == 0) return;

        // 1. Basic skill (skillId == 0) is always unlocked at Lv 1
        for (int i = 0; i < count; i++)
        {
            SkillDefinition s = classSkills[i];
            if (s.SkillId == 0 && actor.GetSkillLevel(0) == 0 && RequiredLevelForNext(s, 0) <= actor.Level)
            {
                actor.SetSkillLevel(0, 1);
                if (actor.UnspentSkillPts > 0) actor.UnspentSkillPts--;
                break;
            }
        }

        // 2. Immediately unlock any class skill whose Lv1 required level is reached
        for (int i = 0; i < count; i++)
        {
            SkillDefinition s = classSkills[i];
            if ((uint)s.SkillId >= ActorProfileData.MaxClassSkillSlots) continue;
            byte curLv = actor.GetSkillLevel(s.SkillId);
            if (curLv == 0 && RequiredLevelForNext(s, 0) <= actor.Level)
            {
                actor.SetSkillLevel(s.SkillId, 1);
                if (actor.UnspentSkillPts > 0) actor.UnspentSkillPts--;
            }
        }

        // 3. Spend remaining skill points by priority: passives/buffs & signature/AoE, balanced up to Lv 10
        int safety = 256;
        while (actor.UnspentSkillPts > 0 && safety-- > 0)
        {
            int bestSkillId = -1;
            int bestScore = int.MinValue;

            for (int i = 0; i < count; i++)
            {
                SkillDefinition s = classSkills[i];
                int sid = s.SkillId;
                if ((uint)sid >= ActorProfileData.MaxClassSkillSlots) continue;
                byte curLv = actor.GetSkillLevel(sid);
                if (curLv >= ActorProfileData.MaxSkillLevel) continue;
                if (RequiredLevelForNext(s, curLv) > actor.Level) continue;

                int score = 100 - curLv * 12;
                if (s.IsPassive || s.Archetype == SkillArchetype.SelfBuff)
                    score += curLv < 5 ? 42 : 18;
                if (s.IsAoe || sid >= 6)
                    score += 48 + sid * 3;
                else if (sid is 1 or 2 or 3)
                    score += 24 + sid * 2;
                if (sid == 0 && curLv >= 3)
                    score -= 10;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestSkillId = sid;
                }
            }

            if (bestSkillId < 0)
                break;

            byte nextLv = (byte)(actor.GetSkillLevel(bestSkillId) + 1);
            actor.SetSkillLevel(bestSkillId, nextLv);
            actor.UnspentSkillPts--;
        }

        // 4. Clan skill unlock at Lv 40+ or for Officers/Commanders (>= Lv 10)
        bool eligibleForClan = actor.Level >= 40 ||
                               ((actor.Flags & (byte)(ActorProfileFlags.IsCommander | ActorProfileFlags.IsOfficer)) != 0 && actor.Level >= 10);
        if (eligibleForClan && catalog.AllClanSkills.Length > 0)
        {
            if (actor.ClanSkillId == ActorProfileData.NoClanSkill || actor.ClanSkillId >= catalog.AllClanSkills.Length)
            {
                int idx = (int)((uint)(entityVariantSeed ^ (actor.ClassId * 37)) % (uint)catalog.AllClanSkills.Length);
                actor.ClanSkillId = (byte)catalog.AllClanSkills[idx].SkillId;
            }
            SkillDefinition? clanDef = catalog.GetClanSkill(actor.ClanSkillId);
            if (clanDef != null)
            {
                int targetLv = actor.Level >= 40 ? Math.Clamp(1 + (actor.Level - 40) / 6, 1, ActorProfileData.MaxSkillLevel) : 1;
                while (actor.ClanSkillLv < targetLv && RequiredLevelForNext(clanDef, actor.ClanSkillLv) <= actor.Level)
                    actor.ClanSkillLv++;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RequiredLevelForNext(SkillDefinition skill, int currentSkillLevel)
    {
        int[] req = skill.RequiredLevelsByLevel;
        if (req == null || req.Length == 0) return 1;
        int idx = Math.Clamp(currentSkillLevel, 0, req.Length - 1);
        return req[idx];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ContainsOrdinalIgnoreCase(string source, string value)
        => source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
}
