using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

/// <summary>
/// Aether Crown AI subsystem: 32x32 map threat grid (ground/air/naval/defense/cloaked),
/// real-radius Anti-Nuke &amp; Turret Density per-cell, per-BaseZone vs distant force tracking,
/// AllyUnderAttack distress detection, resource pool ownership, and strict builder exclusion.
/// </summary>
public sealed partial class WWIntel
{
    public const int MAX_TEAMS = EconomyAndBuildSystem.MaxTeams;
    public const int MaxTeams = MAX_TEAMS;
    public const int GRID_N = 32;
    public const int GridN = GRID_N;
    public const float DefaultAntiNukeCoverRadius = 1150f;

    public readonly record struct AntiNukeBubble(float X, float Y, int Ammo, float Radius);

    public readonly record struct ThreatBreakdown(
        float GroundPower,
        float AirPower,
        float NavalPower,
        float DefensePower,
        int CloakedCount);

    public sealed class BaseZoneIntel
    {
        public int BaseIndex;
        public float X;
        public float Y;
        public float Radius;
        public int NearFriendlyCombatCount;
        public float NearFriendlyCombatPower;
        public float NearEnemyGroundPower;
        public float NearEnemyAirPower;
        public float NearEnemyNavalPower;
        public float NearEnemyDefensePower;
        public int NearEnemyCloakedCount;
    }

    public sealed class GridCell
    {
        public readonly float[] TeamPower = new float[MaxTeams];
        public readonly float[] TeamGroundPower = new float[MaxTeams];
        public readonly float[] TeamAirPower = new float[MaxTeams];
        public readonly float[] TeamNavalPower = new float[MaxTeams];
        public readonly float[] TeamDefensePower = new float[MaxTeams];
        public readonly int[] TeamCloakedCount = new int[MaxTeams];
        public readonly float[] TeamBuildingValue = new float[MaxTeams];
        public readonly float[] TeamTurretDensity = new float[MaxTeams];
        public readonly int[] TeamAntiNukeAmmoCover = new int[MaxTeams];
        public readonly int[] TeamAA = new int[MaxTeams];
        public readonly int[] TeamUnitCount = new int[MaxTeams];
        public readonly int[] TeamAnchorSlot = new int[MaxTeams];
        public readonly float[] TeamAnchorScore = new float[MaxTeams];
        public readonly int[] TeamLandAnchorSlot = new int[MaxTeams];
        public readonly float[] TeamLandAnchorScore = new float[MaxTeams];
        public readonly List<int> Units = new(16);

        public void Reset()
        {
            Array.Clear(TeamPower);
            Array.Clear(TeamGroundPower);
            Array.Clear(TeamAirPower);
            Array.Clear(TeamNavalPower);
            Array.Clear(TeamDefensePower);
            Array.Clear(TeamCloakedCount);
            Array.Clear(TeamBuildingValue);
            Array.Clear(TeamTurretDensity);
            Array.Clear(TeamAntiNukeAmmoCover);
            Array.Clear(TeamAA);
            Array.Clear(TeamUnitCount);
            Array.Fill(TeamAnchorSlot, -1);
            Array.Fill(TeamAnchorScore, -1f);
            Array.Fill(TeamLandAnchorSlot, -1);
            Array.Fill(TeamLandAnchorScore, -1f);
            Units.Clear();
        }
    }

    public sealed class TeamSnapshot
    {
        public int TeamId;
        public bool Alive;
        public int TotalUnits;
        public int OwnUnitCount;
        public int BugUnitCount;
        public int NonBugUnitCount;
        public bool IsBugFaction => BugUnitCount > 0 && BugUnitCount >= NonBugUnitCount;
        public int TotalBuildings;
        public int TotalCombatUnits;
        public float TotalCombatPower;
        public int EstimatedIncome;

        public int GroundArmor, Artillery, GroundAA;
        public int AirTotal, AirInterceptor, AirBomber, AirGunship;
        public int NavalSurface, NavalAA, NavalSub, NavalSiege;
        public int Experimentals;
        public int LandLockedCombat;
        public int HoverCombat;
        public int Builders, CombatEngineers, Transports;
        public int FactoriesLand, FactoriesAir, FactoriesSea, FactoriesMech, FactoriesExp;
        public int Extractors, Fabricators, TurretsGround, TurretsAA, LaserDefs, RepairBays, Outposts;
        public int NukeSilos, AntiNukes;
        public int BaseCount;

        public float CenterX, CenterY;
        public bool UnderMajorAttack;
        public bool HasSafeNearbyPool;
        public float DistressX, DistressY, DistressThreat;

        public bool AllyUnderAttack;
        public int AllyDistressTeamId = -1;
        public float AllyDistressX, AllyDistressY, AllyDistressThreat;

        public UnitHandle AttackedBuilding = UnitHandle.Invalid;
        public UnitHandle AttackedBuildingAttacker = UnitHandle.Invalid;
        public float AttackedBuildingX, AttackedBuildingY;
        public float AttackedBuildingScore = -1f;

