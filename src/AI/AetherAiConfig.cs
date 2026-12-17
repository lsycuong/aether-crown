using System;
using AetherCrown.IO;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public enum GamePhase : byte
{
    Early = 0,
    Mid = 1,
    Late = 2,
    WorldWar = 3
}

/// <summary>
/// Configuration and difficulty tuning for AetherKingdomBrain (zero legacy AetherAiConfig dependency).
/// </summary>
public sealed class AetherAiConfig
{
    public bool Enabled { get; set; } = true;
    public int MaxUnitsPerAi { get; set; } = 0; // 0 = auto-split dynamically by alive factions & map scale
    public int MaxUnitsPerAiBase { get; set; } = 700;
    public int MaxFabricatorsPerAi { get; set; } = 150;
    public bool AllowNukes { get; set; } = true;
    public bool AllowOutposts { get; set; } = true;
    public bool AllowRetreatMicro { get; set; } = true;
    public bool EnableTreasurySavings { get; set; } = true;
    public bool EnableEscortsAndPatrols { get; set; } = true;
    public bool EnableAllyDefense { get; set; } = true;
    public double NukeMinCredits { get; set; } = 35000.0;
    public int NukeMinIncome { get; set; } = 120;
    public int MaxQueuePerFactory { get; set; } = 5;
    public int IntelRefreshTicks { get; set; } = 90;
    public int MaxScorchMarks { get; set; } = 10;
    public int PathfindingThreads { get; set; } = 0;
    public int MinFpsForUnitProduction { get; set; } = 30;
    public float BaseZoneRadiusMain { get; set; } = 680f;
    public float BaseZoneRadiusResource { get; set; } = 580f;
    public float BaseZoneRadiusForward { get; set; } = 560f;
    public float AggressionScale { get; set; } = 1.0f;

    // Aether Crown 3-Tier Sim LOD & Living Kingdom parameters
    public bool EnableSimLod { get; set; } = true;
    public float LodTierARadiusPx { get; set; } = 2560f; // <= 2 sectors around camera / player units
    public float LodTierBRadiusPx { get; set; } = 5120f; // 2..4 sectors regional skirmish
    public float LodTierBCadenceMultiplier { get; set; } = 2.5f;
    public int LodTierCClashIntervalTicks { get; set; } = 150;
    public int MaxMaterializeUnitsPerTick { get; set; } = 12;
    public int DematerializeIdleTicks { get; set; } = 5400; // 180s @ 30Hz

    public bool EnableKingdomColonyActions { get; set; } = true;
    public bool EnableLivingDiplomacy { get; set; } = false; // Enabled explicitly for Living World / Conquest matches
    public bool EnableEspionage { get; set; } = true;
    public int MaxAiSettlementsPerKingdom { get; set; } = 4;

    public static AetherAiConfig CreateDefault(RwAssetVfs? _ = null) => new();

    public GamePhase GetPhase(TeamState team, WWIntel.TeamSnapshot? own, long tickNumber)
    {
        double credits = team.Credits;
        int income = own?.EstimatedIncome ?? 0;
        int combat = own?.TotalCombatUnits ?? 0;
        int bases = own?.BaseCount ?? 1;

        if (credits >= 60000.0 || income >= 210 || combat >= 85 || bases >= 8 || tickNumber > 25500)
            return GamePhase.WorldWar;
        if (credits >= 16000.0 || income >= 90 || combat >= 32 || bases >= 4 || tickNumber > 11400)
            return GamePhase.Late;
        if (credits >= 4000.0 || income >= 32 || combat >= 10 || bases >= 2 || tickNumber > 3900)
            return GamePhase.Mid;
        return GamePhase.Early;
    }

    public int ComputeDynamicUnitCap(SimCore.TeamState team, WWIntel intel, int mapAreaTiles, int engineCap = 3000, bool isMultiplayer = false)
        => ComputeDynamicUnitCap(team, intel, mapAreaTiles, engineCap, isMultiplayer, team.AiDifficulty);

