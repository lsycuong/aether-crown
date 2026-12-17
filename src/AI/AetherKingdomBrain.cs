using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

/// <summary>
/// Master Aether Crown Living Kingdom AI coordinator:
/// - 3-Tier Sim LOD (Tier A Active Tactical, Tier B Regional Skirmish, Tier C Strategic Abstract)
/// - Multi-race Kingdoms (Solarian, Sylvan Elf, Iron Dwarf, Orc, Conclave, Sky-League)
/// - 3-Axis Diplomacy &amp; Espionage integration + Fog-honest TacticalTagMask counter memory
/// - Deterministic per-team xorshift64 PRNG and zero-allocation 30Hz hot-path execution.
/// </summary>
public sealed partial class AetherKingdomBrain
{
    public AetherAiConfig Config { get; private set; } = new();
    public WWUnitCatalog Catalog { get; } = new();
    public WWIntel Intel { get; } = new();
    public DiplomacySystem Diplomacy { get; } = new();
    public EspionageSystem Espionage { get; } = new();
    public readonly TeamState[] States = new TeamState[WWIntel.MaxTeams];
    public bool GlobalPaused { get; set; }
    public int MatchSeed { get; private set; } = 4242;
    public int PlayerTeamId { get; set; } = 0;
    public float CameraFocusX { get; set; }
    public float CameraFocusY { get; set; }

    private Random _rng = new(4242);
    private int _tierCCursor;

    public AetherKingdomBrain()
    {
        Reset(new AetherAiConfig());
    }

    public void Initialize(AetherAiConfig config, RwUnitRegistry registry, int matchSeed = 4242)
    {
        MatchSeed = matchSeed;
        Catalog.Build(registry);
        Reset(config, matchSeed);
    }

    public void Reset(AetherAiConfig config, int matchSeed = 4242)
    {
        Config = config;
        MatchSeed = matchSeed;
        _rng = new Random(matchSeed);
        _tierCCursor = 0;
        Intel.ResetAll();
        for (int i = 0; i < WWIntel.MaxTeams; i++)
        {
            ref readonly KingdomArchetypeDef arch = ref KingdomCatalog.GetArchetypeForTeam(i);
            States[i] = new TeamState
            {
                Kind = i == PlayerTeamId ? FactionKind.Player : FactionKind.AIKingdom,
                Race = arch.Race,
                ArchetypeId = arch.Id,
                Personality = arch.Personality,
                VassalBonus = arch.VassalBonus,
                MacroTimer = (i * 0.13f) % 1.2f,
                ProdTimer = (i * 0.17f) % 1.4f,
                TacticsTimer = (i * 0.21f) % 2.0f,
                StrategicTimer = (i * 0.29f) % 3.0f,
                ConnectivityTimer = (i * 0.40f) % 8.0f,
                KingdomActionTimer = 2.0f + (i * 0.45f) % 4.0f,
                TagMemoryTimer = 1.5f + (i * 0.35f) % 3.0f,
                OutpostDefendTimerRw = (i % 5) * 40f,
                EscortTimerRw = (i % 6) * 50f,
                AllyRescueTimerRw = (i % 7) * 55f
            };
            States[i].SeedRng(i, matchSeed);
        }
        Diplomacy.Reset(States);
        Espionage.Reset();
    }

    public void ConfigureKingdom(int teamId, byte archetypeId, bool isAi = true, int difficulty = 0)
    {
        if ((uint)teamId >= WWIntel.MaxTeams) return;
        int idx = archetypeId % KingdomCatalog.Archetypes.Length;
        ref readonly KingdomArchetypeDef arch = ref KingdomCatalog.Archetypes[idx];
        TeamState st = States[teamId];
        st.IsAiControlled = isAi;
        st.AiDifficulty = difficulty;
        st.Kind = isAi ? FactionKind.AIKingdom : FactionKind.Player;
        st.ArchetypeId = arch.Id;
        st.Race = arch.Race;
        st.Personality = arch.Personality;
        st.VassalBonus = arch.VassalBonus;
    }

    public void SetTeamAi(int teamId, bool enabled)
    {
        if ((uint)teamId < WWIntel.MaxTeams)
        {
            States[teamId].IsAiControlled = enabled;
            States[teamId].Kind = enabled ? FactionKind.AIKingdom : FactionKind.Player;
        }
    }

