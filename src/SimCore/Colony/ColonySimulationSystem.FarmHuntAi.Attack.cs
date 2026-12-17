using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    private void StepCitizenCombatMobTarget(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        UnitStore store,
        int ms,
        int mobLv,
        float dt)
    {
        float tx = store.PosX[ms];
        float ty = store.PosY[ms];
        float dx = tx - u.PosX;
        float dy = ty - u.PosY;
        float distSq = dx * dx + dy * dy;

        int citActorIdx = Combat.ActorBuffCooldownStore.CitizenToActorIndex(idx);
        bool isRanged = u.Profile.ClassEnum is ClassId.PhapSu or ClassId.CungThu;
        float atkRange = (_actorStore?.Catalog != null && u.Profile.Enabled != 0)
            ? world.SkillCombat.GetActiveSkillEngageRange(world, citActorIdx, in u.Profile, ms)
            : ((isRanged ? 90f : 30f) + MathF.Max(0f, store.Radius[ms] - 10f));
        float commitRange = Combat.ActorSkillCombatSystem.ComputeApproachCommitRange(atkRange);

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
            if (world.SkillCombat.TryAutoCastForCitizen(world, idx, ms))
            {
                m.AttackCooldownSec = MathF.Max(0.25f, m.ActiveAttackTickCount * ActorMotionSystem.AnimStepSec + 0.10f);
                return;
            }
        }

        byte splash = (byte)(u.Profile.ClassId & 3);
        ActorMotionSystem.StartAttack(ref m, in u.Profile, _actorStore?.Catalog, splash);
        Motions.AttackTrigger?.OnCitizenAttackTriggered(world, idx, ms, splash, 0);

        float atkStat = u.Profile.Attack > 0 ? u.Profile.Attack : 24f;
        float dmg = MathF.Max(12f, atkStat * 0.78f);

        if (world.Combat.RecentVfx.Count < 384)
            world.Combat.RecentVfx.Add(new VfxEvent(isRanged ? VfxKind.Lightning : VfxKind.Beam, u.PosX, u.PosY, tx, ty, 14f, u.TeamId, 0.25f, 0xFFFFCC66u));

        if (world.Registry != null)
        {
            world.Combat.ApplySingleHitForTest(world, world.Registry, ms, dmg, 1.0f, 0.85f, u.TeamId, -1);
        }
        else
        {
            store.Hp[ms] -= dmg;
            if (_actorStore != null && _actorStore.UnitProfiles[ms].Enabled != 0)
            {
                if (dmg >= MathF.Max(20f, store.MaxHp[ms] * 0.14f))
                    ActorMotionSystem.TriggerKnockUp(ref Motions.UnitMotions[ms], doubleJump: false);
                else
                    Motions.UnitMotions[ms].HitFlashSec = ActorMotionSystem.HitFlashDurationSec;
            }
            if (store.Hp[ms] <= 0f)
            {
                world.DespawnUnit(new UnitHandle(ms, store.Gen[ms]));
                world.Combat.KillCount++;
            }
        }

        bool killed = (store.Flags[ms] & UnitFlags.Active) == 0 || store.Hp[ms] <= 0f;
        if (u.Profile.Enabled != 0)
            ActorProgressionSystem.GrantCitizenExp(world, idx, killed ? (uint)(48 + mobLv * 14) : 8u);
        if (killed) { m.HuntTargetKind = 0; m.HuntTargetSlot = -1; m.HuntSearchCooldown = 0; }
        m.AttackCooldownSec = MathF.Max(0.45f, m.ActiveAttackTickCount * ActorMotionSystem.AnimStepSec + 0.25f);
    }

    private static void UpdateStandardCitizenBubble(ref VisualCitizenSlot u)
    {
        u.BubbleIcon = u.Hunger >= 75f ? CitizenBubble.Hungry
            : (u.Mood <= 30f ? CitizenBubble.Sad
            : (u.DiseaseId != CitizenDisease.None ? CitizenBubble.Sick
            : (u.AgeGroup == CitizenAgeGroup.Elder ? CitizenBubble.Elder : CitizenBubble.None)));
    }
}
