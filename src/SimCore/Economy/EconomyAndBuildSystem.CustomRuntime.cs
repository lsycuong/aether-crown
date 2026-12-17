using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public float GetCustomResource(int slot, string resourceName)
    {
        if (_customUnits.TryGetValue(slot, out var rt) && rt.Resources != null &&
            rt.Resources.TryGetValue(resourceName, out float val))
            return val;
        return 0f;
    }

    public void SetCustomResource(int slot, string resourceName, float val)
    {
        if (!_customUnits.TryGetValue(slot, out var rt))
        {
            rt = new CustomUnitRuntime();
            _customUnits[slot] = rt;
        }
        rt.Resources ??= new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        rt.Resources[resourceName] = val;
    }

    public IReadOnlyList<(string SlotName, UnitHandle Child)> GetAttachments(int slot)
    {
        if (_customUnits.TryGetValue(slot, out var rt) && rt.Attachments != null)
            return rt.Attachments;
        return Array.Empty<(string, UnitHandle)>();
    }

    public float GetActionCooldownRemaining(int slot, string actionName)
    {
        if (!_customUnits.TryGetValue(slot, out var rt)) return 0f;
        float cd = rt.GlobalActionCooldown;
        if (rt.StatusEffects != null)
        {
            for (int i = 0; i < rt.StatusEffects.Count; i++)
            {
                var e = rt.StatusEffects[i];
                if (e.Kind != StatusEffectKind.SpecialActionBlock || e.RemainingSeconds <= 0f) continue;
                if (string.IsNullOrEmpty(e.TagOrAction) || e.TagOrAction.Equals("all", StringComparison.OrdinalIgnoreCase) ||
                    (!e.IsTagFilter && e.TagOrAction.Equals(actionName, StringComparison.OrdinalIgnoreCase)))
                    cd = MathF.Max(cd, e.RemainingSeconds);
            }
        }
        return MathF.Max(0f, cd);
    }

    public bool TryGetHeadActionItem(int slot, out ActionDef? action, out float progressRatio)
    {
        action = null;
        progressRatio = 0f;
        if (!_customUnits.TryGetValue(slot, out var rt) || rt.ActionQueue == null || rt.ActionQueue.Count == 0)
            return false;
        ActionQueueEntry head = rt.ActionQueue[0];
        action = head.Action;
        progressRatio = Math.Clamp(head.ProgressSeconds / MathF.Max(0.01f, head.TotalSeconds), 0f, 1f);
        return true;
    }

    public int GetActionQueueCount(int slot, string? withActionTag = null)
    {
        if (!_customUnits.TryGetValue(slot, out var rt) || rt.ActionQueue == null)
            return 0;
        if (string.IsNullOrEmpty(withActionTag))
            return rt.ActionQueue.Count;
        int n = 0;
        for (int i = 0; i < rt.ActionQueue.Count; i++)
        {
            ActionDef a = rt.ActionQueue[i].Action;
            for (int t = 0; t < a.Tags.Count; t++)
            {
                if (a.Tags[t].Equals(withActionTag, StringComparison.OrdinalIgnoreCase))
                {
                    n++;
                    break;
                }
            }
        }
        return n;
    }

    public bool TryCancelHeadAction(SimWorld world, RwUnitRegistry registry, UnitHandle unit)
    {
        if (!world.Store.IsAlive(unit)) return false;
        int s = unit.Index;
        if (!_customUnits.TryGetValue(s, out var rt) || rt.ActionQueue == null || rt.ActionQueue.Count == 0)
            return false;

        ActionQueueEntry head = rt.ActionQueue[0];
        if (!head.Action.CanPlayerCancel) return false;

        rt.ActionQueue.RemoveAt(0);
        RestoreAfterActionInterruption(world, registry, s, head);
        ApplyResourceBundle(world, s, head.Action.PriceResources, subtract: false);
        DispatchEvent(world, registry, s, ActionEventType.QueueItemCancelled);
        if (rt.ActionQueue.Count > 0)
            ActivateHeadActionEffects(world, registry, s, rt.ActionQueue[0]);
        return true;
    }

    public void ClearActionQueue(SimWorld world, RwUnitRegistry registry, UnitHandle unit, bool refund = false)
    {
        if (!world.Store.IsAlive(unit)) return;
        int s = unit.Index;
        if (!_customUnits.TryGetValue(s, out var rt) || rt.ActionQueue == null || rt.ActionQueue.Count == 0)
            return;

        for (int i = rt.ActionQueue.Count - 1; i >= 0; i--)
        {
            ActionQueueEntry entry = rt.ActionQueue[i];
            if (i == 0)
                RestoreAfterActionInterruption(world, registry, s, entry);
            if (refund)
                ApplyResourceBundle(world, s, entry.Action.PriceResources, subtract: false);
        }
        rt.ActionQueue.Clear();
    }

    private static bool ShouldRunCustomStep(RwUnitDef def)
        => def.Actions.Count > 0 ||
           def.Attachments.Count > 0 ||
           def.Core.SelfRegenRate > 0f ||
           def.Core.IsExperimental;

    private static bool HasLifecycleEvents(RwUnitDef def)
    {
        if (def.Attachments.Count > 0) return true;
        for (int i = 0; i < def.Actions.Count; i++)
        {
            if (def.Actions[i].AutoTriggerOnEvent.Count > 0) return true;
        }
        return false;
    }

    private bool CanAffordResources(SimWorld world, int s, ResourceBundle bundle)
    {
        if (bundle.IsEmpty) return true;
        UnitStore store = world.Store;
        if (bundle.HasFlags != 0u && (store.CustomFlags[s] & bundle.HasFlags) != bundle.HasFlags)
            return false;
        if (bundle.HasMissingFlags != 0u && (store.CustomFlags[s] & bundle.HasMissingFlags) != 0u)
            return false;
        if (bundle.Credits > 0f && GetTeam(store.TeamId[s]).Credits < bundle.Credits)
            return false;
        if (bundle.Energy > 0f && store.Energy[s] < bundle.Energy)
            return false;
        if (bundle.Hp > 0f && store.Hp[s] <= bundle.Hp)
            return false;
        if (bundle.Shield > 0f && store.Shield[s] < bundle.Shield)
            return false;
        if (bundle.Ammo > 0 && store.Ammo[s] < bundle.Ammo)
            return false;
        if (bundle.Custom != null)
        {
            RwUnitDef? uDef = _boundRegistry?.GetUnitById(store.TypeId[s]);
            foreach (var kv in bundle.Custom)
            {
                if (kv.Value > 0f && GetResourceValue(world, s, uDef, kv.Key) < kv.Value)
                    return false;
            }
        }
        return true;
    }

    private void ApplyResourceBundle(SimWorld world, int s, ResourceBundle bundle, bool subtract)
    {
        if (bundle.IsEmpty) return;
        float sign = subtract ? -1f : 1f;
        UnitStore store = world.Store;

        if (bundle.Credits != 0f)
            GetTeam(store.TeamId[s]).Credits = Math.Max(0.0, GetTeam(store.TeamId[s]).Credits + bundle.Credits * sign);
        if (bundle.Energy != 0f)
            store.Energy[s] = Math.Clamp(store.Energy[s] + bundle.Energy * sign, 0f, MathF.Max(store.MaxEnergy[s], store.Energy[s] + bundle.Energy * sign));
        if (bundle.Hp != 0f)
            store.Hp[s] = Math.Clamp(store.Hp[s] + bundle.Hp * sign, 1f, store.MaxHp[s]);
        if (bundle.Shield != 0f)
            store.Shield[s] = Math.Clamp(store.Shield[s] + bundle.Shield * sign, 0f, store.MaxShield[s]);
        if (bundle.Ammo != 0)
        {
            int nextAmmo = Math.Max(0, store.Ammo[s] + (subtract ? -bundle.Ammo : bundle.Ammo));
            store.Ammo[s] = nextAmmo;
            if (store.MaxAmmo[s] < nextAmmo) store.MaxAmmo[s] = nextAmmo;
        }
        if (!subtract)
        {
            store.CustomFlags[s] = (store.CustomFlags[s] & ~bundle.UnsetFlags) | bundle.SetFlags;
        }
        if (bundle.Custom != null)
        {
            RwUnitDef? uDef = _boundRegistry?.GetUnitById(store.TypeId[s]);
            foreach (var kv in bundle.Custom)
            {
                AddResourceValue(world, s, uDef, kv.Key, kv.Value * sign);
            }
        }
    }

    private float ReadBuiltInOrCustomResource(SimWorld world, int s, string name)
    {
        if (name.Equals("energy", StringComparison.OrdinalIgnoreCase)) return world.Store.Energy[s];
        if (name.Equals("hp", StringComparison.OrdinalIgnoreCase)) return world.Store.Hp[s];
        if (name.Equals("shield", StringComparison.OrdinalIgnoreCase)) return world.Store.Shield[s];
        if (name.Equals("ammo", StringComparison.OrdinalIgnoreCase)) return world.Store.Ammo[s];
        return GetResourceValue(world, s, _boundRegistry?.GetUnitById(world.Store.TypeId[s]), name);
    }

    private void WriteBuiltInOrCustomResource(SimWorld world, int s, string name, float value)
    {
        if (name.Equals("energy", StringComparison.OrdinalIgnoreCase))
            world.Store.Energy[s] = Math.Clamp(value, 0f, MathF.Max(world.Store.MaxEnergy[s], value));
        else if (name.Equals("hp", StringComparison.OrdinalIgnoreCase))
            world.Store.Hp[s] = Math.Clamp(value, 1f, world.Store.MaxHp[s]);
        else if (name.Equals("shield", StringComparison.OrdinalIgnoreCase))
            world.Store.Shield[s] = Math.Clamp(value, 0f, world.Store.MaxShield[s]);
        else if (name.Equals("ammo", StringComparison.OrdinalIgnoreCase))
            world.Store.Ammo[s] = Math.Max(0, (int)MathF.Round(value));
        else
            SetResourceValue(world, s, _boundRegistry?.GetUnitById(world.Store.TypeId[s]), name, value);
    }

    private bool StepAttachmentsAndCooldowns(
        SimWorld world,
        RwUnitRegistry registry,
        int s,
        ref RwUnitDef def,
        ref CustomUnitRuntime? rt,
        ref bool underConstruct,
        bool hasAnyCustom,
        float dt)
    {
        UnitStore store = world.Store;
        int attParent = hasAnyCustom ? store.AttachedParentSlot[s] : -1;
        if (attParent >= 0)
        {
            if ((store.Flags[attParent] & UnitFlags.Active) == 0)
            {
                UnitHandle uh = new(s, store.Gen[s]);
                OnUnitRemoved(world, uh, def);
                store.Despawn(uh);
                return false;
            }
            RwUnitDef? parentDef = registry.GetUnitById(store.TypeId[attParent]);
            if (parentDef != null)
            {
                AttachmentDef? slotDef = null;
                if (_customUnits.TryGetValue(attParent, out var prt) && prt.Attachments != null)
                {
                    for (int k = 0; k < prt.Attachments.Count; k++)
                    {
                        if (prt.Attachments[k].Child.Index == s)
                        {
                            string sn = prt.Attachments[k].SlotName;
                            for (int d = 0; d < parentDef.Attachments.Count; d++)
                            {
                                if (parentDef.Attachments[d].Name.Equals(sn, StringComparison.OrdinalIgnoreCase))
                                {
                                    slotDef = parentDef.Attachments[d];
                                    break;
                                }
                            }
                            break;
                        }
                    }
                }
                if (slotDef != null)
                {
                    float cos = MathF.Cos(store.Heading[attParent]);
                    float sin = MathF.Sin(store.Heading[attParent]);
                    store.PosX[s] = store.PosX[attParent] + slotDef.X * cos - slotDef.Y * sin;
                    store.PosY[s] = store.PosY[attParent] + slotDef.X * sin + slotDef.Y * cos;
                    store.PrevPosX[s] = store.PosX[s];
                    store.PrevPosY[s] = store.PosY[s];
                    if (slotDef.LockRotation)
                        store.Heading[s] = store.Heading[attParent] + slotDef.IdleDir * (MathF.PI / 180f);
                }

                // Builder parent builds attached incomplete attachment slot
                if (underConstruct && (store.Flags[attParent] & UnitFlags.UnderConstruction) == 0 && parentDef.Core.NanoBuildSpeed > 0f)
                {
                    float buildSec = Math.Clamp(1.0f / Math.Max(0.0001f, def.Core.BuildSpeed * 60f), 1.0f, 30f);
                    float progressDelta = world.InstantBuildEnabled ? 1.0f : (dt * parentDef.Core.NanoBuildSpeed) / buildSec;
                    store.BuildProgress[s] = MathF.Min(1f, store.BuildProgress[s] + progressDelta);
                    store.Hp[s] = MathF.Min(store.MaxHp[s], store.MaxHp[s] * MathF.Max(0.05f, store.BuildProgress[s]));
                    if (store.BuildProgress[s] >= 1f)
                    {
                        store.Flags[s] &= ~UnitFlags.UnderConstruction;
                        store.Hp[s] = store.MaxHp[s];
                        store.Shield[s] = store.MaxShield[s];
                        underConstruct = false;
                        rt ??= GetOrCreateRuntime(s, world);
                        if (!rt.CompleteAndActiveFired)
                        {
                            rt.CompleteAndActiveFired = true;
                            DispatchEvent(world, registry, s, ActionEventType.CompleteAndActive);
                            def = registry.GetUnitById(store.TypeId[s]) ?? def;
                        }
                    }
                }
            }
        }

        // Update dynamic attached children coordinates for parent units
        if (rt?.Attachments != null && rt.Attachments.Count > 0 && def.Attachments.Count > 0)
        {
            float cos = MathF.Cos(store.Heading[s]);
            float sin = MathF.Sin(store.Heading[s]);
            for (int k = 0; k < rt.Attachments.Count; k++)
            {
                var att = rt.Attachments[k];
                if (!store.IsAlive(att.Child)) continue;
                int cs = att.Child.Index;
                for (int d = 0; d < def.Attachments.Count; d++)
                {
                    AttachmentDef ad = def.Attachments[d];
                    if (!ad.Name.Equals(att.SlotName, StringComparison.OrdinalIgnoreCase)) continue;
                    store.PosX[cs] = store.PosX[s] + ad.X * cos - ad.Y * sin;
                    store.PosY[cs] = store.PosY[s] + ad.X * sin + ad.Y * cos;
                    break;
                }
            }
        }

        // Detect damage taken for tookDamage event triggers & tick cooldowns
        if (rt != null)
        {
            if (store.Hp[s] < rt.LastKnownHp - 0.01f)
            {
                rt.LastKnownHp = store.Hp[s];
                DispatchEvent(world, registry, s, ActionEventType.TookDamage);
            }
            else
            {
                rt.LastKnownHp = store.Hp[s];
            }

            if (rt.GlobalActionCooldown > 0f)
                rt.GlobalActionCooldown = MathF.Max(0f, rt.GlobalActionCooldown - dt);
        }

        StepUnitStatusEffectsAndPhysics(world, s, def, rt, dt);
        return true;
    }

    private bool StepTimedActionQueue(
        SimWorld world,
        RwUnitRegistry registry,
        int s,
        ref RwUnitDef def,
        CustomUnitRuntime? rt,
        float dt)
    {
        if (rt?.ActionQueue == null || rt.ActionQueue.Count == 0)
            return true;

        UnitStore store = world.Store;
        ActionQueueEntry head = rt.ActionQueue[0];
        head.ProgressSeconds += world.InstantBuildEnabled ? head.TotalSeconds : dt;
        if (head.ProgressSeconds < head.TotalSeconds)
            return true;

        rt.ActionQueue.RemoveAt(0);
        ApplyActionCooldowns(s, world, head.Action);

        if (head.SavedSpeedValid)
            store.Flags[s] &= ~UnitFlags.CannotMove;

        if (head.HasTemporaryConvert && string.IsNullOrEmpty(head.Action.ConvertTo) &&
            head.OriginalTypeId != 0 && registry.GetUnitById(head.OriginalTypeId) is { } origDef)
        {
            ConvertUnitTo(world, registry, s, origDef, resetTagsToDefault: false, fireCompleteEvent: false);
            def = origDef;
        }
        else if (head.SavedSpeedValid && string.IsNullOrEmpty(head.Action.ConvertTo))
        {
            store.MaxSpeed[s] = head.SavedMaxSpeed;
        }

        ExecuteActionEffects(world, registry, s, def, head.Action, head.TargetX, head.TargetY, recursionDepth: 0);

        if ((store.Flags[s] & UnitFlags.Active) != 0 && rt.ActionQueue.Count > 0)
            ActivateHeadActionEffects(world, registry, s, rt.ActionQueue[0]);
        else
            return false;

        RwUnitDef? nextDef = registry.GetUnitById(store.TypeId[s]);
        if (nextDef == null) return false;
        def = nextDef;
        return true;
    }
}
