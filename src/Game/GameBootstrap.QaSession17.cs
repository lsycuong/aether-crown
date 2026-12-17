using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.UI;
using Godot;

namespace AetherCrown;

public partial class GameBootstrap
{
    private Vector2 _s17BattleCenter;

    private void StepSession17Qa()
    {
        if (_qaStage == 0)
        {
            GetWindow().Size = new Vector2I(1600, 900);
            LaunchConfiguredMatch(new MatchLaunchConfig
            {
                UseProceduralWorld = true,
                WorldWidth = 1280,
                WorldHeight = 1280,
                MatchSeed = 17017,
                FogEnabled = false,
                FogMode = FogMode.NoFog,
                IsSandboxMode = false,
                StartingCredits = 10000,
                EnableVoidLeviathans = false
            });
            _aiBrain.GlobalPaused = true;

            var ss = _simWorld.Colony.Settlements;
            if (ss.SettlementCount > 0)
            {
                float hx = ss.PosX[0];
                float hy = ss.PosY[0];
                TryPlaceColonyNear(0, ColonyBuildingKind.Tent, hx - 70f, hy + 45f);
                TryPlaceColonyNear(0, ColonyBuildingKind.Kitchen, hx + 68f, hy + 40f);
                TryPlaceColonyNear(0, ColonyBuildingKind.Farm4Season, hx + 85f, hy - 55f);
                for (int i = 0; i < 24; i++)
                {
                    float ang = i * 0.52f;
                    float r = 24f + (i % 4) * 18f;
                    _simWorld.Colony.SpawnVisualCitizen(
                        0, 0, (i & 1) == 0 ? CitizenGender.Male : CitizenGender.Female,
                        (byte)(18 + (i % 35)),
                        hx + MathF.Cos(ang) * r,
                        hy + MathF.Sin(ang) * r,
                        _simWorld.TickNumber + i);
                }
                _camera.FocusWorldPoint(new Vector2(hx, hy), zoom: 1.55f);
            }

            _qaStage = 1;
            _qaFrames = 0;
            return;
        }

        if (_qaStage == 1 && _qaFrames >= 55)
        {
            SaveQa17("01_village_crowded_s17.png");

            var ss = _simWorld.Colony.Settlements;
            float hx = ss.SettlementCount > 0 ? ss.PosX[0] : 420f;
            float hy = ss.SettlementCount > 0 ? ss.PosY[0] : 420f;
            _s17BattleCenter = new Vector2(hx + 290f, hy + 190f);

            int bossIdx = _simWorld.Ecology.SpawnWorldBoss(_simWorld, WorldBossKind.IgnisVex, _s17BattleCenter.X + 75f, _s17BattleCenter.Y - 15f);
            UnitHandle bossH = bossIdx >= 0
                ? new UnitHandle(_simWorld.Ecology.Bosses[bossIdx].BossSlot, _simWorld.Ecology.Bosses[bossIdx].BossGen)
                : default;

            var enemyIds = new[] { "t1_spear", "hum_knight", "hum_arbalest", "hum_steamwagon" };
            for (int i = 0; i < 14; i++)
            {
                var edef = _unitRegistry.GetUnit(enemyIds[i % enemyIds.Length]);
                if (edef == null) continue;
                float ex = _s17BattleCenter.X + 35f + (i % 4) * 26f;
                float ey = _s17BattleCenter.Y - 65f + (i / 4) * 32f;
                UnitHandle eh = _simWorld.SpawnUnitByDef(edef, ex, ey, 1, builtInstant: true);
                if (eh.IsValid && (i % 2 == 0))
                    _simWorld.Store.Hp[eh.Index] = _simWorld.Store.MaxHp[eh.Index] * 0.62f;
            }

            int heroCmdId = _simWorld.Commanders.SpawnHeroCommander(_simWorld, 0, CommanderArchetype.Vaelen, _s17BattleCenter.X - 65f, _s17BattleCenter.Y + 5f);
            var allyIds = new[] { "hum_knight", "hum_arbalest", "t1_spear", "hum_cleric", "hum_paladin_mech" };
            var selectedSlots = new List<int>();
            if (heroCmdId >= 0)
            {
                int heroUnitSlot = _simWorld.Commanders.Store.Commanders[heroCmdId].UnitSlot;
                if (heroUnitSlot >= 0 && _simWorld.Store.IsAlive(new UnitHandle(heroUnitSlot, _simWorld.Store.Gen[heroUnitSlot])))
                {
                    _simWorld.Store.Flags[heroUnitSlot] |= UnitFlags.Selected;
                    selectedSlots.Add(heroUnitSlot);
                }
            }

            for (int i = 0; i < 16; i++)
            {
                var adef = _unitRegistry.GetUnit(allyIds[i % allyIds.Length]);
                if (adef == null) continue;
                float ax = _s17BattleCenter.X - 105f + (i % 4) * 24f;
                float ay = _s17BattleCenter.Y - 65f + (i / 4) * 32f;
                UnitHandle ah = _simWorld.SpawnUnitByDef(adef, ax, ay, 0, builtInstant: true);
                if (!ah.IsValid) continue;

                // Select front 4 allies + hero; leave remaining 12 unselected (half hurt, half intact)
                if (i < 4)
                {
                    _simWorld.Store.Flags[ah.Index] |= UnitFlags.Selected;
                    selectedSlots.Add(ah.Index);
                }
                else if (i % 2 == 1)
                {
                    _simWorld.Store.Hp[ah.Index] = _simWorld.Store.MaxHp[ah.Index] * 0.58f;
                }
            }

            if (bossH.IsValid && selectedSlots.Count > 0)
            {
                _simWorld.IssueAttackTargetOrder(selectedSlots.ToArray(), bossH);
                _unitRenderer.TriggerOrderPulse(new Vector2(_simWorld.Store.PosX[bossH.Index], _simWorld.Store.PosY[bossH.Index]), 1);
            }

            if (bossIdx >= 0)
            {
                ref readonly var b = ref _simWorld.Ecology.Bosses[bossIdx];
                float bx = _simWorld.Store.PosX[b.BossSlot];
                float by = _simWorld.Store.PosY[b.BossSlot];
                _simWorld.Ecology.EmitTelegraph(
                    TelegraphShape.Cone, b.BossSlot, b.BossGen, (byte)b.BossKind,
                    bx, by, MathF.PI, 210f, MathF.PI / 6f, 210f,
                    2.4f, 180f, DamageType.Siege, UnitStatusFlags.Burn, 0xFF4500CCu);
                _simWorld.Ecology.EmitTelegraph(
                    TelegraphShape.Circle, b.BossSlot, b.BossGen, (byte)b.BossKind,
                    _s17BattleCenter.X - 15f, _s17BattleCenter.Y + 25f, 0f, 82f, 0f, 0f,
                    2.4f, 140f, DamageType.Arcane, UnitStatusFlags.Burn, 0xFFB000CCu);
            }

            _camera.FocusWorldPoint(_s17BattleCenter, zoom: 0.95f);
            _qaStage = 2;
            _qaFrames = 0;
            return;
        }

        if (_qaStage == 2 && _qaFrames >= 18)
        {
            SaveQa17("02_combat_tactical_busy_s17.png");
            _camera.FocusWorldPoint(_s17BattleCenter - new Vector2(110f, 70f), zoom: 0.48f);
            _qaStage = 3;
            _qaFrames = 0;
            return;
        }

        if (_qaStage == 3 && _qaFrames >= 20)
        {
            SaveQa17("03_empire_atlas_readability_s17.png");
            GD.Print($"[QA_SESSION17_OK] units={_simWorld.Store.ActiveCount} citizens={_simWorld.Colony.VisualCitizenCount} telegraphs={_simWorld.Ecology.ActiveTelegraphCount} fps={Engine.GetFramesPerSecond():F1}");
            GetTree().Quit(0);
        }
    }

    private void TryPlaceColonyNear(int sid, ColonyBuildingKind kind, float targetX, float targetY)
    {
        for (int attempt = 0; attempt < 24; attempt++)
        {
            float ang = attempt * 0.65f;
            float r = (attempt / 6) * 26f;
            float px = targetX + MathF.Cos(ang) * r;
            float py = targetY + MathF.Sin(ang) * r;
            if (_simWorld.Colony.CanPlaceColonyBuildingAtWorld(_simWorld, sid, kind, px, py))
            {
                _simWorld.Colony.TryConstructColonyBuildingAtWorld(_simWorld, sid, kind, px, py);
                return;
            }
        }
    }

    private void SaveQa17(string fileName)
    {
        string path = Path.Combine(_qaCaptureDir!, fileName);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[QA_S17] saved={path}");
    }
}
