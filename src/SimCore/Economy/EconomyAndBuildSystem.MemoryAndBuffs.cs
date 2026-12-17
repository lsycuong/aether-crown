using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public enum StatusEffectKind : byte
{
    MovementSpeed = 1,
    SpecialActionBlock = 2,
    TimedTagAdd = 3,
    TimedTagRemove = 4
}

/// <summary>
/// Port of AetherCrown simulation architecture / g.d (movementSpeed) / g.e (specialActionBlock) + timed tags.
/// </summary>
public struct UnitStatusEffect
{
    public StatusEffectKind Kind;
    public float Multiplier;
    public string TagOrAction;
    public bool IsTagFilter;
    public float RemainingSeconds;
    public float TotalSeconds;
}

public sealed partial class EconomyAndBuildSystem
{
    // ---------------------------------------------------------
    // 1. VariableScope (Unit Memory 1.15)
    // ---------------------------------------------------------
    public MemoryValue ReadUnitMemory(int slot, RwUnitDef? def, string name)
    {
        if (_customUnits.TryGetValue(slot, out var rt) && rt.Memory != null)
            return rt.Memory.Read(name);
        if (def != null && !string.IsNullOrEmpty(def.Core.DefineUnitMemory))
        {
            var tmp = new UnitMemoryStore();
            tmp.DefineFromSpec(def.Core.DefineUnitMemory);
            return tmp.Read(name);
        }
        return MemoryValue.Null;
    }

    public void WriteUnitMemory(SimWorld world, int slot, RwUnitDef? def, string name, MemoryValue value)
    {
        var rt = GetOrCreateRuntime(slot, world);
        if (rt.Memory == null)
        {
            rt.Memory = new UnitMemoryStore();
            if (def != null && !string.IsNullOrEmpty(def.Core.DefineUnitMemory))
                rt.Memory.DefineFromSpec(def.Core.DefineUnitMemory);
        }
        rt.Memory.Write(name, value);
    }

    public void ApplySetUnitMemorySpec(SimWorld world, RwUnitRegistry registry, int slot, RwUnitDef def, string writeSpec)
    {
        if (string.IsNullOrWhiteSpace(writeSpec)) return;
        var rt = GetOrCreateRuntime(slot, world);
        if (rt.Memory == null)
        {
            rt.Memory = new UnitMemoryStore();
            if (!string.IsNullOrEmpty(def.Core.DefineUnitMemory))
                rt.Memory.DefineFromSpec(def.Core.DefineUnitMemory);
        }
        LogicEvalContext ctx = BuildEvalContext(world, slot, def, GetQueueCount(slot), registry);
        rt.Memory.ApplyWriteSpec(writeSpec, in ctx, unitRef => ResolveUnitReferenceHandle(world, slot, unitRef));
    }

    private (int Slot, uint Gen) ResolveUnitReferenceHandle(SimWorld world, int s, string rawRef)
    {
        string clean = rawRef.Trim().ToLowerInvariant();
        if (clean == "self") return (s, world.Store.Gen[s]);
        if (clean == "parent")
        {
            int ps = world.Store.AttachedParentSlot[s];
            if (ps >= 0 && (world.Store.Flags[ps] & UnitFlags.Active) != 0)
                return (ps, world.Store.Gen[ps]);
            return (-1, 0u);
        }
        if (clean.StartsWith("self.attachment(", StringComparison.Ordinal) || clean.StartsWith("attachment(", StringComparison.Ordinal))
        {
            int eq = rawRef.IndexOf('=');
            int rp = rawRef.LastIndexOf(')');
            if (eq > 0 && rp > eq && _customUnits.TryGetValue(s, out var rt) && rt.Attachments != null)
            {
                string targetSlot = rawRef[(eq + 1)..rp].Trim().Trim('\'', '"');
                for (int i = 0; i < rt.Attachments.Count; i++)
                {
                    if (rt.Attachments[i].SlotName.Equals(targetSlot, StringComparison.OrdinalIgnoreCase) &&
                        world.Store.IsAlive(rt.Attachments[i].Child))
                        return (rt.Attachments[i].Child.Index, rt.Attachments[i].Child.Generation);
                }
            }
        }
        return (-1, 0u);
    }

