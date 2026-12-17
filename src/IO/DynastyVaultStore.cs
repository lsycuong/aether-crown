using System;
using System.IO;
using System.Text.Json;
using AetherCrown.SimCore.Empire;

namespace AetherCrown.IO;

public sealed class HeirloomRecord
{
    public ushort CatalogId { get; set; }
    public byte Rarity { get; set; } = (byte)ItemRarity.Epic;
    public byte TemperLevel { get; set; }
    public byte RuneId { get; set; }
}

public sealed class HeirTransferRecord
{
    public byte Archetype { get; set; }
    public byte StarRank { get; set; } = 1;
    public byte TraitId { get; set; }
    public byte RaceId { get; set; }
    public uint PortraitSeed { get; set; }
    public string CustomName { get; set; } = "";
}

public readonly record struct AscensionModifiers(
    byte Tier,
    float HiveBiomassMult,
    float WinterDurationMult,
    float EclipseCadenceMult,
    float CrisisPoolMult,
    float EssenceGainBonus,
    float EpicMythicDropBonus,
    bool EarlyFlagships,
    bool DoubleFinalBossWave,
    int MaxStoredHeirlooms,
    int MaxStoredHeirs,
    bool AllowLegacyEgg,
    bool AllowStartingBlueprint,
    bool AllowStartingRedRune,
    bool AllowStartingBossRelic);

public sealed class DynastyVaultData
{
    public byte MaxUnlockedAscension { get; set; }
    public byte ActiveAscensionTier { get; set; }
    public byte HighestCampaignChapter { get; set; }
    public bool CampaignCleared { get; set; }
    public uint UnlockedAccountEmblemsMask { get; set; }
    public uint UnlockedCodexPoolMask { get; set; }
    public byte MaxGauntletHeatCleared { get; set; }
    public uint UnlockedRacesMask { get; set; } = 1u; // bit0=Human, bit1=Elf, bit2=Dwarf, bit3=Orc
    public HeirloomRecord?[] StoredHeirlooms { get; set; } = new HeirloomRecord?[3];
    public HeirTransferRecord?[] StoredHeirs { get; set; } = new HeirTransferRecord?[2];
    public ushort StoredDragonEggId { get; set; } // 0 = empty, else (byte)BeastSpeciesId + 1
    public ushort StoredBlueprintId { get; set; } // 0 = empty, else (byte)BlueprintId + 1
    public int WeeklyTrialWeekId { get; set; }
    public byte WeeklyBossRushMask { get; set; }
    public byte WeeklyWinterWaveMask { get; set; }
    public byte WeeklyAsyncTokensEarned { get; set; }
    public int TotalValidVictories { get; set; }
}

