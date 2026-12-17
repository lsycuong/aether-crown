using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    private bool ExecuteActionEffects(
        SimWorld world,
        RwUnitRegistry registry,
        int s,
        RwUnitDef def,
        ActionDef act,
        float targetX,
        float targetY,
        int recursionDepth)
    {
        bool didSomething = false;
        UnitStore store = world.Store;
        RwUnitDef currentDef = def;

        // 1. Tag mutations (permanent or timed via units/g/*)
        if (act.ResetToDefaultTags || act.TemporarilyAddTags.Count > 0 || act.TemporarilyRemoveTags.Count > 0)
        {
            var rt = GetOrCreateRuntime(s, world);
            if (act.ResetToDefaultTags || rt.DynamicTags == null)
                rt.DynamicTags = new HashSet<string>(currentDef.Core.Tags, StringComparer.OrdinalIgnoreCase);
            foreach (string addT in act.TemporarilyAddTags)
            {
                if (act.TemporarilyAddTagsDurationSeconds > 0f)
                    ApplyTimedTag(world, s, currentDef, addT, isRemoval: false, act.TemporarilyAddTagsDurationSeconds);
                else
                    rt.DynamicTags.Add(addT);
            }
            foreach (string remT in act.TemporarilyRemoveTags)
            {
                if (act.TemporarilyAddTagsDurationSeconds > 0f)
                    ApplyTimedTag(world, s, currentDef, remT, isRemoval: true, act.TemporarilyAddTagsDurationSeconds);
                else
                    rt.DynamicTags.Remove(remT);
            }
            didSomething = true;
        }

        // 2. Resource additions & legacy resourceAmount / addEnergy
        if (!act.AddResources.IsEmpty || act.AddEnergy != 0f || !string.IsNullOrEmpty(act.ResourceAmount))
        {
            ApplyResourceBundle(world, s, act.AddResources, subtract: false);
            if (act.AddEnergy != 0f)
                store.Energy[s] = Math.Clamp(store.Energy[s] + act.AddEnergy, 0f, store.MaxEnergy[s]);

            if (!string.IsNullOrEmpty(act.ResourceAmount))
            {
                float cur = ReadBuiltInOrCustomResource(world, s, act.ResourceAmount);
                float nextVal = act.ResourceAmountSetValue ?? cur;
                if (act.ResourceAmountMultiplyBy.HasValue)
                    nextVal *= act.ResourceAmountMultiplyBy.Value;
                WriteBuiltInOrCustomResource(world, s, act.ResourceAmount, nextVal);
            }
            didSomething = true;
        }

        // 3. takeResources (transfer between parent / nearby units and self)
        if (act.TakeResources != null && !act.TakeResources.IsEmpty)
        {
            ExecuteTakeResources(world, s, act);
            didSomething = true;
        }

        // 4. setUnitStats & 4.5 setUnitMemory (VariableScope 1.15)
        if (act.SetUnitStats != null && act.SetUnitStats.Count > 0)
        {
            LogicEvalContext evalCtx = BuildEvalContext(world, s, currentDef, GetQueueCount(s), registry);
            ApplySetUnitStats(world, s, currentDef, act.SetUnitStats, in evalCtx);
            didSomething = true;
        }
        if (!string.IsNullOrEmpty(act.SetUnitMemory))
        {
            ApplySetUnitMemorySpec(world, registry, s, currentDef, act.SetUnitMemory);
            didSomething = true;
        }

        // 5. spawnUnits / produceUnits
        if (!string.IsNullOrEmpty(act.SpawnUnits))
        {
            SpawnUnitsSpec(world, registry, s, act.SpawnUnits);
            didSomething = true;
        }
        if (!string.IsNullOrEmpty(act.ProduceUnits))
        {
            SpawnUnitsSpec(world, registry, s, act.ProduceUnits);
            didSomething = true;
        }

        // 6. Attachment manipulation
        if (act.DisconnectFromParent && store.AttachedParentSlot[s] >= 0)
        {
            int ps = store.AttachedParentSlot[s];
            if (_customUnits.TryGetValue(ps, out var prt) && prt.Attachments != null)
                prt.Attachments.RemoveAll(a => a.Child.Index == s);
            store.AttachedParentSlot[s] = -1;
            store.AttachedParentGen[s] = 0u;
            store.Flags[s] &= ~UnitFlags.AttachedToParent;
            didSomething = true;
        }
        if (!string.IsNullOrEmpty(act.AttachmentsAddNewUnits))
        {
            AttachNewChildUnits(world, registry, s, currentDef, act);
            didSomething = true;
        }

        // 7. convertTo
        if (!string.IsNullOrEmpty(act.ConvertTo))
        {
            RwUnitDef? next = registry.GetUnit(act.ConvertTo);
            if (next != null)
            {
                ConvertUnitTo(world, registry, s, next, act.ResetToDefaultTags, fireCompleteEvent: true, keepCurrentTags: act.ConvertToKeepCurrentTags);
                currentDef = next;
                didSomething = true;
            }
        }

        // 8. setBuilt (must apply AFTER convertTo when e.g. emptySlot converts to incomplete + setBuilt:0)
        if (act.SetBuilt >= 0f)
        {
            store.BuildProgress[s] = Math.Clamp(act.SetBuilt, 0f, 1f);
            if (store.BuildProgress[s] < 1f)
            {
                store.Flags[s] |= UnitFlags.UnderConstruction;
                var rt = GetOrCreateRuntime(s, world);
                rt.CompleteAndActiveFired = false;
                _needsCustomStep[s] = true;
            }
            else
            {
                store.Flags[s] &= ~UnitFlags.UnderConstruction;
                var rt = GetOrCreateRuntime(s, world);
                if (!rt.CompleteAndActiveFired)
                {
                    rt.CompleteAndActiveFired = true;
                    DispatchEvent(world, registry, s, ActionEventType.CompleteAndActive, recursionDepth: recursionDepth + 1);
                }
            }
            didSomething = true;
        }

        // 9. fireTurretXAtGround
        if (!string.IsNullOrEmpty(act.FireTurretXAtGround))
        {
            ExecuteFireTurretAtGround(world, s, currentDef, act, targetX, targetY);
            didSomething = true;
        }

        // 10. Waypoints
        if (act.ClearAllWaypoints || act.ClearActiveWaypoint)
        {
            store.Order[s] = OrderType.None;
            store.TargetX[s] = store.PosX[s];
            store.TargetY[s] = store.PosY[s];
            didSomething = true;
        }
        if (!string.IsNullOrEmpty(act.AddWaypointType) && !float.IsNaN(targetX) && !float.IsNaN(targetY))
        {
            Span<int> single = stackalloc int[1];
            single[0] = s;
            if (act.AddWaypointType.Equals("attackMove", StringComparison.OrdinalIgnoreCase))
                world.IssueAttackMoveOrder(single, targetX, targetY);
            else if (act.AddWaypointType.Equals("move", StringComparison.OrdinalIgnoreCase))
                world.IssueMoveOrder(single, targetX, targetY);
            didSomething = true;
        }

        // 11. SendMessageTo
        if (!string.IsNullOrEmpty(act.SendMessageTo))
        {
            SendActionMessage(world, registry, s, act, targetX, targetY, recursionDepth);
            didSomething = true;
        }

        // 12. alsoTriggerAction / alsoQueueAction
        foreach (string trigName in act.AlsoTriggerAction)
        {
            ActionDef? sub = FindAction(currentDef, trigName);
            if (sub != null)
            {
                ExecuteActionEffects(world, registry, s, currentDef, sub, targetX, targetY, recursionDepth + 1);
                didSomething = true;
            }
        }
        foreach (string qName in act.AlsoQueueAction)
        {
            ActionDef? sub = FindAction(currentDef, qName);
            if (sub != null)
            {
                TryExecuteAction(world, registry, new UnitHandle(s, store.Gen[s]), sub, targetX, targetY, recursionDepth + 1);
                didSomething = true;
            }
        }

        // 13. Effects / Sounds
        if (!string.IsNullOrEmpty(act.SpawnEffects))
        {
            SpawnCustomEffects(world, s, currentDef, act.SpawnEffects);
            didSomething = true;
        }
        if (!string.IsNullOrEmpty(act.PlaySoundAtUnit))
        {
            world.Combat.RecentSounds.Add(new SoundEvent(act.PlaySoundAtUnit, store.PosX[s], store.PosY[s]));
            didSomething = true;
        }

        // 14. deleteSelf
        if (act.DeleteSelf)
        {
            UnitHandle h = new(s, store.Gen[s]);
            OnUnitRemoved(world, h, currentDef);
            store.Despawn(h);
            didSomething = true;
        }

        return didSomething;
    }

    private void ExecuteTakeResources(SimWorld world, int s, ActionDef act)
    {
        ResourceBundle? req = act.TakeResources;
        if (req == null) return;

        int targetSlot = -1;
        if (act.TakeResourcesIncludeParent)
        {
            int ps = world.Store.AttachedParentSlot[s];
            if (ps >= 0 && (world.Store.Flags[ps] & UnitFlags.Active) != 0)
                targetSlot = ps;
        }
        if (targetSlot < 0) return;

        // Negative takeResources transfers resources TO target (e.g. shieldGen heals parent shield=-30)
        if (req.Shield != 0f)
        {
            float transfer = -req.Shield;
            float before = world.Store.Shield[targetSlot];
            float after = Math.Clamp(before + transfer, 0f, world.Store.MaxShield[targetSlot]);
            world.Store.Shield[targetSlot] = after;
            if (!act.TakeResourcesDiscardCollected)
                world.Store.Shield[s] = Math.Clamp(world.Store.Shield[s] + (before - after), 0f, world.Store.MaxShield[s]);
        }
        if (req.Hp != 0f)
        {
            float transfer = -req.Hp;
            world.Store.Hp[targetSlot] = Math.Clamp(world.Store.Hp[targetSlot] + transfer, 1f, world.Store.MaxHp[targetSlot]);
        }
        if (req.Energy != 0f)
        {
            float transfer = -req.Energy;
            world.Store.Energy[targetSlot] = Math.Clamp(world.Store.Energy[targetSlot] + transfer, 0f, world.Store.MaxEnergy[targetSlot]);
        }
        if (req.Custom != null)
        {
            RwUnitDef? tDef = _boundRegistry?.GetUnitById(world.Store.TypeId[targetSlot]);
            foreach (var kv in req.Custom)
            {
                float curT = GetResourceValue(world, targetSlot, tDef, kv.Key);
                SetResourceValue(world, targetSlot, tDef, kv.Key, MathF.Max(0f, curT - kv.Value));
            }
        }
    }

    private void ApplySetUnitStats(SimWorld world, int s, RwUnitDef def, Dictionary<string, string> stats, in LogicEvalContext ctx)
    {
        UnitStore store = world.Store;
        foreach (var kv in stats)
        {
            double val = LogicBoolean.EvaluateNumberOrDefault(kv.Value, in ctx, 0.0);
            switch (kv.Key.ToLowerInvariant())
            {
                case "movespeed":
                {
                    var rt = GetOrCreateRuntime(s, world);
                    rt.MoveSpeedOverride = (float)val;
                    if ((store.Flags[s] & UnitFlags.CannotMove) == 0 && !def.Core.IsBuilding)
                        store.MaxSpeed[s] = val <= 0.0 ? 0f : (float)val * 60f;
                    break;
                }
                case "maxhp":
                {
                    float ratio = store.Hp[s] / MathF.Max(1f, store.MaxHp[s]);
                    store.MaxHp[s] = MathF.Max(1f, (float)val);
                    store.Hp[s] = Math.Clamp(store.MaxHp[s] * ratio, 1f, store.MaxHp[s]);
                    break;
                }
                case "maxshield":
                    store.MaxShield[s] = MathF.Max(0f, (float)val);
                    store.Shield[s] = MathF.Min(store.Shield[s], store.MaxShield[s]);
                    break;
                case "maxenergy":
                    store.MaxEnergy[s] = MathF.Max(0f, (float)val);
                    store.Energy[s] = MathF.Min(store.Energy[s], store.MaxEnergy[s]);
                    break;
                case "sight":
                case "fogofwarsightrange":
                    store.SightRange[s] = MathF.Max(1f, (float)val);
                    break;
                case "mass":
                    store.Mass[s] = MathF.Max(1f, (float)val);
                    break;
            }
        }
    }

    private void ExecuteFireTurretAtGround(SimWorld world, int s, RwUnitDef def, ActionDef act, float targetX, float targetY)
    {
        UnitStore store = world.Store;
        float tx = targetX;
        float ty = targetY;

        if (act.HasFireTurretOffset)
        {
            float cos = MathF.Cos(store.Heading[s]);
            float sin = MathF.Sin(store.Heading[s]);
            tx = store.PosX[s] + act.FireTurretXAtGroundOffsetX * cos - act.FireTurretXAtGroundOffsetY * sin;
            ty = store.PosY[s] + act.FireTurretXAtGroundOffsetX * sin + act.FireTurretXAtGroundOffsetY * cos;
        }
        if (float.IsNaN(tx) || float.IsNaN(ty))
        {
            tx = store.PosX[s] + 120f;
            ty = store.PosY[s];
        }

        TurretDef? turret = def.TurretsByName.TryGetValue(act.FireTurretXAtGround, out var tDef) ? tDef : null;
        string projKey = !string.IsNullOrEmpty(act.FireTurretXAtGroundWithProjectile)
            ? act.FireTurretXAtGroundWithProjectile
            : (turret?.ProjectileName ?? "");
        ProjectileDef? proj = !string.IsNullOrEmpty(projKey) && def.ProjectilesByName.TryGetValue(projKey, out var pDef) ? pDef : null;

        // Passability check (e.g. blink onlyOverPassableTileOf: HOVER)
        if (!string.IsNullOrEmpty(act.FireTurretXAtGroundOnlyOverPassableTileOf) && world.CurrentMap != null)
        {
            MovementType mt = act.FireTurretXAtGroundOnlyOverPassableTileOf.ToUpperInvariant() switch
            {
                "AIR" => MovementType.Air,
                "HOVER" => MovementType.Hover,
                "WATER" => MovementType.Water,
                _ => MovementType.Land
            };
            int tileX = world.Pathing.WorldToTileX(tx);
            int tileY = world.Pathing.WorldToTileY(ty);
            if (!world.Pathing.GetLayer(mt).IsPassable(tileX, tileY))
                return;
        }

        // Teleport source (modularSpider blink)
        if (proj != null && proj.TeleportSource)
        {
            store.PosX[s] = tx;
            store.PosY[s] = ty;
            store.PrevPosX[s] = tx;
            store.PrevPosY[s] = ty;
            store.TargetX[s] = tx;
            store.TargetY[s] = ty;
            store.Order[s] = OrderType.None;
            if (!string.IsNullOrEmpty(proj.ExplodeEffect))
                SpawnCustomEffects(world, s, def, proj.ExplodeEffect);
            else
                world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, tx, ty, tx, ty, 36f, store.TeamId[s], 0.5f));
            if (_boundRegistry != null)
                DispatchEvent(world, _boundRegistry, s, ActionEventType.Teleported);
            return;
        }

        // Nuke launch projectile
        bool isNuke = (proj != null && proj.Tags.Exists(tg => tg.Equals("nuke", StringComparison.OrdinalIgnoreCase))) ||
                      def.Core.Name.Contains("nuke", StringComparison.OrdinalIgnoreCase);
        if (isNuke)
        {
            world.Combat.Projectiles.Spawn(
                s, store.TeamId[s], ProjectileKind.Nuke, store.PosX[s], store.PosY[s], tx, ty,
                -1, 0u, speedPxPerSec: 175f, maxLifeSec: 120f, directDamage: 5400f, areaDamage: 5400f, areaRadius: 320f);
            return;
        }

        // General projectile spawn
        if (proj != null)
        {
            world.Combat.Projectiles.Spawn(
                s, store.TeamId[s], proj.LaserEffect ? ProjectileKind.InstantBeam : ProjectileKind.Ballistic,
                store.PosX[s], store.PosY[s], tx, ty, -1, 0u,
                speedPxPerSec: MathF.Max(80f, proj.Speed * 60f), maxLifeSec: MathF.Max(0.5f, proj.LifeSeconds),
                directDamage: proj.DirectDamage, areaDamage: proj.AreaDamage, areaRadius: proj.AreaRadius);
        }
    }

    private void SpawnUnitsSpec(SimWorld world, RwUnitRegistry registry, int s, string rawSpec)
    {
        foreach (string raw in RwIniDocument.SplitCommaList(rawSpec))
        {
            int paren = raw.IndexOf('(');
            string baseSpec = paren > 0 ? raw[..paren].Trim() : raw.Trim();
            string[] countSplit = baseSpec.Split('*');
            string uName = countSplit[0].Trim();
            int count = countSplit.Length > 1 && int.TryParse(countSplit[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c)
                ? Math.Clamp(c, 1, 20)
                : 1;

            RwUnitDef? spawnDef = registry.GetUnit(uName);
            if (spawnDef == null) continue;

            for (int i = 0; i < count; i++)
            {
                float offX = 22f + (i % 4) * 14f;
                float offY = 22f + (i / 4) * 14f;
                SpawnFromDef(world, spawnDef, world.Store.PosX[s] + offX, world.Store.PosY[s] + offY, world.Store.TeamId[s], builtInstant: true);
            }
        }
    }

    private void AttachNewChildUnits(SimWorld world, RwUnitRegistry registry, int s, RwUnitDef parentDef, ActionDef act)
    {
        string uName = act.AttachmentsAddNewUnits.Split('(')[0].Trim();
        RwUnitDef? childDef = registry.GetUnit(uName);
        if (childDef == null) return;

        var rt = GetOrCreateRuntime(s, world);
        rt.Attachments ??= new List<(string, UnitHandle)>(parentDef.Attachments.Count);
        foreach (AttachmentDef attDef in parentDef.Attachments)
        {
            if (act.AttachmentsOnlyOnSlots.Count > 0 &&
                !act.AttachmentsOnlyOnSlots.Exists(n => n.Equals(attDef.Name, StringComparison.OrdinalIgnoreCase)))
                continue;
            bool occupied = rt.Attachments.Exists(a => a.SlotName.Equals(attDef.Name, StringComparison.OrdinalIgnoreCase) && world.Store.IsAlive(a.Child));
            if (occupied) continue;

            UnitHandle ch = SpawnFromDef(world, childDef, world.Store.PosX[s] + attDef.X, world.Store.PosY[s] + attDef.Y, world.Store.TeamId[s], builtInstant: true);
            if (ch.IsValid)
            {
                world.Store.AttachedParentSlot[ch.Index] = s;
                world.Store.AttachedParentGen[ch.Index] = world.Store.Gen[s];
                world.Store.Flags[ch.Index] |= UnitFlags.AttachedToParent;
                ActiveAttachedSlots.Add(ch.Index);
                rt.Attachments.Add((attDef.Name, ch));
            }
            break;
        }
    }
}
