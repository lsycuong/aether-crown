using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed class FactoryQueueState
{
    public readonly List<QueueEntry> Items = new(8);
    public bool InfiniteQueue;
    public bool HasRally;
    public float RallyX;
    public float RallyY;
    public float DoorOpenProgress; // 0 = closed, 1 = fully open (release / >78% progress)
    public float DoorHoldTimer;

    public struct QueueEntry
    {
        public ushort TypeId;
        public float ProgressSeconds;
        public float TotalSeconds;
    }
}

public sealed class ActionQueueEntry
{
    public required ActionDef Action;
    public ushort OriginalTypeId;
    public bool HasTemporaryConvert;
    public bool HasTargetPos;
    public float TargetX;
    public float TargetY;
    public float ProgressSeconds;
    public float TotalSeconds;
    public float SavedMaxSpeed;
    public bool SavedSpeedValid;
}

internal sealed class CustomUnitRuntime
{
    public Dictionary<string, float>? Resources;
    public UnitMemoryStore? Memory;
    public List<UnitStatusEffect>? StatusEffects;
    public List<(string SlotName, UnitHandle Child)>? Attachments;
    public HashSet<string>? DynamicTags;
    public List<ActionQueueEntry>? ActionQueue;
    public float GlobalActionCooldown;
    public float MoveSpeedOverride = -1f;
    public float LastKnownHp = -1f;
    public bool NeedsInitLifecycle;
    public bool CompleteAndActiveFired;
    public string? PendingEventTag;
    public double PendingEventData;
    public float PendingEventTargetX = float.NaN;
    public float PendingEventTargetY = float.NaN;
}

/// <summary>
/// Manages 20-faction economy (Credits, Extractors, Fabricators, Command Centers),
/// builder construction/repair/reclaim, factory production queues + rally points,
/// T1-&gt;T2-&gt;T3 building upgrades, transport loading/unloading, custom INI resources,
/// attachments, timed action queues, LogicBoolean evaluations, and event-driven actions.
/// </summary>
public sealed partial class EconomyAndBuildSystem
{
    public const int MaxTeams = 20;

    private readonly TeamState[] _teams = new TeamState[MaxTeams];
    private readonly TeamState _neutralTeam = new(-1, -1) { Credits = 0 };
    private readonly Dictionary<int, FactoryQueueState> _queues = new();
    private readonly Dictionary<int, List<UnitHandle>> _transportCargo = new();
    private readonly Dictionary<int, (float X, float Y)> _pendingTargetedUnload = new();
    private readonly HashSet<int> _occupiedResPools = new();

    // Sparse custom-unit runtime tables (zero heap alloc for vanilla combat units in 50K loop)
    private readonly Dictionary<int, CustomUnitRuntime> _customUnits = new();
    private readonly bool[] _needsCustomStep = new bool[UnitStore.Capacity];
    private readonly bool[] _hasQueueSlot = new bool[UnitStore.Capacity];
    private RwUnitRegistry? _boundRegistry;
    private ushort[]? _cachedStoreTypes;

    public List<int> ActiveBuilderBeamSlots { get; } = new(64);
    public List<int> ActiveAttachedSlots { get; } = new(64);
    private readonly List<ActionDef> _autoTriggerScratch = new(8);

    public EconomyAndBuildSystem()
    {
        for (int t = 0; t < MaxTeams; t++)
            _teams[t] = new TeamState(t, t);
    }

    public void BindRegistry(RwUnitRegistry registry) => _boundRegistry = registry;
    public int TeamUnitCap { get; set; } = 1000;

    public TeamState GetTeam(int teamId)
    {
        if ((uint)teamId < MaxTeams) return _teams[teamId];
        return _neutralTeam;
    }

    public void FillTeamAlliances(Span<int> dst)
    {
        int n = Math.Min(MaxTeams, dst.Length);
        for (int t = 0; t < n; t++)
            dst[t] = _teams[t].Alliance;
    }

    public void Reset(double startingCredits = 4000.0)
    {
        TeamUnitCap = 1000;
        for (int t = 0; t < MaxTeams; t++)
        {
            _teams[t] = new TeamState(t, t) { Credits = startingCredits };
        }
        _queues.Clear();
        _transportCargo.Clear();
        _pendingTargetedUnload.Clear();
        _occupiedResPools.Clear();
        _reclaimTileTargets.Clear();
        _reclaimTileHp.Clear();
        _clearedTerrainTiles.Clear();
        _customUnits.Clear();
        ActiveBuilderBeamSlots.Clear();
        ActiveAttachedSlots.Clear();
        Array.Clear(_needsCustomStep, 0, UnitStore.Capacity);
        Array.Clear(_hasQueueSlot, 0, UnitStore.Capacity);
    }

