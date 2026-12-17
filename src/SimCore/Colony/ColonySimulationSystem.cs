using System;
using AetherCrown.Map;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public enum PendingColonyDispatchKind : byte
{
    None = 0,
    Famine = 1,          // DSP_05
    LowHappiness = 2,    // DSP_06
    Plague = 3,          // DSP_07
    ConvoyThreatened = 4,// DSP_08
    MassStrike = 5,      // DSP_17
    ElderRetired = 6,    // DSP_55
    ChildGraduated = 7   // DSP_56
}

public struct PendingColonyDispatch
{
    public PendingColonyDispatchKind Kind;
    public short SettlementId;
    public float WorldX;
    public float WorldY;
}

/// <summary>
/// Deterministic 30Hz zero-allocation simulation for Settlements (T0..T3), 4-Season Farming,
/// Automated Supply Convoys (materialized + Virtual LOD), and Hybrid Citizen Sim (100 visual Chibi + Cohort).
/// </summary>
public sealed partial class ColonySimulationSystem
{
    public const int MaxSupplyRoutes = 256;
    public const int MaxVisualCitizens = 512;
    public const int MobileVisualCitizenCap = 30;
    public const int MaxPendingDispatches = 16;

    public int EffectiveVisualCitizenCap { get; set; } = MaxVisualCitizens;
    public bool SingleMainHallPerTeam { get; set; } = true;

    public SettlementStore Settlements { get; } = new();
    public readonly SupplyRouteSlot[] Routes = new SupplyRouteSlot[MaxSupplyRoutes];
    public readonly VisualCitizenSlot[] Citizens = new VisualCitizenSlot[MaxVisualCitizens];
    public readonly PendingColonyDispatch[] PendingDispatches = new PendingColonyDispatch[MaxPendingDispatches];
    internal struct BlockingColonyBox { public float PosX, PosY, HalfW, HalfH; }
    private const int MaxRtsCachedBoxes = 128;
    internal readonly BlockingColonyBox[] _blockingBoxes = new BlockingColonyBox[SettlementStore.MaxColonyBuildings + MaxRtsCachedBoxes];
    private readonly BlockingColonyBox[] _rtsBoxes = new BlockingColonyBox[MaxRtsCachedBoxes];
    internal readonly ulong[] _blockBloom = new ulong[16];
    internal int _blockingBoxCount;
    internal int _colonyBlockingBoxCount;
    private int _rtsBoxCount;
    private int _cachedRtsBuildingTotal = -1;
    internal bool _hasUncachedRtsBuildings;
    internal float _blockMinX, _blockMaxX, _blockMinY, _blockMaxY;
    internal int _citizenAStarBudget;
    private readonly ushort[] _cohortTmpKids = new ushort[SettlementStore.MaxSettlements];
    private readonly ushort[] _cohortTmpAdults = new ushort[SettlementStore.MaxSettlements];
    private readonly ushort[] _cohortTmpElders = new ushort[SettlementStore.MaxSettlements];
    private readonly ushort[] _cohortTmpMales = new ushort[SettlementStore.MaxSettlements];
    private readonly ushort[] _cohortTmpFemales = new ushort[SettlementStore.MaxSettlements];
    private readonly ushort[] _cohortTmpSick = new ushort[SettlementStore.MaxSettlements];
    private readonly ushort[] _cohortTmpStrikes = new ushort[SettlementStore.MaxSettlements];
    private readonly ushort[] _cohortTmpCount = new ushort[SettlementStore.MaxSettlements];
    private readonly float[] _cohortTmpH = new float[SettlementStore.MaxSettlements];
    private readonly float[] _cohortTmpM = new float[SettlementStore.MaxSettlements];
    private readonly float[] _cohortTmpF = new float[SettlementStore.MaxSettlements];
    private SimWorld? _boundWorld;
    private ActorProfileStore? _actorStore;
    private ActorMotionStore? _motionStore;
    private readonly ActorMotionStore _fallbackMotionStore = new();
    private readonly uint[] _citizenCarcassGen = new uint[MaxVisualCitizens];
    private int _citizenSpawnSerial;
    private long _lastWorldTick = -1;
    private long _stepTick;
    private int _activeUpgradeCount;

