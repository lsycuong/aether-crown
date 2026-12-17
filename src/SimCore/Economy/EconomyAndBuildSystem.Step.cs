using System;
using System.Collections.Generic;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public void Step(SimWorld world, RwUnitRegistry registry, float dt, double incomeMultiplier = 1.0)
    {
        _boundRegistry = registry;
        _cachedStoreTypes = world.Store.TypeId;
        ActiveBuilderBeamSlots.Clear();
        UnitStore store = world.Store;
        if (ActiveAttachedSlots.Count > 0)
        {
            for (int a = ActiveAttachedSlots.Count - 1; a >= 0; a--)
            {
                int slotA = ActiveAttachedSlots[a];
                if ((store.Flags[slotA] & (UnitFlags.Active | UnitFlags.AttachedToParent)) != (UnitFlags.Active | UnitFlags.AttachedToParent))
                {
                    int last = ActiveAttachedSlots.Count - 1;
                    if (a != last) ActiveAttachedSlots[a] = ActiveAttachedSlots[last];
                    ActiveAttachedSlots.RemoveAt(last);
                }
            }
        }
        int count = store.ActiveCount;
        bool hasAnyCustom = _customUnits.Count > 0;
        bool hasTargetedUnloads = _pendingTargetedUnload.Count > 0;
        Span<int> singleSlot = stackalloc int[1];

        for (int i = 0; i < count; i++)
        {
            int s = store.ActiveIndices[i];
            store.TimeAlive[s] += dt;

            // Keep carried units locked onto transport position
            int cargoParent = store.CargoParentSlot[s];
            if (cargoParent >= 0)
            {
                if ((store.Flags[cargoParent] & UnitFlags.Active) != 0)
                {
                    store.PosX[s] = store.PosX[cargoParent];
                    store.PosY[s] = store.PosY[cargoParent];
                }
                continue;
            }

            // Fast O(1) skip for standard mobile combat units in 50K battles
            UnitFlags uFlags = store.Flags[s];
            OrderType ord = store.Order[s];
            if (!_needsCustomStep[s] &&
                (uFlags & (UnitFlags.Building | UnitFlags.Builder | UnitFlags.UnderConstruction)) == 0 &&
                ord != OrderType.Build && ord != OrderType.Repair && ord != OrderType.Reclaim && ord != OrderType.LoadCargo &&
                store.MaxShield[s] <= 0f && store.MaxEnergy[s] <= 0f &&
                !_hasQueueSlot[s] &&
                (!hasTargetedUnloads || !_pendingTargetedUnload.ContainsKey(s)) &&
                store.UpgradeTargetTypeId[s] == 0)
            {
                continue;
            }

            RwUnitDef? def = registry.GetUnitById(store.TypeId[s]);
            if (def == null) continue;

            // Lazy lifecycle init if unit was spawned before registry was bound
            CustomUnitRuntime? rt = (hasAnyCustom && _customUnits.TryGetValue(s, out var existingRt)) ? existingRt : null;
            if (rt != null && rt.NeedsInitLifecycle)
            {
                rt.NeedsInitLifecycle = false;
                InitializeUnitLifecycle(world, registry, s, def, (uFlags & UnitFlags.UnderConstruction) == 0);
                def = registry.GetUnitById(store.TypeId[s]) ?? def;
                uFlags = store.Flags[s];
                hasAnyCustom = _customUnits.Count > 0;
            }

            bool underConstruct = (uFlags & UnitFlags.UnderConstruction) != 0;

            if (!StepAttachmentsAndCooldowns(world, registry, s, ref def, ref rt, ref underConstruct, hasAnyCustom, dt))
                continue;

            // 1. Income generation from finished buildings (scaled by global + AI difficulty multiplier)
            if (!underConstruct && def.Core.GenerationCredits > 0)
            {
                store.IncomeTimer[s] += dt;
                float delay = MathF.Max(0.25f, def.Core.GenerationDelay);
                if (store.IncomeTimer[s] >= delay)
                {
                    store.IncomeTimer[s] -= delay;
                    TeamState team = GetTeam(store.TeamId[s]);
                    team.Credits += def.Core.GenerationCredits * team.GetEffectiveIncomeMultiplier(incomeMultiplier);
                }
            }

            // 2. Energy regen & Shield/HP regen
            if (!underConstruct)
            {
                if (store.MaxEnergy[s] > 0f && def.Core.EnergyRegen > 0f)
                    store.Energy[s] = MathF.Min(store.MaxEnergy[s], store.Energy[s] + def.Core.EnergyRegen * 60f * dt * (1f / 60f));

                if (store.MaxShield[s] > 0f && def.Core.ShieldRegen > 0f)
                    store.Shield[s] = MathF.Min(store.MaxShield[s], store.Shield[s] + def.Core.ShieldRegen * 60f * dt * 0.25f);

                if (def.Core.SelfRegenRate > 0f && store.Hp[s] < store.MaxHp[s])
                    store.Hp[s] = MathF.Min(store.MaxHp[s], store.Hp[s] + def.Core.SelfRegenRate * 60f * dt * 0.25f);
            }

            // 3. Builder Build / Repair / Reclaim Orders & Passive RepairBay / Idle Builder Auto-Work
            if (!underConstruct && (uFlags & UnitFlags.Building) != 0 && def.Core.IsBuilder && def.Core.NanoRepairSpeed > 0f && ord != OrderType.Repair)
            {
                ProcessRepairBayPassiveScan(world, registry, s, def, dt);
                ord = store.Order[s];
            }
            else if (!underConstruct && (uFlags & (UnitFlags.Builder | UnitFlags.Building)) == UnitFlags.Builder && ord == OrderType.None)
            {
                ProcessIdleBuilderAutoWork(world, registry, s, def, dt);
                ord = store.Order[s];
            }

            if (!underConstruct && (uFlags & (UnitFlags.Experimental | UnitFlags.Air)) == UnitFlags.Experimental)
            {
                CrushTreesNearUnit(world, s);
            }

            if (ord == OrderType.Build || ord == OrderType.Repair || ord == OrderType.Reclaim)
            {
                ActiveBuilderBeamSlots.Add(s);
                ProcessBuilderOrder(world, registry, s, def, dt);
            }
            else if (ord == OrderType.LoadCargo)
            {
                ProcessLoadCargoOrder(world, registry, s);
            }

            // 3.5 Transport targeted unload arrival check
            if (!underConstruct && hasTargetedUnloads)
                StepTargetedUnload(world, registry, s, ord);

            // 4. Factory Production Queue
            if (!underConstruct)
                StepFactoryQueue(world, registry, s, def, dt, singleSlot);

            // 5. Building Upgrade Progress
            if (!underConstruct && store.UpgradeTargetTypeId[s] != 0)
                StepBuildingUpgrade(world, registry, s, ref def, dt);

            // 5.5 Timed Action Queue
            if (!StepTimedActionQueue(world, registry, s, ref def, rt, dt))
                continue;

            // 6. Custom INI [hiddenAction_*] / autoTrigger evaluation (staggered every 15 ticks for 50K perf)
            if (def.Actions.Count > 0 && ((world.TickNumber + s) % 15) == 0)
            {
                LogicEvalContext ctx = BuildEvalContext(world, s, def, GetQueueCount(s), registry);
                RwActionEvaluator.EvaluateAutoTriggers(def, in ctx, _autoTriggerScratch);
                for (int f = 0; f < _autoTriggerScratch.Count; f++)
                {
                    ActionDef fa = _autoTriggerScratch[f];
                    if (underConstruct && !fa.IsHidden) continue;
                    TryExecuteAction(world, registry, new UnitHandle(s, store.Gen[s]), fa);
                    if ((store.Flags[s] & UnitFlags.Active) == 0) break;
                }
            }
        }
    }
}