    private CustomUnitRuntime GetOrCreateRuntime(int slot, SimWorld world)
    {
        if (!_customUnits.TryGetValue(slot, out CustomUnitRuntime? rt))
        {
            rt = new CustomUnitRuntime { LastKnownHp = world.Store.Hp[slot] };
            _customUnits[slot] = rt;
        }
        return rt;
    }

    public UnitHandle SpawnFromDef(
        SimWorld world,
        RwUnitDef def,
        float x,
        float y,
        int teamId,
        bool builtInstant = true)
    {
        float speed = def.Core.IsBuilding || def.Movement.MoveSpeed <= 0f
            ? 0f
            : MathF.Max(15f, def.Movement.WorldSpeedPxPerSec);
        if (!def.Attack.CachesBuilt)
            RwUnitDefCacheBuilder.BuildDerivedCombatCaches(def);
        float turn = MathF.Max(1.5f, def.Movement.WorldTurnRadPerSec);
        float rad = MathF.Max(6f, def.Core.Radius);

        UnitHandle h = world.Store.Spawn(
            x, y, teamId, def.Movement.MovementType,
            maxSpeed: speed, turnRate: turn, radius: rad,
            maxHp: def.Core.MaxHp, typeId: def.RuntimeTypeId,
            isBuilding: def.Core.IsBuilding);

        if (!h.IsValid) return h;

        int s = h.Index;
        world.Store.MaxShield[s] = def.Core.MaxShield;
        world.Store.Shield[s] = builtInstant ? def.Core.MaxShield : 0f;
        world.Store.Energy[s] = def.Core.EnergyMax;
        world.Store.MaxEnergy[s] = def.Core.EnergyMax;
        world.Store.ColorMode[s] = (byte)def.Graphics.TeamColoringMode;
        world.Store.SightRange[s] = Math.Max(4f, def.Core.FogOfWarSightRange);
        world.Store.AttackRange[s] = def.Attack.CanAttack ? MathF.Max(28f, def.Attack.MaxAttackRange) : 0f;
        world.Store.ArmorAndDmgClass[s] = (byte)(((int)def.Core.ArmorClass << 4) | ((int)def.Core.DamageType & 0xF));
        world.Store.TacticalTagMask[s] = def.Core.TacticalTagMask;
        float initDepth = def.Movement.MovementType == MovementType.Air
            ? (def.Movement.TargetHeight > 0f ? def.Movement.TargetHeight : 24f)
            : def.Movement.TargetHeight;
        world.Store.Height[s] = initDepth;
        world.Store.TargetDepthHeight[s] = initDepth;
        if (initDepth <= -1.0f) world.Store.Flags[s] |= UnitFlags.Submerged; else world.Store.Flags[s] &= ~UnitFlags.Submerged;
        world.Store.DiveSpeed[s] = def.Movement.MovementType == MovementType.Water && def.Movement.TargetHeight <= -1f ? 4.8f : 2.4f;
        world.Store.ApplyMovementDef(s, def);

        UnitFlags extra = UnitFlags.None;
        if (def.Core.IsBuilder || def.Ai.UseAsBuilder) extra |= UnitFlags.Builder;
        if (def.Core.ResourceRate > 0f) extra |= UnitFlags.Extractor;
        if (def.Core.IsExperimental) extra |= UnitFlags.Experimental;
        if (!builtInstant)
        {
            extra |= UnitFlags.UnderConstruction;
            world.Store.BuildProgress[s] = 0.01f;
            world.Store.Hp[s] = MathF.Max(1f, def.Core.MaxHp * 0.05f);
        }
        world.Store.Flags[s] |= extra;

        if (def.Core.IsBuilding)
        {
            ApplyBuildingFootprint(world, x, y, def, blocked: true);
        }

        if ((uint)teamId < MaxTeams)
        {
            _teams[teamId].UnitCount++;
            if (def.Core.IsBuilding) _teams[teamId].BuildingsBuilt++;
            else _teams[teamId].UnitsCreated++;
        }

        bool needsCustom = ShouldRunCustomStep(def);
        _needsCustomStep[s] = needsCustom;

        if (needsCustom && HasLifecycleEvents(def))
        {
            if (_boundRegistry != null)
            {
                InitializeUnitLifecycle(world, _boundRegistry, s, def, builtInstant);
            }
            else
            {
                var rt = GetOrCreateRuntime(s, world);
                rt.NeedsInitLifecycle = true;
            }
        }
        if (UnitKinematicsSolver.NeedsKinematicsRuntime(def))
            world.Kinematics.RegisterUnit(s, world.Store.Gen[s], def, world.Store.PosX[s], world.Store.PosY[s], world.Store.Heading[s]);

        if (Titans.TitanCatalogs.TryResolveArchetypeByName(def.Core.Name, out Titans.TitanArchetypeId titanArch))
            world.Titans.RegisterTitanUnit(world, s, titanArch);
        else if (def.Core.Name.Equals("dwf_nautilus", StringComparison.OrdinalIgnoreCase))
            world.Naval.RegisterSubmarineUnit(s);

        if (!def.Core.IsBuilding)
            Actors.ActorProgressionSystem.InitUnit(world.Actors, world.Store, s, def, world.MatchSeed, world.TickNumber);

        return h;
    }