    internal int CitizenSpawnSerial { get => _citizenSpawnSerial; set => _citizenSpawnSerial = value; }
    internal long LastWorldTick { get => _lastWorldTick; set => _lastWorldTick = value; }
    internal long StepTick { get => _stepTick; set => _stepTick = value; }

    internal ActorMotionStore Motions => _motionStore ?? _fallbackMotionStore;

    public void BindActorStore(ActorProfileStore? store, ActorMotionStore? motionStore = null)
    {
        _actorStore = store;
        _motionStore = motionStore;
    }

    public int RouteCount { get; private set; }
    public int VisualCitizenCount { get; private set; }
    public int PendingDispatchCount { get; private set; }

    public int MatchSeed { get; private set; } = 4242;
    public SeasonKind CurrentSeason { get; private set; } = SeasonKind.Spring;
    public SeasonKind? SeasonOverride { get; set; }
    public float AgeTicksPerYear { get; set; } = 5400f; // 3.0 min at 30Hz (configurable for tests)
    public float CitizenHungerRatePerSec { get; set; } = 0.16f;
    public float CitizenMoodDecayPerSec { get; set; } = 0.032f;
    public float CameraFocusX { get; set; }
    public float CameraFocusY { get; set; }
    public float CameraActiveRadiusPx { get; set; } = 1600f;

    public int VisualBirthCount { get; private set; }
    public int VisualDeathCount { get; private set; }
    public int TotalConvoyDeliveries { get; private set; }

    public void Reset(int matchSeed)
    {
        MatchSeed = matchSeed;
        Settlements.Clear();
        _fallbackMotionStore.Clear();
        _motionStore?.Clear();
        Array.Clear(Routes);
        Array.Clear(Citizens);
        Array.Clear(PendingDispatches);
        Array.Clear(_citizenCarcassGen);
        RouteCount = 0;
        VisualCitizenCount = 0;
        PendingDispatchCount = 0;
        _citizenSpawnSerial = 0;
        _lastWorldTick = -1;
        _stepTick = 0;
        _activeUpgradeCount = 0;
        _rtsBoxCount = 0;
        _cachedRtsBuildingTotal = -1;
        _hasUncachedRtsBuildings = false;
        _blockingBoxCount = 0;
        _colonyBlockingBoxCount = 0;
        Array.Clear(_blockBloom);
        _boundWorld = null;
        SeasonOverride = null;
        CurrentSeason = SeasonKind.Spring;
        AgeTicksPerYear = 5400f;
        CitizenHungerRatePerSec = 0.16f;
        CitizenMoodDecayPerSec = 0.032f;
        VisualBirthCount = 0;
        VisualDeathCount = 0;
        TotalConvoyDeliveries = 0;
        SingleMainHallPerTeam = true;
    }

