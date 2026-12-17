using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Actors;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

/// <summary>
/// Pure C# Fixed-Timestep Simulation Engine (no Godot runtime dependency).
/// Runs 50,000+ units using parallel SoA batching, SpatialHashGrid soft separation,
/// Flow-Field steering, and Local A* corner recovery.
/// </summary>
public sealed partial class SimWorld : IDisposable
{
    public const int ParallelChunkSize = 512;
    public const int MaxNeighborChecksPerUnit = 12;

    public UnitStore Store { get; } = new();
    public ActorProfileStore Actors { get; } = new();
    public ActorMotionStore ActorMotions { get; } = new();
    public BuildingAndPropStore Props { get; } = new();
    public ColonySimulationSystem Colony { get; } = new();
    public CommanderSimulationSystem Commanders { get; } = new();
    public Ecology.EcologySystem Ecology { get; } = new();
    public Ecology.WorldEcologySystem WorldEcology { get; } = new();
    public Empire.EmpireProgressionSystem Empire { get; } = new();
    public Campaign.CampaignAndDirectorSystem Director { get; } = new();
    public Titans.TitanAndRailSystem Titans { get; } = new();
    public Naval.NavalAndCorsairSystem Naval { get; } = new();
    public Dungeons.DungeonSystem Dungeons { get; } = new();
    public Exploration.WaygateAndCodexSystem Waygates { get; } = new();
    public Governance.GovernanceSystem Governance { get; } = new();
    public Terraforming.TerraformingSystem Terraforming { get; } = new();
    public WarForge.WarForgeSystem WarForge { get; } = new();
    public Mercenaries.MercenaryAndNemesisSystem Mercenaries { get; } = new();
    public Trade.TradeAndMarketSystem Trade { get; } = new();
    public Command.AcademyAndExpeditionSystem Academy { get; } = new();
    public Progression.ProgressionAndChronicleSystem Progression { get; } = new();
    public Progression.AetherGauntletSystem Gauntlet { get; } = new();
    public WorldClock Clock { get; } = new();
    public SpatialHashGrid SpatialGrid { get; } = new();
    public PathingWorld Pathing { get; } = new();
    public EconomyAndBuildSystem Economy { get; } = new();
    public CombatSystem Combat { get; } = new();
    private Combat.ActorSkillCombatSystem? _skillCombat;
    public Combat.ActorSkillCombatSystem SkillCombat => _skillCombat ??= CreateSkillCombat();
    internal Combat.ActorSkillCombatSystem? SkillCombatOrNull => _skillCombat;
    public int WeatherOverrideTypeId { get; set; } = -1;
    public FogOfWarSystem Fog { get; } = new();

    private Combat.ActorSkillCombatSystem CreateSkillCombat()
    {
        var sc = new Combat.ActorSkillCombatSystem();
        sc.Reset(MatchSeed);
        return sc;
    }

    public bool IsActorCrowdControlled(int actorIndex)
        => _skillCombat != null && _skillCombat.Buffs.IsCrowdControlled(actorIndex);
    public TriggerEngine Triggers { get; } = new();
    public UnitKinematicsSolver Kinematics { get; } = new();
    public RwUnitRegistry? Registry { get; set; }
    public RwTmxMap? CurrentMap { get; private set; }

    public long TickNumber { get; private set; }
    public int MatchSeed { get; set; } = 4242;
    public double LastStepMs { get; private set; }
    public double LastMovementMs { get; private set; }
    public double LastFlowDrainMs { get; private set; }
    public int LastFlowReqCount { get; private set; }
    public bool InstantBuildEnabled { get; set; }
    public bool SharedControl { get; set; }
    public double IncomeMultiplier { get; set; } = 1.0;

    public SimWorld()
    {
        Colony.BindActorStore(Actors, ActorMotions);
    }

    public void BindRealmCatalog(RealmMasterCatalog? catalog)
    {
        Actors.BindCatalog(catalog);
        if (catalog != null && _skillCombat == null)
            _skillCombat = CreateSkillCombat();
    }

    public void SetTickNumber(long tick) => TickNumber = tick;

    private readonly ConcurrentQueue<int> _pendingFlowReqs = new();
    private readonly List<int> _pendingFlowSortBuf = new(256);

