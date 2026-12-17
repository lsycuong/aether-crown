using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static partial class Phase3Tests
{
    private static void FindLandAndWaterCoords(RwTmxMap map, out float landX, out float landY, out float land2X, out float land2Y, out float waterX, out float waterY)
    {
        landX = 400f; landY = 400f;
        land2X = 600f; land2Y = 600f;
        waterX = 1000f; waterY = 1000f;
        bool foundLand = false, foundLand2 = false, foundWater = false;
        bool IsOpenLand(int cx, int cy)
        {
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    TileTerrainFlags tf = map.GetTerrainFlags(cx + dx, cy + dy);
                    if ((tf & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.ShallowWater)) != 0)
                        return false;
                    if (!map.IsPassable(cx + dx, cy + dy, MovementType.Land))
                        return false;
                }
            return true;
        }
        for (int ty = 20; ty < map.Height - 20 && (!foundLand || !foundLand2 || !foundWater); ty += 2)
        {
            for (int tx = 20; tx < map.Width - 20 && (!foundLand || !foundLand2 || !foundWater); tx += 2)
            {
                TileTerrainFlags tf = map.GetTerrainFlags(tx, ty);
                bool isWater = (tf & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.ShallowWater)) != 0;
                if (!foundLand && IsOpenLand(tx, ty))
                {
                    landX = (tx + 0.5f) * map.TileWidth;
                    landY = (ty + 0.5f) * map.TileHeight;
                    foundLand = true;
                }
                else if (foundLand && !foundLand2 && IsOpenLand(tx, ty))
                {
                    float cx = (tx + 0.5f) * map.TileWidth;
                    float cy = (ty + 0.5f) * map.TileHeight;
                    if (MathF.Abs(cx - landX) + MathF.Abs(cy - landY) > 200f)
                    {
                        land2X = cx;
                        land2Y = cy;
                        foundLand2 = true;
                    }
                }
                else if (!foundWater && isWater)
                {
                    waterX = (tx + 0.5f) * map.TileWidth;
                    waterY = (ty + 0.5f) * map.TileHeight;
                    foundWater = true;
                }
            }
        }
    }

    public static int Run()
    {
        Console.WriteLine("--- Phase 3 Tests: Solarian .ini Roster + void_leviathans + LogicBooleans + Actions/Attachments/Resources + .acpack ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var sw = Stopwatch.StartNew();
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true);
        sw.Stop();

        Console.WriteLine($"[INI_LOAD] solarian={reg.VanillaCount} (templates={reg.DontLoadTemplateCount}) mod={reg.ModCount} total={reg.AllUnits.Count} parseErrors={reg.ParseErrors.Count} missingImages={reg.MissingImages.Count} in {sw.ElapsedMilliseconds}ms");

        if (reg.ParseErrors.Count > 0)
        {
            foreach (string err in reg.ParseErrors.Take(20))
                Console.Error.WriteLine($"[INI_ERR] {err}");
            return 1;
        }
        if (reg.MissingImages.Count > 0)
        {
            foreach (string miss in reg.MissingImages.Take(25))
                Console.Error.WriteLine($"[INI_MISSING_IMG] {miss}");
            return 1;
        }
        if (reg.VanillaCount + reg.DontLoadTemplateCount != 31 || reg.ModCount != 5)
        {
            Console.Error.WriteLine($"[FAIL] Expected 31 Solarian/AetherCrown units + 5 void_leviathans, got {reg.VanillaCount}+{reg.DontLoadTemplateCount} and {reg.ModCount}");
            return 1;
        }

        // Register synthetic unit fixtures to test ConvertTo, Attachments, Nuke fireTurretXAtGround, and legacy action_1_*
        RwUnitDef nukeLauncherDef = reg.RegisterSyntheticUnit(
            "[core]\nname: syn_nuke_silo\ndisplayText: Nuke Launcher\nisBuilding: true\nprice: 15000\nmaxHp: 2500\nisLockedIfGameModeNoNuke: true\n[attack]\ncanAttack: false\n[turret_1]\nx: 0\ny: 0\ninvisible: true\ncanShoot: false\nprojectile: nuke\n[projectile_nuke]\ndirectDamage: 100\nareaDamage: 4000\nareaRadius: 220\nspeed: 0.8\nlife: 30s\nnukeWeapon: true\n[action_buildNuke]\ntext: Build Nuke\nprice: 4000\nbuildSpeed: 45s\naddResources: ammo=1\n[action_launchNuke]\ntext: Launch Nuke\nprice: 0\nbuildSpeed: 0.5s\nfireTurretXAtGround: 1\nisActive: self.ammo(greaterThan=0)\naddResources: ammo=-1\n[movement]\nmovementType: BUILDING");
        RwUnitDef flyingMech = reg.RegisterSyntheticUnit(
            "[core]\nname: syn_flying_mech\nmaxHp: 500\n[attack]\ncanAttack: false\n[action_1_fly]\ntext: Take Off\nconvertTo: syn_flying_mech_air\nbuildSpeed: 1s\n[movement]\nmovementType: LAND\nmoveSpeed: 1.0");
        reg.RegisterSyntheticUnit("[core]\nname: syn_flying_mech_air\nmaxHp: 500\n[movement]\nmovementType: AIR\nmoveSpeed: 1.5\ntargetHeight: 25");

        // 1. All 5 Void Leviathans verification
        string[] voidNames = { "astralLeviathan", "abyssalKraken", "nebulaWeaver", "starlightManta", "voidStalker" };
        foreach (string vn in voidNames)
        {
            RwUnitDef? vDef = reg.GetUnit(vn);
            if (vDef == null || vDef.Turrets.Count == 0 || vDef.Projectiles.Count == 0)
            {
                Console.Error.WriteLine($"[FAIL] Void Leviathan unit missing or incomplete: {vn}");
                return 1;
            }
        }
        RwUnitDef lev = reg.GetUnit("astralLeviathan")!;
        if (lev.Core.MaxHp != 9500f || lev.Core.MaxShield != 5500f || lev.Movement.MovementType != MovementType.Hover ||
            !lev.TurretsByName.TryGetValue("arc2", out TurretDef? arc2) || arc2.LimitingRange != 250f)
        {
            Console.Error.WriteLine("[FAIL] astralLeviathan core/movement/turret verification failed");
            return 1;
        }

        // 2. Legacy action_1_* parsing + buildSpeed rate accuracy
        ActionDef? buildNukeAct = nukeLauncherDef.Actions.FirstOrDefault(a => a.Name.Equals("buildNuke", StringComparison.OrdinalIgnoreCase));
        if (buildNukeAct == null || buildNukeAct.BuildSpeedSeconds < 40f || buildNukeAct.AddResources.Ammo != 1)
        {
            Console.Error.WriteLine($"[FAIL] syn_nuke_silo buildNuke speed/ammo mismatch: sec={buildNukeAct?.BuildSpeedSeconds}");
            return 1;
        }
        if (!flyingMech.Actions.Any(a => !string.IsNullOrEmpty(a.ConvertTo)))
        {
            Console.Error.WriteLine("[FAIL] Legacy [core] action_1_* parsing failed on syn_flying_mech");
            return 1;
        }

        // 3. LogicBoolean expressions (select, math, resource.*, flags, attached/team counts)
        LogicBoolean? exprSpeed = LogicBoolean.TryParse("0.4 + select(self.numberOfAttachedUnits(withTag='modularSpider_speedSlot')>0, 0.3, 0.2)");
        var speedTestCtx0 = new LogicEvalContext { CountAttachedUnits = (_, _) => 0 };
        var speedTestCtx1 = new LogicEvalContext { CountAttachedUnits = (wt, _) => wt == "modularSpider_speedSlot" ? 1 : 0 };
        if (exprSpeed == null ||
            Math.Abs(exprSpeed.EvaluateNumber(in speedTestCtx0) - 0.6) > 1e-4 ||
            Math.Abs(exprSpeed.EvaluateNumber(in speedTestCtx1) - 0.7) > 1e-4)
        {
            Console.Error.WriteLine("[FAIL] LogicBoolean arithmetic/select evaluation failed");
            return 1;
        }

        // 4. Simulation integration tests (amphibiousJet, nautilus, modularSpider, nukeLauncherC, Void Leviathans)
        RwTmxMap testMap = TestCompatMap.Create20TeamMap();
        FindLandAndWaterCoords(testMap, out float landX, out float landY, out float land2X, out float land2Y, out float waterX, out float waterY);
        using var sim = new SimWorld();
        sim.Initialize(testMap, reg, startingCredits: 100000.0, maxScorchMarks: 10);

        // 4a. Synthetic amphibiousJet dive & surface lifecycle
        RwUnitDef ampJet = reg.RegisterSyntheticUnit(
            "[core]\nname: c_amphibiousJet\nmaxHp: 400\n[action_dive]\ntext: Dive\nbuildSpeed: 1.5s\nisActive: self.isOverWater()\nwhenBuilding_cannotMove: true\nwhenBuilding_temporarilyConvertTo: c_amphibiousJet_transition\nconvertTo: c_amphibiousJet_underwater\n[movement]\nmovementType: AIR\nmoveSpeed: 1.6\ntargetHeight: 25");
        reg.RegisterSyntheticUnit("[core]\nname: c_amphibiousJet_transition\nmaxHp: 400\ncannotMove: true\n[movement]\nmovementType: WATER\nmoveSpeed: 0");
        reg.RegisterSyntheticUnit("[core]\nname: c_amphibiousJet_underwater\nmaxHp: 400\n[action_fly]\ntext: Surface\nbuildSpeed: 1.5s\nconvertTo: c_amphibiousJet\n[movement]\nmovementType: WATER\nmoveSpeed: 1.1\ntargetHeight: -10");

        ActionDef diveAct = ampJet.Actions.First(a => a.Name == "dive");
        if (Math.Abs(diveAct.BuildSpeedSeconds - 1.5f) > 0.05f)
        {
            Console.Error.WriteLine($"[FAIL] amphibiousJet dive BuildSpeedSeconds expected 1.5s, got {diveAct.BuildSpeedSeconds}");
            return 1;
        }

        // Spawn over land: dive must be blocked by isOverWater()
        UnitHandle jetH = sim.Economy.SpawnFromDef(sim, ampJet, landX, landY, 0, builtInstant: true);
        if (sim.Economy.TryExecuteAction(sim, reg, jetH, diveAct))
        {
            Console.Error.WriteLine("[FAIL] amphibiousJet should not dive over land");
            return 1;
        }

        // Move jet over water, damage it to 50% HP, rotate it, and dive
        sim.Store.PosX[jetH.Index] = waterX;
        sim.Store.PosY[jetH.Index] = waterY;
        sim.Store.Hp[jetH.Index] = ampJet.Core.MaxHp * 0.5f;
        sim.Store.Heading[jetH.Index] = 1.25f;
        if (!sim.Economy.TryExecuteAction(sim, reg, jetH, diveAct))
        {
            Console.Error.WriteLine("[FAIL] amphibiousJet failed to start dive over water");
            return 1;
        }
        // During transition (whenBuilding_temporarilyConvertTo + cannotMove):
        RwUnitDef? midDef = reg.GetUnitById(sim.Store.TypeId[jetH.Index]);
        if (midDef?.Core.Name != "c_amphibiousJet_transition" || (sim.Store.Flags[jetH.Index] & UnitFlags.CannotMove) == 0)
        {
            Console.Error.WriteLine($"[FAIL] Expected c_amphibiousJet_transition + CannotMove during dive, got {midDef?.Core.Name}");
            return 1;
        }
        for (int t = 0; t < 110; t++) sim.Step(1f / 60f);
        RwUnitDef? uwDef = reg.GetUnitById(sim.Store.TypeId[jetH.Index]);
        if (uwDef?.Core.Name != "c_amphibiousJet_underwater" ||
            sim.Store.MoveType[jetH.Index] != MovementType.Water ||
            (sim.Store.Flags[jetH.Index] & UnitFlags.Air) != 0 ||
            MathF.Abs(sim.Store.Hp[jetH.Index] - uwDef.Core.MaxHp * 0.5f) > 5f ||
            MathF.Abs(sim.Store.Heading[jetH.Index] - 1.25f) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] amphibiousJet dive completion mismatch: type={uwDef?.Core.Name} move={sim.Store.MoveType[jetH.Index]} hp={sim.Store.Hp[jetH.Index]}");
            return 1;
        }

        // Surface back to air
        ActionDef flyAct = uwDef.Actions.First(a => a.Name == "fly");
        if (!sim.Economy.TryExecuteAction(sim, reg, jetH, flyAct))
        {
            Console.Error.WriteLine("[FAIL] amphibiousJet_underwater failed to surface");
            return 1;
        }
        for (int t = 0; t < 110; t++) sim.Step(1f / 60f);
        if (reg.GetUnitById(sim.Store.TypeId[jetH.Index])?.Core.Name != "c_amphibiousJet" ||
            (sim.Store.Flags[jetH.Index] & UnitFlags.Air) == 0)
        {
            Console.Error.WriteLine("[FAIL] amphibiousJet failed to surface back to c_amphibiousJet");
            return 1;
        }

        // 4b. Synthetic nautilus autoTrigger over land -> nautilusSubmarineLand
        RwUnitDef nautilusDef = reg.RegisterSyntheticUnit(
            "[core]\nname: nautilusSubmarine\nmaxHp: 900\n[hiddenAction_autoSurface]\nautoTrigger: not self.isOverWater()\nconvertTo: nautilusSubmarineLand\n[movement]\nmovementType: OVER_CLIFF_WATER\nmoveSpeed: 1.0");
        reg.RegisterSyntheticUnit("[core]\nname: nautilusSubmarineLand\nmaxHp: 900\n[movement]\nmovementType: OVER_CLIFF_WATER\nmoveSpeed: 0.8");
        UnitHandle nautH = sim.Economy.SpawnFromDef(sim, nautilusDef, landX, landY, 0, builtInstant: true);
        for (int t = 0; t < 20; t++) sim.Step(1f / 60f);
        if (reg.GetUnitById(sim.Store.TypeId[nautH.Index])?.Core.Name != "nautilusSubmarineLand")
        {
            Console.Error.WriteLine($"[FAIL] nautilusSubmarine autoTrigger on land mismatch: {reg.GetUnitById(sim.Store.TypeId[nautH.Index])?.Core.Name}");
            return 1;
        }

        // 4c. Synthetic Modular Spider: 6 slots, resources, selectSlot UI exposure, gun + speed + blink
        reg.RegisterSyntheticUnit("[core]\nname: modularSpider_emptySlot\ndisplayText: Empty\nmaxHp: 100\nshowOnMinimap: false\nisAttachedToParent: true\n[resource_slotid]\nhidden: true\n[action_buildGun]\ntext: Gun\nprice: 100\nbuildSpeed: 1s\nconvertTo: modularSpider_gunturret\n[action_buildSpeed]\ntext: Speed\nprice: 100\nbuildSpeed: 1s\nconvertTo: modularSpider_speed\n[action_buildBlink]\ntext: Blink\nprice: 100\nbuildSpeed: 1s\nconvertTo: modularSpider_blink\n[movement]\nmovementType: LAND\nmoveSpeed: 0");
        reg.RegisterSyntheticUnit("[core]\nname: modularSpider_gunturret\ndisplayText: Gun T1\ntags: modularSpider_gun\nmaxHp: 200\n[hiddenAction_sync]\nautoTriggerOnEvent: completeAndActive\nbuildSpeed: 0s\nsendMessageTo: parent\nsendMessageWithTags: spd\n[movement]\nmovementType: LAND\nmoveSpeed: 0");
        reg.RegisterSyntheticUnit("[core]\nname: modularSpider_speed\ndisplayText: Speed\ntags: modularSpider_speedSlot\nmaxHp: 200\n[hiddenAction_sync]\nautoTriggerOnEvent: completeAndActive\nbuildSpeed: 0s\nsendMessageTo: parent\nsendMessageWithTags: spd\n[movement]\nmovementType: LAND\nmoveSpeed: 0");
        reg.RegisterSyntheticUnit("[core]\nname: modularSpider_blink\ndisplayText: Blink\nmaxHp: 200\n[action_blink]\ntext: Blink\nbuildSpeed: 0.01s\nsendMessageTo: parent\nsendMessageWithTags: blink\n[movement]\nmovementType: LAND\nmoveSpeed: 0");
        RwUnitDef spiderDef = reg.RegisterSyntheticUnit(
            "[core]\nname: modularSpider\nmaxHp: 4500\n[turret_blink]\nx:0\ny:0\ninvisible:true\ncanShoot:false\n[projectile_blinkProj]\nteleportSource: true\ndirectDamage: 0\nexplodeEffect: CUSTOM:blinkFlash\n[effect_blinkFlash]\nlife: 0.4s\nscaleFrom: 3.8\nscaleTo: 1.0\n[attachment_1]\nx: -10\ny: 10\nonCreateSpawnUnitOf: modularSpider_emptySlot(addResources=slotid:1)\nshowAllActionsFrom: self.hasFlag(id=1)\n[attachment_2]\nx: 10\ny: 10\nonCreateSpawnUnitOf: modularSpider_emptySlot(addResources=slotid:2)\n[attachment_3]\nx: -10\ny: -10\nonCreateSpawnUnitOf: modularSpider_emptySlot(addResources=slotid:3)\n[attachment_4]\nx: 10\ny: -10\nonCreateSpawnUnitOf: modularSpider_emptySlot(addResources=slotid:4)\n[attachment_5]\nx: 0\ny: 14\nonCreateSpawnUnitOf: modularSpider_emptySlot(addResources=slotid:5)\n[attachment_6]\nx: 0\ny: -14\nonCreateSpawnUnitOf: modularSpider_emptySlot(addResources=slotid:6)\n[action_selectSlot1]\ntext: Slot 1\nbuildSpeed: 0s\naddResources: setFlag=1\n[hiddenAction_blink]\ntags: blink\nautoTriggerOnEvent: newMessage\nbuildSpeed: 3.5s\nfireTurretXAtGround: blink\nfireTurretXAtGround_withProjectile: blinkProj\n[hiddenAction_spd]\ntags: spd\nautoTriggerOnEvent: completeAndActive, newMessage\nbuildSpeed: 0s\nsetUnitStats: moveSpeed=0.6 + select(self.numberOfAttachedUnits(withTag='modularSpider_speedSlot')>0, 0.3, 0.0) - select(self.numberOfAttachedUnits(withTag='modularSpider_gun')>0, 0.2, 0.0)\n[movement]\nmovementType: OVER_CLIFF\nmoveSpeed: 0.6");
        UnitHandle spiderH = sim.Economy.SpawnFromDef(sim, spiderDef, landX, landY, 0, builtInstant: true);
        var slots = sim.Economy.GetAttachments(spiderH.Index);
        if (slots.Count != 6 || MathF.Abs(sim.Store.MaxSpeed[spiderH.Index] - 36f) > 0.5f)
        {
            Console.Error.WriteLine($"[FAIL] modularSpider expected 6 slots and initial speed 36 (0.6*60), got slots={slots.Count} speed={sim.Store.MaxSpeed[spiderH.Index]}");
            return 1;
        }

        // Slot 1 custom resource `slotid` == 1
        UnitHandle slot1 = slots[0].Child;
        UnitHandle slot2 = slots[1].Child;
        UnitHandle slot3 = slots[2].Child;
        if (MathF.Abs(sim.Economy.GetCustomResource(slot1.Index, "slotid") - 1f) > 0.01f)
        {
            Console.Error.WriteLine("[FAIL] modularSpider slot1 resource.slotid != 1");
            return 1;
        }

        // Select slot 1 -> flag 1 set -> showAllActionsFrom exposes emptySlot actions
        ActionDef selSlot1 = spiderDef.Actions.First(a => a.Name == "selectSlot1");
        sim.Economy.TryExecuteAction(sim, reg, spiderH, selSlot1);
        var uiActions = sim.Economy.GetVisibleUiActions(sim, reg, spiderH.Index);
        if (!uiActions.Any(x => x.OwnerSlot == slot1.Index && x.Act.Name == "buildGun"))
        {
            Console.Error.WriteLine("[FAIL] showAllActionsFrom failed to expose slot1 buildGun action");
            return 1;
        }

        // Upgrade slot 1 -> gun turret (reduces speed bonus from 0.6 -> 0.4 once complete)
        RwUnitDef emptySlotDef = reg.GetUnit("modularSpider_emptySlot")!;
        ActionDef buildGun = emptySlotDef.Actions.First(a => a.Name == "buildGun");
        sim.Economy.TryExecuteAction(sim, reg, slot1, buildGun);
        sim.Economy.CompleteAllBuilds(sim, reg);
        for (int t = 0; t < 10; t++) sim.Step(1f / 60f);
        if (reg.GetUnitById(sim.Store.TypeId[slot1.Index])?.Core.Name != "modularSpider_gunturret" ||
            MathF.Abs(sim.Store.MaxSpeed[spiderH.Index] - 24f) > 0.5f)
        {
            Console.Error.WriteLine($"[FAIL] modularSpider gun attach/speed mismatch: slot={reg.GetUnitById(sim.Store.TypeId[slot1.Index])?.Core.Name} speed={sim.Store.MaxSpeed[spiderH.Index]}");
            return 1;
        }

        // Upgrade slot 2 -> speedIncomplete -> built -> speed -> boosts parent speed to 0.7 * 60 = 42
        ActionDef buildSpeed = emptySlotDef.Actions.First(a => a.Name == "buildSpeed");
        sim.Economy.TryExecuteAction(sim, reg, slot2, buildSpeed);
        sim.Economy.CompleteAllBuilds(sim, reg);
        for (int t = 0; t < 15; t++) sim.Step(1f / 60f);
        if (reg.GetUnitById(sim.Store.TypeId[slot2.Index])?.Core.Name != "modularSpider_speed" ||
            MathF.Abs(sim.Store.MaxSpeed[spiderH.Index] - 42f) > 0.5f)
        {
            Console.Error.WriteLine($"[FAIL] modularSpider speed slot mismatch: slot={reg.GetUnitById(sim.Store.TypeId[slot2.Index])?.Core.Name} speed={sim.Store.MaxSpeed[spiderH.Index]}");
            return 1;
        }

        // Upgrade slot 3 -> blink & teleport parent to (land2X, land2Y)
        ActionDef buildBlink = emptySlotDef.Actions.First(a => a.Name == "buildBlink");
        sim.Economy.TryExecuteAction(sim, reg, slot3, buildBlink);
        sim.Economy.CompleteAllBuilds(sim, reg);
        for (int t = 0; t < 10; t++) sim.Step(1f / 60f);
        RwUnitDef blinkDef = reg.GetUnitById(sim.Store.TypeId[slot3.Index])!;
        ActionDef blinkAct = blinkDef.Actions.First(a => a.Name == "blink");
        float beforeBx = sim.Store.PosX[spiderH.Index], beforeBy = sim.Store.PosY[spiderH.Index];
        if (!sim.Economy.TryExecuteAction(sim, reg, slot3, blinkAct, land2X, land2Y))
        {
            Console.Error.WriteLine("[FAIL] modularSpider blink slot failed to send blink action");
            return 1;
        }
        int qAfterSend = sim.Economy.GetActionQueueCount(spiderH.Index, "blink");
        // Step past 3.5s blink charge
        for (int t = 0; t < 230 && sim.Combat.Projectiles.ActiveCount == 0; t++) sim.Step(1f / 60f);
        if (MathF.Abs(sim.Store.PosX[spiderH.Index] - land2X) > 25f || MathF.Abs(sim.Store.PosY[spiderH.Index] - land2Y) > 25f)
        {
            Console.Error.WriteLine($"[FAIL] modularSpider blink teleport failed: before=({beforeBx:0.#},{beforeBy:0.#}) after=({sim.Store.PosX[spiderH.Index]:0.#},{sim.Store.PosY[spiderH.Index]:0.#}) target=({land2X:0.#},{land2Y:0.#}) qBlink={qAfterSend}");
            return 1;
        }

        // 4d. Nuke Launcher build + launch via fireTurretXAtGround
        UnitHandle siloH = sim.Economy.SpawnFromDef(sim, nukeLauncherDef!, landX + 40f, landY, 0, builtInstant: true);
        ActionDef launchNukeAct = nukeLauncherDef!.Actions.First(a => a.Name.Equals("launchNuke", StringComparison.OrdinalIgnoreCase));
        if (!sim.Economy.TryExecuteAction(sim, reg, siloH, buildNukeAct!))
        {
            Console.Error.WriteLine("[FAIL] nukeLauncherC failed to start building nuke ammo");
            return 1;
        }
        sim.Economy.CompleteAllBuilds(sim, reg);
        sim.Step(1f / 60f);
        if (sim.Store.Ammo[siloH.Index] != 1)
        {
            Console.Error.WriteLine($"[FAIL] Expected nuke silo ammo=1 after buildNuke complete, got {sim.Store.Ammo[siloH.Index]}");
            return 1;
        }
        if (!sim.Economy.TryExecuteAction(sim, reg, siloH, launchNukeAct, waterX, waterY))
        {
            Console.Error.WriteLine("[FAIL] nukeLauncherC failed to queue launchNuke");
            return 1;
        }
        for (int t = 0; t < 230 && sim.Combat.Projectiles.ActiveCount == 0; t++) sim.Step(1f / 60f);
        if (sim.Store.Ammo[siloH.Index] != 0 || sim.Combat.Projectiles.ActiveCount == 0)
        {
            Console.Error.WriteLine($"[FAIL] nukeLauncherC failed to spawn Nuke projectile: ammo={sim.Store.Ammo[siloH.Index]} proj={sim.Combat.Projectiles.ActiveCount}");
            return 1;
        }

        // Verify Void Leviathans spawn cleanly in SimWorld without errors
        foreach (string vn in voidNames)
        {
            UnitHandle vh = sim.Economy.SpawnFromDef(sim, reg.GetUnit(vn)!, landX, landY + 80f, 1, builtInstant: true);
            if (!sim.Store.IsAlive(vh))
            {
                Console.Error.WriteLine($"[FAIL] Failed to spawn Void Leviathan unit {vn}");
                return 1;
            }
        }
        sim.Step(1f / 60f);

        // 4e. VariableScope (Unit Memory 1.15), [global_resource_*], units/g/* buffs/cooldowns, [effect_*], events & keepCurrentTags
        if (RunParityChecks(sim, reg, landX, landY) != 0)
            return 1;

        // 5. Encrypted .acpack roundtrip check
        string tempPack = Path.Combine(Path.GetTempPath(), $"rwclone_test_{Guid.NewGuid():N}.acpack");
        try
        {
            var packSw = Stopwatch.StartNew();
            AcPackReader.PackDirectory(gameDataRoot, tempPack);
            using var packVfs = RwAssetVfs.OpenFromPack(tempPack);
            var packReg = new RwUnitRegistry(packVfs);
            packReg.LoadAll(includeVoidLeviathans: true);
            packSw.Stop();

            if (packReg.VanillaCount != 31 || packReg.ModCount != 5 || packReg.ParseErrors.Count != 0 || packReg.MissingImages.Count != 0)
            {
                Console.Error.WriteLine($"[FAIL] Encrypted .acpack roundtrip validation failed (vanilla={packReg.VanillaCount}, mod={packReg.ModCount}, errs={packReg.ParseErrors.Count}, miss={packReg.MissingImages.Count})");
                return 1;
            }

            Console.WriteLine($"[PASS] Encrypted .acpack roundtrip OK: {new FileInfo(tempPack).Length / 1024} KB, units={packReg.AllUnits.Count}, time={packSw.ElapsedMilliseconds}ms");
        }
        finally
        {
            if (File.Exists(tempPack)) File.Delete(tempPack);
        }

        Console.WriteLine("[PASS] Phase 3 verification passed (31 Solarian + 5 void_leviathans + LogicBoolean + CustomResources + Actions/Attachments/ConvertTo/Blink/Nuke + .acpack).");
        return 0;
    }
}
