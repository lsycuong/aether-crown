using System;
using System.IO;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Empire;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private float _s9Cx;
    private float _s9Cy;
    private UnitHandle _s9Dragon;

    private void StepSession9Qa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_S9] {fileName} era={_simWorld.Empire.GetTeamEra(0)} tick={_simWorld.TickNumber}");
        }

        switch (_qaStage)
        {
            case 0:
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                DisplayServer.WindowSetSize(new Vector2I(1280, 720));
                LaunchConfiguredMatch(new MatchLaunchConfig
                {
                    UseProceduralWorld = true,
                    WorldWidth = 1024,
                    WorldHeight = 1024,
                    MatchSeed = 9009,
                    IsSandboxMode = true,
                    FogEnabled = false,
                    FogMode = FogMode.NoFog,
                    StartingCredits = 100000
                });
                _qaStage = 1;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 1:
                if (_qaFrames < 4) return;
                SetupSession9Showcase();
                _camera.FocusWorldPoint(new Vector2(_s9Cx + 10f, _s9Cy + 20f), zoom: 1.60f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.VillageLife, immediate: true);
                _qaStage = 2;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 2:
                if (_qaElapsed < 1.40) return;
                Snap("s9_01_world_closeup.png");
                _inGameHud.ToggleDrawer(EmpireDrawerKind.WarForge);
                _qaStage = 3;
                _qaFrames = 0;
                break;

            case 3:
                if (_qaFrames < 4) return;
                Snap("s9_02_drawer3_forge.png");
                _inGameHud.ToggleDrawer(EmpireDrawerKind.Hatchery);
                _qaStage = 4;
                _qaFrames = 0;
                break;

            case 4:
                if (_qaFrames < 4) return;
                Snap("s9_03_drawer4_hatchery.png");
                _simWorld.Empire.TryPullBanner(_simWorld, 0, SummonBannerKind.HallOfCrowns, 10);
                _inGameHud.ToggleDrawer(EmpireDrawerKind.AstralSpire);
                _qaStage = 5;
                _qaFrames = 0;
                break;

            case 5:
                if (_qaFrames < 4) return;
                Snap("s9_04_drawer5_spire_10x.png");
                _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.RoyalCourt, 1);
                _qaStage = 6;
                _qaFrames = 0;
                break;

            case 6:
                if (_qaFrames < 4) return;
                Snap("s9_05_enclaves_court.png");
                _inGameHud.CloseActiveDrawer();
                GetTree().Quit(0);
                break;
        }
    }

    private void SetupSession9Showcase()
    {
        _aiBrain.GlobalPaused = true;
        var emp = _simWorld.Empire;
        var ss = _simWorld.Colony.Settlements;
        float cx = ss.PosX[0];
        float cy = ss.PosY[0];
        _s9Cx = cx;
        _s9Cy = cy;

        // 1. Advance to Era IV (Magitech Crown) & Patron Deity
        ss.Tier[0] = SettlementTier.CitadelT3;
        ss.Cohorts[0].AdultsCount = 95;
        ss.StockAlloy[0] = 8000f;
        ss.StockFuel[0] = 3000f;
        ss.StockRations[0] = 5000f;
        _simWorld.Ecology.TeamLoot[0].CrystalCores = 20;
        _simWorld.Ecology.TeamLoot[0].GloryTokens = 30;
        _simWorld.Ecology.TeamLoot[0].RelicShards = 4000;
        _simWorld.Ecology.TeamLoot[0].MythicMaterials = 4;

        emp.TryAdvanceEra(_simWorld, 0, false, instantAscend: true);
        emp.TryAdvanceEra(_simWorld, 0, false, instantAscend: true);
        emp.TryAdvanceEra(_simWorld, 0, false, instantAscend: true);
        emp.AddFaith(0, 420, cx, cy);
        emp.SelectPatronDeity(_simWorld, 0, GuardianDeityId.Aurelia, freeFirstOrLaw13: true);

        // 2. Build Hatchery, Grand Sanctum, Elf & Dwarf Enclaves cleanly around village
        _simWorld.Colony.TryConstructColonyBuilding(_simWorld, 0, ColonyBuildingKind.Hatchery);
        _simWorld.Colony.TryConstructColonyBuilding(_simWorld, 0, ColonyBuildingKind.GrandSanctum);
        emp.SeedSettlementDemographics(_simWorld, 0, 0, 90, 1, 0.30f);
        ss.Cohorts[0].RacePop2 = 22;
        ss.Cohorts[0].RacePop3 = 18;
        ss.Cohorts[0].SetRaceHarmony(1, 82);
        ss.Cohorts[0].SetRaceHarmony(2, 85);
        ss.Cohorts[0].SetRaceHarmony(3, 76);
        emp.SetImperialRaceLaw(0, ImperialRaceLaw.IntegrationLaw18);
        emp.TryBuildEnclave(_simWorld, 0, 1); // Elf Enclave
        emp.TryBuildEnclave(_simWorld, 0, 2); // Dwarf Enclave
        emp.TryHoldGrandUnityFestival(_simWorld, 0, out _);

        // 3. Incubate Dragon Egg (88% -> WOBBLING!) + Instant Hatch & Deploy Flying Fire Dragon!
        emp.GrantEgg(0, BeastSpeciesId.DragonFire, 2);
        emp.GrantEgg(0, BeastSpeciesId.Wolf, 1);
        int n0 = emp.InsertEggIntoIncubator(_simWorld, 0, BeastSpeciesId.DragonFire);
        if (n0 >= 0)
        {
            emp.TryInstantHatchForTestOrSandbox(_simWorld, 0, n0);
            emp.TamedBeasts[0].JuvenileTicksLeft = 0;
            emp.TamedBeasts[0].Role = BeastRoleKind.AdultIdle;
            emp.TryNurtureBeast(_simWorld, 0, 0, 85);
            _s9Dragon = emp.TryDeployBeastCombat(_simWorld, 0, 0, cx + 90f, cy + 80f);
            if (_s9Dragon.IsValid)
                _simWorld.IssuePatrolOrder(new[] { _s9Dragon.Index }, cx - 75f, cy + 90f);
        }
        int n1 = emp.InsertEggIntoIncubator(_simWorld, 0, BeastSpeciesId.DragonFire);
        if (n1 >= 0) emp.Incubators[n1].ProgressTicks = (ushort)(emp.Incubators[n1].TargetTicks * 0.88f);

        // 4. Forge & Equip Boss Sword + Crystal Crown onto Vaelen + spawn Multiracial Auxiliaries + Era IV SkyClipper
        int cmdId = _simWorld.Commanders.Store.CommanderCount > 0 ? 0
            : _simWorld.Commanders.SpawnHeroCommander(_simWorld, 0, CommanderArchetype.Vaelen, cx - 10f, cy + 95f);
        if (cmdId >= 0 && _simWorld.Commanders.Store.Commanders[cmdId].UnitSlot >= 0)
        {
            int vs = _simWorld.Commanders.Store.Commanders[cmdId].UnitSlot;
            _simWorld.Store.PosX[vs] = cx - 10f;
            _simWorld.Store.PosY[vs] = cy + 95f;
        }
        int wSlot = emp.TryCraftTargetedItem(_simWorld, 0, 19, true); // B1 Ignis-Edge Tyrant Blade
        int aSlot = emp.TryCraftTargetedItem(_simWorld, 0, 20, true); // B2 Glaci-Aegis Crystal Crown
        if (wSlot >= 0) emp.TryEquipItemToCommander(_simWorld, 0, wSlot, cmdId);
        if (aSlot >= 0) emp.TryEquipItemToCommander(_simWorld, 0, aSlot, cmdId);

        emp.TryRecruitAuxiliaryUnit(_simWorld, 0, 1, 0); // elf_longbow
        emp.TryRecruitAuxiliaryUnit(_simWorld, 0, 1, 1); // elf_druid
        emp.TryRecruitAuxiliaryUnit(_simWorld, 0, 2, 0); // dwf_ironbreaker
        emp.TryRecruitAuxiliaryUnit(_simWorld, 0, 2, 1); // dwf_runesmith

        RwUnitDef? clipperDef = _unitRegistry.GetUnit("hum_skyclipper");
        if (clipperDef != null)
            _simWorld.Economy.SpawnFromDef(_simWorld, clipperDef, cx - 80f, cy + 40f, 0, builtInstant: true);
    }
}