    // Pre-bound Parallel.For state to avoid per-tick lambda closure allocations at 20K-50K units
    private Action<int>? _movementChunkAction;
    private int _stepActiveCount;
    private float _stepDt, _stepWorldW, _stepWorldH, _stepInvTileW, _stepInvTileH, _stepGridInvCell;
    private int _stepTileW, _stepTileH, _stepGridW, _stepGridH;
    private FlowFieldCache? _stepFlowCache;
    private LocalAStar _stepLocalAStar = null!;

    private void RunMovementChunkDispatch(int chunkIdx)
    {
        int start = chunkIdx * ParallelChunkSize;
        int end = Math.Min(_stepActiveCount, start + ParallelChunkSize);
        RunMovementChunkFast(
            start, end, _stepActiveCount, TickNumber, _stepDt,
            _stepWorldW, _stepWorldH, _stepTileW, _stepTileH, _stepInvTileW, _stepInvTileH,
            _stepGridInvCell, _stepGridW, _stepGridH,
            _stepFlowCache, _stepLocalAStar);
    }

    public void Initialize(RwTmxMap map, RwUnitRegistry? registry = null, double startingCredits = 4000.0, int maxScorchMarks = 350, bool fogEnabled = true)
    {
        bool reuseStaticPathing = ReferenceEquals(CurrentMap, map) && !map.HasRuntimeTerrainEdits && Pathing.IsBakedFor(map);
        CurrentMap = map;
        Registry = registry;
        InstantBuildEnabled = false;
        SharedControl = false;
        IncomeMultiplier = 1.0;
        WeatherOverrideTypeId = -1;
        ResetDiplomacyMasks();
        Store.Clear();
        Actors.Clear();
        ActorMotions.Clear();
        Props.Clear();
        Colony.BindActorStore(Actors, ActorMotions);
        Colony.Reset(MatchSeed);
        Commanders.Reset();
        Ecology.Reset(MatchSeed);
        WorldEcology.Reset(MatchSeed);
        Empire.Reset(MatchSeed);
        Director.Reset(MatchSeed);
        Titans.Reset();
        Naval.InitializeFromMap(map, MatchSeed);
        Dungeons.Initialize(map, MatchSeed);
        Waygates.Initialize(map, MatchSeed);
        Governance.Reset(MatchSeed);
        Terraforming.Reset(MatchSeed, map);
        WarForge.Reset(MatchSeed);
        Mercenaries.Reset(MatchSeed);
        Trade.Reset(MatchSeed, map);
        Academy.Reset(MatchSeed);
        Progression.Reset(MatchSeed);
        Clock.Reset();
        Economy.Reset(startingCredits);
        if (registry != null) Economy.BindRegistry(registry);
        Combat.Reset(maxScorchMarks);
        _skillCombat?.Reset(MatchSeed);
        Fog.Initialize(map.Width, map.Height, fogEnabled);
        Triggers.Initialize(map, this);
        Kinematics.Reset();
        TickNumber = 0;

        if (map.ProceduralProps.Count > 0)
        {
            for (int i = 0; i < map.ProceduralProps.Count; i++)
            {
                ProceduralPropSpawn p = map.ProceduralProps[i];
                bool blocks = p.Kind is PropKind.Tree or PropKind.MushroomTree or PropKind.Rock;
                float regrow = p.Kind switch
                {
                    PropKind.Tree or PropKind.MushroomTree => 45f,
                    PropKind.Rock => 75f,
                    _ => 90f
                };
                Props.SpawnProp(
                    p.Kind, p.Biome, p.TileX, p.TileY,
                    map.TileWidth, map.TileHeight, map.Width,
                    p.MaxAmount, blocks, regrow,
                    p.WorldTemplateId, p.DrawX, p.DrawY, p.SortY, p.IsHarvestable);
            }
            Props.BuildSectorIndex(map.Width, map.Height);
        }

        _recentSingleWriteIdx = 0;
        Array.Clear(_recentSingleSlots);
        Array.Clear(_recentSingleGens);
        Array.Clear(_recentSingleX);
        Array.Clear(_recentSingleY);
        while (_pendingFlowReqs.TryDequeue(out _)) { }
        _pendingFlowSortBuf.Clear();
        ClearAllOrderQueues();

        SpatialGrid.Resize(map.WorldWidth, map.WorldHeight);
        if (reuseStaticPathing)
            Pathing.ResetDynamicObstacles();
        else
        {
            Pathing.BakeFromMap(map);
            if (!map.IsProcedural && Props.ActiveCount > 0)
                Props.SyncAllPropObstacles(this);
        }
    }

