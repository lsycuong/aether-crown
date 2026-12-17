using System;
using System.IO;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Mercenaries;
using AetherCrown.SimCore.Trade;
using AetherCrown.SimCore.WarForge;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private UnitHandle _qa14WfUnit0;
    private UnitHandle _qa14WfUnit1;
    private float _qa14StartX;
    private float _qa14StartY;

    private void StepSession14Qa()
    {
        if (_qaStage == 0 && _qaElapsed >= 1.2)
        {
            _qaStage = 1;
            _qaElapsed = 0.0;
            LaunchConfiguredMatch(new MatchLaunchConfig
            {
                UseProceduralWorld = true,
                WorldWidth = 1280,
                WorldHeight = 1280,
                MatchSeed = 14141,
                FogEnabled = false,
                FogMode = FogMode.NoFog,
                IsSandboxMode = true,
                StartingCredits = 100000,
                EnableVoidLeviathans = false
            });
            SetupSession14Showcase();
            _qaFrames = 0;
        }
        else if (_qaStage == 1 && _qaFrames >= 14)
        {
            string shot1 = Path.Combine(_qaCaptureDir!, "session14_warforge_drawer3.png");
            GetViewport().GetTexture().GetImage().SavePng(shot1);
            GD.Print($"[QA_S14] saved={shot1}");

            _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.RoyalCourt, 2);
            _qaStage = 2;
            _qaElapsed = 0.0;
            _qaFrames = 0;
        }
        else if (_qaStage == 2 && _qaFrames >= 12)
        {
            string shot2 = Path.Combine(_qaCaptureDir!, "session14_merc_trade_drawer1.png");
            GetViewport().GetTexture().GetImage().SavePng(shot2);
            GD.Print($"[QA_S14] saved={shot2}");

            _inGameHud.CloseActiveDrawer();
            _inGameHud.SetOverlayLens(MapOverlayLens.ResourcesAndEcology);
            _qaStage = 3;
            _qaElapsed = 0.0;
            _qaFrames = 0;
        }
        else if (_qaStage == 3 && _qaElapsed >= 1.35)
        {
            string shot3 = Path.Combine(_qaCaptureDir!, "session14_rig_march_and_f4_lens.png");
            GetViewport().GetTexture().GetImage().SavePng(shot3);

            var map = _simWorld.CurrentMap;
            if (map != null)
                _camera.FocusWorldPoint(new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f), zoom: 0.25f);
            _qaStage = 4;
            _qaElapsed = 0.0;
            _qaFrames = 0;
        }
        else if (_qaStage == 4 && _qaFrames >= 6)
        {
            string shot4 = Path.Combine(_qaCaptureDir!, "session14_f4_macro_prices.png");
            GetViewport().GetTexture().GetImage().SavePng(shot4);

            float dx0 = _qa14WfUnit0.IsValid ? _simWorld.Store.PosX[_qa14WfUnit0.Index] - _qa14StartX : 0f;
            float dy0 = _qa14WfUnit0.IsValid ? _simWorld.Store.PosY[_qa14WfUnit0.Index] - _qa14StartY : 0f;
            float movedPx = MathF.Sqrt(dx0 * dx0 + dy0 * dy0);
            int mercHired = _simWorld.Mercenaries.CountActiveHired(0);
            int routes = _simWorld.Trade.CountTeamRoutes(0);
            double fps = Engine.GetFramesPerSecond();
            GD.Print($"[QA_SESSION14_OK] wfMovedPx={movedPx:F1} mercHired={mercHired} tradeRoutes={routes} activeUnits={_simWorld.Store.ActiveCount} fps={fps:F1}");
            GetTree().Quit(0);
        }
    }

    private void SetupSession14Showcase()
    {
        var map = _simWorld.CurrentMap;
        if (map == null) return;

        float cx = map.WorldWidth * 0.50f;
        float cy = map.WorldHeight * 0.50f;
        _aiBrain.GlobalPaused = false;
        _simWorld.Economy.GetTeam(0).Credits = 80000;
        _simWorld.Economy.GetTeam(1).Credits = 80000;
        _simWorld.Economy.GetTeam(0).Alliance = 0;
        _simWorld.Economy.GetTeam(1).Alliance = 1;

        int s0 = _simWorld.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead, cx - 220f, cy - 60f, 35, 30);
        int s1 = _simWorld.Colony.Settlements.CreateSettlement(1, SettlementTier.MarketTownT2, SettlementProfession.FoundryHamlet, cx + 220f, cy + 60f, 35, 25);

        // 1. Assemble & compile custom War-Forge pattern (CH_01 + CR_05 Turbo + WP_06 + WP_09 + R08) -> Slot 0
        var customBp = new CustomPatternBlueprint
        {
            FactionOwnerId = 0,
            ChassisId = (byte)WarForgeChassisId.CH_01_SolarianSteamCarriage,
            CoreId = (byte)WarForgeCoreId.CR_05_OverpressureTurboCore,
            WeaponId0 = (byte)WarForgeWeaponId.WP_06_TungstenBoltThrower,
            WeaponId1 = (byte)WarForgeWeaponId.WP_09_TwinTierSteamCannon,
            AugmentId = (byte)WarForgeAugmentId.R08_ShadowVeil
        };
        _simWorld.WarForge.TrySavePattern(_simWorld, 0, 0, customBp, out _, bypassUnlockCheck: true);
        ushort wfTid = (ushort)(WarForgeSystem.RuntimeTypeIdBase + 0);
        RwUnitDef? wfDef = _unitRegistry.GetUnitById(wfTid);
        if (wfDef != null)
        {
            _qa14StartX = cx - 120f;
            _qa14StartY = cy + 20f;
            _qa14WfUnit0 = _simWorld.SpawnUnitByDef(wfDef, _qa14StartX, _qa14StartY, 0, builtInstant: true);
            _qa14WfUnit1 = _simWorld.SpawnUnitByDef(wfDef, _qa14StartX - 28f, _qa14StartY + 34f, 0, builtInstant: true);
            _simWorld.IssueMoveOrder(new[] { _qa14WfUnit0.Index, _qa14WfUnit1.Index }, cx + 140f, cy + 20f);
        }

        // 2. Hire Mercenary Company MC_01 & promote a scarred Tier-3 Nemesis Warlord nearby
        _simWorld.Mercenaries.TryHireCompany(_simWorld, 0, 1, MercMissionType.Escort, 0, cx - 50f, cy - 35f, bypassCostForTest: true);

        int nemCmd = _simWorld.Commanders.Store.AddCommander(new CommanderSlot { TeamId = 1, Archetype = CommanderArchetype.FieldOfficer, StarRank = 3 });
        if (_unitRegistry.GetUnit("hum_knight") is { } knDef)
        {
            var nemUnit = _simWorld.SpawnUnitByDef(knDef, cx + 110f, cy - 45f, 1, builtInstant: true);
            int nemIdx = _simWorld.Mercenaries.TryPromoteToNemesis(_simWorld, nemCmd, 1, 0, 0);
            if (nemIdx >= 0)
            {
                _simWorld.Mercenaries.Nemeses[nemIdx].UnitSlot = nemUnit.Index;
                _simWorld.Mercenaries.Nemeses[nemIdx].UnitGen = nemUnit.Generation;
                _simWorld.Mercenaries.Nemeses[nemIdx].SetRaceAndTier(0, 3);
                _simWorld.Mercenaries.Nemeses[nemIdx].ScarMask = 0b1011u; // SCR_01, SCR_02, SCR_04
                _simWorld.Mercenaries.RefreshBountyBoard();
            }
        }

        // 3. Launch Exotic Trade Route between Settlement 0 & Settlement 1
        _simWorld.Trade.TryCreateTradeRoute(_simWorld, 0, s0, s1, CommodityKind.Exotic, exotic: ExoticBiomeItemId.EXO_05_FrostberryWine);

        _camera.FocusWorldPoint(new Vector2(cx, cy), zoom: 1.45f);
        _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.WarForge, 2);
    }
}
