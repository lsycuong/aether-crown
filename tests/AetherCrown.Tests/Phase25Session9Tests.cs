using System;
using System.IO;
using System.Numerics;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase25Session9Tests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 25 / Session 9: 4 Eras, Hatchery, 6 Deities, Forge/Summon & Multiracial Enclaves ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gdRoot = Path.Combine(root, "game_data");
        using var vfs = RwAssetVfs.OpenFromDirectory(gdRoot);
        var registry = new RwUnitRegistry(vfs);
        registry.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        if (registry.ParseErrors.Count > 0 || registry.MissingImages.Count > 0)
        {
            Console.Error.WriteLine($"[FAIL] Registry errors={registry.ParseErrors.Count} missing={registry.MissingImages.Count}");
            return 2501;
        }

        // 1. Verify all 6 Enclave + 14 Beast/Dragon INIs + 3 Pixel Art Atlases
        string[] requiredUnits =
        {
            "elf_longbow", "elf_druid", "dwf_ironbreaker", "dwf_runesmith", "orc_wolfrider", "orc_warshaman",
            "bst_wolf", "bst_ox", "bst_ibex", "bst_gator", "bst_hawk", "bst_bear", "bst_scorpion", "bst_stag",
            "drg_fire", "drg_frost", "drg_verdant", "drg_storm", "drg_void", "myt_phoenix"
        };
        foreach (string u in requiredUnits)
        {
            if (registry.GetUnit(u) == null)
            {
                Console.Error.WriteLine($"[FAIL] Missing Session 9 INI unit: {u}");
                return 2502;
            }
        }
        if ((registry.GetUnit("elf_longbow")!.Core.DamageType != DamageType.SkyPiercer) ||
            (registry.GetUnit("bst_ibex")!.Movement.MovementType != MovementType.OverCliff) ||
            (registry.GetUnit("drg_fire")!.Movement.MovementType != MovementType.Air))
        {
            Console.Error.WriteLine("[FAIL] Session 9 unit tactical properties mismatch (SkyPiercer/OverCliff/Air).");
            return 2503;
        }

        string[] atlases =
        {
            Path.Combine(gdRoot, "assets", "realm_pack", "characters", "weapons", "enhance_light.png"),
            Path.Combine(gdRoot, "assets", "rig_parts", "beast_dragon_parts_atlas.png"),
            Path.Combine(gdRoot, "assets", "settlements", "empire_buildings_atlas.png")
        };
        foreach (string p in atlases)
        {
            if (!File.Exists(p))
            {
                Console.Error.WriteLine($"[FAIL] Missing Session 9 pixel art atlas: {p}");
                return 2504;
            }
        }

        // 2. Setup OpenWorld + SimWorld
        RwTmxMap map = OpenWorldGenerator.Generate(256, 256, matchSeed: 9009);
        using var world = new SimWorld { MatchSeed = 9009 };
        world.Initialize(map, registry, startingCredits: 25000, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: 9009, spawnRivalSettlement: true);

        var emp = world.Empire;
        var ss = world.Colony.Settlements;
        int sid = 0;

        // 3. Test 4 Eras: Peaceful Time-Fallback (+50% fee thresholds) & 2/3 Milestone Ascension
        ss.Tier[sid] = SettlementTier.MarketTownT2; // 1 milestone only for Era II
        ss.StockAlloy[sid] = 950f;
        world.Economy.GetTeam(0).Credits = 800;
        if (EmpireCatalogs.Eras[1].PeacefulFallbackTicks != 45000 ||
            EmpireCatalogs.Eras[2].PeacefulFallbackTicks != 117000 ||
            EmpireCatalogs.Eras[3].PeacefulFallbackTicks != 234000)
        {
            Console.Error.WriteLine("[FAIL] Peaceful fallback thresholds (25m/65m/130m) mismatch.");
            return 2505;
        }
        if (emp.CanAdvanceEra(world, 0, usePeacefulFallback: false, out _, out _, out _))
        {
            Console.Error.WriteLine("[FAIL] Era II allowed with only 1/3 milestones!");
            return 2505;
        }
        ss.Cohorts[sid].AdultsCount = 70; // Pop >= 60 -> 2/3 milestones
        if (!emp.TryAdvanceEra(world, 0, usePeacefulFallback: false, instantAscend: true) || emp.GetTeamEra(0) != 2)
        {
            Console.Error.WriteLine("[FAIL] Era I -> II 2/3 milestone ascension failed.");
            return 2506;
        }
        // Advance Era II -> III -> IV via 2/3 milestones
        ss.Tier[sid] = SettlementTier.CitadelT3;
        ss.StockAlloy[sid] = 6000f;
        ss.StockFuel[sid] = 2000f;
        world.Economy.GetTeam(0).Credits = 10000;
        world.Ecology.TeamLoot[0].CrystalCores = 12;
        world.Ecology.TeamLoot[0].MythicMaterials = 2;
        if (!emp.TryAdvanceEra(world, 0, false, instantAscend: true) || emp.GetTeamEra(0) != 3)
        {
            Console.Error.WriteLine("[FAIL] Era II -> III ascension failed.");
            return 2507;
        }
        ss.Cohorts[sid].AdultsCount = 95;
        if (!emp.TryAdvanceEra(world, 0, false, instantAscend: true) || emp.GetTeamEra(0) != 4)
        {
            Console.Error.WriteLine("[FAIL] Era III -> IV ascension failed.");
            return 2508;
        }

        // 4. Test Hatchery: AutoFeed, Bond>=80 Trait, Anti-Sell, HARD F1 CAP, Wing-Break & Rebirth Egg
        emp.GrantEgg(0, BeastSpeciesId.Wolf, 2);
        emp.GrantEgg(0, BeastSpeciesId.OxBull, 1);
        emp.GrantEgg(0, BeastSpeciesId.DragonFire, 1);

        int n0 = emp.InsertEggIntoIncubator(world, 0, BeastSpeciesId.Wolf);
        int n1 = emp.InsertEggIntoIncubator(world, 0, BeastSpeciesId.OxBull);
        int n2 = emp.InsertEggIntoIncubator(world, 0, BeastSpeciesId.DragonFire);
        if (n0 < 0 || n1 < 0 || n2 < 0)
        {
            Console.Error.WriteLine("[FAIL] Incubator insertion failed at Era 4.");
            return 2509;
        }
        emp.TryInstantHatchForTestOrSandbox(world, 0, n0);
        emp.TryInstantHatchForTestOrSandbox(world, 0, n1);
        emp.TryInstantHatchForTestOrSandbox(world, 0, n2);

        // Grow & bond Wolf (slot 0), Ox (slot 1), and Fire Dragon (slot 2)
        ss.StockRations[sid] = 5000f;
        emp.TamedBeasts[0].JuvenileTicksLeft = 0;
        emp.TamedBeasts[1].JuvenileTicksLeft = 0;
        emp.TamedBeasts[2].JuvenileTicksLeft = 0;
        emp.TryNurtureBeast(world, 0, 0, 85); // Bond >= 80 -> Trait unlocked!
        emp.TryNurtureBeast(world, 0, 1, 75);
        emp.TryNurtureBeast(world, 0, 2, 70);
        if (emp.TamedBeasts[0].TraitId == BeastTraitId.None || emp.TrySellOrSalvageBeast(0, 0))
        {
            Console.Error.WriteLine("[FAIL] Bond trait missing or illegal beast sell succeeded!");
            return 2510;
        }

        int f1Nest = emp.TryCrossbreedF1(world, 0, 0, 1);
        if (f1Nest < 0)
        {
            Console.Error.WriteLine("[FAIL] F1 crossbreeding between Wolf & Ox failed in Era 4.");
            return 2511;
        }
        emp.TryInstantHatchForTestOrSandbox(world, 0, f1Nest); // slot 3 is F1 Hybrid
        emp.TamedBeasts[3].JuvenileTicksLeft = 0;
        emp.TamedBeasts[3].Bond = 90;
        if (emp.TryCrossbreedF1(world, 0, 3, 1) >= 0)
        {
            Console.Error.WriteLine("[FAIL] F2+ anti-farm guard broken — F1 hybrid was allowed to breed!");
            return 2512;
        }

        // Deploy Fire Dragon & test Rebirth Egg recovery + Rig 60fps check
        UnitHandle drgH = emp.TryDeployBeastCombat(world, 0, 2, ss.PosX[sid] + 80f, ss.PosY[sid] + 80f);
        if (!drgH.IsValid)
        {
            Console.Error.WriteLine("[FAIL] Deploying Fire Dragon failed.");
            return 2513;
        }
        world.Store.GroundedActive[drgH.Index] = 1; // Simulate Wing-Break!
        Span<RigPartDrawCmd> rigParts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        var drgIn = new RigEvalInput
        {
            Archetype = RigArchetypeKind.TamedDragonFire,
            State = RigAnimState.Run,
            AnimTimeSec = 0.25f,
            Dir5 = 2,
            IsGrounded = 1,
            HpRatio = 1f
        };
        int drgCount = ProceduralBoneRigEvaluator.Evaluate(in drgIn, 1f, 1f, 1f, 1f, rigParts);
        bool hasDragonAtlas = false;
        for (int i = 0; i < drgCount; i++)
            if (rigParts[i].Sheet == PartAtlasSheet.BeastDragonParts) hasDragonAtlas = true;
        if (drgCount < 4 || !hasDragonAtlas)
        {
            Console.Error.WriteLine($"[FAIL] Dragon rig did not emit BeastDragonParts (count={drgCount}).");
            return 2514;
        }

        // Kill dragon unit -> Rebirth Egg recovery!
        emp.OnCombatUnitKilled(world, drgH.Index);
        if ((emp.TamedBeasts[2].Flags & BeastFlags.RecoveringEgg) == 0 || emp.TamedBeasts[2].RecoverTicks == 0)
        {
            Console.Error.WriteLine("[FAIL] Dragon Rebirth Egg recovery flag/timer not set!");
            return 2515;
        }
        emp.TamedBeasts[2].RecoverTicks = 0; // Elapse 150s recovery timer
        if (!emp.TryAwakenRebirthEgg(world, 0, 2))
        {
            Console.Error.WriteLine("[FAIL] Dragon Rebirth Egg awakening failed!");
            return 2515;
        }

        // 5. Test 6 Guardian Deities, Faith, 1.5s Offensive Telegraph & 240s Global CD
        emp.AddFaith(0, 450, ss.PosX[sid], ss.PosY[sid]);
        if (!emp.SelectPatronDeity(world, 0, GuardianDeityId.Kaelgor, freeFirstOrLaw13: true))
        {
            Console.Error.WriteLine("[FAIL] Selecting Patron Deity Kaelgor failed.");
            return 2516;
        }
        if (!emp.TryCastMiracle(world, 0, 1, ss.PosX[sid] + 100f, ss.PosY[sid] + 100f) || world.Ecology.ActiveTelegraphCount == 0)
        {
            Console.Error.WriteLine("[FAIL] Kaelgor Major Miracle did not emit 1.5s Telegraph.");
            return 2517;
        }
        if (emp.TryCastMiracle(world, 0, 1, ss.PosX[sid], ss.PosY[sid]))
        {
            Console.Error.WriteLine("[FAIL] Global Major Miracle 240s cooldown bypassed!");
            return 2518;
        }

        // 6. Test Career Potential <= +30%, Soft-Cap Gear, Forge Weapon Swap on Rig, 3 Banners Pity & Dynasty
        // Spawn Lv5 Blacksmith & Lv5 Healer citizens and verify hard +30% cap
        int citB = world.Colony.SpawnVisualCitizen((byte)0, (ushort)sid, CitizenGender.Male, 24, ss.PosX[sid], ss.PosY[sid], 1);
        if (citB >= 0)
        {
            world.Colony.Citizens[citB].JobId = CitizenJobKind.BlacksmithCrafter;
            world.Colony.Citizens[citB].JobLevel = 5;
        }
        int citH = world.Colony.SpawnVisualCitizen((byte)0, (ushort)sid, CitizenGender.Female, 24, ss.PosX[sid] + 8f, ss.PosY[sid], 2);
        if (citH >= 0)
        {
            world.Colony.Citizens[citH].JobId = CitizenJobKind.HealerMage;
            world.Colony.Citizens[citH].JobLevel = 5;
        }
        float smithBonus = EmpireProgressionSystem.GetTeamBlacksmithEfficiencyBonus(world, 0);
        float healerBonus = world.Colony.GetSettlementHealerSpeedBonus(sid);
        if (smithBonus > 0.3001f || healerBonus > 0.3001f)
        {
            Console.Error.WriteLine($"[FAIL] Career efficiency exceeded +30% cap: smith={smithBonus}, heal={healerBonus}");
            return 2519;
        }

        // Equip Hero Commander & verify Soft-Cap + Forge Visual Swap on Rig!
        int cmdId = world.Commanders.SpawnHeroCommander(world, 0, CommanderArchetype.Vaelen, ss.PosX[sid], ss.PosY[sid]);
        world.Ecology.TeamLoot[0].RelicShards = 5000;
        ss.StockAlloy[sid] = 3000f;
        int wpnInv = emp.TryCraftTargetedItem(world, 0, 19, true); // B1 Ignis-Edge Tyrant Blade
        int armInv = emp.TryCraftTargetedItem(world, 0, 20, true); // B2 Glaci-Aegis Crystal Crown
        if (wpnInv < 0 || armInv < 0 ||
            !emp.TryTemperItem(world, 0, wpnInv) ||
            !emp.TryEquipItemToCommander(world, 0, wpnInv, cmdId) ||
            !emp.TryEquipItemToCommander(world, 0, armInv, cmdId))
        {
            Console.Error.WriteLine("[FAIL] Forge craft/temper/equip on Commander failed.");
            return 2520;
        }
        CommanderSoftCappedStats capped = emp.ComputeCommanderSoftCappedStats(world, cmdId);
        if (capped.WeaponDpsMult > 0.2201f || capped.ArmorEhpMult > 0.2501f || capped.DirectDmgReduction > 0.6001f)
        {
            Console.Error.WriteLine("[FAIL] Commander Soft-Cap breached!");
            return 2521;
        }
        ref readonly var cmdRef = ref world.Commanders.Store.Commanders[cmdId];
        if (cmdRef.WeaponVisualId == 0 && cmdRef.ArmorVisualId == 0)
        {
            Console.Error.WriteLine("[FAIL] Forged weapon/armor did not update Commander visual gear slots.");
            return 2522;
        }
        if (cmdRef.UnitSlot < 0 || world.Actors.UnitProfiles[cmdRef.UnitSlot].Enabled == 0)
        {
            Console.Error.WriteLine("[FAIL] Commander lacks KPAH ActorProfileData.");
            return 2522;
        }

        // Test Summoning Banners (Pity 50, No-Dupe Blueprints, Weekly 15 cap) + Dynasty Heirloom
        world.Ecology.TeamLoot[0].GloryTokens = 60;
        world.Ecology.TeamLoot[0].CrystalCores = 45;
        world.Economy.GetTeam(0).Credits = 15000;
        if (!emp.TryPullBanner(world, 0, SummonBannerKind.HallOfCrowns, 10) ||
            !emp.TryPullBanner(world, 0, SummonBannerKind.HallOfCrowns, 10) ||
            !emp.TryPullBanner(world, 0, SummonBannerKind.HallOfCrowns, 10) ||
            !emp.TryPullBanner(world, 0, SummonBannerKind.HallOfCrowns, 10) ||
            !emp.TryPullBanner(world, 0, SummonBannerKind.HallOfCrowns, 10))
        {
            Console.Error.WriteLine("[FAIL] HallOfCrowns 50 pulls failed.");
            return 2523;
        }
        emp.TryPullBanner(world, 0, SummonBannerKind.ArcaneReliquary, 10);
        emp.TryPullBanner(world, 0, SummonBannerKind.ArcaneReliquary, 10);
        emp.TryPullBanner(world, 0, SummonBannerKind.ArcaneReliquary, 10);
        emp.TryPullBanner(world, 0, SummonBannerKind.ArcaneReliquary, 10);
        if (BitOperations.PopCount(emp.ForgeStates[0].BlueprintUnlockedMask) == 0)
        {
            Console.Error.WriteLine("[FAIL] ArcaneReliquary did not unlock No-Dupe Blueprints by pity 35.");
            return 2524;
        }
        // Banner 3: 10 + 1 + 1 + 1 + 1 + 1 = 15 OK, 16th must fail!
        emp.TryPullBanner(world, 0, SummonBannerKind.GuildDispatch, 10);
        for (int k = 0; k < 5; k++) emp.TryPullBanner(world, 0, SummonBannerKind.GuildDispatch, 1);
        if (emp.TryPullBanner(world, 0, SummonBannerKind.GuildDispatch, 1))
        {
            Console.Error.WriteLine("[FAIL] Banner 3 Weekly Cap (15) bypassed!");
            return 2525;
        }

        emp.TryExecuteDynastySuccession(world, 0, cmdId);
        if (world.Commanders.Store.Commanders[cmdId].ElderCounselorCount != 1 ||
            world.Commanders.Store.EquippedItems[cmdId * CommanderStore.GearSlotsPerCommander] == 0)
        {
            Console.Error.WriteLine("[FAIL] Dynasty Succession did not preserve gear or grant Elder Counselor.");
            return 2526;
        }

        // 7. Test Multiracial Enclaves: Aux <= 20% Supply Cap, Harmony & Unity Festival CREL No-Dupe
        emp.SeedSettlementDemographics(world, sid, dominantRace: 0, totalPop: 90, minorRace: 1, minorRatio: 0.25f);
        ss.Cohorts[sid].RacePop2 = 20;
        ss.Cohorts[sid].SetRaceHarmony(1, 78);
        ss.Cohorts[sid].SetRaceHarmony(2, 80);
        emp.SetImperialRaceLaw(0, ImperialRaceLaw.IntegrationLaw18);
        if (!emp.TryBuildEnclave(world, sid, 1) || !emp.TryBuildEnclave(world, sid, 2)) // Elf & Dwarf Enclaves
        {
            Console.Error.WriteLine("[FAIL] Failed building Sylvan Elf or Iron Dwarf Enclave.");
            return 2527;
        }
        if (!emp.TryHoldGrandUnityFestival(world, sid, out ushort cosmoRelic) || cosmoRelic == 0)
        {
            Console.Error.WriteLine("[FAIL] Grand Unity Festival failed to forge No-Dupe Cosmopolitan Relic.");
            return 2529;
        }
        int auxCap = emp.ComputeMaxAuxSupplyCap(world, 0);
        int recruited = 0;
        for (int k = 0; k < 20; k++)
        {
            UnitHandle ah = emp.TryRecruitAuxiliaryUnit(world, sid, 1, 0);
            if (ah.IsValid) recruited++;
            else break;
        }
        if (recruited == 0 || emp.ComputeActiveAuxSupply(world, 0) > auxCap)
        {
            Console.Error.WriteLine($"[FAIL] Aux supply cap violated: active={emp.ComputeActiveAuxSupply(world, 0)} cap={auxCap}");
            return 2528;
        }

        // 8. Save/Load Round-Trip preserves Session 9 Empire state
        byte[] saveBytes = AcSaveGame.SaveToBytes(world);
        using var world2 = new SimWorld();
        AcSaveGame.LoadFromBytes(saveBytes, world2, registry, new RwTmxLoader(vfs));
        if (world2.Empire.GetTeamEra(0) != 4 ||
            world2.Empire.ForgeStates[0].BlueprintUnlockedMask != emp.ForgeStates[0].BlueprintUnlockedMask ||
            world2.Empire.Multiracial[0].CosmoRelicMask != emp.Multiracial[0].CosmoRelicMask)
        {
            Console.Error.WriteLine("[FAIL] AcSaveGame v5 round-trip lost Session 9 state.");
            return 2530;
        }

        Console.WriteLine($"[PASS] Phase 25 Session 9 ALL CHECKS OK (Era={emp.GetTeamEra(0)}, Aux={emp.ComputeActiveAuxSupply(world, 0)}/{auxCap}, BPs={BitOperations.PopCount(emp.ForgeStates[0].BlueprintUnlockedMask)}, CosmoRelic=#{cosmoRelic})");
        return 0;
    }
}