    // ---------------------------------------------------------
    // 2. Global ([global_resource_*]) vs Local ([resource_*])
    // ---------------------------------------------------------
    public bool IsGlobalResourceForUnit(RwUnitDef? def, string resourceName)
    {
        if (string.IsNullOrWhiteSpace(resourceName)) return false;
        if (def != null && def.CustomResources.TryGetValue(resourceName, out var rDef))
            return rDef.IsGlobal;
        return _boundRegistry != null && _boundRegistry.IsGlobalResource(resourceName);
    }

    public float GetResourceValue(SimWorld world, int slot, RwUnitDef? def, string resourceName)
    {
        if (IsGlobalResourceForUnit(def, resourceName))
            return GetTeam(world.Store.TeamId[slot]).GetGlobalResource(resourceName);
        return GetCustomResource(slot, resourceName);
    }

    public void SetResourceValue(SimWorld world, int slot, RwUnitDef? def, string resourceName, float value)
    {
        if (IsGlobalResourceForUnit(def, resourceName))
        {
            GetTeam(world.Store.TeamId[slot]).SetGlobalResource(resourceName, value);
            return;
        }
        SetCustomResource(slot, resourceName, value);
    }

    public void AddResourceValue(SimWorld world, int slot, RwUnitDef? def, string resourceName, float delta)
    {
        if (IsGlobalResourceForUnit(def, resourceName))
        {
            GetTeam(world.Store.TeamId[slot]).AddGlobalResource(resourceName, delta);
            return;
        }
        SetCustomResource(slot, resourceName, GetCustomResource(slot, resourceName) + delta);
    }

    // ---------------------------------------------------------
    // 3. units/g/* Temporary Buffs, Action Blocks & Timed Tags
    // ---------------------------------------------------------
    public void ApplyMovementSpeedBuff(SimWorld world, int slot, float multiplier, float durationSeconds)
    {
        if (durationSeconds <= 0f || (world.Store.Flags[slot] & UnitFlags.Active) == 0) return;
        var rt = GetOrCreateRuntime(slot, world);
        rt.StatusEffects ??= new List<UnitStatusEffect>(4);
        rt.StatusEffects.Add(new UnitStatusEffect
        {
            Kind = StatusEffectKind.MovementSpeed,
            Multiplier = MathF.Max(0.05f, multiplier),
            TagOrAction = "",
            RemainingSeconds = durationSeconds,
            TotalSeconds = durationSeconds
        });
        _needsCustomStep[slot] = true;
        RecalculateUnitMoveSpeed(world, slot, _boundRegistry?.GetUnitById(world.Store.TypeId[slot]), rt);
    }

    public void ApplyActionBlock(SimWorld world, int slot, string? actionOrTag, bool isTagFilter, float durationSeconds)
    {
        if (durationSeconds <= 0f || (world.Store.Flags[slot] & UnitFlags.Active) == 0) return;
        var rt = GetOrCreateRuntime(slot, world);
        rt.StatusEffects ??= new List<UnitStatusEffect>(4);
        string key = actionOrTag?.Trim() ?? "";
        for (int i = 0; i < rt.StatusEffects.Count; i++)
        {
            var e = rt.StatusEffects[i];
            if (e.Kind == StatusEffectKind.SpecialActionBlock && e.IsTagFilter == isTagFilter &&
                e.TagOrAction.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                e.RemainingSeconds = MathF.Max(e.RemainingSeconds, durationSeconds);
                e.TotalSeconds = MathF.Max(e.TotalSeconds, durationSeconds);
                rt.StatusEffects[i] = e;
                return;
            }
        }
        rt.StatusEffects.Add(new UnitStatusEffect
        {
            Kind = StatusEffectKind.SpecialActionBlock,
            TagOrAction = key,
            IsTagFilter = isTagFilter,
            RemainingSeconds = durationSeconds,
            TotalSeconds = durationSeconds
        });
        _needsCustomStep[slot] = true;
    }