        public int NearBaseCombatUnits;
        public float NearBaseCombatPower;
        public int DistantCombatUnits;
        public float DistantCombatPower;

        public readonly List<UnitHandle> CommandCenters = new();
        public readonly List<UnitHandle> Factories = new();
        public readonly List<UnitHandle> BuildersList = new();
        public readonly List<UnitHandle> NukeSiloList = new();
        public readonly List<UnitHandle> AntiNukeList = new();
        public readonly List<UnitHandle> RepairBayList = new();
        public readonly List<UnitHandle> UpgradableBuildings = new();
        public readonly List<UnitHandle> CombatUnits = new();
        public readonly List<UnitHandle> IdleCombatUnits = new();
        public readonly List<UnitHandle> AvailableCombatUnits = new();
        public readonly List<UnitHandle> DamagedTitans = new();
        public readonly List<UnitHandle> VipUnits = new();
        public readonly List<UnitHandle> EscortCandidates = new();
        public readonly List<UnitHandle> PatrolCandidates = new();
        public readonly List<UnitHandle> TransportsList = new();
        public readonly List<UnitHandle> LoadedTransports = new();
        public readonly List<AntiNukeBubble> AntiNukeBubbles = new();
        public readonly List<BaseZoneIntel> BaseZonesIntel = new();

        public List<UnitHandle> AllCombatUnits => CombatUnits;

        public void Reset(int id)
        {
            TeamId = id;
            Alive = false;
            TotalUnits = OwnUnitCount = BugUnitCount = NonBugUnitCount = TotalBuildings = TotalCombatUnits = 0;
            TotalCombatPower = 0f;
            EstimatedIncome = 0;

            GroundArmor = Artillery = GroundAA = 0;
            AirTotal = AirInterceptor = AirBomber = AirGunship = 0;
            NavalSurface = NavalAA = NavalSub = NavalSiege = 0;
            Experimentals = LandLockedCombat = HoverCombat = Builders = CombatEngineers = Transports = 0;
            FactoriesLand = FactoriesAir = FactoriesSea = FactoriesMech = FactoriesExp = 0;
            Extractors = Fabricators = TurretsGround = TurretsAA = LaserDefs = RepairBays = Outposts = 0;
            NukeSilos = AntiNukes = BaseCount = 0;
            CenterX = CenterY = 0f;
            UnderMajorAttack = HasSafeNearbyPool = false;
            DistressX = DistressY = DistressThreat = 0f;
            AllyUnderAttack = false;
            AllyDistressTeamId = -1;
            AllyDistressX = AllyDistressY = AllyDistressThreat = 0f;
            AttackedBuilding = UnitHandle.Invalid;
            AttackedBuildingAttacker = UnitHandle.Invalid;
            AttackedBuildingX = AttackedBuildingY = 0f;
            AttackedBuildingScore = -1f;
            NearBaseCombatUnits = DistantCombatUnits = 0;
            NearBaseCombatPower = DistantCombatPower = 0f;

            CommandCenters.Clear();
            Factories.Clear();
            BuildersList.Clear();
            NukeSiloList.Clear();
            AntiNukeList.Clear();
            RepairBayList.Clear();
            UpgradableBuildings.Clear();
            CombatUnits.Clear();
            IdleCombatUnits.Clear();
            AvailableCombatUnits.Clear();
            DamagedTitans.Clear();
            VipUnits.Clear();
            EscortCandidates.Clear();
            PatrolCandidates.Clear();
            TransportsList.Clear();
            LoadedTransports.Clear();
            AntiNukeBubbles.Clear();
            BaseZonesIntel.Clear();
        }
    }

    public readonly TeamSnapshot[] Teams = new TeamSnapshot[MaxTeams];
    public readonly GridCell[] Grid = new GridCell[GridN * GridN];
    public int AliveTeamCount { get; private set; }
    public float MapWidth { get; private set; } = 2000f;
    public float MapHeight { get; private set; } = 2000f;
    public float CellW { get; private set; } = 100f;
    public float CellH { get; private set; } = 100f;

    public int PoolCount { get; private set; }
    public float[] PoolX { get; private set; } = Array.Empty<float>();
    public float[] PoolY { get; private set; } = Array.Empty<float>();
    public int[] PoolOwnerTeam { get; private set; } = Array.Empty<int>();

    private long _lastRefreshTick = -9999;
    private readonly double[] _sumXScratch = new double[MaxTeams];
    private readonly double[] _sumYScratch = new double[MaxTeams];
    private readonly int[] _posCountScratch = new int[MaxTeams];

    public WWIntel()
    {
        for (int i = 0; i < MaxTeams; i++) Teams[i] = new TeamSnapshot { TeamId = i };
        for (int i = 0; i < Grid.Length; i++) Grid[i] = new GridCell();
    }

    public void ResetAll() => _lastRefreshTick = -9999;

    public TeamSnapshot GetTeam(int teamId)
        => (uint)teamId < MaxTeams ? Teams[teamId] : Teams[0];

