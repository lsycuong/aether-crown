using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public static LogicEvalContext BuildEvalContext(
        SimWorld world,
        int s,
        RwUnitDef def,
        int queueSize,
        RwUnitRegistry? registry = null,
        string? eventTag = null,
        double eventVal = 0.0)
    {
        UnitStore store = world.Store;
        EconomyAndBuildSystem econ = world.Economy;
        RwUnitRegistry? reg = registry ?? econ._boundRegistry;

        bool isAir = (store.Flags[s] & UnitFlags.Air) != 0;
        bool isMoving = (store.VelX[s] * store.VelX[s] + store.VelY[s] * store.VelY[s]) > 4f;
        bool overWater = false;
        if (world.CurrentMap != null)
        {
            int tx = world.Pathing.WorldToTileX(store.PosX[s]);
            int ty = world.Pathing.WorldToTileY(store.PosY[s]);
            TileTerrainFlags tf = world.CurrentMap.GetTerrainFlags(tx, ty);
            overWater = (tf & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.ShallowWater)) != 0;
        }
        bool isUnderwater = store.MoveType[s] == MovementType.Water && store.Height[s] < -1f;

        econ._customUnits.TryGetValue(s, out CustomUnitRuntime? rt);
        IReadOnlyCollection<string>? tags = rt?.DynamicTags ?? (IReadOnlyCollection<string>?)def.Core.Tags;

        int queuedAmmo = 0;
        if (rt?.ActionQueue != null)
        {
            for (int i = 0; i < rt.ActionQueue.Count; i++)
            {
                int aDelta = rt.ActionQueue[i].Action.AddResources.Ammo;
                if (aDelta > 0) queuedAmmo += aDelta;
            }
        }

        int parentSlot = store.AttachedParentSlot[s];
        bool hasAttachedParent = parentSlot >= 0 && (store.Flags[parentSlot] & UnitFlags.Active) != 0;
        bool hasCargoParent = store.CargoParentSlot[s] >= 0;

        return new LogicEvalContext(tags)
        {
            Slot = s,
            TeamId = store.TeamId[s],
            Hp = store.Hp[s],
            MaxHp = store.MaxHp[s],
            Shield = store.Shield[s],
            MaxShield = store.MaxShield[s],
            Energy = store.Energy[s],
            MaxEnergy = store.MaxEnergy[s],
            Ammo = store.Ammo[s],
            QueuedAmmo = queuedAmmo,
            TimeAliveSeconds = store.TimeAlive[s],
            FlagsMask = store.CustomFlags[s],
            BuildProgress = store.BuildProgress[s],
            Height = store.Height[s],
            IsOverWater = overWater,
            IsOverLiquid = overWater,
            IsUnderwater = isUnderwater,
            IsFlying = isAir,
            IsMoving = isMoving,
            IsAttacking = store.TargetSlot[s] >= 0,
            HasParent = hasAttachedParent || hasCargoParent,
            ParentSlot = hasAttachedParent ? parentSlot : store.CargoParentSlot[s],
            NukesEnabled = true,
            MapWidth = world.CurrentMap?.Width ?? 100,
            MapHeight = world.CurrentMap?.Height ?? 100,
            TransportCount = econ.GetCargoCount(s),
            QueueSize = queueSize,
            EventMessageTag = eventTag ?? rt?.PendingEventTag,
            EventDataNumber = eventVal != 0.0 ? eventVal : (rt?.PendingEventData ?? 0.0),
            GetCustomResource = resName => econ.GetResourceValue(world, s, def, resName),
            GetGlobalResource = resName => econ.GetTeam(store.TeamId[s]).GetGlobalResource(resName),
            ReadUnitMemory = memName => econ.ReadUnitMemory(s, def, memName),
            ResolveUnitByHandle = (uSlot, uGen) =>
            {
                if (uSlot < 0 || uSlot >= UnitStore.Capacity || reg == null || !store.IsAlive(new UnitHandle(uSlot, uGen)))
                    return (false, default);
                RwUnitDef? uDef = reg.GetUnitById(store.TypeId[uSlot]);
                if (uDef == null) return (false, default);
                return (true, BuildEvalContext(world, uSlot, uDef, econ.GetQueueCount(uSlot), reg));
            },
            GetQueueSize = (actionTag, _) => string.IsNullOrEmpty(actionTag)
                ? queueSize
                : econ.GetActionQueueCount(s, actionTag),
            CountAttachedUnits = (wt, slotFilter) => econ.CountAttachedMatching(world, reg, s, wt, slotFilter),
            CountTeamUnits = (isAlly, ownOnly, wt, range, incomplete) =>
                econ.CountTeamMatching(world, reg, s, isAlly, ownOnly, wt, range, incomplete),
            ResolveParent = () =>
            {
                int ps = hasAttachedParent ? parentSlot : store.CargoParentSlot[s];
                if (ps < 0 || (store.Flags[ps] & UnitFlags.Active) == 0 || reg == null)
                    return (false, default);
                RwUnitDef? pDef = reg.GetUnitById(store.TypeId[ps]);
                if (pDef == null) return (false, default);
                return (true, BuildEvalContext(world, ps, pDef, econ.GetQueueCount(ps), reg));
            },
            ResolveAttachment = (slotName, wt) =>
            {
                if (rt?.Attachments == null || reg == null) return (false, default);
                for (int i = 0; i < rt.Attachments.Count; i++)
                {
                    var a = rt.Attachments[i];
                    if (!world.Store.IsAlive(a.Child)) continue;
                    if (!string.IsNullOrEmpty(slotName) && !a.SlotName.Equals(slotName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    int cs = a.Child.Index;
                    RwUnitDef? cDef = reg.GetUnitById(store.TypeId[cs]);
                    if (cDef == null) continue;
                    if (!string.IsNullOrEmpty(wt) && !econ.UnitHasTag(cs, cDef, wt))
                        continue;
                    return (true, BuildEvalContext(world, cs, cDef, econ.GetQueueCount(cs), reg));
                }
                return (false, default);
            }
        };
    }

    public bool UnitHasTag(int slot, RwUnitDef? def, string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return true;
        if (_customUnits.TryGetValue(slot, out var rt) && rt.DynamicTags != null)
        {
            foreach (string t in rt.DynamicTags)
                if (t.Equals(tag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        if (def == null) return false;
        for (int i = 0; i < def.Core.Tags.Count; i++)
            if (def.Core.Tags[i].Equals(tag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private int CountAttachedMatching(SimWorld world, RwUnitRegistry? reg, int s, string? withTag, string? slotFilter)
    {
        if (!_customUnits.TryGetValue(s, out var rt) || rt.Attachments == null) return 0;
        int n = 0;
        for (int i = 0; i < rt.Attachments.Count; i++)
        {
            var att = rt.Attachments[i];
            if (!world.Store.IsAlive(att.Child)) continue;
            if (!string.IsNullOrEmpty(slotFilter) && !att.SlotName.Equals(slotFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(withTag))
            {
                RwUnitDef? cd = reg?.GetUnitById(world.Store.TypeId[att.Child.Index]);
                if (cd == null || !UnitHasTag(att.Child.Index, cd, withTag))
                    continue;
            }
            n++;
        }
        return n;
    }

    private int CountTeamMatching(
        SimWorld world,
        RwUnitRegistry? reg,
        int originSlot,
        bool isAlly,
        bool ownOnly,
        string? withTag,
        float withinRange,
        bool incompleteBuildings)
    {
        UnitStore store = world.Store;
        int myTeam = store.TeamId[originSlot];
        float ox = store.PosX[originSlot];
        float oy = store.PosY[originSlot];
        float rangeSq = withinRange > 0f ? withinRange * withinRange : -1f;
        int cnt = 0;

        for (int i = 0; i < store.ActiveCount; i++)
        {
            int o = store.ActiveIndices[i];
            int t = store.TeamId[o];
            if (ownOnly)
            {
                if (t != myTeam) continue;
            }
            else if (isAlly)
            {
                if (t != myTeam) continue;
            }
            else
            {
                if (t == myTeam || t < 0) continue;
            }

            if (!incompleteBuildings && (store.Flags[o] & UnitFlags.UnderConstruction) != 0)
                continue;

            if (rangeSq > 0f)
            {
                float dx = store.PosX[o] - ox;
                float dy = store.PosY[o] - oy;
                if (dx * dx + dy * dy > rangeSq) continue;
            }

            if (!string.IsNullOrEmpty(withTag))
            {
                RwUnitDef? od = reg?.GetUnitById(store.TypeId[o]);
                if (od == null || !UnitHasTag(o, od, withTag)) continue;
            }

            cnt++;
        }
        return cnt;
    }
}
