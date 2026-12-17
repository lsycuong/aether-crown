using System;
using System.IO;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private float _monCx;
    private float _monCy;
    private int _monBossIdx = -1;
    private int _monHiveIdx = -1;
    private int _monHiveDmgIdx = -1;

    private void StepMonstersQa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_MONSTERS] {fileName} tick={_simWorld.TickNumber} bossHp={GetBossHpStr()} season={_simWorld.Ecology.Season.CurrentSeason} eclipse={_simWorld.Ecology.Eclipse.Phase}");
        }

        string GetBossHpStr()
        {
            if (_monBossIdx < 0) return "none";
            ref readonly var b = ref _simWorld.Ecology.Bosses[_monBossIdx];
            return b.Active != 0 ? $"{_simWorld.Store.Hp[b.BossSlot]:0}/{_simWorld.Store.MaxHp[b.BossSlot]:0}" : "dead";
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
                    MatchSeed = 4242,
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
                SetupMonstersShowcase();
                _camera.FocusWorldPoint(new Vector2(_monCx + 20f, _monCy), zoom: 1.40f);
                _qaStage = 2;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 2:
                if (_qaElapsed < 0.30) return;
                Snap("mon_01_winter_boss_wings_open.png");
                _qaStage = 3;
                _qaElapsed = 0.0;
                break;

            case 3:
                if (_qaElapsed < 0.35) return;
                // Trigger Blood Eclipse + Boss Line/Cone Telegraph + Roar Jaw!
                _simWorld.Ecology.TriggerBloodEclipseNow(_simWorld);
                if (_monBossIdx >= 0)
                {
                    ref var b = ref _simWorld.Ecology.Bosses[_monBossIdx];
                    if (b.Active != 0)
                    {
                        float bx = _simWorld.Store.PosX[b.BossSlot];
                        float by = _simWorld.Store.PosY[b.BossSlot];
                        _simWorld.Ecology.EmitTelegraph(
                            TelegraphShape.Line, b.BossSlot, b.BossGen, (byte)b.BossKind,
                            bx, by, 0.25f, 44f, 0f, 340f, 2.2f, 260f,
                            DamageType.Arcane, UnitStatusFlags.Corrode, 0xCC33FFFFu);
                        _simWorld.Ecology.EmitTelegraph(
                            TelegraphShape.Circle, b.BossSlot, b.BossGen, (byte)b.BossKind,
                            bx + 150f, by + 55f, 0f, 95f, 0f, 0f, 2.0f, 180f,
                            DamageType.Siege, UnitStatusFlags.Burn, 0xFF5522FFu);
                    }
                }
                _qaStage = 4;
                _qaElapsed = 0.0;
                break;

            case 4:
                if (_qaElapsed < 0.35) return;
                Snap("mon_02_blood_eclipse_telegraph_jaw.png");
                _qaStage = 5;
                _qaElapsed = 0.0;
                break;

            case 5:
                if (_qaElapsed < 0.35) return;
                // Drop Vael-Nyx below 65% HP -> Phase 2 Void Pillars + Interrupt Window!
                if (_monBossIdx >= 0)
                {
                    ref var b = ref _simWorld.Ecology.Bosses[_monBossIdx];
                    if (b.Active != 0)
                    {
                        _simWorld.Store.Hp[b.BossSlot] = _simWorld.Store.MaxHp[b.BossSlot] * 0.62f;
                        b.InterruptRemainingTicks = 75;
                    }
                }
                _qaStage = 6;
                _qaElapsed = 0.0;
                break;

            case 6:
                if (_qaElapsed < 0.35) return;
                Snap("mon_03_phase2_pillars_interrupt_ring.png");
                // Focus close-up on Living Hives (T4 spawn-charging + <50% HP cracked/smoking)
                if (_monHiveIdx >= 0)
                {
                    _simWorld.Ecology.Hives[_monHiveIdx].SpawnCharge01 = 0.92f;
                    _camera.FocusWorldPoint(new Vector2(_simWorld.Ecology.Hives[_monHiveIdx].PosX + 55f, _simWorld.Ecology.Hives[_monHiveIdx].PosY), zoom: 1.65f);
                }
                _qaStage = 7;
                _qaElapsed = 0.0;
                break;

            case 7:
                if (_qaElapsed < 0.35) return;
                Snap("mon_04_living_hives_pulse_cracks.png");
                GetTree().Quit(0);
                break;
        }
    }

    private void SetupMonstersShowcase()
    {
        _aiBrain.GlobalPaused = true;
        var col = _simWorld.Colony;
        float cx = col.Settlements.PosX[0];
        float cy = col.Settlements.PosY[0];
        _monCx = cx + 240f;
        _monCy = cy;

        // Enable Winter snow + frozen open farms
        _simWorld.Ecology.SetSeason(_simWorld, SeasonKind.Winter, immediateVisual: true);
        _simWorld.Clock.SetTimeOfDay(0.35f);

        // Spawn Vael-Nyx World Boss + Ignis-Vex nearby + Abyssal guard pack
        _monBossIdx = _simWorld.Ecology.SpawnWorldBoss(_simWorld, WorldBossKind.VaelNyx, _monCx - 40f, _monCy - 10f);
        _simWorld.Ecology.SpawnWorldBoss(_simWorld, WorldBossKind.IgnisVex, _monCx + 150f, _monCy - 90f);

        // Spawn 2 Living Hives near village perimeter: 1 T4 charging spawn, 1 <50% HP cracked & smoking!
        _monHiveIdx = _simWorld.Ecology.SpawnHive(_simWorld, HiveArchetypeKind.AbyssalRift, _monCx - 175f, _monCy + 95f, initialTier: 4);
        _monHiveDmgIdx = _simWorld.Ecology.SpawnHive(_simWorld, HiveArchetypeKind.Mycelium, _monCx - 35f, _monCy + 105f, initialTier: 3);
        if (_monHiveDmgIdx >= 0)
        {
            int slot = _simWorld.Ecology.Hives[_monHiveDmgIdx].UnitSlot;
            if (slot >= 0)
            {
                _simWorld.Store.Hp[slot] = _simWorld.Store.MaxHp[slot] * 0.36f;
                _simWorld.Ecology.Hives[_monHiveDmgIdx].Hp = _simWorld.Store.Hp[slot];
            }
        }

        // Spawn player army engaging Boss
        void SpawnFriendly(string id, float x, float y)
        {
            RwUnitDef? d = _unitRegistry.GetUnit(id);
            if (d != null) _simWorld.Economy.SpawnFromDef(_simWorld, d, x, y, 0, builtInstant: true);
        }
        SpawnFriendly("hum_knight", _monCx + 95f, _monCy + 35f);
        SpawnFriendly("hum_knight", _monCx + 115f, _monCy + 55f);
        SpawnFriendly("hum_arbalest", _monCx + 145f, _monCy + 35f);
        SpawnFriendly("hum_cleric", _monCx + 165f, _monCy + 55f);
        SpawnFriendly("hum_steamwagon", _monCx + 135f, _monCy + 85f);
    }
}