/// <summary>
/// Account-wide Dynasty Vault &amp; Ascension I..X progression persisted under user data.
/// Enforces Era-Scaled Heirloom rules, Lv1 Heir succession, and CreativeSandbox / Modded lockouts.
/// </summary>
public static class DynastyVaultStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string VaultFilePath => Path.Combine(AcUserPaths.RootDir, "dynasty_vault.json");

    public static DynastyVaultData Load()
    {
        string path = VaultFilePath;
        if (!File.Exists(path)) return new DynastyVaultData();
        try
        {
            DynastyVaultData? data = JsonSerializer.Deserialize<DynastyVaultData>(File.ReadAllText(path));
            if (data == null) return new DynastyVaultData();
            data.StoredHeirlooms = EnsureLen(data.StoredHeirlooms, 3);
            data.StoredHeirs = EnsureLen(data.StoredHeirs, 2);
            data.MaxUnlockedAscension = Math.Clamp(data.MaxUnlockedAscension, (byte)0, (byte)10);
            data.ActiveAscensionTier = Math.Clamp(data.ActiveAscensionTier, (byte)0, data.MaxUnlockedAscension);
            return data;
        }
        catch
        {
            return new DynastyVaultData();
        }
    }

    public static void Save(DynastyVaultData data)
    {
        try
        {
            AcUserPaths.EnsureDirectories();
            File.WriteAllText(VaultFilePath, JsonSerializer.Serialize(data, JsonOpts));
        }
        catch { }
    }

    public static float GetEraScaledHeirloomFactor(byte era) => era switch
    {
        <= 1 => 0.50f,
        2 => 0.75f,
        _ => 1.00f
    };

    public static bool IsHeirloomSetBonusAllowed(byte era) => era >= 2;

    public static AscensionModifiers GetAscensionModifiers(byte tier)
    {
        byte t = Math.Clamp(tier, (byte)0, (byte)10);
        return t switch
        {
            0 => new(0, 1.00f, 1.00f, 1.00f, 1.00f, 0.00f, 0.00f, false, false, 2, 1, false, false, false, false),
            1 or 2 => new(t, 1.15f, 1.10f, 1.05f, 1.00f, 0.15f, 0.10f, false, false, 2, 1, false, false, false, false),
            3 or 4 => new(t, 1.25f, 1.15f, 1.15f, 1.00f, 0.25f, 0.12f, false, false, 3, 1, true, false, false, false),
            5 or 6 => new(t, 1.35f, 1.25f, 1.20f, 1.10f, 0.35f, 0.15f, false, false, 3, 2, true, true, false, false),
            7 or 8 => new(t, 1.45f, 1.30f, 1.25f, 1.25f, 0.45f, 0.20f, false, false, 3, 2, true, true, true, false),
            _ => new(t, 1.60f, 1.40f, 1.35f, 1.35f, 0.60f, 0.25f, true, true, 3, 2, true, true, true, true)
        };
    }

    public static bool RecordValidVictory(
        DynastyVaultData vault,
        bool isCreativeSandbox,
        bool hasModdedCombatStats,
        bool completedCampaign,
        byte unlockedRaceMaskDelta = 0)
    {
        if (isCreativeSandbox || hasModdedCombatStats)
            return false;

        vault.TotalValidVictories++;
        vault.UnlockedRacesMask |= unlockedRaceMaskDelta;
        if (completedCampaign)
        {
            vault.CampaignCleared = true;
            vault.HighestCampaignChapter = 5;
            vault.UnlockedRacesMask |= 0b1111u;
        }
        if (vault.MaxUnlockedAscension < 10)
            vault.MaxUnlockedAscension++;
        Save(vault);
        return true;
    }

    public static void SetStoredHeirloom(DynastyVaultData vault, int slot, ushort catalogId, byte rarity, byte temperLevel, byte runeId = 0)
    {
        if ((uint)slot >= 3) return;
        vault.StoredHeirlooms[slot] = catalogId == 0
            ? null
            : new HeirloomRecord
            {
                CatalogId = catalogId,
                Rarity = rarity,
                TemperLevel = temperLevel,
                RuneId = runeId
            };
    }

    public static void SetStoredHeir(DynastyVaultData vault, int slot, byte archetype, byte starRank, byte traitId, byte raceId, uint portraitSeed, string customName)
    {
        if ((uint)slot >= 2) return;
        vault.StoredHeirs[slot] = new HeirTransferRecord
        {
            Archetype = archetype,
            StarRank = Math.Clamp(starRank, (byte)1, (byte)5),
            TraitId = traitId,
            RaceId = raceId,
            PortraitSeed = portraitSeed,
            CustomName = customName ?? ""
        };
    }

    public static bool TryClaimWeeklyTrialMilestone(DynastyVaultData vault, int currentWeekId, bool isBossRush, byte milestoneBit)
    {
        if (vault.WeeklyTrialWeekId != currentWeekId)
        {
            vault.WeeklyTrialWeekId = currentWeekId;
            vault.WeeklyBossRushMask = 0;
            vault.WeeklyWinterWaveMask = 0;
            vault.WeeklyAsyncTokensEarned = 0;
        }

        if (isBossRush)
        {
            if ((vault.WeeklyBossRushMask & milestoneBit) != 0) return false;
            vault.WeeklyBossRushMask |= milestoneBit;
            Save(vault);
            return true;
        }

        if ((vault.WeeklyWinterWaveMask & milestoneBit) != 0) return false;
        vault.WeeklyWinterWaveMask |= milestoneBit;
        Save(vault);
        return true;
    }

    public static bool TryGrantAsyncMercGloryToken(DynastyVaultData vault, int currentWeekId)
    {
        if (vault.WeeklyTrialWeekId != currentWeekId)
        {
            vault.WeeklyTrialWeekId = currentWeekId;
            vault.WeeklyBossRushMask = 0;
            vault.WeeklyWinterWaveMask = 0;
            vault.WeeklyAsyncTokensEarned = 0;
        }
        if (vault.WeeklyAsyncTokensEarned >= 3) return false;
        vault.WeeklyAsyncTokensEarned++;
        Save(vault);
        return true;
    }

    private static T?[] EnsureLen<T>(T?[]? arr, int len) where T : class
    {
        var res = new T?[len];
        if (arr != null)
            Array.Copy(arr, res, Math.Min(arr.Length, len));
        return res;
    }
}
