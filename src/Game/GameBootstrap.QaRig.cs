using System;
using System.IO;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private float _rigCx;
    private float _rigCy;
    private int _rigChildIdx = -1;
    private UnitHandle _rigKnight;
    private UnitHandle _rigCatapult;
    private UnitHandle _rigWagon;
    private UnitHandle _rigEnemy;

    private void StepRigQa()
    {
        string dir = _qaCaptureDir!;

        void Snap(string fileName)
        {
            Godot.Image? img = GetViewport().GetTexture().GetImage();
            if (img == null) return;
            img.SavePng(Path.Combine(dir, fileName));
            GD.Print($"[QA_RIG] {fileName} zoom={_camera.Zoom.X:F2} tick={_simWorld.TickNumber} citizens={_simWorld.Colony.VisualCitizenCount} dbJson={Rendering.Rig.DragonBonesCurveBank.IsJsonLoaded}");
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
                SetupRigShowcase();
                _camera.FocusWorldPoint(new Vector2(_rigCx, _rigCy + 10f), zoom: 1.75f);
                _camera.SetStrategicZoomTier(StrategicZoomTier.VillageLife, immediate: true);
                _qaStage = 2;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 2:
                if (_qaElapsed < 0.25) return;
                Snap("rig_01_t0_pose.png");
                _qaStage = 3;
                _qaElapsed = 0.0;
                break;

            case 3:
                if (_qaElapsed < 0.35) return;
                Snap("rig_02_t1_walk_wheels.png");
                // Trigger combat & skill swing for Anticipation -> Strike -> Follow-Through
                if (_simWorld.Store.IsAlive(_rigEnemy))
                {
                    if (_simWorld.Store.IsAlive(_rigKnight))
                        _simWorld.IssueAttackTargetOrder(new[] { _rigKnight.Index }, _rigEnemy);
                    if (_simWorld.Store.IsAlive(_rigCatapult))
                        _simWorld.IssueAttackTargetOrder(new[] { _rigCatapult.Index }, _rigEnemy);
                    if (_simWorld.Store.IsAlive(_rigWagon))
                        _simWorld.IssueAttackTargetOrder(new[] { _rigWagon.Index }, _rigEnemy);
                    if (_simWorld.Commanders.Store.CommanderCount > 0)
                        _simWorld.Commanders.TryCastSkill(_simWorld, 0, CommanderSkillSlot.SkillQ, _rigCx + 75f, _rigCy + 20f);
                }
                _qaStage = 4;
                _qaElapsed = 0.0;
                break;

            case 4:
                if (_qaElapsed < 0.45) return;
                Snap("rig_03_t2_attack_fire.png");
                // Inflict Wounded (<30% HP) & Hurt flash on knight + citizen
                if (_simWorld.Store.IsAlive(_rigKnight))
                    _simWorld.Store.Hp[_rigKnight.Index] = _simWorld.Store.MaxHp[_rigKnight.Index] * 0.22f;
                if (_simWorld.Colony.VisualCitizenCount > 0)
                    _simWorld.Colony.Citizens[0].Hp = _simWorld.Colony.Citizens[0].MaxHp * 0.20f;
                _qaStage = 5;
                _qaElapsed = 0.0;
                break;

            case 5:
                if (_qaElapsed < 0.25) return;
                Snap("rig_04_t3_hurt_wounded_damaged.png");
                // Select Child citizen and manually assign Blacksmith job (JobManualLock=1)
                if (_rigChildIdx >= 0)
                {
                    for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
                        _simWorld.Store.Flags[_simWorld.Store.ActiveIndices[i]] &= ~UnitFlags.Selected;
                    _simWorld.Colony.TryAssignCitizenJob(_rigChildIdx, CitizenJobKind.BlacksmithCrafter, lockManual: true);
                    _inGameHud.Snapshot.SelectedCitizenIdx = _rigChildIdx;
                }
                _qaStage = 6;
                _qaFrames = 0;
                _qaElapsed = 0.0;
                break;

            case 6:
                if (_qaFrames < 4) return;
                Snap("rig_05_child_selected_job_ui.png");
                _inGameHud.ToggleDrawer(EmpireDrawerKind.Society);
                _qaStage = 7;
                _qaFrames = 0;
                break;

            case 7:
                if (_qaFrames < 4) return;
                Snap("rig_06_society_f7_jobs.png");
                _inGameHud.CloseActiveDrawer();
                GetTree().Quit(0);
                break;
        }
    }

    private void SetupRigShowcase()
    {
        _aiBrain.GlobalPaused = true;
        var col = _simWorld.Colony;
        float cx = col.Settlements.PosX[0];
        float cy = col.Settlements.PosY[0];
        _rigCx = cx;
        _rigCy = cy;

        // Assign distinct jobs to nearby citizens so tool/hat swapping is visible in village
        _rigChildIdx = -1;
        int jobCycle = 1;
        for (int i = 0; i < col.VisualCitizenCount; i++)
        {
            ref var cu = ref col.Citizens[i];
            if (cu.Alive == 0 || cu.HomeSettlementId != 0) continue;
            if (cu.AgeGroup == CitizenAgeGroup.Child && _rigChildIdx < 0)
            {
                _rigChildIdx = i;
                cu.PosX = cx - 26f;
                cu.PosY = cy + 90f;
                cu.TargetX = cx - 26f;
                cu.TargetY = cy + 90f;
                continue;
            }
            col.TryAssignCitizenJob(i, (CitizenJobKind)(1 + (jobCycle++ % 6)), lockManual: false);
        }

        UnitHandle Spawn(string id, float x, float y, int team = 0, bool instant = true)
        {
            RwUnitDef? def = _unitRegistry.GetUnit(id);
            return def != null ? _simWorld.Economy.SpawnFromDef(_simWorld, def, x, y, team, builtInstant: instant) : UnitHandle.Invalid;
        }

        // Military Squad + Siege Vehicles + Enlarged Buildings (camera-angle staggered spacing)
        UnitHandle s1 = Spawn("t1_spear", cx - 125f, cy + 40f);
        _rigKnight = Spawn("hum_knight", cx - 84f, cy + 62f);
        UnitHandle s2 = Spawn("hum_arbalest", cx - 32f, cy + 44f);
        UnitHandle s3 = Spawn("hum_cleric", cx + 28f, cy + 66f);
        if (s1.IsValid) _simWorld.Store.Heading[s1.Index] = 1.25f;
        if (_rigKnight.IsValid) _simWorld.Store.Heading[_rigKnight.Index] = 1.25f;
        if (s2.IsValid) _simWorld.Store.Heading[s2.Index] = 1.45f;
        if (s3.IsValid) _simWorld.Store.Heading[s3.Index] = 1.65f;

        _rigCatapult = Spawn("hum_catapult", cx + 86f, cy + 102f);
        _rigWagon = Spawn("hum_steamwagon", cx + 156f, cy + 56f);
        if (_rigWagon.IsValid)
            _simWorld.IssueMoveOrder(new[] { _rigWagon.Index }, cx + 104f, cy + 72f);

        Spawn("bld_foundry", cx - 216f, cy - 26f);
        Spawn("bld_aether_sanctum", cx + 225f, cy - 26f);
        UnitHandle ucBarracks = Spawn("bld_barracks", cx - 216f, cy + 106f, instant: false);
        if (ucBarracks.IsValid) _simWorld.Store.BuildProgress[ucBarracks.Index] = 0.45f;

        UnitHandle dmgTower = Spawn("bld_watchtower", cx + 215f, cy + 104f);
        if (dmgTower.IsValid) _simWorld.Store.Hp[dmgTower.Index] = _simWorld.Store.MaxHp[dmgTower.Index] * 0.35f;

        _rigEnemy = Spawn("hum_knight", cx - 14f, cy + 148f, team: 1);
        if (_rigEnemy.IsValid) _simWorld.Store.Heading[_rigEnemy.Index] = -1.57f;
    }
}