    public void EnsureUpdated(
        SimWorld world,
        WWUnitCatalog catalog,
        int refreshTicks,
        AetherKingdomBrain.TeamState[]? states = null,
        float baseZoneRadius = 680f)
    {
        int effectiveRefresh = world.Store.ActiveCount < 600 ? Math.Min(refreshTicks, 30) : refreshTicks;
        if (world.TickNumber - _lastRefreshTick < effectiveRefresh && _lastRefreshTick >= 0)
            return;

        _lastRefreshTick = world.TickNumber;
        Rebuild(world, catalog, states, baseZoneRadius);
    }

    public void Rebuild(
        SimWorld world,
        WWUnitCatalog catalog,
        AetherKingdomBrain.TeamState[]? states = null,
        float baseZoneRadius = 680f)
    {
        for (int i = 0; i < MaxTeams; i++) Teams[i].Reset(i);
        for (int i = 0; i < Grid.Length; i++) Grid[i].Reset();

        if (world.CurrentMap == null) return;

        MapWidth = WWMapBridge.GetMapWidth(world);
        MapHeight = WWMapBridge.GetMapHeight(world);
        CellW = MathF.Max(1f, MapWidth / GridN);
        CellH = MathF.Max(1f, MapHeight / GridN);

        int pCount = WWMapBridge.GetPoolCount(world);
        if (pCount > 0)
        {
            if (PoolX.Length != pCount)
            {
                PoolX = new float[pCount];
                PoolY = new float[pCount];
                PoolOwnerTeam = new int[pCount];
            }
            PoolCount = pCount;
            for (int i = 0; i < pCount; i++)
            {
                PoolX[i] = WWMapBridge.GetPoolWorldX(world, i);
                PoolY[i] = WWMapBridge.GetPoolWorldY(world, i);
                PoolOwnerTeam[i] = -1;
            }
        }
        else
        {
            PoolCount = 0;
        }

        double[] sumX = _sumXScratch;
        double[] sumY = _sumYScratch;
        int[] posCount = _posCountScratch;
        Array.Clear(sumX);
        Array.Clear(sumY);
        Array.Clear(posCount);

        UnitStore store = world.Store;
        int active = store.ActiveCount;
        long nowTick = world.TickNumber;

        for (int i = 0; i < active; i++)
        {
            int s = store.ActiveIndices[i];
            int tid = store.TeamId[s];
            if ((uint)tid >= MaxTeams) continue;

            TeamSnapshot ts = Teams[tid];
            ts.Alive = true;
            ts.TotalUnits++;
            ts.OwnUnitCount++;

            float x = store.PosX[s];
            float y = store.PosY[s];
            bool inTransport = (store.Flags[s] & UnitFlags.CarriedInTransport) != 0;
            bool isUnderConstruct = (store.Flags[s] & UnitFlags.UnderConstruction) != 0;
            bool isBuilding = (store.Flags[s] & UnitFlags.Building) != 0;

            int gx = ClampGrid((int)(x / CellW));
            int gy = ClampGrid((int)(y / CellH));
            GridCell cell = Grid[gy * GridN + gx];
            cell.Units.Add(s);

            WWUnitProfile? prof = catalog.Get(store.TypeId[s]);
            if (prof == null) continue;

            if (!inTransport)
            {
                sumX[tid] += x;
                sumY[tid] += y;
                posCount[tid]++;
            }

            if (isBuilding) ts.TotalBuildings++;

            if (!inTransport)
            {
                AccumulateGridCellStats(world, store, s, tid, x, y, isBuilding, prof, cell);
            }

            if (isBuilding && !inTransport)
            {
                // 4500ms ~ 135 ticks, 7000ms ~ 210 ticks @30Hz
                long age = nowTick - store.LastDamagedTick[s];
                if (store.LastDamagedTick[s] >= 0 &&
                    (age <= 135 || (store.Hp[s] < store.MaxHp[s] * 0.92f && age <= 210)))
                {
                    float atkScore = prof.Price
                                     + (prof.IsCommandCenter ? 20000f : 0f)
                                     + (prof.IsFabricator ? 3500f : 0f)
                                     + (prof.Role == WWRole.FACTORY_EXP ? 12000f : 0f);
                    if (atkScore > ts.AttackedBuildingScore)
                    {
                        ts.AttackedBuildingScore = atkScore;
                        ts.AttackedBuilding = new UnitHandle(s, store.Gen[s]);
                        ts.AttackedBuildingX = x;
                        ts.AttackedBuildingY = y;
                        int atkSlot = store.LastAttackerSlot[s];
                        if (atkSlot >= 0 && (uint)atkSlot < UnitStore.Capacity &&
                            (store.Flags[atkSlot] & UnitFlags.Active) != 0 &&
                            world.AreTeamsHostile(tid, store.TeamId[atkSlot]))
                        {
                            ts.AttackedBuildingAttacker = new UnitHandle(atkSlot, store.Gen[atkSlot]);
                        }
                    }
                }
            }

            ClassifyUnitIntoSnapshot(world, store, s, tid, x, y, isBuilding, isUnderConstruct, inTransport, prof, ts);
        }

        FinalizeTeamSnapshots(world, nowTick, sumX, sumY, posCount, states, baseZoneRadius);
    }
}