    private void InitializeUnitLifecycle(SimWorld world, RwUnitRegistry registry, int s, RwUnitDef def, bool builtInstant)
    {
        UnitStore store = world.Store;
        if (def.Attachments.Count > 0)
        {
            var rt = GetOrCreateRuntime(s, world);
            rt.Attachments ??= new List<(string, UnitHandle)>(def.Attachments.Count);
            float cos = MathF.Cos(store.Heading[s]);
            float sin = MathF.Sin(store.Heading[s]);
            foreach (AttachmentDef att in def.Attachments)
            {
                if (string.IsNullOrEmpty(att.OnCreateSpawnUnitOf)) continue;
                RwUnitDef? childDef = registry.GetUnit(att.OnCreateSpawnUnitOf);
                if (childDef == null) continue;

                float rx = store.PosX[s] + att.X * cos - att.Y * sin;
                float ry = store.PosY[s] + att.X * sin + att.Y * cos;
                bool childBuilt = !att.CreateIncompleteIfParentIs || builtInstant;
                UnitHandle childH = SpawnFromDef(world, childDef, rx, ry, store.TeamId[s], builtInstant: childBuilt);
                if (!childH.IsValid) continue;

                int cs = childH.Index;
                store.AttachedParentSlot[cs] = s;
                store.AttachedParentGen[cs] = store.Gen[s];
                store.Flags[cs] |= UnitFlags.AttachedToParent;
                ActiveAttachedSlots.Add(cs);
                store.Heading[cs] = store.Heading[s] + att.IdleDir * (MathF.PI / 180f);
                store.TurretHeading[cs] = store.Heading[cs];
                _needsCustomStep[cs] = true;

                if (att.OnCreateAddResources != null)
                    ApplyResourceBundle(world, cs, att.OnCreateAddResources, subtract: false);

                rt.Attachments.Add((att.Name, childH));
            }
        }

        DispatchEvent(world, registry, s, ActionEventType.Created);
        if (builtInstant)
        {
            var rt = GetOrCreateRuntime(s, world);
            if (!rt.CompleteAndActiveFired)
            {
                rt.CompleteAndActiveFired = true;
                DispatchEvent(world, registry, s, ActionEventType.CompleteAndActive);
            }
        }
    }

