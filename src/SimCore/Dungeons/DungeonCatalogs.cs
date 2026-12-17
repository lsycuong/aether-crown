using System;
using AetherCrown.Map;
using AetherCrown.SimCore.Empire;

namespace AetherCrown.SimCore.Dungeons;

public readonly record struct VaultArchetypeSpec(
    VaultArchetypeId Archetype,
    string Code,
    string DisplayName,
    string BossName,
    string BossUnitId,
    string MobUnitA,
    string MobUnitB,
    float BossBaseHp,
    float BossBaseAegis);

public static class DungeonCatalogs
{
    public const int MaxArenaSlots = 4;
    public const int MaxVaultPois = 32;
    public const int MaxTrapsPerArena = 32;
    public const int MaxLootBagSlots = 24;
    public const int MaxArenaGridDim = 192;
    public const int MaxSquadUnitsPerArena = 32;

    public const int LockoutTicksT12 = 36 * 60 * 30; // 36 min (3 game days)
    public const int LockoutTicksT35 = 60 * 60 * 30; // 60 min (5 game days)
    public const int CollapseDurationTicks = 75 * 30; // 75s
    public const int ExtractChannelTicks = 3 * 30;    // 3s
    public const int AbortChannelTicks = 5 * 30;      // 5s
    public const int CommanderWoundTicks = 300 * 30;  // 300s (Watchlist #13)

    public static readonly VaultArchetypeSpec[] Archetypes =
    {
        new(VaultArchetypeId.Rune,   "vault_rune",   "Ancient Rune Vault",  "Aegis-Prime",     "aby_crag",    "aby_knight",  "aby_imp",     4500f, 2500f),
        new(VaultArchetypeId.Dragon, "vault_dragon", "Dragonbone Sanctum",  "Pyro-Varn",       "aby_drake",   "aby_drake",   "aby_spitter", 7200f, 0f),
        new(VaultArchetypeId.Warren, "vault_warren", "Abyssal Warren",      "Brood-Matriarch", "aby_spitter", "aby_imp",     "aby_spitter", 6800f, 0f),
        new(VaultArchetypeId.Spire,  "vault_spire",  "Sunken Arcane Spire", "Archon Malakor",  "aby_knight",  "aby_knight",  "aby_crag",    8500f, 4500f)
    };

    public static ref readonly VaultArchetypeSpec GetArchetype(VaultArchetypeId id)
        => ref Archetypes[Math.Clamp((int)id, 0, Archetypes.Length - 1)];

    public static byte GetSupplyCapForTier(byte tier) => tier switch
    {
        <= 1 => 12,
        2 => 16,
        3 => 20,
        _ => 24
    };

    public static byte GetTotalFloorsForTier(byte tier) => tier switch
    {
        <= 1 => 3,
        <= 3 => 4,
        _ => 5
    };

    public static int GetAlertLevel(float score) => score switch
    {
        < 25f => 1,
        < 50f => 2,
        < 75f => 3,
        < 95f => 4,
        _ => 5
    };

    public static (VaultArchetypeId Arch, byte Tier) ResolveForBiome(BiomeId biome, uint hash)
    {
        return biome switch
        {
            BiomeId.WindmillHeartlands => (VaultArchetypeId.Rune, 1),
            BiomeId.IronspineCanyons => ((hash & 1) == 0 ? VaultArchetypeId.Rune : VaultArchetypeId.Dragon, 2),
            BiomeId.BrimstoneMarshes => (VaultArchetypeId.Warren, (byte)(2 + (hash & 1))),
            BiomeId.TempestArchipelago => ((hash & 1) == 0 ? VaultArchetypeId.Warren : VaultArchetypeId.Spire, (byte)(2 + (hash & 1))),
            BiomeId.PrismfrostTundra => ((hash & 1) == 0 ? VaultArchetypeId.Rune : VaultArchetypeId.Dragon, 3),
            BiomeId.CinderforgeWastes => (VaultArchetypeId.Dragon, (byte)(3 + (hash & 1))),
            BiomeId.MycelialCanopy => ((hash & 1) == 0 ? VaultArchetypeId.Warren : VaultArchetypeId.Spire, (byte)(3 + (hash & 1))),
            BiomeId.AbyssalScar => (VaultArchetypeId.Spire, (byte)(4 + (hash & 1))),
            _ => (VaultArchetypeId.Rune, 1)
        };
    }

    public static BeastSpeciesId ResolveElementalDragonEgg(VaultArchetypeId arch, BiomeId biome)
    {
        // Watchlist #1 / #13: Dungeons ONLY drop rare beasts & 5 elemental dragon eggs — NEVER Vael-Nyx or Sol-Aurex!
        if (biome == BiomeId.PrismfrostTundra) return BeastSpeciesId.DragonFrost;
        if (biome == BiomeId.TempestArchipelago) return BeastSpeciesId.DragonStorm;
        if (biome == BiomeId.MycelialCanopy || arch == VaultArchetypeId.Warren) return BeastSpeciesId.DragonVerdant;
        if (arch == VaultArchetypeId.Rune) return BeastSpeciesId.DragonStone;
        return BeastSpeciesId.DragonFire;
    }

    public static string GetPresetName(VaultStrikePreset p) => p switch
    {
        VaultStrikePreset.VanguardBreachers => "1. Vanguard Breachers",
        VaultStrikePreset.MistwoodRaiders => "2. Mistwood Raiders",
        _ => "3. Arcane Breakers"
    };
}