    public void ClearActionBlocks(int slot)
    {
        if (!_customUnits.TryGetValue(slot, out var rt)) return;
        rt.GlobalActionCooldown = 0f;
        rt.StatusEffects?.RemoveAll(e => e.Kind == StatusEffectKind.SpecialActionBlock);
    }

    public void ApplyTimedTag(SimWorld world, int slot, RwUnitDef def, string tag, bool isRemoval, float durationSeconds)
    {
        if (string.IsNullOrWhiteSpace(tag) || durationSeconds <= 0f) return;
        var rt = GetOrCreateRuntime(slot, world);
        rt.DynamicTags ??= new HashSet<string>(def.Core.Tags, StringComparer.OrdinalIgnoreCase);
        if (isRemoval) rt.DynamicTags.Remove(tag);
        else rt.DynamicTags.Add(tag);

        rt.StatusEffects ??= new List<UnitStatusEffect>(4);
        rt.StatusEffects.Add(new UnitStatusEffect
        {
            Kind = isRemoval ? StatusEffectKind.TimedTagRemove : StatusEffectKind.TimedTagAdd,
            TagOrAction = tag,
            RemainingSeconds = durationSeconds,
            TotalSeconds = durationSeconds
        });
        _needsCustomStep[slot] = true;
    }

    public float GetActionCooldownRemaining(int slot, ActionDef act)
    {
        float cd = GetActionCooldownRemaining(slot, act.Name);
        if (!_customUnits.TryGetValue(slot, out var rt) || rt.StatusEffects == null)
            return cd;

        for (int i = 0; i < rt.StatusEffects.Count; i++)
        {
            var e = rt.StatusEffects[i];
            if (e.Kind != StatusEffectKind.SpecialActionBlock || e.RemainingSeconds <= 0f) continue;
            if (string.IsNullOrEmpty(e.TagOrAction) || e.TagOrAction.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                cd = MathF.Max(cd, e.RemainingSeconds);
            }
            else if (e.IsTagFilter)
            {
                for (int t = 0; t < act.Tags.Count; t++)
                {
                    if (act.Tags[t].Equals(e.TagOrAction, StringComparison.OrdinalIgnoreCase))
                    {
                        cd = MathF.Max(cd, e.RemainingSeconds);
                        break;
                    }
                }
            }
            else if (act.Name.Equals(e.TagOrAction, StringComparison.OrdinalIgnoreCase))
            {
                cd = MathF.Max(cd, e.RemainingSeconds);
            }
        }
        return cd;
    }

