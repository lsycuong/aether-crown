using System;
using System.IO;
using Godot;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.UI;

namespace AetherCrown;

public partial class GameBootstrap
{
    private Vector2 _qa16PlacedPos;

    private void StepSession16Qa()
    {
        if (_qaStage == 0 && _qaElapsed >= 1.0)
        {
            DisplayServer.WindowSetSize(new Vector2I(1920, 1080));
            _qaStage = 1;
            _qaElapsed = 0.0;
            _qaFrames = 0;
        }
        else if (_qaStage == 1 && _qaFrames >= 8)
        {
            SaveQa16("01_title_vi_1920.png");
            DisplayServer.WindowSetSize(new Vector2I(1280, 720));
            _qaStage = 2;
            _qaFrames = 0;
        }
        else if (_qaStage == 2 && _qaFrames >= 8)
        {
            SaveQa16("01b_title_vi_1280.png");
            DisplayServer.WindowSetSize(new Vector2I(1920, 1080));
            _menuScreens.ShowScreen(AetherMenuScreens.ScreenId.NewConquest);
            _qaStage = 3;
            _qaFrames = 0;
        }
        else if (_qaStage == 3 && _qaFrames >= 8)
        {
            SaveQa16("02_conquest_vi_1920.png");
            LaunchConfiguredMatch(new MatchLaunchConfig
            {
                UseProceduralWorld = true,
                WorldWidth = 1280,
                WorldHeight = 1280,
                MatchSeed = 16016,
                FogEnabled = false,
                FogMode = FogMode.NoFog,
                IsSandboxMode = false,
                StartingCredits = 10000,
                EnableVoidLeviathans = false
            });
            _aiBrain.GlobalPaused = false;
            _qaStage = 4;
            _qaFrames = 0;
        }
        else if (_qaStage == 4 && _qaFrames >= 18)
        {
            var ss = _simWorld.Colony.Settlements;
            int hallIdx = FindBuildingByKind(ss, 0, ColonyBuildingKind.SettlementHall);
            if (hallIdx >= 0)
            {
                ref readonly var h = ref ss.Buildings[hallIdx];
                ss.StockAlloy[h.SettlementId] = 2400f;
                ss.StockRations[h.SettlementId] = 800f;
                _simWorld.Economy.GetTeam(0).Credits = 6500;
                _camera.FocusWorldPoint(new Vector2(h.PosX, h.PosY), zoom: 1.45f);
                HandleSingleClickSelection(new Vector2(h.PosX, h.PosY), 10f, false, false, 0, -99);
                _inGameHud.QaSetCivicBuildMenuOpen(false);
            }
            _qaStage = 5;
            _qaFrames = 0;
        }
        else if (_qaStage == 5 && _qaFrames >= 10)
        {
            SaveQa16("03_townhall_selected_vi.png");
            _inGameHud.QaSetCivicBuildMenuOpen(true);
            var ss = _simWorld.Colony.Settlements;
            int hallIdx = FindBuildingByKind(ss, 0, ColonyBuildingKind.SettlementHall);
            if (hallIdx >= 0)
            {
                ref readonly var h = ref ss.Buildings[hallIdx];
                _qa16PlacedPos = FindValidColonySpot(_simWorld, h.SettlementId, ColonyBuildingKind.Tent, h.PosX, h.PosY);
                _inGameHud.BeginColonyBuildPlacement(h.SettlementId, ColonyBuildingKind.Tent);
            }
            _qaStage = 6;
            _qaFrames = 0;
        }
        else if (_qaStage == 6 && _qaFrames >= 10)
        {
            SaveQa16("03b_townhall_civic_build_vi.png");
            bool built = _inGameHud.TryPlacePendingColonyBuilding(_qa16PlacedPos, keepMode: false);
            GD.Print($"[QA_S16] mousePlacedTent={built} pos=({_qa16PlacedPos.X:0},{_qa16PlacedPos.Y:0})");

            var ss = _simWorld.Colony.Settlements;
            int kitIdx = FindBuildingByKind(ss, 0, ColonyBuildingKind.Kitchen);
            if (kitIdx >= 0)
            {
                ref readonly var k = ref ss.Buildings[kitIdx];
                _camera.FocusWorldPoint(new Vector2(k.PosX, k.PosY), zoom: 1.45f);
                HandleSingleClickSelection(new Vector2(k.PosX, k.PosY), 10f, false, false, 0, -99);
            }
            _qaStage = 7;
            _qaFrames = 0;
        }
        else if (_qaStage == 7 && _qaFrames >= 10)
        {
            SaveQa16("04_kitchen_selected_vi.png");
            var ss = _simWorld.Colony.Settlements;
            int hallIdx = FindBuildingByKind(ss, 0, ColonyBuildingKind.SettlementHall);
            Vector2 bxPos = hallIdx >= 0
                ? new Vector2(ss.Buildings[hallIdx].PosX - 155f, ss.Buildings[hallIdx].PosY + 85f)
                : new Vector2(640f, 640f);
            if (_unitRegistry.GetUnit("bld_barracks") is { } barDef)
                _simWorld.SpawnUnitByDef(barDef, bxPos.X, bxPos.Y, 0, builtInstant: true);
            _camera.FocusWorldPoint(bxPos, zoom: 1.45f);
            HandleSingleClickSelection(bxPos, 18f, false, false, 0, -99);
            _qaStage = 8;
            _qaFrames = 0;
        }
        else if (_qaStage == 8 && _qaFrames >= 10)
        {
            SaveQa16("05_barracks_and_built_vi.png");
            _inGameHud.TriggerActionHotkeySlot(0);
            DisplayServer.WindowSetSize(new Vector2I(1280, 720));
            for (int i = 0; i < _simWorld.Colony.VisualCitizenCount; i++)
            {
                ref readonly var c = ref _simWorld.Colony.Citizens[i];
                if (c.Alive == 0 || c.TeamId != 0) continue;
                Vector2 cp = new(c.PosX, c.PosY);
                _camera.FocusWorldPoint(cp, zoom: 1.5f);
                HandleSingleClickSelection(cp, 14f, false, false, 0, -99);
                break;
            }
            _qaStage = 9;
            _qaFrames = 0;
        }
        else if (_qaStage == 9 && _qaFrames >= 12)
        {
            SaveQa16("06_citizen_chibi_vi_1280.png");
            DisplayServer.WindowSetSize(new Vector2I(1920, 1080));
            _inGameHud.ToggleQuickGuide(true);
            _qaStage = 10;
            _qaFrames = 0;
        }
        else if (_qaStage == 10 && _qaFrames >= 10)
        {
            SaveQa16("07_quick_guide_vi_1920.png");
            _inGameHud.CloseQuickGuide();
            GD.Print($"[QA_SESSION16_OK] lang={_strings.ActiveLocaleCode} keys={_strings.KeyCount} objStep={_simWorld.Director.ActiveObjectiveStep} selColBld={_inGameHud.Snapshot.SelectedColonyBuildingIdx} selCit={_inGameHud.Snapshot.SelectedCitizenIdx} fps={Engine.GetFramesPerSecond():F1}");
            GetTree().Quit(0);
        }
    }

    private void SaveQa16(string fileName)
    {
        string path = Path.Combine(_qaCaptureDir!, fileName);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[QA_S16] saved={path}");
    }

    private static Vector2 FindValidColonySpot(SimWorld world, int sid, ColonyBuildingKind kind, float hx, float hy)
    {
        float[] radii = { 100f, 130f, 160f, 190f };
        for (int r = 0; r < radii.Length; r++)
        {
            for (int a = 0; a < 12; a++)
            {
                float ang = a * (MathF.PI / 6f);
                float px = hx + MathF.Cos(ang) * radii[r];
                float py = hy + MathF.Sin(ang) * radii[r];
                if (world.Colony.CanPlaceColonyBuildingAtWorld(world, sid, kind, px, py))
                    return new Vector2(px, py);
            }
        }
        return new Vector2(hx + 160f, hy + 20f);
    }

    private static int FindBuildingByKind(SettlementStore ss, int sid, ColonyBuildingKind kind)
    {
        for (int i = 0; i < ss.BuildingCount; i++)
        {
            ref readonly var b = ref ss.Buildings[i];
            if (b.Active != 0 && b.SettlementId == sid && b.Kind == kind) return i;
        }
        return -1;
    }
}
