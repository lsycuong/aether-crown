using System;
using System.IO;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Dungeons;
using AetherCrown.SimCore.Exploration;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private float _s12Cx;
    private float _s12Cy;
    private int _s12CmdSlot = -1;
    private int _s12WgSrc;
    private int _s12WgDst;

    private void StepSession12Qa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_S12] {fileName} fps={Engine.GetFramesPerSecond()} dbLoaded={Rendering.Rig.DragonBonesCurveBank.IsJsonLoaded} stasis={_simWorld.Dungeons.IsOverworldStasisActive} tick={_simWorld.TickNumber}");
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
                    MatchSeed = 122026,
                    IsSandboxMode = true,
                    FogEnabled = false,
                    FogMode = FogMode.NoFog,
                    StartingCredits = 150000
                });
                _qaStage = 1;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 1:
                if (_qaFrames < 4) return;
                SetupSession12Showcase();
                _camera.FocusWorldPoint(new Vector2(_s12Cx, _s12Cy), zoom: 1.75f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.VillageLife, immediate: true);
                _qaStage = 2;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 2:
                if (_qaElapsed < 1.20) return;
                Snap("s12_01_palette_rig_skeleton2d.png");
                // Enter Dungeon #0 for Tactical Stasis + Traps + Boss screenshot
                EnterDungeonForQa();
                _qaStage = 3;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 3:
                if (_qaElapsed < 1.00) return;
                Snap("s12_02_dungeon_vault_stasis_traps.png");
                // Extract cleanly back to Overworld, then trigger Waygate jump
                int slot = _simWorld.Dungeons.FindActiveArenaForTeam(0);
                if (slot >= 0)
                {
                    _simWorld.Dungeons.Arenas[slot].BossCleared = 1;
                    _simWorld.Dungeons.BeginRecallExtract(_simWorld, slot);
                }
                _qaStage = 4;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 4:
                if (_qaElapsed < 3.40) return;
                TriggerWaygateForQa();
                _qaStage = 5;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 5:
                if (_qaElapsed < 1.60) return;
                Snap("s12_03_waygate_jump_diorama.png");
                _inGameHud.OpenDrawerSubTab(EmpireDrawerKind.Society, 3);
                _qaStage = 6;
                _qaFrames = 0;
                break;

            case 6:
                if (_qaFrames < 6) return;
                Snap("s12_04_codex_journal_drawer.png");
                _inGameHud.CloseActiveDrawer();
                GetTree().Quit(0);
                break;
        }
    }

    private void SetupSession12Showcase()
    {
        _aiBrain.GlobalPaused = true;
        RwTmxMap map = _simWorld.CurrentMap!;
        var (ax, ay) = _simWorld.FindMapSpawnAnchor(0);
        _s12Cx = ax;
        _s12Cy = ay;

        UnitHandle Spawn(string name, float x, float y, int team)
        {
            RwUnitDef? d = _unitRegistry.GetUnit(name);
            return d != null ? _simWorld.Economy.SpawnFromDef(_simWorld, d, x, y, team, builtInstant: true) : UnitHandle.Invalid;
        }

        // Quantized Chibi Citizens + Commander Vaelen (Skeleton2D) + Dragon + Knight + Boss
        _simWorld.InstantBuildEnabled = true;
        _simWorld.Colony.Settlements.CreateSettlement(0, SimCore.Colony.SettlementTier.CitadelT3, SimCore.Colony.SettlementProfession.GranaryStead, ax - 110f, ay - 40f, (int)(ax / 20f) - 5, (int)(ay / 20f) - 2);
        _simWorld.Colony.SpawnVisualCitizen(0, 0, SimCore.Colony.CitizenGender.Male, 22, ax - 50f, ay + 15f, 1);
        _simWorld.Colony.SpawnVisualCitizen(0, 0, SimCore.Colony.CitizenGender.Female, 20, ax - 25f, ay + 20f, 2);

        int cIdx = _simWorld.Commanders.SpawnHeroCommander(_simWorld, 0, CommanderArchetype.Vaelen, ax + 10f, ay + 5f, createCorps: false);
        _s12CmdSlot = _simWorld.Commanders.Store.Commanders[cIdx].UnitSlot;

        Spawn("hum_knight", ax + 45f, ay + 10f, 0);
        Spawn("dwf_ironbreaker", ax + 75f, ay + 15f, 0);
        Spawn("drg_fire", ax - 10f, ay - 45f, 0);
        Spawn("drg_void", ax + 90f, ay - 35f, 1);
    }

    private void EnterDungeonForQa()
    {
        if (_s12CmdSlot < 0) return;
        ref readonly var poi = ref _simWorld.Dungeons.VaultPois[0];
        float px = (poi.TileX + 0.5f) * 20f, py = (poi.TileY + 0.5f) * 20f;

        Span<int> squad = stackalloc int[4];
        squad[0] = _s12CmdSlot;
        var k = _unitRegistry.GetUnit("hum_knight");
        var b = _unitRegistry.GetUnit("dwf_ironbreaker");
        UnitHandle uk = k != null ? _simWorld.Economy.SpawnFromDef(_simWorld, k, px, py, 0, true) : UnitHandle.Invalid;
        UnitHandle ub = b != null ? _simWorld.Economy.SpawnFromDef(_simWorld, b, px + 20f, py, 0, true) : UnitHandle.Invalid;
        int cnt = 1;
        if (uk.IsValid) squad[cnt++] = uk.Index;
        if (ub.IsValid) squad[cnt++] = ub.Index;

        if (_simWorld.Dungeons.TryEnterVault(_simWorld, 0, 0, squad.Slice(0, cnt)))
        {
            _simWorld.Dungeons.Arenas[0].AlertScore = 52f;
            for (int i = 0; i < cnt; i++)
            {
                int us = squad[i];
                float sx = (36 + i * 2) * 20f, sy = 64f * 20f;
                _simWorld.Store.PosX[us] = sx;
                _simWorld.Store.PosY[us] = sy;
                _simWorld.Store.PrevPosX[us] = sx;
                _simWorld.Store.PrevPosY[us] = sy;
            }
            _camera.FocusWorldPoint(new Vector2(48f * 20f, 64f * 20f), zoom: 0.92f);
            _camera.SetStrategicZoomTier(StrategicZoomTier.TacticalRts, immediate: true);
        }
    }

    private void TriggerWaygateForQa()
    {
        var wg = _simWorld.Waygates;
        if (wg.WaygateCount < 2) return;
        _s12WgSrc = 0;
        _s12WgDst = 1;
        wg.Waygates[_s12WgSrc].OwnerFactionId = 0;
        wg.Waygates[_s12WgSrc].StateFlags = WaygateFlags.Active;
        wg.Waygates[_s12WgDst].OwnerFactionId = 0;
        wg.Waygates[_s12WgDst].StateFlags = WaygateFlags.Active;

        float sx = (wg.Waygates[_s12WgSrc].TileX + 0.5f) * 20f;
        float sy = (wg.Waygates[_s12WgSrc].TileY + 0.5f) * 20f;
        if (_s12CmdSlot >= 0 && (_simWorld.Store.Flags[_s12CmdSlot] & UnitFlags.Active) != 0)
        {
            _simWorld.Store.PosX[_s12CmdSlot] = sx - 36f;
            _simWorld.Store.PosY[_s12CmdSlot] = sy + 14f;
            _simWorld.Store.PrevPosX[_s12CmdSlot] = sx - 36f;
            _simWorld.Store.PrevPosY[_s12CmdSlot] = sy + 14f;
            wg.TryBeginWaygateJump(_simWorld, _s12WgSrc, _s12WgDst, 0, new[] { _s12CmdSlot });
        }
        wg.TryBuildSealPillar(_simWorld, 1, wg.Waygates[_s12WgSrc].TileX + 9, wg.Waygates[_s12WgSrc].TileY);
        _camera.FocusWorldPoint(new Vector2(sx + 50f, sy), zoom: 1.05f);
    }
}