    public void EnableAllAliveTeamsAsAi(SimWorld world, int excludeTeamId = -1)
    {
        Intel.Rebuild(world, Catalog);
        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            bool ai = Intel.Teams[t].Alive && t != excludeTeamId;
            States[t].IsAiControlled = ai;
            States[t].Kind = ai ? FactionKind.AIKingdom : FactionKind.Player;
            SimCore.TeamState simTeam = world.Economy.GetTeam(t);
            simTeam.IsAi = ai;
            simTeam.AiDifficulty = States[t].AiDifficulty;
        }
    }

    public void Tick(SimWorld world, RwUnitRegistry registry, float dt, float currentFps = 60f)
    {
        if (GlobalPaused || !Config.Enabled || world.CurrentMap == null || world.Dungeons.IsOverworldStasisActive) return;
        bool anyAi = false;
        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            TeamState st = States[t];
            SimCore.TeamState simTeam = world.Economy.GetTeam(t);
            simTeam.IsAi = st.IsAiControlled;
            simTeam.AiDifficulty = st.AiDifficulty;
            if (st.IsAiControlled && !st.IsDefeated) anyAi = true;
        }
        if (!anyAi) return;

        Intel.EnsureUpdated(world, Catalog, Config.IntelRefreshTicks, States, Config.BaseZoneRadiusMain);

        if (Config.EnableSimLod)
            UpdateLodTiersAndTierCSlice(world, registry, dt);

        if (Config.EnableLivingDiplomacy)
            Diplomacy.Step(world, Intel, States, dt);

        if (Config.EnableEspionage)
            Espionage.Step(world, Diplomacy, States, dt);

        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            TeamState st = States[t];
            if (!st.IsAiControlled) continue;
            WWIntel.TeamSnapshot own = Intel.Teams[t];
            if (!own.Alive && st.Strategic.SettlementCount == 0) continue;
            if (st.IsDefeated) continue;

            // Tier C kingdoms skip full tactical/macro ticks and run in abstract slice above
            if (Config.EnableSimLod && st.LodTier == SimLodTier.TierC_StrategicAbstract)
                continue;

            float lodCadence = (Config.EnableSimLod && st.LodTier == SimLodTier.TierB_RegionalSkirmish)
                ? Config.LodTierBCadenceMultiplier
                : 1.0f;

            st.ConnectivityTimer -= dt;
            if (!st.ConnectivityInitialized || st.ConnectivityTimer <= 0f)
            {
                bool firstInit = !st.ConnectivityInitialized;
                st.ConnectivityInitialized = true;
                st.ConnectivityTimer = firstInit ? MathF.Max(0.4f, 8.0f - ((t * 0.40f) % 8.0f)) : 8.0f;
                RefreshConnectivity(world, t, own, st);
            }

            st.TagMemoryTimer -= dt;
            if (st.TagMemoryTimer <= 0f)
            {
                st.TagMemoryTimer = 3.0f * lodCadence;
                WWDoctrine.UpdateEnemyTagExposure(world, registry, Espionage, st, t, 0.25f);
            }

            if (Config.EnableKingdomColonyActions)
            {
                st.KingdomActionTimer -= dt;
                if (st.KingdomActionTimer <= 0f)
                {
                    st.KingdomActionTimer = 4.0f * lodCadence;
                    StepKingdomLivingActions(world, registry, t, st, own);
                }
            }

            float diffCadence = AetherAiConfig.GetDifficultyCadence(st.AiDifficulty) * lodCadence;

            WWMacro.TryExecuteReadyGoal(world, registry, Catalog, Config, Intel, st, t, currentFps);

            st.MacroTimer -= dt;
            if (st.MacroTimer <= 0f)
            {
                st.CachedThreat = WWDoctrine.AnalyzeThreats(world, t, Intel);
                float elapsed = 1.2f * diffCadence - st.MacroTimer;
                st.MacroTimer = 1.2f * diffCadence;
                WWMacro.TickMacro(world, registry, Catalog, Config, Intel, st, t, elapsed);
            }

            st.ProdTimer -= dt;
            if (st.ProdTimer <= 0f)
            {
                st.CachedThreat = WWDoctrine.AnalyzeThreats(world, t, Intel);
                st.ProdTimer = 1.3f * diffCadence;
                WWProduction.ProduceUnits(world, registry, Catalog, Config, Intel, st, t, currentFps);
            }

            st.TacticsTimer -= dt;
            if (st.TacticsTimer <= 0f)
            {
                float interval = 2.0f * diffCadence;
                float elapsed = interval - st.TacticsTimer;
                st.TacticsTimer = interval;
                WWTactics.TickTactics(world, Config, Intel, st, t, elapsed);
            }

            st.StrategicTimer -= dt;
            if (st.StrategicTimer <= 0f)
            {
                st.StrategicTimer = MathF.Max(2.2f, 3.0f * diffCadence);
                EnemyThreatProfile threat = WWDoctrine.AnalyzeThreats(world, t, Intel);
                st.CachedThreat = threat;
                WWStrategicWeapons.TickStrategicWeapons(world, t, Config, Intel, threat, st, _rng);
                WWBrainWaygates.StepAiWaygates(world, t, st, Intel);
                WWBrainSeasonal.StepAiSeasonalAndGovernance(world, t, st);
                WWBrainTradeAndMercs.StepAiTradeAndMercenaries(world, t, st, own, Diplomacy);
            }
        }

        if (world.Pathing.FlowCache != null && world.Pathing.FlowCache.DeterministicSync)
            world.Pathing.FlowCache.FlushPending();
    }

    private void RefreshConnectivity(SimWorld world, int myTeam, WWIntel.TeamSnapshot own, TeamState st)
    {
        GetTeamAnchor(world, own, st, out float ownX, out float ownY);
        bool hasAnyEnemy = false;
        bool anyLandReach = false;
        bool anyHoverReach = false;

        for (int e = 0; e < WWIntel.MaxTeams; e++)
        {
            WWIntel.TeamSnapshot enemy = Intel.Teams[e];
            if (!enemy.Alive || !world.AreTeamsHostile(myTeam, e)) continue;
            hasAnyEnemy = true;
            GetTeamAnchor(world, enemy, States[e], out float ex, out float ey);

            if (!anyLandReach && WWMapBridge.CanReachSafe(world.Pathing, ownX, ownY, ex, ey, MovementType.Land))
                anyLandReach = true;
            if (!anyHoverReach && WWMapBridge.CanReachSafe(world.Pathing, ownX, ownY, ex, ey, MovementType.Hover))
                anyHoverReach = true;
            if (anyLandReach && anyHoverReach)
                break;
        }

        st.LandConnectedToEnemy = !hasAnyEnemy || anyLandReach;
        st.HoverConnectedToEnemy = !hasAnyEnemy || anyHoverReach;

        bool poolsLand = true;
        bool poolsHover = true;
        for (int pIdx = 0; pIdx < Intel.PoolCount; pIdx++)
        {
            float px = Intel.PoolX[pIdx];
            float py = Intel.PoolY[pIdx];
            if (poolsLand && !WWMapBridge.CanReachSafe(world.Pathing, ownX, ownY, px, py, MovementType.Land))
                poolsLand = false;
            if (poolsHover && !WWMapBridge.CanReachSafe(world.Pathing, ownX, ownY, px, py, MovementType.Hover))
                poolsHover = false;
            if (!poolsLand && !poolsHover) break;
        }
        st.PoolsReachableByLand = poolsLand;
        st.PoolsReachableByHover = poolsHover;

        int tx = world.Pathing.WorldToTileX(ownX);
        int ty = world.Pathing.WorldToTileY(ownY);
        var waterLayer = world.Pathing.GetLayer(MovementType.Water);
        st.HasWaterAccess = false;
        for (int dy = -25; dy <= 25 && !st.HasWaterAccess; dy += 5)
        {
            for (int dx = -25; dx <= 25; dx += 5)
            {
                if (waterLayer.IsPassable(tx + dx, ty + dy))
                {
                    st.HasWaterAccess = true;
                    break;
                }
            }
        }
    }

    private static void GetTeamAnchor(SimWorld world, WWIntel.TeamSnapshot snap, TeamState? st, out float x, out float y)
    {
        for (int i = 0; i < snap.CommandCenters.Count; i++)
        {
            UnitHandle cc = snap.CommandCenters[i];
            if (world.Store.IsAlive(cc))
            {
                x = world.Store.PosX[cc.Index];
                y = world.Store.PosY[cc.Index];
                return;
            }
        }
        for (int i = 0; i < snap.Factories.Count; i++)
        {
            UnitHandle fac = snap.Factories[i];
            if (world.Store.IsAlive(fac))
            {
                x = world.Store.PosX[fac.Index];
                y = world.Store.PosY[fac.Index];
                return;
            }
        }
        if (st != null && st.BaseZones.Count > 0 && !st.BaseZones[0].Destroyed)
        {
            x = st.BaseZones[0].X;
            y = st.BaseZones[0].Y;
            return;
        }
        x = snap.CenterX;
        y = snap.CenterY;
    }
}