    public void OnUnitRemoved(SimWorld world, UnitHandle handle, RwUnitDef? def)
    {
        if (!handle.IsValid) return;
        int s = handle.Index;
        int team = world.Store.TeamId[s];
        if ((uint)team < MaxTeams)
        {
            if (_teams[team].UnitCount > 0) _teams[team].UnitCount--;
            if ((world.Store.Flags[s] & UnitFlags.Building) != 0) _teams[team].BuildingsLost++;
            else _teams[team].UnitsLost++;
        }

        if (def != null && _boundRegistry != null)
        {
            DispatchEvent(world, _boundRegistry, s, ActionEventType.Destroyed);
            DispatchEvent(world, _boundRegistry, s, ActionEventType.Deleted);
        }

        _queues.Remove(s);
        _hasQueueSlot[s] = false;
        _pendingTargetedUnload.Remove(s);
        _reclaimTileTargets.Remove(s);
        world.ClearUnitOrderQueue(s);
        if (_transportCargo.Remove(s, out var lostCargo) && lostCargo.Count > 0)
        {
            foreach (UnitHandle ch in lostCargo)
            {
                if (world.Store.IsAlive(ch))
                {
                    RwUnitDef? cd = _boundRegistry?.GetUnitById(world.Store.TypeId[ch.Index]);
                    world.Store.CargoParentSlot[ch.Index] = -1;
                    world.Store.Flags[ch.Index] &= ~UnitFlags.CarriedInTransport;
                    OnUnitRemoved(world, ch, cd);
                    world.Store.Despawn(ch);
                }
            }
        }
        _needsCustomStep[s] = false;

        // Despawn attached child units cleanly and detach from parent if child
        if (_customUnits.TryGetValue(s, out var rt))
        {
            if (rt.Attachments != null)
            {
                for (int i = 0; i < rt.Attachments.Count; i++)
                {
                    UnitHandle ch = rt.Attachments[i].Child;
                    if (world.Store.IsAlive(ch))
                    {
                        RwUnitDef? cd = _boundRegistry?.GetUnitById(world.Store.TypeId[ch.Index]);
                        world.Store.AttachedParentSlot[ch.Index] = -1;
                        OnUnitRemoved(world, ch, cd);
                        world.Store.Despawn(ch);
                    }
                }
                rt.Attachments.Clear();
            }
            _customUnits.Remove(s);
        }

        int parentS = world.Store.AttachedParentSlot[s];
        if (parentS >= 0 && _customUnits.TryGetValue(parentS, out var parentRt) && parentRt.Attachments != null)
        {
            int removed = 0;
            for (int a = parentRt.Attachments.Count - 1; a >= 0; a--)
            {
                if (parentRt.Attachments[a].Child.Index == s)
                {
                    parentRt.Attachments.RemoveAt(a);
                    removed++;
                }
            }
            if (removed > 0 && _boundRegistry != null && (world.Store.Flags[parentS] & UnitFlags.Active) != 0)
                DispatchEvent(world, _boundRegistry, parentS, ActionEventType.AttachmentRemoved);
        }
        world.Store.AttachedParentSlot[s] = -1;
        world.Store.AttachedParentGen[s] = 0u;

        if (def != null && def.Core.IsBuilding)
        {
            ApplyBuildingFootprint(world, world.Store.PosX[s], world.Store.PosY[s], def, blocked: false);
        }
    }

    public int CompleteAllBuilds(SimWorld world, RwUnitRegistry registry)
    {
        _boundRegistry = registry;
        int completed = 0;
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.UnderConstruction) != 0)
            {
                store.Flags[s] &= ~UnitFlags.UnderConstruction;
                store.BuildProgress[s] = 1f;
                store.Hp[s] = store.MaxHp[s];
                store.Shield[s] = store.MaxShield[s];
                var rt = GetOrCreateRuntime(s, world);
                if (!rt.CompleteAndActiveFired)
                {
                    rt.CompleteAndActiveFired = true;
                    DispatchEvent(world, registry, s, ActionEventType.CompleteAndActive);
                }
                completed++;
            }
            if (store.UpgradeTargetTypeId[s] != 0)
            {
                store.UpgradeProgress[s] = 1f;
                completed++;
            }
            if (_customUnits.TryGetValue(s, out var crt) && crt.ActionQueue != null && crt.ActionQueue.Count > 0)
            {
                crt.ActionQueue[0].ProgressSeconds = crt.ActionQueue[0].TotalSeconds;
                completed++;
            }
        }
        foreach (var kv in _queues)
        {
            if (kv.Value.Items.Count > 0)
            {
                var head = kv.Value.Items[0];
                head.ProgressSeconds = head.TotalSeconds;
                kv.Value.Items[0] = head;
                completed++;
            }
        }
        return completed;
    }

    public int HealAllUnits(SimWorld world)
    {
        int healed = 0;
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.Hp[s] < store.MaxHp[s] || store.Shield[s] < store.MaxShield[s])
            {
                store.Hp[s] = store.MaxHp[s];
                store.Shield[s] = store.MaxShield[s];
                healed++;
            }
        }
        return healed;
    }

    public float GetTeamIncomePerSecond(SimWorld world, RwUnitRegistry registry, int teamId, double incomeMultiplier = 1.0)
    {
        float sum = 0f;
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId || (store.Flags[s] & UnitFlags.UnderConstruction) != 0) continue;
            RwUnitDef? def = registry.GetUnitById(store.TypeId[s]);
            if (def != null && def.Core.GenerationCredits > 0)
            {
                float delay = MathF.Max(0.25f, def.Core.GenerationDelay);
                sum += (float)(def.Core.GenerationCredits * incomeMultiplier) / delay;
            }
        }
        return sum;
    }
}