    public void Step(float dt)
    {
        if (CurrentMap == null || dt <= 0f) return;

        var startTs = System.Diagnostics.Stopwatch.GetTimestamp();
        bool stasis = Dungeons.IsOverworldStasisActive;
        if (!stasis)
        {
            TickNumber++;
            Pathing.FlowCache?.AdvanceTick();
            Clock.SyncAtmosphere(Ecology.EclipseVisualIntensity, Ecology.Season.WinterSnowFactor);
            Clock.Step(dt);
            Pathing.StepDirtySectors(maxSectorsPerTick: 2);
            Props.Step(this, dt);
            Colony.Step(this, dt);
            Commanders.Step(this, dt);
            Ecology.Step(this, dt);
            WorldEcology.Step(this, dt);
            Empire.Step(this, dt);
            Director.Step(this, dt);
            Titans.Step(this, dt);
            Naval.Step(this, dt);
            Waygates.Step(this, dt);
            Governance.Step(this, dt);
            Terraforming.Step(this, dt);
            WarForge.Step(this, dt);
            Mercenaries.Step(this, dt);
            Trade.Step(this, dt);
            Academy.Step(this, dt);
            Progression.Step(this, dt);
        }
        Dungeons.Step(this, dt);

        int activeCount = Store.ActiveCount;
        if (activeCount == 0)
        {
            if (!stasis && Actors.Catalog != null) SkillCombat.Step(this, dt);
            if (!stasis) Triggers.Step(this, Registry, dt);
            LastStepMs = 0;
            return;
        }

        Store.SnapshotPositions();
        SpatialGrid.Build(Store);

        if (Registry != null)
        {
            if (!stasis) Economy.Step(this, Registry, dt, IncomeMultiplier);
            Combat.Step(this, Registry, dt);
        }
        if (!stasis && Actors.Catalog != null)
        {
            SkillCombat.Step(this, dt);
        }
        if (!stasis)
        {
            Fog.Step(this);
            Triggers.Step(this, Registry, dt);
        }

        float worldW = CurrentMap.WorldWidth;
        float worldH = CurrentMap.WorldHeight;
        int tileW = CurrentMap.TileWidth;
        int tileH = CurrentMap.TileHeight;
        float invTileW = 1f / tileW;
        float invTileH = 1f / tileH;
        float gridInvCell = 1f / SpatialHashGrid.CellSize;
        int gridW = SpatialGrid.GridWidth;
        int gridH = SpatialGrid.GridHeight;

        FlowFieldCache? flowCache = Pathing.FlowCache;
        LocalAStar localAStar = Pathing.LocalAStar;

        var mvTs = System.Diagnostics.Stopwatch.GetTimestamp();
        int numChunks = (activeCount + ParallelChunkSize - 1) / ParallelChunkSize;
        if (numChunks <= 1)
        {
            RunMovementChunkFast(
                0, activeCount, activeCount, TickNumber, dt,
                worldW, worldH, tileW, tileH, invTileW, invTileH,
                gridInvCell, gridW, gridH,
                flowCache, localAStar);
        }
        else
        {
            _stepActiveCount = activeCount;
            _stepDt = dt;
            _stepWorldW = worldW; _stepWorldH = worldH;
            _stepTileW = tileW; _stepTileH = tileH;
            _stepInvTileW = invTileW; _stepInvTileH = invTileH;
            _stepGridInvCell = gridInvCell; _stepGridW = gridW; _stepGridH = gridH;
            _stepFlowCache = flowCache;
            _stepLocalAStar = localAStar;
            _movementChunkAction ??= RunMovementChunkDispatch;
            Parallel.For(0, numChunks, _movementChunkAction);
        }
        ActorMotionSystem.StepUnitsPostSnapshot(this, dt);
        LastMovementMs = System.Diagnostics.Stopwatch.GetElapsedTime(mvTs).TotalMilliseconds;

        var fdTs = System.Diagnostics.Stopwatch.GetTimestamp();
        LastFlowReqCount = _pendingFlowReqs.Count;
        DrainPendingFlowRequests(flowCache);
        LastFlowDrainMs = System.Diagnostics.Stopwatch.GetElapsedTime(fdTs).TotalMilliseconds;
        DrainPendingQueueAdvances();
        Kinematics.Step(this, Registry, dt);

        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(startTs);
        LastStepMs = elapsed.TotalMilliseconds;
    }

    public void Dispose()
    {
        Pathing.Dispose();
    }
}