    public int DrainPendingDispatches(Span<PendingColonyDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++)
            dest[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++)
                PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else
        {
            PendingDispatchCount = 0;
        }
        return n;
    }

    private void PushDispatch(PendingColonyDispatchKind kind, short sid, float wx, float wy)
    {
        for (int i = 0; i < PendingDispatchCount; i++)
        {
            if (PendingDispatches[i].Kind == kind && PendingDispatches[i].SettlementId == sid)
                return;
        }
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++)
                PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingColonyDispatch
        {
            Kind = kind,
            SettlementId = sid,
            WorldX = wx,
            WorldY = wy
        };
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f) return;
        _boundWorld = world;

        CurrentSeason = SeasonOverride ?? world.Ecology.Season.CurrentSeason;
        long worldTick = world.TickNumber;
        if (worldTick != _lastWorldTick)
        {
            _lastWorldTick = worldTick;
            _stepTick = worldTick;
        }
        else
        {
            _stepTick++;
        }
        long tick = _stepTick;

        Settlements.SyncBuildingFootprints(world);
        RebuildBlockingColonyBoxCache();
        StepColonyBuildings(world, dt);
        StepSettlements(world, tick, dt);
        StepConvoys(world, dt);
        StepCitizens(world, tick, dt);
    }

    internal void StepCitizensStandalone(SimWorld world, float dt)
    {
        _boundWorld = world;
        long worldTick = world.TickNumber;
        if (worldTick != _lastWorldTick)
        {
            _lastWorldTick = worldTick;
            _stepTick = worldTick;
        }
        else
        {
            _stepTick++;
        }
        Settlements.SyncBuildingFootprints(world);
        RebuildBlockingColonyBoxCache();
        StepCitizens(world, _stepTick, dt);
    }

    private void StepColonyBuildings(SimWorld world, float dt)
    {
        if (_activeUpgradeCount > 0)
        {
            for (int sid = 0; sid < Settlements.SettlementCount; sid++)
            {
                if (!Settlements.Active[sid] || Settlements.IsMainHallUpgrading[sid] == 0) continue;
                Settlements.MainHallUpgradeRemainingSec[sid] -= dt;
                int hIdx = Settlements.HallBuildingIdx[sid];
                if ((uint)hIdx < (uint)Settlements.BuildingCount && Settlements.Buildings[hIdx].Active != 0)
                {
                    Settlements.Buildings[hIdx].IsUpgrading = 1;
                    Settlements.Buildings[hIdx].UpgradeDurationSec = Settlements.MainHallUpgradeDurationSec[sid];
                    Settlements.Buildings[hIdx].UpgradeRemainingSec = MathF.Max(0f, Settlements.MainHallUpgradeRemainingSec[sid]);
                }
                if (Settlements.MainHallUpgradeRemainingSec[sid] <= 0f)
                    CompleteMainHallUpgrade(world, sid);
            }
        }

        for (int i = 0; i < Settlements.BuildingCount; i++)
        {
            ref var b = ref Settlements.Buildings[i];
            if (b.Active == 0) continue;

            if (_activeUpgradeCount > 0 && b.Kind == ColonyBuildingKind.WardBanner && b.IsUpgrading != 0)
            {
                b.UpgradeRemainingSec -= dt;
                if (b.UpgradeRemainingSec <= 0f)
                    CompleteWardBannerUpgrade(world, i);
            }

            if (b.HeartTimerSec > 0f)
            {
                b.HeartTimerSec -= dt;
                if (b.HeartTimerSec < 0f) b.HeartTimerSec = 0f;
            }

            if (b.Kind == ColonyBuildingKind.FlowerBush && b.IsDepleted != 0)
            {
                b.RegrowTimerSec -= dt;
                if (b.RegrowTimerSec <= 0f)
                {
                    b.IsDepleted = 0;
                    b.RegrowTimerSec = 0f;
                    Settlements.RecalculateSettlementInfrastructure(b.SettlementId);
                }
            }
        }
    }

    private void StepSettlements(SimWorld world, long tick, float dt)
    {
        float seasonFarmMult = GetSeasonFarmMultiplier(CurrentSeason);
        for (int sid = 0; sid < Settlements.SettlementCount; sid++)
        {
            if (!Settlements.Active[sid]) continue;

            if (Settlements.FestivalTimerSec[sid] > 0f)
            {
                Settlements.FestivalTimerSec[sid] = MathF.Max(0f, Settlements.FestivalTimerSec[sid] - dt);
                if (Settlements.FestivalTimerSec[sid] > 0f)
                    Settlements.StatusFlags[sid] |= SettlementStatusFlags.FestivalActive;
                else
                    Settlements.StatusFlags[sid] &= ~SettlementStatusFlags.FestivalActive;
            }
            if (Settlements.FestivalCooldownSec[sid] > 0f)
                Settlements.FestivalCooldownSec[sid] = MathF.Max(0f, Settlements.FestivalCooldownSec[sid] - dt);

            // Staggered 1Hz settlement economy & cohort tick (0-alloc)
            if (((tick + sid) % 30) != 0) continue;
            const float sec = 1.0f;

            ref var c = ref Settlements.Cohorts[sid];
            int farms = Settlements.CountBuildings(sid, ColonyBuildingKind.Farm4Season);
            float tombstoneMult = 1.0f + Math.Min(5, (int)c.TombstoneCount) * 0.02f; // +2%/tombstone up to +10%
            float stanceProd = Settlements.Stance[sid] switch
            {
                CharterStance.Nurture => 0.90f,
                CharterStance.WarRequisition => 1.35f,
                _ => 1.0f
            };
            float strikeMult = c.StrikeCount > 0 ? MathF.Max(0.25f, 1.0f - (c.StrikeCount / MathF.Max(1f, c.TotalPopulation)) * 0.75f) : 1.0f;

            // Capped career performance bonuses (PHASE_24 §2.3: max +35% speed, +20% yield)
            ComputeSettlementCareerBonuses(sid, out float farmBonusMult, out float alloyBonusMult, out float tradeBonusMult);

            // 4-Season Farming -> StockRations (MiracleWarmth keeps Winter farms at 65%, TER_08 Glasshouse keeps 55%!)
            float effSeasonFarmMult = seasonFarmMult;
            if (CurrentSeason == SeasonKind.Winter)
            {
                if (world.Ecology.Season.MiracleWarmthTicks > 0) effSeasonFarmMult = 0.65f;
                else if (world.Terraforming.HasStructureInRadius(Terraforming.TerraformKind.TER_08_HeatedGlasshouse, Settlements.PosX[sid], Settlements.PosY[sid], 16f * 20f))
                    effSeasonFarmMult = 0.55f;
            }
            byte teamId = Settlements.OwnerTeam[sid];
            float lawFoodMult = teamId < EconomyAndBuildSystem.MaxTeams ? world.Governance.TeamLaws[teamId].Multipliers.FoodTaxMult : 1.0f;
            float farmRationsPerSec = farms * 0.95f * effSeasonFarmMult * tombstoneMult * strikeMult * farmBonusMult * MathF.Max(0.4f, lawFoodMult);
            if (Settlements.Profession[sid] == SettlementProfession.GranaryStead)
                farmRationsPerSec *= 1.25f;

            // Winter cold heating drain (+35% base + 0.045/pop heating load; halved under Sanctuary Miracle or TER_02 Thermal Brazier)
            float baseDrain = c.TotalPopulation * 0.01f;
            float winterDrain = CurrentSeason == SeasonKind.Winter
                ? Math.Max(0.45f, baseDrain * 1.35f + c.TotalPopulation * 0.045f)
                : baseDrain;
            if (world.Ecology.Season.MiracleWarmthTicks > 0 ||
                world.Terraforming.HasStructureInRadius(Terraforming.TerraformKind.TER_02_ThermalBrazier, Settlements.PosX[sid], Settlements.PosY[sid], 14f * 20f))
                winterDrain *= 0.50f;
            Settlements.StockRations[sid] = Math.Clamp(Settlements.StockRations[sid] + (farmRationsPerSec - winterDrain) * sec, 0f, 5000f);

            // Local Alloy / Aether Fuel generation from profession & settlement tier
            float tierProdMult = Settlements.Tier[sid] switch
            {
                SettlementTier.CitadelT3 => 1.50f,
                SettlementTier.MarketTownT2 => 1.25f,
                SettlementTier.HamletT1 => 1.00f,
                _ => 0.75f
            };
            float alloyRate = (Settlements.Profession[sid] == SettlementProfession.FoundryHamlet ? 1.5f : 0.45f) * tierProdMult;
            float fuelRate = (Settlements.Profession[sid] == SettlementProfession.AetherWellspring ? 1.1f : 0.15f) * tierProdMult;
            Settlements.StockAlloy[sid] = Math.Clamp(Settlements.StockAlloy[sid] + alloyRate * stanceProd * tombstoneMult * strikeMult * alloyBonusMult * sec, 0f, 8500f);
            Settlements.StockFuel[sid] = Math.Clamp(Settlements.StockFuel[sid] + fuelRate * stanceProd * sec, 0f, 5000f);

            // Prosperity & Loyalty
            float dPros = 0.025f;
            if (Settlements.StockRations[sid] > 100f) dPros += 0.03f;
            if (Settlements.StockRations[sid] <= 0.1f) dPros -= 0.065f;
            if (Settlements.Stance[sid] == CharterStance.Nurture) dPros += 0.033f;
            else if (Settlements.Stance[sid] == CharterStance.WarRequisition) dPros -= 0.033f;
            Settlements.Prosperity[sid] = Math.Clamp(Settlements.Prosperity[sid] + dPros * sec, 0f, 100f);

            if (Settlements.Prosperity[sid] >= 60f)
                Settlements.HighProsperitySec[sid] += sec;
            else
                Settlements.HighProsperitySec[sid] = 0f;

            float dLoy = Settlements.Stance[sid] switch
            {
                CharterStance.Nurture => 0.05f,
                CharterStance.WarRequisition => -0.042f,
                _ => 0.005f
            };
            if (Settlements.FestivalTimerSec[sid] > 0f) dLoy += 0.18f;
            if (Settlements.StockRations[sid] <= 0.1f) dLoy -= 0.06f;
            Settlements.Loyalty[sid] = Math.Clamp(Settlements.Loyalty[sid] + dLoy * sec, 0f, 100f);

            // Status Flags & Dispatches
            if (Settlements.StockRations[sid] <= 1f)
            {
                Settlements.StatusFlags[sid] |= SettlementStatusFlags.Famine;
                PushDispatch(PendingColonyDispatchKind.Famine, (short)sid, Settlements.PosX[sid], Settlements.PosY[sid]);
            }
            else
            {
                Settlements.StatusFlags[sid] &= ~SettlementStatusFlags.Famine;
            }

            if (c.StrikeCount > 0)
            {
                Settlements.StatusFlags[sid] |= SettlementStatusFlags.StrikeActive;
                PushDispatch(PendingColonyDispatchKind.MassStrike, (short)sid, Settlements.PosX[sid], Settlements.PosY[sid]);
            }
            else
            {
                Settlements.StatusFlags[sid] &= ~SettlementStatusFlags.StrikeActive;
            }

            if (c.AvgMood < 35)
                PushDispatch(PendingColonyDispatchKind.LowHappiness, (short)sid, Settlements.PosX[sid], Settlements.PosY[sid]);

            // Taxes -> Team Crowns
            float baseTaxPerSec = Settlements.Tier[sid] switch
            {
                SettlementTier.CitadelT3 => 5.5f,
                SettlementTier.MarketTownT2 => 3.0f,
                SettlementTier.HamletT1 => 1.3f,
                _ => 0.25f
            };
            float stanceTax = Settlements.Stance[sid] == CharterStance.Nurture ? 0.6f : 1.0f;
            float tax = baseTaxPerSec * (0.5f + Settlements.Prosperity[sid] / 100f) * stanceTax * strikeMult * tradeBonusMult * sec;
            TeamState team = world.Economy.GetTeam(Settlements.OwnerTeam[sid]);
            team.Credits += tax;
        }
    }

    public int CreateSupplyRoute(
        byte ownerTeam,
        int sourceSid,
        int destSid,
        ColonyResourceKind kind,
        bool autoReplace = true,
        bool virtualLod = false)
    {
        if ((uint)sourceSid >= SettlementStore.MaxSettlements || (uint)destSid >= SettlementStore.MaxSettlements || sourceSid == destSid)
            return -1;
        if (!Settlements.Active[sourceSid] || !Settlements.Active[destSid])
            return -1;

        for (int i = 0; i < MaxSupplyRoutes; i++)
        {
            if (Routes[i].Active != 0) continue;
            Routes[i] = new SupplyRouteSlot
            {
                Active = 1,
                OwnerTeam = ownerTeam,
                SourceSettlementId = (ushort)sourceSid,
                DestSettlementId = (ushort)destSid,
                ResourceKind = kind,
                Flags = (autoReplace ? SupplyRouteFlags.AutoReplace : SupplyRouteFlags.None) |
                        (virtualLod ? SupplyRouteFlags.VirtualLod : SupplyRouteFlags.None),
                ConvoyAlive = 1,
                Returning = 0,
                ConvoyX = Settlements.PosX[sourceSid],
                ConvoyY = Settlements.PosY[sourceSid],
                ConvoyHp = 450f,
                ConvoyMaxHp = 450f,
                CargoAmount = 0f,
                CargoCapacity = 120f,
                VirtualProgress01 = 0f,
                RespawnTimerSec = 0f,
                LossWindowTimerSec = 0f,
                LossCountWindow = 0,
                TripsCompleted = 0,
                Mode = SupplyRouteMode.Road,
                TargetTitanIdx = -1
            };
            LoadConvoyAtSource(ref Routes[i]);
            if (i >= RouteCount) RouteCount = i + 1;
            return i;
        }
        return -1;
    }
}
