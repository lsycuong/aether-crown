using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public List<(int OwnerSlot, ActionDef Act, string? AttachmentSlot)> GetVisibleUiActions(
        SimWorld world,
        RwUnitRegistry registry,
        int slot)
    {
        var result = new List<(int, ActionDef, string?)>();
        UnitHandle uh = new(slot, world.Store.Gen[slot]);
        if (!world.Store.IsAlive(uh)) return result;

        RwUnitDef? def = registry.GetUnitById(world.Store.TypeId[slot]);
        if (def == null) return result;

        LogicEvalContext ctx = BuildEvalContext(world, slot, def, GetQueueCount(slot), registry);
        for (int i = 0; i < def.Actions.Count; i++)
        {
            ActionDef a = def.Actions[i];
            if (a.IsHidden || a.DisplayType.StartsWith("infoOnly", StringComparison.OrdinalIgnoreCase)) continue;
            if (a.IsVisible != null && !a.IsVisible.Evaluate(in ctx)) continue;
            result.Add((slot, a, null));
        }

        if (_customUnits.TryGetValue(slot, out var rt) && rt.Attachments != null)
        {
            for (int i = 0; i < rt.Attachments.Count; i++)
            {
                var att = rt.Attachments[i];
                if (!world.Store.IsAlive(att.Child)) continue;
                AttachmentDef? attDef = null;
                for (int d = 0; d < def.Attachments.Count; d++)
                {
                    if (def.Attachments[d].Name.Equals(att.SlotName, StringComparison.OrdinalIgnoreCase))
                    {
                        attDef = def.Attachments[d];
                        break;
                    }
                }
                if (attDef?.ShowAllActionsFrom == null) continue;
                if (!attDef.ShowAllActionsFrom.Evaluate(in ctx)) continue;

                int cs = att.Child.Index;
                RwUnitDef? cDef = registry.GetUnitById(world.Store.TypeId[cs]);
                if (cDef == null) continue;
                LogicEvalContext cCtx = BuildEvalContext(world, cs, cDef, GetQueueCount(cs), registry);
                for (int j = 0; j < cDef.Actions.Count; j++)
                {
                    ActionDef ca = cDef.Actions[j];
                    if (ca.IsHidden || ca.DisplayType.StartsWith("infoOnly", StringComparison.OrdinalIgnoreCase)) continue;
                    if (ca.IsVisible != null && !ca.IsVisible.Evaluate(in cCtx)) continue;
                    result.Add((cs, ca, att.SlotName));
                }
            }
        }

        result.Sort((a, b) => a.Item2.Pos.CompareTo(b.Item2.Pos));
        return result;
    }

    public bool TryExecuteAction(SimWorld world, RwUnitRegistry registry, UnitHandle unit, ActionDef act)
        => TryExecuteAction(world, registry, unit, act, float.NaN, float.NaN, 0);

    public bool TryExecuteAction(
        SimWorld world,
        RwUnitRegistry registry,
        UnitHandle unit,
        ActionDef act,
        float targetX,
        float targetY,
        int recursionDepth = 0)
    {
        _boundRegistry = registry;
        if (!world.Store.IsAlive(unit)) return false;
        int s = unit.Index;

        // Hidden lifecycle/message actions can fire even while incomplete (e.g. modularSpider_speedIncomplete)
        bool isUnderConstruction = (world.Store.Flags[s] & UnitFlags.UnderConstruction) != 0;
        if (isUnderConstruction && !act.IsHidden && act.SetBuilt < 0f)
            return false;

        if (recursionDepth > Math.Max(1, act.AutoTriggerOnEventRecursionLimit))
            return false;

        RwUnitDef? def = registry.GetUnitById(world.Store.TypeId[s]);
        if (def == null) return false;

        if (GetActionCooldownRemaining(s, act) > 0f)
            return false;

        LogicEvalContext ctx = BuildEvalContext(world, s, def, GetQueueCount(s), registry);
        if (recursionDepth == 0 && act.IsActive != null && !act.IsActive.Evaluate(in ctx)) return false;
        if (act.IsLocked != null && act.IsLocked.Evaluate(in ctx)) return false;
        if (act.RequireConditional != null && !act.RequireConditional.Evaluate(in ctx)) return false;

        if (!act.AllowMultipleInQueue && IsActionAlreadyQueued(s, act.Name))
            return false;
        if (act.OnlyOneUnitAtATime && IsActionAlreadyQueued(s, act.Name))
            return false;

        if (!CanAffordResources(world, s, act.PriceResources))
            return false;

        // Legacy building upgrade path (pure T1->T2 building convertTo without custom action flags)
        if (!act.IsHidden &&
            act.BuildSpeedSeconds > 0.5f &&
            def.Core.IsBuilding &&
            !string.IsNullOrEmpty(act.ConvertTo) &&
            string.IsNullOrEmpty(act.WhenBuildingTemporarilyConvertTo) &&
            act.AddResources.IsEmpty &&
            act.TakeResources == null &&
            string.IsNullOrEmpty(act.FireTurretXAtGround))
        {
            RwUnitDef? next = registry.GetUnit(act.ConvertTo);
            if (next != null && world.Store.UpgradeTargetTypeId[s] == 0)
            {
                ApplyResourceBundle(world, s, act.PriceResources, subtract: true);
                world.Store.UpgradeTargetTypeId[s] = next.RuntimeTypeId;
                world.Store.UpgradeProgress[s] = 0f;
                return true;
            }
        }

        // Immediate execution if instant (hidden action or buildSpeed <= 0.02s)
        bool instant = world.InstantBuildEnabled || act.IsHidden || act.BuildSpeedSeconds <= 0.02f;
        ApplyResourceBundle(world, s, act.PriceResources, subtract: true);

        if (instant)
        {
            ApplyActionCooldowns(s, world, act);
            bool ok = ExecuteActionEffects(world, registry, s, def, act, targetX, targetY, recursionDepth);
            return ok || !act.PriceResources.IsEmpty;
        }

        // Timed action: enqueue in unit's ActionQueue
        var rt = GetOrCreateRuntime(s, world);
        rt.ActionQueue ??= new List<ActionQueueEntry>(4);
        _needsCustomStep[s] = true;

        var entry = new ActionQueueEntry
        {
            Action = act,
            HasTargetPos = !float.IsNaN(targetX) && !float.IsNaN(targetY),
            TargetX = targetX,
            TargetY = targetY,
            ProgressSeconds = 0f,
            TotalSeconds = act.BuildSpeedSeconds
        };

        bool wasEmpty = rt.ActionQueue.Count == 0;
        if (act.HighPriorityQueue)
        {
            if (!wasEmpty)
                RestoreAfterActionInterruption(world, registry, s, rt.ActionQueue[0]);
            rt.ActionQueue.Insert(0, entry);
            ActivateHeadActionEffects(world, registry, s, entry);
        }
        else
        {
            rt.ActionQueue.Add(entry);
            if (wasEmpty)
                ActivateHeadActionEffects(world, registry, s, entry);
        }

        if (!string.IsNullOrEmpty(act.SpawnEffectsOnQueue))
            SpawnCustomEffects(world, s, def, act.SpawnEffectsOnQueue);

        DispatchEvent(world, registry, s, ActionEventType.QueueItemAdded, recursionDepth: recursionDepth + 1);
        return true;
    }

    private bool IsActionAlreadyQueued(int s, string actionName)
    {
        if (!_customUnits.TryGetValue(s, out var rt) || rt.ActionQueue == null) return false;
        for (int i = 0; i < rt.ActionQueue.Count; i++)
        {
            if (rt.ActionQueue[i].Action.Name.Equals(actionName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void ActivateHeadActionEffects(SimWorld world, RwUnitRegistry registry, int s, ActionQueueEntry entry)
    {
        ActionDef act = entry.Action;
        if (act.WhenBuildingCannotMove)
        {
            entry.SavedMaxSpeed = world.Store.MaxSpeed[s];
            entry.SavedSpeedValid = true;
            world.Store.Flags[s] |= UnitFlags.CannotMove;
            world.Store.MaxSpeed[s] = 0f;
            world.Store.VelX[s] = 0f;
            world.Store.VelY[s] = 0f;
        }

        if (!string.IsNullOrEmpty(act.WhenBuildingTemporarilyConvertTo) &&
            registry.GetUnit(act.WhenBuildingTemporarilyConvertTo) is { } tempDef)
        {
            entry.OriginalTypeId = world.Store.TypeId[s];
            entry.HasTemporaryConvert = true;
            ConvertUnitTo(world, registry, s, tempDef, resetTagsToDefault: false, fireCompleteEvent: false);
            if (act.WhenBuildingCannotMove)
            {
                world.Store.Flags[s] |= UnitFlags.CannotMove;
                world.Store.MaxSpeed[s] = 0f;
            }
        }

        if (!string.IsNullOrEmpty(act.WhenBuildingTriggerAction) &&
            registry.GetUnitById(world.Store.TypeId[s]) is { } curDef)
        {
            ActionDef? sub = FindAction(curDef, act.WhenBuildingTriggerAction);
            if (sub != null)
                ExecuteActionEffects(world, registry, s, curDef, sub, entry.TargetX, entry.TargetY, 1);
        }
    }

    private void RestoreAfterActionInterruption(SimWorld world, RwUnitRegistry registry, int s, ActionQueueEntry entry)
    {
        if (entry.SavedSpeedValid)
        {
            world.Store.Flags[s] &= ~UnitFlags.CannotMove;
        }
        if (entry.HasTemporaryConvert && entry.OriginalTypeId != 0 &&
            registry.GetUnitById(entry.OriginalTypeId) is { } origDef)
        {
            ConvertUnitTo(world, registry, s, origDef, resetTagsToDefault: false, fireCompleteEvent: false);
        }
        else if (entry.SavedSpeedValid)
        {
            world.Store.MaxSpeed[s] = entry.SavedMaxSpeed;
        }
    }

    private void ApplyActionCooldowns(int s, SimWorld world, ActionDef act)
    {
        if (act.ClearAllActionCooldowns)
            ClearActionBlocks(s);

        if (act.AddActionCooldownTimeSeconds <= 0f && act.AddAllActionCooldownsTimeSeconds <= 0f)
            return;

        if (act.AddAllActionCooldownsTimeSeconds > 0f)
            ApplyActionBlock(world, s, "all", isTagFilter: false, act.AddAllActionCooldownsTimeSeconds);

        if (act.AddActionCooldownTimeSeconds > 0f)
        {
            if (!string.IsNullOrEmpty(act.AddActionCooldownApplyToTag))
            {
                ApplyActionBlock(world, s, act.AddActionCooldownApplyToTag, isTagFilter: true, act.AddActionCooldownTimeSeconds);
            }
            else if (act.AddActionCooldownApplyToActions.Count > 0)
            {
                for (int i = 0; i < act.AddActionCooldownApplyToActions.Count; i++)
                    ApplyActionBlock(world, s, act.AddActionCooldownApplyToActions[i], isTagFilter: false, act.AddActionCooldownTimeSeconds);
            }
            else
            {
                ApplyActionBlock(world, s, act.Name, isTagFilter: false, act.AddActionCooldownTimeSeconds);
            }
        }
        _needsCustomStep[s] = true;
    }

    private void ConvertUnitTo(
        SimWorld world,
        RwUnitRegistry registry,
        int s,
        RwUnitDef next,
        bool resetTagsToDefault,
        bool fireCompleteEvent,
        bool keepCurrentTags = false)
    {
        UnitStore store = world.Store;
        RwUnitDef? prev = registry.GetUnitById(store.TypeId[s]);
        if (prev != null && prev.Core.IsBuilding != next.Core.IsBuilding)
        {
            if (prev.Core.IsBuilding)
                ApplyBuildingFootprint(world, store.PosX[s], store.PosY[s], prev, blocked: false);
            if (next.Core.IsBuilding)
                ApplyBuildingFootprint(world, store.PosX[s], store.PosY[s], next, blocked: true);
        }

        float hpRatio = store.Hp[s] / MathF.Max(1f, store.MaxHp[s]);
        float savedHeading = store.Heading[s];
        float savedTargetHeading = store.TargetHeading[s];
        float savedTurretHeading = store.TurretHeading[s];

        store.TypeId[s] = next.RuntimeTypeId;
        store.MaxHp[s] = next.Core.MaxHp;
        store.Hp[s] = Math.Clamp(next.Core.MaxHp * hpRatio, 1f, next.Core.MaxHp);
        store.MaxShield[s] = next.Core.MaxShield;
        store.Shield[s] = MathF.Min(store.Shield[s], next.Core.MaxShield);
        store.MaxEnergy[s] = next.Core.EnergyMax;
        if (next.Core.EnergyMax > 0f)
            store.Energy[s] = MathF.Min(store.Energy[s], next.Core.EnergyMax);
        store.MoveType[s] = next.Movement.MovementType;

        _customUnits.TryGetValue(s, out var rt);
        if (rt != null && rt.MoveSpeedOverride > 0f)
            store.MaxSpeed[s] = rt.MoveSpeedOverride * 60f;
        else if (next.Core.IsBuilding || next.Movement.MoveSpeed <= 0f)
            store.MaxSpeed[s] = 0f;
        else
            store.MaxSpeed[s] = MathF.Max(15f, next.Movement.WorldSpeedPxPerSec);

        store.TurnRate[s] = MathF.Max(1.5f, next.Movement.WorldTurnRadPerSec);
        store.SightRange[s] = Math.Max(4f, next.Core.FogOfWarSightRange);
        store.AttackRange[s] = next.Attack.CanAttack ? MathF.Max(40f, next.Attack.MaxAttackRange) : 0f;
        if (next.Core.IsBuilding) store.Flags[s] |= UnitFlags.Building; else store.Flags[s] &= ~UnitFlags.Building;
        if (next.Movement.MovementType == MovementType.Air) store.Flags[s] |= UnitFlags.Air; else store.Flags[s] &= ~UnitFlags.Air;
        store.Flags[s] &= ~UnitFlags.CannotMove;

        store.Heading[s] = savedHeading;
        store.TargetHeading[s] = savedTargetHeading;
        store.TurretHeading[s] = savedTurretHeading;
        store.TargetDepthHeight[s] = next.Movement.MovementType == MovementType.Air
            ? (next.Movement.TargetHeight > 0f ? next.Movement.TargetHeight : 24f)
            : next.Movement.TargetHeight;

        if (keepCurrentTags && !resetTagsToDefault)
        {
            rt ??= GetOrCreateRuntime(s, world);
            if (rt.DynamicTags == null && prev != null)
                rt.DynamicTags = new HashSet<string>(prev.Core.Tags, StringComparer.OrdinalIgnoreCase);
        }
        else if (rt != null)
        {
            rt.DynamicTags = resetTagsToDefault
                ? new HashSet<string>(next.Core.Tags, StringComparer.OrdinalIgnoreCase)
                : null;
        }

        _needsCustomStep[s] = ShouldRunCustomStep(next) ||
                              (rt?.ActionQueue?.Count > 0) ||
                              store.AttachedParentSlot[s] >= 0;

        if (fireCompleteEvent && (store.Flags[s] & UnitFlags.UnderConstruction) == 0 && store.BuildProgress[s] >= 1f)
        {
            DispatchEvent(world, registry, s, ActionEventType.CompleteAndActive);
        }
    }

    private void SendActionMessage(
        SimWorld world,
        RwUnitRegistry registry,
        int senderSlot,
        ActionDef act,
        float targetX,
        float targetY,
        int recursionDepth)
    {
        UnitStore store = world.Store;
        string to = act.SendMessageTo.Trim().ToLowerInvariant();
        string tag = act.SendMessageWithTags.Count > 0 ? act.SendMessageWithTags[0] : "";

        if (to == "parent")
        {
            int ps = store.AttachedParentSlot[senderSlot];
            if (ps >= 0 && (store.Flags[ps] & UnitFlags.Active) != 0)
            {
                DispatchEvent(world, registry, ps, ActionEventType.NewMessage, tag, 0.0, targetX, targetY, recursionDepth + 1);
            }
        }
        else if (to is "attachedunits" or "children")
        {
            if (_customUnits.TryGetValue(senderSlot, out var rt) && rt.Attachments != null)
            {
                for (int i = 0; i < rt.Attachments.Count; i++)
                {
                    UnitHandle ch = rt.Attachments[i].Child;
                    if (store.IsAlive(ch))
                        DispatchEvent(world, registry, ch.Index, ActionEventType.NewMessage, tag, 0.0, targetX, targetY, recursionDepth + 1);
                }
            }
        }
        else if (to == "self")
        {
            DispatchEvent(world, registry, senderSlot, ActionEventType.NewMessage, tag, 0.0, targetX, targetY, recursionDepth + 1);
        }
    }

    public void DispatchEvent(
        SimWorld world,
        RwUnitRegistry registry,
        int slot,
        ActionEventType eventType,
        string? messageTag = null,
        double eventData = 0.0,
        float targetX = float.NaN,
        float targetY = float.NaN,
        int recursionDepth = 0)
    {
        if ((world.Store.Flags[slot] & UnitFlags.Active) == 0) return;
        RwUnitDef? def = registry.GetUnitById(world.Store.TypeId[slot]);
        if (def == null) return;

        bool anyMatch = false;
        for (int i = 0; i < def.Actions.Count && !anyMatch; i++)
        {
            var trigs = def.Actions[i].AutoTriggerOnEvent;
            for (int t = 0; t < trigs.Count; t++)
            {
                if (trigs[t].EventType == eventType)
                {
                    anyMatch = true;
                    break;
                }
            }
        }
        if (!anyMatch) return;

        var rt = GetOrCreateRuntime(slot, world);
        string? prevTag = rt.PendingEventTag;
        double prevData = rt.PendingEventData;
        float prevTx = rt.PendingEventTargetX;
        float prevTy = rt.PendingEventTargetY;
        rt.PendingEventTag = messageTag;
        rt.PendingEventData = eventData;
        rt.PendingEventTargetX = targetX;
        rt.PendingEventTargetY = targetY;

        try
        {
            for (int i = 0; i < def.Actions.Count; i++)
            {
                ActionDef act = def.Actions[i];
                if (recursionDepth > Math.Max(1, act.AutoTriggerOnEventRecursionLimit))
                    continue;

                bool matches = false;
                for (int t = 0; t < act.AutoTriggerOnEvent.Count; t++)
                {
                    var trig = act.AutoTriggerOnEvent[t];
                    if (trig.EventType != eventType) continue;
                    if (!string.IsNullOrEmpty(trig.WithTag) &&
                        !trig.WithTag.Equals(messageTag, StringComparison.OrdinalIgnoreCase))
                        continue;
                    matches = true;
                    break;
                }
                if (!matches) continue;

                LogicEvalContext ctx = BuildEvalContext(world, slot, def, GetQueueCount(slot), registry, messageTag, eventData);
                if (act.AutoTrigger != null && !act.AutoTrigger.Evaluate(in ctx)) continue;
                if (act.RequireConditional != null && !act.RequireConditional.Evaluate(in ctx)) continue;
                if (act.IsActive != null && !act.IsActive.Evaluate(in ctx)) continue;

                float tx = float.IsNaN(targetX) ? rt.PendingEventTargetX : targetX;
                float ty = float.IsNaN(targetY) ? rt.PendingEventTargetY : targetY;
                ExecuteActionEffects(world, registry, slot, def, act, tx, ty, recursionDepth + 1);
            }
        }
        finally
        {
            rt.PendingEventTag = prevTag;
            rt.PendingEventData = prevData;
            rt.PendingEventTargetX = prevTx;
            rt.PendingEventTargetY = prevTy;
        }
    }

    private static ActionDef? FindAction(RwUnitDef def, string name)
    {
        for (int i = 0; i < def.Actions.Count; i++)
        {
            if (def.Actions[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return def.Actions[i];
        }
        return null;
    }
}