    public int ComputeDynamicUnitCap(SimCore.TeamState team, WWIntel intel, int mapAreaTiles, int engineCap, bool isMultiplayer, int aiDifficulty)
    {
        int capSetting = engineCap > 0 ? engineCap : 3000;
        int resolvedCap;
        if (MaxUnitsPerAi > 0)
        {
            resolvedCap = !isMultiplayer
                ? Math.Max(50, MaxUnitsPerAi)
                : Math.Max(50, Math.Min((int)(capSetting * 0.96f), MaxUnitsPerAi));
        }
        else
        {
            int aliveTeams = intel.AliveTeamCount > 0 ? intel.AliveTeamCount : 2;
            int mapScale = mapAreaTiles >= 250000 ? 2 : 1;
            int budgetPerTeam = Math.Max(220, (MaxUnitsPerAiBase * 14 * mapScale) / Math.Max(2, aliveTeams));
            int softCap = Math.Min((int)(capSetting * 0.94f), budgetPerTeam);
            if (aliveTeams <= 4 || team.Credits > 150000.0)
            {
                softCap = Math.Min((int)(capSetting * 0.96f), Math.Max(softCap, (int)(capSetting * 0.85f)));
            }
            else if (team.Credits > 60000.0)
            {
                softCap = Math.Min((int)(capSetting * 0.95f), (int)(softCap * 1.30f));
            }
            resolvedCap = Math.Max(150, softCap);
        }

        if (engineCap > 0)
            resolvedCap = Math.Min(resolvedCap, engineCap);

        return aiDifficulty switch
        {
            <= -2 => Math.Min(resolvedCap, 60),
            -1 => Math.Min(resolvedCap, 140),
            0 => Math.Min(resolvedCap, Math.Max(220, (resolvedCap * 3) / 4)),
            _ => resolvedCap
        };
    }

    public static float GetAiIncomeMultiplier(int aiDifficulty)
        => TeamState.GetAiIncomeMultiplier(aiDifficulty);

    public static float GetDifficultyCadence(int aiDifficulty) => aiDifficulty switch
    {
        <= -2 => 1.75f,
        -1 => 1.35f,
        0 => 1.0f,
        1 => 0.88f,
        2 => 0.76f,
        _ => 0.65f
    };

    public float GetEffectiveAggressionScale(int aiDifficulty)
    {
        float factor = aiDifficulty switch
        {
            <= -2 => 0.55f,
            -1 => 0.75f,
            0 => 1.0f,
            1 => 1.15f,
            2 => 1.30f,
            _ => 1.50f
        };
        return Math.Clamp(AggressionScale * factor, 0.35f, 2.5f);
    }

    public static int GetMaxTechTierForDifficulty(int aiDifficulty) => aiDifficulty switch
    {
        <= -2 => 1,
        -1 => 2,
        _ => 4
    };

    public static bool AllowExperimentalForDifficulty(int aiDifficulty) => aiDifficulty >= 0;

    public bool AllowNukesForDifficulty(int aiDifficulty) => AllowNukes && aiDifficulty >= 0;

    public bool IsUnitAllowedForDifficulty(int aiDifficulty, WWUnitProfile prof)
    {
        if (prof.TechTier > GetMaxTechTierForDifficulty(aiDifficulty))
            return false;
        if (prof.IsExperimental && !AllowExperimentalForDifficulty(aiDifficulty))
            return false;
        if (prof.IsNukeSilo && !AllowNukesForDifficulty(aiDifficulty))
            return false;
        return true;
    }

    public int ComputeDynamicFabCap(WWIntel intel, int mapAreaTiles = 40000)
    {
        if (MaxFabricatorsPerAi > 0) return MaxFabricatorsPerAi;
        int area = mapAreaTiles > 0 ? mapAreaTiles : 40000;
        int alive = intel.AliveTeamCount > 0 ? intel.AliveTeamCount : 2;
        int byMap = area >= 250000 ? 90 : (area >= 90000 ? 75 : 55);
        return Math.Clamp(byMap - Math.Max(0, alive - 4) * 3, 45, 90);
    }

    public bool ShouldPauseProduction(float currentFps, bool isMultiplayer = false)
        => MinFpsForUnitProduction > 0 && !isMultiplayer && currentFps > 1f && currentFps < MinFpsForUnitProduction;
}