    private void StepUnitStatusEffectsAndPhysics(SimWorld world, int slot, RwUnitDef def, CustomUnitRuntime? rt, float dt)
    {
        UnitStore store = world.Store;

        // Vertical height/dive/climb physics integration (amphibious_jet / air / sub)
        float targetH = store.TargetDepthHeight[slot];
        float curH = store.Height[slot];
        if (MathF.Abs(curH - targetH) > 0.05f)
        {
            float climbRate = MathF.Max(8f, (def.Movement.TargetHeightDrift > 0f ? def.Movement.TargetHeightDrift : 0.6f) * 30f);
            float step = climbRate * dt;
            store.Height[slot] = curH < targetH ? MathF.Min(targetH, curH + step) : MathF.Max(targetH, curH - step);
        }

        if (rt?.StatusEffects == null || rt.StatusEffects.Count == 0)
            return;

        bool speedChanged = false;
        for (int i = rt.StatusEffects.Count - 1; i >= 0; i--)
        {
            UnitStatusEffect eff = rt.StatusEffects[i];
            eff.RemainingSeconds -= dt;
            if (eff.RemainingSeconds > 0f)
            {
                rt.StatusEffects[i] = eff;
                continue;
            }

            rt.StatusEffects.RemoveAt(i);
            if (eff.Kind == StatusEffectKind.MovementSpeed)
            {
                speedChanged = true;
            }
            else if (eff.Kind == StatusEffectKind.TimedTagAdd && rt.DynamicTags != null)
            {
                if (!def.Core.Tags.Exists(t => t.Equals(eff.TagOrAction, StringComparison.OrdinalIgnoreCase)))
                    rt.DynamicTags.Remove(eff.TagOrAction);
            }
            else if (eff.Kind == StatusEffectKind.TimedTagRemove && rt.DynamicTags != null)
            {
                if (def.Core.Tags.Exists(t => t.Equals(eff.TagOrAction, StringComparison.OrdinalIgnoreCase)))
                    rt.DynamicTags.Add(eff.TagOrAction);
            }
        }

        if (speedChanged)
            RecalculateUnitMoveSpeed(world, slot, def, rt);
    }

    private static void RecalculateUnitMoveSpeed(SimWorld world, int slot, RwUnitDef? def, CustomUnitRuntime rt)
    {
        if (def == null || def.Core.IsBuilding || (world.Store.Flags[slot] & UnitFlags.CannotMove) != 0)
            return;

        float baseSpeed = rt.MoveSpeedOverride > 0f
            ? rt.MoveSpeedOverride * 60f
            : (def.Movement.MoveSpeed <= 0f ? 0f : MathF.Max(15f, def.Movement.WorldSpeedPxPerSec));

        float mult = 1f;
        if (rt.StatusEffects != null)
        {
            for (int i = 0; i < rt.StatusEffects.Count; i++)
            {
                if (rt.StatusEffects[i].Kind == StatusEffectKind.MovementSpeed && rt.StatusEffects[i].RemainingSeconds > 0f)
                    mult *= rt.StatusEffects[i].Multiplier;
            }
        }
        world.Store.MaxSpeed[slot] = baseSpeed * mult;
    }

    // ---------------------------------------------------------
    // 4. [effect_*] Custom Particle Spawner & Team Change Event
    // ---------------------------------------------------------
    public bool TryGetAttachmentDefForChild(
        SimWorld world,
        RwUnitRegistry registry,
        int childSlot,
        out int parentSlot,
        out AttachmentDef? attDef)
    {
        parentSlot = world.Store.AttachedParentSlot[childSlot];
        attDef = null;
        if (parentSlot < 0 || (world.Store.Flags[parentSlot] & UnitFlags.Active) == 0) return false;
        RwUnitDef? pDef = registry.GetUnitById(world.Store.TypeId[parentSlot]);
        if (pDef == null || !_customUnits.TryGetValue(parentSlot, out var prt) || prt.Attachments == null) return false;
        for (int i = 0; i < prt.Attachments.Count; i++)
        {
            if (prt.Attachments[i].Child.Index != childSlot) continue;
            string slotName = prt.Attachments[i].SlotName;
            for (int d = 0; d < pDef.Attachments.Count; d++)
            {
                if (pDef.Attachments[d].Name.Equals(slotName, StringComparison.OrdinalIgnoreCase))
                {
                    attDef = pDef.Attachments[d];
                    return true;
                }
            }
            break;
        }
        return false;
    }

