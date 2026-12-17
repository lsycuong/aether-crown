using System;
using System.Collections.Generic;
using System.Linq;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static partial class Phase3Tests
{
    private static int RunParityChecks(SimWorld sim, RwUnitRegistry reg, float landX, float landY)
    {
        // 1. Verify [effect_*] spawned from modularSpider blink (`explodeEffect: CUSTOM:blinkFlash,CUSTOM:blinkGlow,...`)
        if (!sim.Combat.RecentCustomEffects.Any(e => e.EffectName.Equals("blinkFlash", StringComparison.OrdinalIgnoreCase) &&
                                                     MathF.Abs(e.ScaleFrom - 3.8f) < 0.05f &&
                                                     MathF.Abs(e.ScaleTo - 1.0f) < 0.05f))
        {
            Console.Error.WriteLine($"[FAIL] Expected CUSTOM:blinkFlash particle in RecentCustomEffects (count={sim.Combat.RecentCustomEffects.Count})");
            return 1;
        }

        // Build a synthetic INI-like custom unit def testing VariableScope, global_resource_*, units/g/*, [effect_*], TeamChanged & convertTo_keepCurrentTags
        var synthetic = new RwUnitDef { RuntimeTypeId = 1900 };
        synthetic.Core.Name = "test_parity_unit";
        synthetic.Core.MaxHp = 5000f;
        synthetic.Core.Tags.Add("baseTag");
        synthetic.Core.DefineUnitMemory = "number counter, boolean armed, string mode, unit buddy";
        synthetic.Movement.MovementType = MovementType.Land;
        synthetic.Movement.MoveSpeed = 1.0f;

        synthetic.CustomResources["voidCharge"] = new ResourceDef { Name = "voidCharge", IsGlobal = true, DisplayName = "Void Charge" };
        synthetic.CustomResources["localShard"] = new ResourceDef { Name = "localShard", IsGlobal = false, DisplayName = "Local Shard" };
        reg.GlobalResources["voidCharge"] = synthetic.CustomResources["voidCharge"];

        synthetic.Effects["sparkBurst"] = EffectDef.Parse("sparkBurst", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["life"] = "1.2s",
            ["scaleFrom"] = "0.5",
            ["scaleTo"] = "2.5",
            ["alpha"] = "0.8",
            ["attachedToUnit"] = "true",
            ["drawUnderUnits"] = "true",
            ["xSpeedRelative"] = "1.5",
            ["ySpeedRelative"] = "-0.5",
            ["physics"] = "true",
            ["physicsGravity"] = "1.2",
            ["createWhenZoomedOut"] = "false",
            ["color"] = "#FF3366FF"
        });

        ActionDef memAct = ActionDef.Parse("stepMemory", false, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["buildSpeed"] = "0s",
            ["setUnitMemory"] = "counter = self.readUnitMemory(name='counter', type='number') + 2, armed = true, mode = 'siege', buddy = self",
            ["spawnEffects"] = "CUSTOM:sparkBurst*2"
        });
        ActionDef addGlobalAct = ActionDef.Parse("gainResources", false, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["buildSpeed"] = "0s",
            ["addResources"] = "voidCharge=5, localShard=3"
        });
        ActionDef spendGlobalAct = ActionDef.Parse("spendGlobal", false, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["buildSpeed"] = "0s",
            ["price"] = "voidCharge=2",
            ["tags"] = "skillGroup",
            ["addActionCooldownTime"] = "2s",
            ["addActionCooldownApplyToTag"] = "skillGroup"
        });
        ActionDef sharedTagAct = ActionDef.Parse("otherSkill", false, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["buildSpeed"] = "0s",
            ["tags"] = "skillGroup",
            ["temporarilyAddTags"] = "overclocked",
            ["temporarilyAddTags_duration"] = "0.5s"
        });
        ActionDef clearCdAct = ActionDef.Parse("resetCd", false, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["buildSpeed"] = "0s",
            ["clearAllActionCooldowns"] = "true"
        });
        ActionDef onTeamChangedAct = ActionDef.Parse("onTeamSwap", true, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["autoTriggerOnEvent"] = "teamChanged",
            ["setUnitMemory"] = "mode = 'converted'"
        });

        var convertedDef = new RwUnitDef { RuntimeTypeId = 1901 };
        convertedDef.Core.Name = "test_parity_unit_mk2";
        convertedDef.Core.MaxHp = 600f;
        convertedDef.Core.Tags.Add("mk2Tag");
        convertedDef.Movement.MovementType = MovementType.Land;
        convertedDef.Movement.MoveSpeed = 1.0f;

        ActionDef convertKeepAct = ActionDef.Parse("morphKeep", false, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["buildSpeed"] = "0s",
            ["convertTo"] = "test_parity_unit_mk2",
            ["convertTo_keepCurrentTags"] = "true"
        });

        synthetic.Actions.AddRange(new[] { memAct, addGlobalAct, spendGlobalAct, sharedTagAct, clearCdAct, onTeamChangedAct, convertKeepAct });
        reg.RegisterDynamicDef(synthetic);
        reg.RegisterDynamicDef(convertedDef);

        UnitHandle uA = sim.Economy.SpawnFromDef(sim, synthetic, landX, landY + 20f, teamId: 0, builtInstant: true);
        UnitHandle uB = sim.Economy.SpawnFromDef(sim, synthetic, landX + 40f, landY + 20f, teamId: 0, builtInstant: true);
        UnitHandle uEnemy = sim.Economy.SpawnFromDef(sim, synthetic, landX + 80f, landY + 20f, teamId: 1, builtInstant: true);

        // 2. VariableScope unit memory + [effect_*] spawn check
        int beforeFxCount = sim.Combat.RecentCustomEffects.Count;
        if (!sim.Economy.TryExecuteAction(sim, reg, uA, memAct))
        {
            Console.Error.WriteLine("[FAIL] VariableScope stepMemory action failed");
            return 1;
        }
        LogicEvalContext ctxA = EconomyAndBuildSystem.BuildEvalContext(sim, uA.Index, synthetic, 0, reg);
        LogicBoolean lbNum = LogicBoolean.TryParse("self.readUnitMemory(name='counter', type='number') == 2")!;
        LogicBoolean lbBool = LogicBoolean.TryParse("self.readUnitMemory(name='armed', type='boolean')")!;
        LogicBoolean lbStr = LogicBoolean.TryParse("self.readUnitMemory(name='mode', type='string') == 'siege'")!;
        LogicBoolean lbUnit = LogicBoolean.TryParse("self.readUnitMemory(name='buddy', type='unit').hp > 100")!;
        LogicBoolean lbDef = LogicBoolean.TryParse("self.readUnitMemory(name='missingVar', type='number', default=7) == 7")!;
        if (!lbNum.Evaluate(in ctxA) || !lbBool.Evaluate(in ctxA) || !lbStr.Evaluate(in ctxA) || !lbUnit.Evaluate(in ctxA) || !lbDef.Evaluate(in ctxA))
        {
            Console.Error.WriteLine("[FAIL] VariableScope readUnitMemory evaluation mismatch");
            return 1;
        }
        var spawnedSparks = sim.Combat.RecentCustomEffects.Skip(beforeFxCount).Where(e => e.EffectName == "sparkBurst").ToList();
        if (spawnedSparks.Count != 2 || !spawnedSparks[0].AttachedToUnit || !spawnedSparks[0].DrawUnderUnits ||
            !spawnedSparks[0].Physics || spawnedSparks[0].CreateWhenZoomedOut || MathF.Abs(spawnedSparks[0].Alpha - 0.8f) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] Custom [effect_*] sparkBurst properties mismatch (count={spawnedSparks.Count})");
            return 1;
        }

        // 3. [global_resource_*] shared across uA & uB on team 0, isolated from team 1, while [resource_*] stays local to uA
        sim.Economy.TryExecuteAction(sim, reg, uA, addGlobalAct);
        LogicEvalContext ctxB = EconomyAndBuildSystem.BuildEvalContext(sim, uB.Index, synthetic, 0, reg);
        LogicEvalContext ctxE = EconomyAndBuildSystem.BuildEvalContext(sim, uEnemy.Index, synthetic, 0, reg);
        LogicBoolean checkGlobal5 = LogicBoolean.TryParse("self.resource.voidCharge == 5 and self.globalResource.voidCharge == 5")!;
        LogicBoolean checkLocal0 = LogicBoolean.TryParse("self.resource.localShard == 0")!;
        if (!checkGlobal5.Evaluate(in ctxB) || !checkLocal0.Evaluate(in ctxB) ||
            LogicBoolean.TryParse("self.globalResource.voidCharge == 0")!.Evaluate(in ctxE) == false)
        {
            Console.Error.WriteLine("[FAIL] global_resource_* team sharing or local resource isolation failed");
            return 1;
        }

        // uB spends 2 voidCharge -> team 0 drops to 3 for both uA and uB, and tag cooldown blocks sharedTagAct
        if (!sim.Economy.TryExecuteAction(sim, reg, uB, spendGlobalAct) ||
            MathF.Abs(sim.Economy.GetTeam(0).GetGlobalResource("voidCharge") - 3f) > 0.01f)
        {
            Console.Error.WriteLine("[FAIL] global_resource_* spend by teammate failed");
            return 1;
        }
        if (sim.Economy.TryExecuteAction(sim, reg, uB, sharedTagAct))
        {
            Console.Error.WriteLine("[FAIL] units/g/e tag-scoped SpecialActionBlock failed to block sharedTagAct");
            return 1;
        }

        // clearAllActionCooldowns unblocks sharedTagAct immediately; timed tag expires after 0.6s
        sim.Economy.TryExecuteAction(sim, reg, uB, clearCdAct);
        if (!sim.Economy.TryExecuteAction(sim, reg, uB, sharedTagAct) || !sim.Economy.UnitHasTag(uB.Index, synthetic, "overclocked"))
        {
            Console.Error.WriteLine("[FAIL] clearAllActionCooldowns or temporarilyAddTags_duration failed");
            return 1;
        }
        float baseSpeedB = sim.Store.MaxSpeed[uB.Index];
        sim.Economy.ApplyMovementSpeedBuff(sim, uB.Index, 1.5f, 0.5f);
        if (MathF.Abs(sim.Store.MaxSpeed[uB.Index] - baseSpeedB * 1.5f) > 0.5f)
        {
            Console.Error.WriteLine("[FAIL] units/g/d MovementSpeedBuff did not scale speed");
            return 1;
        }
        for (int t = 0; t < 40; t++) sim.Step(1f / 60f); // ~0.66s
        if (sim.Economy.UnitHasTag(uB.Index, synthetic, "overclocked") ||
            MathF.Abs(sim.Store.MaxSpeed[uB.Index] - baseSpeedB) > 0.5f)
        {
            Console.Error.WriteLine("[FAIL] units/g/* timed tag or MovementSpeedBuff failed to expire cleanly");
            return 1;
        }

        // 4. TeamChanged event + convertTo_keepCurrentTags
        sim.Economy.ChangeUnitTeam(sim, reg, uA, newTeamId: 2);
        if (sim.Economy.ReadUnitMemory(uA.Index, synthetic, "mode").AsString() != "converted")
        {
            Console.Error.WriteLine("[FAIL] autoTriggerOnEvent: teamChanged failed to trigger setUnitMemory");
            return 1;
        }
        sim.Economy.ApplyTimedTag(sim, uA.Index, synthetic, "persistentTag", isRemoval: false, 5f);
        sim.Economy.TryExecuteAction(sim, reg, uA, convertKeepAct);
        if (!sim.Economy.UnitHasTag(uA.Index, convertedDef, "persistentTag"))
        {
            Console.Error.WriteLine("[FAIL] convertTo_keepCurrentTags: true did not preserve active tags");
            return 1;
        }

        // 5. Level-2 Cross-layer wiring: NewWaypointGivenByPlayer, RedirectDamageToParentShieldOnly, DisableDeathOnZeroHp, TookDamage, KilledAnyUnit, AttachmentRemoved
        var crossDef = new RwUnitDef { RuntimeTypeId = 1902 };
        crossDef.Core.Name = "test_cross_unit";
        crossDef.Core.MaxHp = 100f;
        crossDef.Core.MaxShield = 200f;
        crossDef.Core.DisableDeathOnZeroHp = true;
        crossDef.Core.DefineUnitMemory = "number wpCount, number dmgCount, number killCount, number attRemoved";
        crossDef.Movement.MovementType = MovementType.Land;
        crossDef.Movement.MoveSpeed = 1.0f;
        crossDef.Attachments.Add(new AttachmentDef
        {
            Name = "slotA",
            OnCreateSpawnUnitOf = "test_parity_unit_mk2",
            RedirectDamageToParent = true,
            RedirectDamageToParentShieldOnly = true
        });
        crossDef.Actions.Add(ActionDef.Parse("onWp", true, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["autoTriggerOnEvent"] = "newWaypointGivenByPlayer",
            ["setUnitMemory"] = "wpCount = self.readUnitMemory(name='wpCount', type='number') + 1"
        }));
        crossDef.Actions.Add(ActionDef.Parse("onDmg", true, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["autoTriggerOnEvent"] = "tookDamage",
            ["setUnitMemory"] = "dmgCount = self.readUnitMemory(name='dmgCount', type='number') + 1"
        }));
        crossDef.Actions.Add(ActionDef.Parse("onKill", true, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["autoTriggerOnEvent"] = "killedAnyUnit",
            ["setUnitMemory"] = "killCount = self.readUnitMemory(name='killCount', type='number') + 1"
        }));
        crossDef.Actions.Add(ActionDef.Parse("onAttRem", true, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["autoTriggerOnEvent"] = "attachmentRemoved",
            ["setUnitMemory"] = "attRemoved = self.readUnitMemory(name='attRemoved', type='number') + 1"
        }));
        reg.RegisterDynamicDef(crossDef);

        UnitHandle uCross = sim.Economy.SpawnFromDef(sim, crossDef, landX + 120f, landY + 20f, teamId: 0, builtInstant: true);
        UnitHandle uFragile = sim.Economy.SpawnFromDef(sim, convertedDef, landX + 150f, landY + 20f, teamId: 1, builtInstant: true);
        sim.Store.Hp[uFragile.Index] = 20f;

        // 5a. NewWaypointGivenByPlayer on selected order
        for (int i = 0; i < sim.Store.ActiveCount; i++) sim.Store.Flags[sim.Store.ActiveIndices[i]] &= ~UnitFlags.Selected;
        sim.Store.Flags[uCross.Index] |= UnitFlags.Selected;
        sim.IssueMoveOrderSelected(landX + 160f, landY + 40f);
        if (sim.Economy.ReadUnitMemory(uCross.Index, crossDef, "wpCount").AsNumber() < 1f)
        {
            Console.Error.WriteLine("[FAIL] newWaypointGivenByPlayer did not trigger on IssueMoveOrderSelected");
            return 1;
        }

        // 5b. RedirectDamageToParentShieldOnly: damaging attached child drains parent shield instead of child HP
        var crossAtts = sim.Economy.GetAttachments(uCross.Index);
        if (crossAtts.Count != 1)
        {
            Console.Error.WriteLine("[FAIL] crossDef did not spawn 1 attachment");
            return 1;
        }
        UnitHandle childH = crossAtts[0].Child;
        float parentShieldBefore = sim.Store.Shield[uCross.Index];
        float childHpBefore = sim.Store.Hp[childH.Index];
        sim.Combat.ApplySingleHitForTest(sim, reg, childH.Index, 80f, 1f, 1f, attackerTeam: 1, attackerSlot: uEnemy.Index);
        if (MathF.Abs((parentShieldBefore - sim.Store.Shield[uCross.Index]) - 80f) > 1f || MathF.Abs(sim.Store.Hp[childH.Index] - childHpBefore) > 1f)
        {
            Console.Error.WriteLine($"[FAIL] redirectDamageToParent_shieldOnly mismatch (parentShield={sim.Store.Shield[uCross.Index]}/{parentShieldBefore}, childHp={sim.Store.Hp[childH.Index]}/{childHpBefore})");
            return 1;
        }

        // 5c. DisableDeathOnZeroHp + TookDamage: lethal hit leaves uCross alive at 1 HP and fires tookDamage
        sim.Store.Shield[uCross.Index] = 0f;
        sim.Combat.ApplySingleHitForTest(sim, reg, uCross.Index, 500f, 1f, 1f, attackerTeam: 1, attackerSlot: uEnemy.Index);
        if (!sim.Store.IsAlive(uCross) || sim.Store.Hp[uCross.Index] < 0.9f ||
            sim.Economy.ReadUnitMemory(uCross.Index, crossDef, "dmgCount").AsNumber() < 1f)
        {
            Console.Error.WriteLine("[FAIL] disableDeathOnZeroHp or tookDamage event failed");
            return 1;
        }

        // 5d. KilledAnyUnit on attacker + AttachmentRemoved when child is removed
        sim.Combat.ApplySingleHitForTest(sim, reg, uFragile.Index, 100f, 1f, 1f, attackerTeam: 0, attackerSlot: uCross.Index);
        if (sim.Store.IsAlive(uFragile) || sim.Economy.ReadUnitMemory(uCross.Index, crossDef, "killCount").AsNumber() < 1f)
        {
            Console.Error.WriteLine("[FAIL] killedAnyUnit event did not trigger on attacker");
            return 1;
        }
        sim.Combat.ApplySingleHitForTest(sim, reg, childH.Index, 2000f, 1f, 1f, attackerTeam: 1, attackerSlot: uEnemy.Index);
        if (sim.Store.IsAlive(childH) || sim.Economy.ReadUnitMemory(uCross.Index, crossDef, "attRemoved").AsNumber() < 1f)
        {
            Console.Error.WriteLine("[FAIL] attachmentRemoved event did not trigger when attached child died");
            return 1;
        }

        // 5e. Localization + displayType:NONE HUD visibility for synthetic slots & nuke silo
        RwUnitDef? emptySlotDef = reg.GetUnit("modularSpider_emptySlot");
        RwUnitDef? gunSlotDef = reg.GetUnit("modularSpider_gunturret");
        RwUnitDef? nukeDef = reg.GetUnit("syn_nuke_silo");
        if (emptySlotDef == null || emptySlotDef.Core.DisplayText != "Empty" ||
            gunSlotDef == null || gunSlotDef.Core.DisplayText != "Gun T1" ||
            nukeDef == null || nukeDef.Core.DisplayText != "Nuke Launcher")
        {
            Console.Error.WriteLine($"[FAIL] Unit localization mismatch: empty={emptySlotDef?.Core.DisplayText} gun={gunSlotDef?.Core.DisplayText} nuke={nukeDef?.Core.DisplayText}");
            return 1;
        }
        UnitHandle silo = sim.Economy.SpawnFromDef(sim, nukeDef, landX + 20f, landY + 20f, teamId: 0, builtInstant: true);
        var siloActs = sim.Economy.GetVisibleUiActions(sim, reg, silo.Index);
        if (!siloActs.Any(a => a.Act.Name == "buildNuke" && a.Act.Text == "Build Nuke") ||
            !siloActs.Any(a => a.Act.Name == "launchNuke" && a.Act.Text == "Launch Nuke"))
        {
            Console.Error.WriteLine($"[FAIL] nukeLauncherC HUD actions missing buildNuke/launchNuke (count={siloActs.Count})");
            return 1;
        }

        Console.WriteLine("[PASS] Phase 3.2/3.3 Parity + Level-2 wiring verified: VariableScope, global_resource_*, units/g/*, [effect_*], waypoint/damage/kill/attachment events, redirectDamage, disableDeathOnZeroHp.");
        return 0;
    }
}
