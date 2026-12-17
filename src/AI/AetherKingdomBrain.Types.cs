using System;
using System.Collections.Generic;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public sealed partial class AetherKingdomBrain
{
    public enum BaseZoneKind : byte
    {
        Main = 0,
        ResourceOutpost = 1,
        ForwardOutpost = 2
    }

    public enum BaseZoneStage : byte
    {
        Expanding = 0,
        Active = 1
    }

    public sealed class BaseZone
    {
        public int ZoneId;
        public BaseZoneKind Kind;
        public BaseZoneStage Stage = BaseZoneStage.Active;
        public float X;
        public float Y;
        public float Radius = 680f;
        public bool Destroyed;
        public bool UnderAttack;
        public bool WasUnderAttack;
        public float UnderAttackSec;
        public float AttackDecaySec;
        public bool HasFactory;
        public bool EverHadFactory;
        public bool NeedsBuilderFallback;
        public int BuildingCount;
        public int BuilderCount;
        public int IdleBuilderCount;
        public int EnemiesInBaseCount;
        public float BuildTimerSec;
        public float TransferTimerSec;
        public float BuilderCheckTimerSec;
        public float DefendTimerSec;
        public float EmptyAbandonTimerSec;
        public float PromoteTimerSec;
        public float ProductionCharge;
        public float BuildScore;
        public int TransferredBuildersCount;
        public int SuccessfulBuilds;
        public int FailedBuilds;
        public ushort LastBuildTypeId;
        public long CreatedTick;
        public long LastRallyTick;

        public readonly List<UnitHandle> BuildingsInBase = new(24);
        public readonly List<UnitHandle> DamagedOrIncompleteBuildings = new(8);
        public readonly List<UnitHandle> BuildersInBase = new(8);

        public bool Contains(float wx, float wy, float extraRadius = 0f)
        {
            float r = Radius + extraRadius;
            float dx = wx - X;
            float dy = wy - Y;
            return dx * dx + dy * dy <= r * r;
        }

        public float DistSq(float wx, float wy)
        {
            float dx = wx - X;
            float dy = wy - Y;
            return dx * dx + dy * dy;
        }
    }

    public enum SquadDomain : byte
    {
        Ground = 0,
        Hover = 1,
        AirWing = 2,
        Naval = 3
    }

    public enum SquadState : byte
    {
        Gathering = 0,
        Attacking = 1,
        Defending = 2,
        Retreating = 3,
        AmphibiousCrossing = 4
    }

    public sealed class AiSquad
    {
        public int Id;
        public SquadDomain Domain;
        public SquadState State;
        public bool IsDefense;
        public bool IsNaval;
        public bool Launched;
        public bool StagingActive;
        public bool StagingSpotPicked;
        public int DesiredSize = 8;
        public int AnchorBaseZoneId;
        public UnitHandle TargetUnit = UnitHandle.Invalid;
        public readonly List<UnitHandle> Members = new(24);
        public float StagingX;
        public float StagingY;
        public float TargetX;
        public float TargetY;
        public long CreatedTick;
        public long LastProgressTick;
        public float LastCenterX;
        public float LastCenterY;
        public float GatherTimerRw;
        public float LaunchDelayRw;
        public float ReissueTimerRw;
        public float StagingRetryRw;
        public float StagingTimeoutRw;
        public float ActiveAgeRw;
        public float DefendTimerRw;
        public UnitHandle Transport;
        public bool TransportDispatched;
    }

    public enum GoalKind : byte
    {
        None = 0,
        UpgradeBuilding = 1,
        BuildStructure = 2,
        TrainCapitalUnit = 3
    }

    public sealed class TeamState
    {
        public bool IsAiControlled;
        public int AiDifficulty;
        public FactionKind Kind = FactionKind.AIKingdom;
        public KingdomRace Race = KingdomRace.Solarian;
        public byte ArchetypeId;
        public PersonalityVector Personality;
        public VassalBonusKind VassalBonus;
        public SimLodTier LodTier = SimLodTier.TierA_ActiveTactical;
        public bool LodOverrideActive;
        public SimLodTier LodOverrideTier;
        public StrategicKingdomState Strategic;
        public readonly float[] EnemyTagExposure = new float[16];
        public float TagMemoryTimer;
        public float KingdomActionTimer;
        public int MaterializeBudgetLeft;

        public GoalKind Goal;
        public UnitHandle GoalTargetUnit = UnitHandle.Invalid;
        public ushort GoalUnitTypeId;
        public float GoalCost;
        public long GoalExpireTick;
        public long GoalCooldownUntilTick;
        public int ConsecutiveUpgradeGoals;

        public long LastFabWantedTick = -99999;
        public int LastFabPrice = 1500;
        public int UpgradeScanCursor;

        public bool LandConnectedToEnemy = true;
        public bool HoverConnectedToEnemy = true;
        public bool PoolsReachableByLand = true;
        public bool PoolsReachableByHover = true;
        public bool HasWaterAccess;
        public bool ConnectivityInitialized;
        public EnemyThreatProfile CachedThreat;

        public float MacroTimer;
        public float ProdTimer;
        public float TacticsTimer;
        public float StrategicTimer;
        public float ConnectivityTimer;

        public float OutpostDefendTimerRw;
        public float EscortTimerRw;
        public float AllyRescueTimerRw;
        public float PatrolTimerRw;
        public UnitHandle PrimaryTarget = UnitHandle.Invalid;
        public UnitHandle SecondaryTarget = UnitHandle.Invalid;
        public int AttackSquadCounter;
        public int AttackSquadsLaunched;
        public int DefenseSquadCounter;
        public bool DefensivePersonality;
        public readonly Dictionary<int, int> EscortCounts = new();
        public readonly Dictionary<int, (float X, float Y)> TransportDrops = new();

        public float RallyTimerSec;
        public float ExpandPoolTimerSec;
        public float ExpandForwardTimerSec;
        public float BatchUpgradeTimerSec;
        public float BatchUpgradeWaitSec;
        public bool InitialPoolBasesScanned;
        public int NextBaseZoneId = 1;
        public int BaseExpansionCount;
        public bool IsDefeated;
        public ulong RngState = 1;

        public long LastTransportQueuedTick = -99999;
        public int NextSquadId = 1;
        public readonly List<BaseZone> BaseZones = new(6);
        public readonly List<AiSquad> Squads = new(12);

        public void SeedRng(int teamId, int matchSeed)
        {
            ulong s = unchecked((ulong)matchSeed * 6364136223846793005UL + (ulong)(teamId + 1) * 1442695040888963407UL + 0x9E3779B97F4A7C15UL);
            RngState = s == 0 ? 0x9E3779B97F4A7C15UL : s;
        }

        public double NextDouble()
        {
            ulong x = RngState;
            if (x == 0) x = 0x9E3779B97F4A7C15UL;
            x ^= x >> 12;
            x ^= x << 25;
            x ^= x >> 27;
            RngState = x;
            ulong v = (x * 2685821657736338717UL) >> 11;
            return v * (1.0 / (1UL << 53));
        }

        public float NextFloat(float minInclusive, float maxInclusive)
            => minInclusive + (float)NextDouble() * (maxInclusive - minInclusive);

        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            return minInclusive + (int)(NextDouble() * (maxExclusive - minInclusive));
        }

        public void SetGoal(GoalKind kind, ushort typeId, float cost, long nowTick, int durationTicks)
            => SetGoal(kind, UnitHandle.Invalid, typeId, cost, nowTick, durationTicks);

        public void SetGoal(GoalKind kind, UnitHandle targetUnit, ushort typeId, float cost, long nowTick, int durationTicks)
        {
            Goal = kind;
            GoalTargetUnit = targetUnit;
            GoalUnitTypeId = typeId;
            GoalCost = cost;
            GoalExpireTick = nowTick + durationTicks;
        }

        public void ClearGoal(long nowTick = 0, int cooldownTicks = 0)
        {
            Goal = GoalKind.None;
            GoalTargetUnit = UnitHandle.Invalid;
            GoalUnitTypeId = 0;
            GoalCost = 0f;
            GoalExpireTick = 0;
            if (cooldownTicks > 0 || nowTick > 0)
                GoalCooldownUntilTick = nowTick + cooldownTicks;
        }

        public bool HasActiveGoal(long nowTick, SimWorld? world = null)
        {
            if (Goal == GoalKind.None || nowTick >= GoalExpireTick || GoalCost <= 0f)
            {
                if (Goal != GoalKind.None) ClearGoal(nowTick, 75);
                return false;
            }
            if ((Goal == GoalKind.UpgradeBuilding || Goal == GoalKind.TrainCapitalUnit) &&
                GoalTargetUnit.IsValid && world != null && !world.Store.IsAlive(GoalTargetUnit))
            {
                ClearGoal(nowTick, 45);
                return false;
            }
            return true;
        }

        public bool IsSavingActive(double credits, long nowTick, SimWorld? world = null)
            => HasActiveGoal(nowTick, world) && credits < GoalCost;

        public double GetProtectedReserve(long nowTick, SimWorld? world = null)
            => HasActiveGoal(nowTick, world) ? GoalCost : 0.0;
    }
}