    public int SpawnCustomEffects(SimWorld world, int slot, RwUnitDef def, string rawSpec, int depth = 0, float? overrideX = null, float? overrideY = null)
    {
        if (string.IsNullOrWhiteSpace(rawSpec) || depth > 3) return 0;
        UnitStore store = world.Store;
        float ux = overrideX ?? store.PosX[slot];
        float uy = overrideY ?? store.PosY[slot];
        float uh = store.Height[slot];
        float heading = store.Heading[slot];
        float cos = MathF.Cos(heading);
        float sin = MathF.Sin(heading);
        int spawned = 0;

        foreach (string token in RwIniDocument.SplitCommaList(rawSpec))
        {
            string clean = token.Trim();
            if (clean.Length == 0 || clean.Equals("NONE", StringComparison.OrdinalIgnoreCase)) continue;

            if (clean.StartsWith("CUSTOM:", StringComparison.OrdinalIgnoreCase) ||
                clean.StartsWith("CUSTOM|", StringComparison.OrdinalIgnoreCase))
                clean = clean[7..].Trim();

            string[] countSplit = clean.Split('*');
            string effName = countSplit[0].Trim();
            int count = countSplit.Length > 1 && int.TryParse(countSplit[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c)
                ? Math.Clamp(c, 1, 24)
                : 1;

            if (!def.Effects.TryGetValue(effName, out EffectDef? ed))
            {
                world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, ux, uy, ux, uy, store.Radius[slot], store.TeamId[slot], 0.45f));
                spawned++;
                continue;
            }

            for (int i = 0; i < count; i++)
            {
                float px = ux + ed.XOffsetRelative * cos - ed.YOffsetRelative * sin;
                float py = uy + ed.XOffsetRelative * sin + ed.YOffsetRelative * cos;
                float vx = ed.XSpeedAbsolute * 60f + (ed.XSpeedRelative * cos - ed.YSpeedRelative * sin) * 60f;
                float vy = ed.YSpeedAbsolute * 60f + (ed.XSpeedRelative * sin + ed.YSpeedRelative * cos) * 60f;
                float rot = (ed.AlwaysStartDirAtZero ? 0f : heading) + ed.DirOffset * (MathF.PI / 180f);

                if (world.Combat.RecentCustomEffects.Count > 2048)
                    world.Combat.RecentCustomEffects.RemoveRange(0, 1024);

                world.Combat.RecentCustomEffects.Add(new CustomEffectEvent(
                    ed.Name,
                    ed.ResolvedImagePath,
                    px, py, uh + ed.HOffset,
                    vx, vy, ed.HSpeed * 60f,
                    rot,
                    ed.LifeSeconds,
                    ed.ScaleFrom,
                    ed.ScaleTo,
                    ed.Alpha,
                    ed.ColorRgba,
                    ed.AttachedToUnit,
                    ed.AttachedToUnit ? slot : -1,
                    ed.AttachedToUnit ? store.Gen[slot] : 0u,
                    ed.LiveAfterAttachedDies,
                    ed.DrawUnderUnits,
                    ed.CreateWhenZoomedOut,
                    ed.FadeOut,
                    ed.FadeInTimeSeconds,
                    ed.DelayedStartTimerSeconds,
                    ed.Physics,
                    ed.PhysicsGravity,
                    ed.TotalFrames,
                    ed.FrameIndex));
                spawned++;
            }

            if (!string.IsNullOrEmpty(ed.AlsoEmitEffects))
                spawned += SpawnCustomEffects(world, slot, def, ed.AlsoEmitEffects, depth + 1);
        }

        return spawned;
    }

    public bool ChangeUnitTeam(SimWorld world, RwUnitRegistry registry, UnitHandle unit, int newTeamId)
    {
        if (!world.Store.IsAlive(unit)) return false;
        int s = unit.Index;
        int oldTeam = world.Store.TeamId[s];
        if (oldTeam == newTeamId) return false;

        if ((uint)oldTeam < MaxTeams && _teams[oldTeam].UnitCount > 0) _teams[oldTeam].UnitCount--;
        if ((uint)newTeamId < MaxTeams) _teams[newTeamId].UnitCount++;
        world.Store.TeamId[s] = newTeamId;
        DispatchEvent(world, registry, s, ActionEventType.TeamChanged);
        return true;
    }
}
