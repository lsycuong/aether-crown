using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    private bool TryAssignWorldMonsterHuntTarget(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        float effRadius,
        float centerX,
        float centerY,
        int citLv,
        bool ignoreLevelBand = false)
    {
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        if (wms.AliveCount <= 0) return false;

        Span<int> worldHits = stackalloc int[24];
        int wn = wms.Grid.QueryRadius(wms, centerX, centerY, effRadius, worldHits);
        int bestWorldMob = -1;
        float bestWorldScore = float.MaxValue;
        bool explicitCombat = ignoreLevelBand ||
                              (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) != 0 ||
                              u.State is CitizenState.AutoHuntMonster or CitizenState.Attack ||
                              u.JobId is CitizenJobKind.MilitiaSoldier or CitizenJobKind.HealerMage;

        for (int i = 0; i < wn; i++)
        {
            int ms = worldHits[i];
            int mobLv = Math.Max(1, (int)wms.Level[ms]);
            if (wms.IsBoss[ms] != 0)
            {
                bool injuredFinish = wms.Hp[ms] < wms.MaxHp[ms] * 0.35;
                if (!ignoreLevelBand && !injuredFinish && (!explicitCombat || citLv < mobLv + 2))
                    continue;
            }
            else if (!explicitCombat && mobLv > citLv + 4)
            {
                continue;
            }
            if (!ignoreLevelBand && Math.Abs(mobLv - citLv) > CitizenHuntLevelBand) continue;
            float dx = wms.PosX[ms] - u.PosX;
            float dy = wms.PosY[ms] - u.PosY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestWorldScore)
            {
                bestWorldScore = d2;
                bestWorldMob = ms;
            }
        }

        if (bestWorldMob < 0) return false;

        m.HuntTargetKind = 3;
        m.HuntTargetSlot = (short)bestWorldMob;
        m.FarmTargetPropSlot = -1;
        u.State = CitizenState.AutoHuntMonster;
        u.TargetX = wms.PosX[bestWorldMob];
        u.TargetY = wms.PosY[bestWorldMob];
        return true;
    }

    private void StepAutoHuntWorldMonster(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        long tick,
        float dt)
    {
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        int ms = m.HuntTargetSlot;
        bool manualTarget = (m.MotionFlags & ActorMotionState.MotionFlagManualCombatTarget) != 0;
        bool manualOrder = manualTarget || (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) != 0 || u.ManualLocked != 0;
        int mobLv = 1;
        bool validMob = ms >= 0 && wms.IsAliveSlot(ms);
        if (validMob)
        {
            mobLv = Math.Max(1, (int)wms.Level[ms]);
            int citLv = Math.Max(1, (int)u.Profile.Level);
            if (!manualTarget)
            {
                float distHomeSq = (wms.PosX[ms] - Settlements.PosX[sid]) * (wms.PosX[ms] - Settlements.PosX[sid]) +
                                   (wms.PosY[ms] - Settlements.PosY[sid]) * (wms.PosY[ms] - Settlements.PosY[sid]);
                bool roamWild = (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) != 0;
                if ((!roamWild && Math.Abs(mobLv - citLv) > CitizenHuntLevelBand) ||
                    (!roamWild && distHomeSq > CitizenHuntGiveUpFromVillagePx * CitizenHuntGiveUpFromVillagePx))
                    validMob = false;
            }
        }

        if (!validMob)
        {
            m.MotionFlags &= unchecked((byte)~ActorMotionState.MotionFlagManualCombatTarget);
            m.HuntTargetKind = 0;
            m.HuntTargetSlot = -1;
            int citLv = Math.Max(1, (int)u.Profile.Level);
            if (manualOrder)
            {
                if (!TryAssignWorldMonsterHuntTarget(world, idx, ref u, ref m, sid, 360f, u.PosX, u.PosY, citLv, ignoreLevelBand: (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) != 0))
                {
                    u.State = CitizenState.Idle;
                    u.PrevTaskState = CitizenState.Idle;
                    u.TargetX = u.PosX;
                    u.TargetY = u.PosY;
                }
                return;
            }
            if (!TryAssignHuntTarget(world, idx, ref u, ref m, sid, radiusPx: 320f, centerX: u.PosX, centerY: u.PosY))
            {
                u.State = CitizenState.FarmResource;
                AssignNextFarmTarget(world, idx, ref u, ref m, sid, tick);
            }
            return;
        }

        float tx = wms.PosX[ms];
        float ty = wms.PosY[ms];
        float dx = tx - u.PosX;
        float dy = ty - u.PosY;
        float distSq = dx * dx + dy * dy;

        int citActorIdx = ActorBuffCooldownStore.CitizenToActorIndex(idx);
        int monsterActorIdx = ActorBuffCooldownStore.WorldMonsterToActorIndex(ms);
        bool isRanged = u.Profile.ClassEnum is ClassId.PhapSu or ClassId.CungThu;
        float atkRange = (_actorStore?.Catalog != null && u.Profile.Enabled != 0)
            ? world.SkillCombat.GetActiveSkillEngageRange(world, citActorIdx, in u.Profile, monsterActorIdx)
            : ((isRanged ? 90f : 30f) + MathF.Max(0f, wms.FrameWidth[ms] * 0.25f - 6f));
        float commitRange = ActorSkillCombatSystem.ComputeApproachCommitRange(atkRange);

        if (m.AnimState == (byte)CharacterAnimState.Attack)
            return;

        bool wasApproaching = u.State == CitizenState.AutoHuntMonster;
        if (m.AttackCooldownSec > 0f)
        {
            if (distSq > commitRange * commitRange)
            {
                u.State = CitizenState.AutoHuntMonster;
                u.TargetX = tx;
                u.TargetY = ty;
                MoveTowards(world, idx, ref u, tx, ty, dt);
            }
            return;
        }

        float triggerRange = (wasApproaching && Motions.CitizenStuckTimer[idx] < 0.25f) ? commitRange : atkRange;
        if (distSq > triggerRange * triggerRange)
        {
            u.State = CitizenState.AutoHuntMonster;
            u.TargetX = tx;
            u.TargetY = ty;
            MoveTowards(world, idx, ref u, tx, ty, dt);
            return;
        }

        u.State = CitizenState.Attack;
        m.Direction = ActorMotionSystem.DirectionFromDelta(dx, dy, m.Direction);
        ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);

        if (_actorStore?.Catalog != null && u.Profile.Enabled != 0)
        {
            if (world.SkillCombat.TryAutoCastForCitizen(world, idx, monsterActorIdx))
            {
                m.AttackCooldownSec = MathF.Max(0.25f, m.ActiveAttackTickCount * ActorMotionSystem.AnimStepSec + 0.10f);
                return;
            }
        }

        byte splash = (byte)(u.Profile.ClassId & 3);
        ActorMotionSystem.StartAttack(ref m, in u.Profile, _actorStore?.Catalog, splash);
        Motions.AttackTrigger?.OnCitizenAttackTriggered(world, idx, monsterActorIdx, splash, 0);

        float atkStat = u.Profile.Attack > 0 ? u.Profile.Attack : 24f;
        double dmg = Math.Max(4.0, atkStat * 0.85 - wms.Defense[ms] * 0.35);
        if (world.Combat.RecentVfx.Count < 384)
            world.Combat.RecentVfx.Add(new VfxEvent(isRanged ? VfxKind.Lightning : VfxKind.Beam, u.PosX, u.PosY, tx, ty, 14f, u.TeamId, 0.25f, 0xFFFFCC66u));

        bool killed = world.WorldEcology.ApplyDamage(world, ms, dmg, ActorBuffCooldownStore.CitizenToActorIndex(idx), 0u, u.TeamId, isCrit: false);
        if (u.Profile.Enabled != 0)
            ActorProgressionSystem.GrantCitizenExp(world, idx, killed ? (uint)(48 + mobLv * 14) : 8u);
        if (killed)
        {
            m.MotionFlags &= unchecked((byte)~ActorMotionState.MotionFlagManualCombatTarget);
            m.HuntTargetKind = 0;
            m.HuntTargetSlot = -1;
            _citizenCarcassGen[idx] = 0;
            m.HuntSearchCooldown = 0;
            if (manualOrder)
            {
                int citLv = Math.Max(1, (int)u.Profile.Level);
                if (!TryAssignWorldMonsterHuntTarget(world, idx, ref u, ref m, sid, 280f, u.PosX, u.PosY, citLv, ignoreLevelBand: (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) != 0))
                {
                    u.State = CitizenState.Idle;
                    u.PrevTaskState = CitizenState.Idle;
                    u.TargetX = u.PosX;
                    u.TargetY = u.PosY;
                }
            }
            else
            {
                bool preferHarvest = u.State == CitizenState.FarmResource || u.JobId == CitizenJobKind.FarmerGatherer;
                if (preferHarvest && TryAssignCarcassHarvestTarget(world, idx, ref u, ref m, sid, u.PosX, u.PosY, maxOriginRadiusPx: 180f))
                    u.State = CitizenState.FarmResource;
            }
        }
        m.AttackCooldownSec = MathF.Max(0.45f, m.ActiveAttackTickCount * ActorMotionSystem.AnimStepSec + 0.25f);
    }

    private bool TryAssignCarcassHarvestTarget(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        float originX,
        float originY,
        float maxOriginRadiusPx)
    {
        WorldCarcassStore cs = world.WorldEcology.Carcasses;
        if (cs.ActiveCount <= 0) return false;

        int slot = cs.FindNearestForVillager(originX, originY, u.PosX, u.PosY, maxOriginRadiusPx);
        if (slot < 0) return false;

        m.HuntTargetKind = 4;
        m.HuntTargetSlot = (short)slot;
        m.FarmTargetPropSlot = -1;
        _citizenCarcassGen[idx] = cs.Gen[slot];
        u.State = CitizenState.FarmResource;
        u.TargetX = cs.PosX[slot];
        u.TargetY = cs.PosY[slot];
        u.StateTimerSec = 0f;
        return true;
    }

    private void StepHarvestWorldCarcass(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        long tick,
        float dt)
    {
        WorldCarcassStore cs = world.WorldEcology.Carcasses;
        int slot = m.HuntTargetSlot;
        uint expectedGen = _citizenCarcassGen[idx];

        if (slot < 0 || !cs.IsActiveSlot(slot, expectedGen))
        {
            m.HuntTargetKind = 0;
            m.HuntTargetSlot = -1;
            _citizenCarcassGen[idx] = 0;
            AssignNextFarmTarget(world, idx, ref u, ref m, sid, tick);
            return;
        }

        if (m.AnimState == (byte)CharacterAnimState.Attack)
        {
            u.StateTimerSec = MathF.Max(0f, u.StateTimerSec - dt);
            return;
        }

        u.TargetX = cs.PosX[slot];
        u.TargetY = cs.PosY[slot];

        float dx = u.TargetX - u.PosX;
        float dy = u.TargetY - u.PosY;
        const float harvestRange = 28f;
        if (dx * dx + dy * dy > harvestRange * harvestRange)
        {
            MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt);
            return;
        }

        if (u.StateTimerSec > 0f)
        {
            u.StateTimerSec -= dt;
            return;
        }

        m.Direction = ActorMotionSystem.DirectionFromDelta(dx, dy, m.Direction);
        ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
        ActorMotionSystem.StartAttack(ref m, in u.Profile, _actorStore?.Catalog, splashType: 0, overrideAttackTicks: 8);
        u.StateTimerSec = 1.15f;

        if (((idx + tick) % 4) == 0)
            TryAddCitizenSound(world, "civ_hoe_dig", u.PosX, u.PosY);

        if (world.WorldEcology.TryHarvestCarcass(
                world, slot, expectedGen, drainAmount: 12f, sid, u.TeamId,
                out CarcassStage stage, out _, out bool toBones, out bool depleted))
        {
            if (u.Profile.Enabled != 0)
                ActorProgressionSystem.GrantCitizenExp(world, idx, stage == CarcassStage.Meat ? 9u : 11u);

            if (depleted)
            {
                m.HuntTargetKind = 0;
                m.HuntTargetSlot = -1;
                _citizenCarcassGen[idx] = 0;
            }
            else if (toBones)
            {
                // Meat exhausted -> same carcass slot is now Stage == Bones; keep same HuntTargetSlot & Gen!
                u.StateTimerSec = 0.75f;
            }
        }
    }

    public bool TryCommandCitizenHuntWorldMonster(SimWorld world, int citizenIdx, int monsterSlot)
    {
        if ((uint)citizenIdx >= (uint)VisualCitizenCount) return false;
        ref var u = ref Citizens[citizenIdx];
        if (u.Alive == 0 || u.AgeGroup == CitizenAgeGroup.Child || u.State == CitizenState.Strike) return false;
        if (!world.WorldEcology.Monsters.IsAliveSlot(monsterSlot)) return false;

        if (TryCommandCitizenHuntWorldMonsterTarget(world, citizenIdx, monsterSlot))
            return true;
        return false;
    }

    private bool TryCommandCitizenHuntWorldMonsterTarget(SimWorld world, int citizenIdx, int monsterSlot)
    {
        _boundWorld = world;
        CancelCitizenCurrentTask(citizenIdx, lockManualIdle: false);
        SwitchCitizenCareerForTask(citizenIdx, CitizenJobKind.MilitiaSoldier, unlockManual: true);
        ref var u = ref Citizens[citizenIdx];
        ref ActorMotionState m = ref Motions.CitizenMotions[citizenIdx];
        m.HuntTargetKind = 3;
        m.HuntTargetSlot = (short)monsterSlot;
        m.FarmTargetPropSlot = -1;
        m.HuntSearchCooldown = 0;
        m.MotionFlags = ActorMotionState.MotionFlagManualCombatTarget;
        u.State = CitizenState.AutoHuntMonster;
        u.PrevTaskState = CitizenState.AutoHuntMonster;
        u.StateTimerSec = 28f;
        u.ManualLocked = 1;
        u.TargetX = world.WorldEcology.Monsters.PosX[monsterSlot];
        u.TargetY = world.WorldEcology.Monsters.PosY[monsterSlot];
        return true;
    }

    public bool TryCommandCitizenFarmWorldProp(SimWorld world, int citizenIdx, float worldX, float worldY)
    {
        if (world.CurrentMap == null || (uint)citizenIdx >= (uint)VisualCitizenCount) return false;
        ref var u = ref Citizens[citizenIdx];
        if (u.Alive == 0 || u.AgeGroup == CitizenAgeGroup.Child || u.State == CitizenState.Strike) return false;

        int tx = Math.Clamp((int)(worldX / world.CurrentMap.TileWidth), 0, world.CurrentMap.Width - 1);
        int ty = Math.Clamp((int)(worldY / world.CurrentMap.TileHeight), 0, world.CurrentMap.Height - 1);
        BuildingAndPropStore props = world.Props;

        int bestProp = -1;
        float bestD2 = 20f * 20f;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int slot = props.FindPropAtTile(tx + dx, ty + dy);
                if (slot < 0 || props.IsHarvestable[slot] == 0 || props.Amount[slot] <= 0.01f) continue;
                float px = props.WorldX[slot] - worldX;
                float py = props.WorldY[slot] - worldY;
                float d2 = px * px + py * py;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    bestProp = slot;
                }
            }
        }

        if (bestProp < 0) return false;
        _boundWorld = world;
        CancelCitizenCurrentTask(citizenIdx, lockManualIdle: false);
        CitizenJobKind propCareer = props.Kind[bestProp] switch
        {
            Map.PropKind.Tree => CitizenJobKind.BuilderForester,
            Map.PropKind.Rock or Map.PropKind.AetherDeposit => CitizenJobKind.BlacksmithCrafter,
            _ => CitizenJobKind.FarmerGatherer
        };
        SwitchCitizenCareerForTask(citizenIdx, propCareer, unlockManual: true);
        ref ActorMotionState m = ref Motions.CitizenMotions[citizenIdx];
        m.FarmTargetPropSlot = (short)bestProp;
        m.HuntTargetKind = 0;
        m.HuntTargetSlot = -1;
        u.State = CitizenState.FarmResource;
        u.PrevTaskState = CitizenState.FarmResource;
        u.StateTimerSec = 24f;
        u.TargetX = props.WorldX[bestProp];
        u.TargetY = props.WorldY[bestProp];
        return true;
    }
}
