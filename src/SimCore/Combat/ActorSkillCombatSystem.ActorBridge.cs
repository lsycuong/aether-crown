using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Combat;

public sealed partial class ActorSkillCombatSystem
{
    private bool ResolveTargetPositionForProjectile(int targetActorIndex, uint targetGen, out float x, out float y, out int height, out float knockZ)
    {
        x = y = knockZ = 0f;
        height = 28;
        SimWorld? w = _activeStepWorld;
        if (w == null || !IsActorAlive(w, targetActorIndex, targetGen)) return false;
        return TryGetActorPosition(w, targetActorIndex, out x, out y, out height, out knockZ);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetActorGen(SimWorld world, int actorIndex)
        => (uint)actorIndex < UnitStore.Capacity
            ? world.Store.Gen[actorIndex]
            : (ActorBuffCooldownStore.IsWorldMonsterActor(actorIndex) ? GetWorldMonsterGen(world, actorIndex) : 0u);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsActorAlive(SimWorld world, int actorIndex, uint expectedGen)
    {
        if ((uint)actorIndex < UnitStore.Capacity)
            return world.Store.Gen[actorIndex] == expectedGen && (world.Store.Flags[actorIndex] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active;
        if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            return (uint)cIdx < (uint)world.Colony.VisualCitizenCount && world.Colony.Citizens[cIdx].Alive != 0;
        }
        if (ActorBuffCooldownStore.IsWorldMonsterActor(actorIndex))
            return IsWorldMonsterAlive(world, actorIndex, expectedGen);
        return false;
    }

    private static bool TryGetActorTeam(SimWorld world, int actorIndex, out int teamId)
    {
        if ((uint)actorIndex < UnitStore.Capacity)
        {
            teamId = world.Store.TeamId[actorIndex];
            return (world.Store.Flags[actorIndex] & UnitFlags.Active) != 0;
        }
        if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount && world.Colony.Citizens[cIdx].Alive != 0)
            {
                teamId = world.Colony.Citizens[cIdx].TeamId;
                return true;
            }
        }
        if (ActorBuffCooldownStore.IsWorldMonsterActor(actorIndex))
        {
            int m = ActorBuffCooldownStore.ActorToWorldMonsterIndex(actorIndex);
            if (world.WorldEcology.Monsters.IsAliveSlot(m))
            {
                teamId = Ecology.WorldMonsterStore.AbyssalTeamId;
                return true;
            }
        }
        teamId = -1;
        return false;
    }

    private static bool TryGetActorPosition(SimWorld world, int actorIndex, out float x, out float y, out int height, out float knockZ)
    {
        if ((uint)actorIndex < UnitStore.Capacity)
        {
            if ((world.Store.Flags[actorIndex] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active)
            {
                x = world.Store.PosX[actorIndex];
                y = world.Store.PosY[actorIndex];
                height = 30;
                knockZ = world.ActorMotions.UnitMotions[actorIndex].JumpZ;
                return true;
            }
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount && world.Colony.Citizens[cIdx].Alive != 0)
            {
                x = world.Colony.Citizens[cIdx].PosX;
                y = world.Colony.Citizens[cIdx].PosY;
                height = 28;
                knockZ = world.ActorMotions.CitizenMotions[cIdx].JumpZ;
                return true;
            }
        }
        else if (ActorBuffCooldownStore.IsWorldMonsterActor(actorIndex))
        {
            return TryGetWorldMonsterPosition(world, actorIndex, out x, out y, out height, out knockZ);
        }
        x = y = knockZ = 0f;
        height = 28;
        return false;
    }

    private static bool TryGetActorState(
        SimWorld world, int actorIndex,
        out ActorProfileData profile, out float x, out float y, out byte dir, out uint gen,
        out bool isDead, out int teamId, out CombatantStats stats)
    {
        if ((uint)actorIndex < UnitStore.Capacity)
        {
            UnitStore st = world.Store;
            UnitFlags f = st.Flags[actorIndex];
            if ((f & UnitFlags.Active) != 0)
            {
                profile = world.Actors.UnitProfiles[actorIndex];
                x = st.PosX[actorIndex];
                y = st.PosY[actorIndex];
                dir = world.ActorMotions.UnitMotions[actorIndex].Direction;
                gen = st.Gen[actorIndex];
                isDead = (f & UnitFlags.Dead) != 0 || st.Hp[actorIndex] <= 0f;
                teamId = st.TeamId[actorIndex];
                bool isEliteOrBoss = (st.CustomFlags[actorIndex] & UnitStore.CustomFlagCommander) != 0 || st.MaxHp[actorIndex] >= 3000f;
                int maxHp = Math.Max(1, (int)MathF.Round(st.MaxHp[actorIndex]));
                int curHp = Math.Max(0, (int)MathF.Round(st.Hp[actorIndex]));
                stats = profile.Enabled != 0
                    ? profile.ToCombatantStats(maxHp, curHp, isEliteOrBoss)
                    : new CombatantStats(24, 10, 10, maxHp, curHp, 0, 0, IsEliteOrBoss: isEliteOrBoss);
                return true;
            }
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount)
            {
                ref readonly VisualCitizenSlot c = ref world.Colony.Citizens[cIdx];
                profile = c.Profile;
                x = c.PosX;
                y = c.PosY;
                dir = world.ActorMotions.CitizenMotions[cIdx].Direction;
                gen = 0u;
                isDead = c.Alive == 0 || c.Hp <= 0f;
                teamId = c.TeamId;
                int maxHp = Math.Max(1, (int)MathF.Round(c.MaxHp));
                int curHp = Math.Max(0, (int)MathF.Round(c.Hp));
                stats = profile.Enabled != 0
                    ? profile.ToCombatantStats(maxHp, curHp)
                    : new CombatantStats(18, 8, 8, maxHp, curHp, 0, 0);
                return true;
            }
        }
        else if (ActorBuffCooldownStore.IsWorldMonsterActor(actorIndex))
        {
            profile = default;
            return TryGetWorldMonsterState(world, actorIndex, out x, out y, out dir, out gen, out isDead, out teamId, out stats);
        }

        profile = default;
        x = y = 0f;
        dir = 0;
        gen = 0u;
        isDead = true;
        teamId = -1;
        stats = default;
        return false;
    }

    private static void SpendActorMp(SimWorld world, int actorIndex, int mpCost)
    {
        if (mpCost <= 0) return;
        if ((uint)actorIndex < UnitStore.Capacity)
        {
            ref ActorProfileData p = ref world.Actors.UnitProfiles[actorIndex];
            p.CurrentMp = Math.Max(0, p.CurrentMp - mpCost);
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount)
            {
                ref ActorProfileData p = ref world.Colony.Citizens[cIdx].Profile;
                p.CurrentMp = Math.Max(0, p.CurrentMp - mpCost);
            }
        }
    }

    private static void HealActorHp(SimWorld world, int actorIndex, int amount)
    {
        if (amount <= 0) return;
        if ((uint)actorIndex < UnitStore.Capacity)
        {
            UnitStore st = world.Store;
            if ((st.Flags[actorIndex] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active)
                st.Hp[actorIndex] = MathF.Min(st.MaxHp[actorIndex], st.Hp[actorIndex] + amount);
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount && world.Colony.Citizens[cIdx].Alive != 0)
            {
                ref VisualCitizenSlot c = ref world.Colony.Citizens[cIdx];
                c.Hp = MathF.Min(c.MaxHp, c.Hp + amount);
            }
        }
    }

    private static void ApplyReflectDamageToCaster(SimWorld world, int casterActorIndex, int reflectDmg)
    {
        if (reflectDmg <= 0) return;
        if ((uint)casterActorIndex < UnitStore.Capacity)
        {
            UnitStore st = world.Store;
            if ((st.Flags[casterActorIndex] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active)
                st.Hp[casterActorIndex] = MathF.Max(1f, st.Hp[casterActorIndex] - reflectDmg);
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(casterActorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(casterActorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount && world.Colony.Citizens[cIdx].Alive != 0)
                world.Colony.Citizens[cIdx].Hp = MathF.Max(1f, world.Colony.Citizens[cIdx].Hp - reflectDmg);
        }
    }

    private static void SetActorAirborne(SimWorld world, int actorIndex, float knockZ, bool suspended)
    {
        if ((uint)actorIndex < UnitStore.Capacity)
            ActorMotionSystem.SetAirborneSuspension(ref world.ActorMotions.UnitMotions[actorIndex], knockZ, suspended);
        else if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            if ((uint)cIdx < ActorMotionStore.CitizenCapacity)
                ActorMotionSystem.SetAirborneSuspension(ref world.ActorMotions.CitizenMotions[cIdx], knockZ, suspended);
        }
        else if (ActorBuffCooldownStore.IsWorldMonsterActor(actorIndex))
        {
            SetWorldMonsterAirborne(world, actorIndex, knockZ, suspended);
        }
    }

    private static void StartActorAttackAnimation(
        SimWorld world, RealmMasterCatalog catalog, int casterIdx, int targetIdx, byte facing, SkillDefinition skill, ushort? overrideTicks)
    {
        byte splash = (byte)Math.Clamp(skill.SplashVariant, 0, 7);
        if ((uint)casterIdx < UnitStore.Capacity)
        {
            ref ActorMotionState m = ref world.ActorMotions.UnitMotions[casterIdx];
            m.Direction = facing;
            ActorMotionSystem.StartAttack(ref m, in world.Actors.UnitProfiles[casterIdx], catalog, splash, overrideTicks);
            world.ActorMotions.AttackTrigger?.OnUnitAttackTriggered(world, casterIdx, targetIdx, splash, skill.SkillId);
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(casterIdx))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(casterIdx);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount)
            {
                ref VisualCitizenSlot c = ref world.Colony.Citizens[cIdx];
                ref ActorMotionState m = ref world.ActorMotions.CitizenMotions[cIdx];
                m.Direction = facing;
                ActorMotionSystem.SyncLegacyCitizenFacing(facing, m.CharFrame, ref c);
                ActorMotionSystem.StartAttack(ref m, in c.Profile, catalog, splash, overrideTicks);
                world.ActorMotions.AttackTrigger?.OnCitizenAttackTriggered(world, cIdx, targetIdx, splash, skill.SkillId);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ComputeEffectiveSkillRange(SimWorld world, int casterIdx, int targetIdx, int baseSkillRange)
    {
        float pad = 0f;
        if ((uint)casterIdx < UnitStore.Capacity)
            pad += MathF.Max(0f, world.Store.Radius[casterIdx] - ActorMotionSystem.CollisionHalfWidth);
        if ((uint)targetIdx < UnitStore.Capacity)
            pad += MathF.Max(0f, world.Store.Radius[targetIdx] - ActorMotionSystem.CollisionHalfWidth);
        else if (ActorBuffCooldownStore.IsWorldMonsterActor(targetIdx))
        {
            int mSlot = ActorBuffCooldownStore.ActorToWorldMonsterIndex(targetIdx);
            if ((uint)mSlot < Ecology.WorldMonsterStore.Capacity)
                pad += MathF.Max(0f, world.WorldEcology.Monsters.FrameWidth[mSlot] * 0.25f - 6f);
        }
        return MathF.Max(26f, baseSkillRange) + pad;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeApproachCommitRange(float effectiveRange)
        => MathF.Max(22f, effectiveRange - Math.Clamp(effectiveRange * 0.22f, 8f, 20f));

    private static void IssueMoveApproachOrder(SimWorld world, int casterIdx, int targetIdx, ref PendingApproachSlot slot)
    {
        if (!TryGetActorPosition(world, targetIdx, out float tx, out float ty, out _, out _)) return;
        slot.LastChaseTargetX = tx;
        slot.LastChaseTargetY = ty;
        if ((uint)casterIdx < UnitStore.Capacity)
        {
            UnitStore st = world.Store;
            if ((st.Flags[casterIdx] & (UnitFlags.Building | UnitFlags.CannotMove)) == 0)
            {
                st.Order[casterIdx] = OrderType.Move;
                st.TargetX[casterIdx] = tx;
                st.TargetY[casterIdx] = ty;
                if ((uint)targetIdx < UnitStore.Capacity)
                {
                    st.TargetSlot[casterIdx] = targetIdx;
                    st.TargetGen[casterIdx] = st.Gen[targetIdx];
                }
            }
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(casterIdx))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(casterIdx);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount)
            {
                world.Colony.Citizens[cIdx].TargetX = tx;
                world.Colony.Citizens[cIdx].TargetY = ty;
            }
        }
    }

    private static void ClearTemporaryApproachOrder(SimWorld world, int casterIdx)
    {
        if ((uint)casterIdx < UnitStore.Capacity)
        {
            UnitStore st = world.Store;
            if (st.Order[casterIdx] == OrderType.Move)
            {
                st.Order[casterIdx] = OrderType.None;
                st.VelX[casterIdx] = 0f;
                st.VelY[casterIdx] = 0f;
            }
        }
    }

    private bool ApplyDamageToActor(SimWorld world, int victimActorIndex, int amount, int attackerActorIndex, int attackerTeam, bool isCrit)
    {
        if (amount <= 0) return true;

        if (ActorBuffCooldownStore.IsCitizenActor(victimActorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(victimActorIndex);
            if ((uint)cIdx >= (uint)world.Colony.VisualCitizenCount) return false;
            ref VisualCitizenSlot c = ref world.Colony.Citizens[cIdx];
            if (c.Alive == 0) return false;
            c.Hp -= amount;
            if (c.Hp > 0f)
            {
                ref ActorMotionState cm = ref world.ActorMotions.CitizenMotions[cIdx];
                if (isCrit) ActorMotionSystem.TriggerKnockUp(ref cm, doubleJump: true);
                else cm.HitFlashSec = ActorMotionSystem.HitFlashDurationSec;
                return true;
            }
            c.Hp = 0f;
            c.Alive = 0;
            ActorMotionSystem.Die(ref world.ActorMotions.CitizenMotions[cIdx]);
            Vfx.SpawnExplosion(c.PosX, c.PosY);
            ClearActor(victimActorIndex);
            GrantKillAndAssistExp(world, attackerActorIndex, attackerTeam, c.PosX, c.PosY, Math.Max(1, (int)c.Profile.Level), isEliteOrBoss: false);
            return false;
        }

        if (ActorBuffCooldownStore.IsWorldMonsterActor(victimActorIndex))
            return ApplyDamageToWorldMonster(world, victimActorIndex, amount, attackerActorIndex, attackerTeam, isCrit);

        if ((uint)victimActorIndex >= UnitStore.Capacity) return false;
        UnitStore store = world.Store;
        if ((store.Flags[victimActorIndex] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active) return false;

        int victimTeam = store.TeamId[victimActorIndex];
        float vx = store.PosX[victimActorIndex];
        float vy = store.PosY[victimActorIndex];
        int victimLv = world.Actors.UnitProfiles[victimActorIndex].Enabled != 0
            ? Math.Max(1, (int)world.Actors.UnitProfiles[victimActorIndex].Level)
            : 1;
        bool isEliteOrBoss = (store.CustomFlags[victimActorIndex] & UnitStore.CustomFlagCommander) != 0 || store.MaxHp[victimActorIndex] >= 3000f;

        store.LastDamagedTick[victimActorIndex] = world.TickNumber;
        if ((uint)attackerActorIndex < UnitStore.Capacity && attackerTeam != victimTeam)
            store.LastAttackerSlot[victimActorIndex] = attackerActorIndex;
        if (attackerTeam != victimTeam)
            world.Combat.RecordExternalCombatDamage(victimTeam, world.TickNumber, amount);

        if (world.TickNumber - store.HpDeltaTick[victimActorIndex] > 45L)
            store.HpDelta[victimActorIndex] = amount;
        else
            store.HpDelta[victimActorIndex] += amount;
        store.HpDeltaTick[victimActorIndex] = world.TickNumber;
        store.Hp[victimActorIndex] -= amount;

        if (store.Hp[victimActorIndex] > 0f)
        {
            if (world.Actors.UnitProfiles[victimActorIndex].Enabled != 0)
            {
                ref ActorMotionState vm = ref world.ActorMotions.UnitMotions[victimActorIndex];
                if (isCrit) ActorMotionSystem.TriggerKnockUp(ref vm, doubleJump: true);
                else vm.HitFlashSec = ActorMotionSystem.HitFlashDurationSec;
            }
            if (world.Registry != null)
                world.Economy.DispatchEvent(world, world.Registry, victimActorIndex, ActionEventType.TookDamage);
            return true;
        }

        RwUnitDef? vDef = world.Registry?.GetUnitById(store.TypeId[victimActorIndex]);
        if (vDef != null && vDef.Core.DisableDeathOnZeroHp) { store.Hp[victimActorIndex] = 1f; return true; }
        if (world.Ecology.TryTriggerPhoenixEggRebirth(world, victimActorIndex)) return true;
        if (world.Mercenaries.HandleNemesisZeroHp(world, victimActorIndex, attackerTeam)) return true;
        if ((store.CustomFlags[victimActorIndex] & UnitStore.CustomFlagCommander) != 0 &&
            world.Commanders.HandleCommanderZeroHp(world, victimActorIndex))
            return true;

        Vfx.SpawnExplosion(vx, vy);
        bool isBld = (store.Flags[victimActorIndex] & UnitFlags.Building) != 0;
        var handle = new UnitHandle(victimActorIndex, store.Gen[victimActorIndex]);
        world.Empire.OnCombatUnitKilled(world, victimActorIndex);
        world.Economy.OnUnitRemoved(world, handle, vDef);
        ClearActor(victimActorIndex);
        world.Actors.ClearUnitSlot(victimActorIndex);
        world.ActorMotions.ClearUnitSlot(victimActorIndex);
        store.Despawn(handle);
        world.Ecology.OnUnitKilled(world, victimActorIndex, vDef, attackerTeam, (uint)attackerActorIndex < UnitStore.Capacity ? attackerActorIndex : -1);
        world.Combat.KillCount++;

        if (attackerTeam >= 0 && attackerTeam != victimTeam)
        {
            TeamState kTeam = world.Economy.GetTeam(attackerTeam);
            if (isBld) kTeam.BuildingsKilled++;
            else kTeam.UnitsKilled++;
        }

        GrantKillAndAssistExp(world, attackerActorIndex, attackerTeam, vx, vy, victimLv, isEliteOrBoss);
        return false;
    }

    private void GrantKillAndAssistExp(SimWorld world, int killerActorIndex, int killerTeam, float vx, float vy, int victimLv, bool isEliteOrBoss)
    {
        uint killXp = (uint)(48 + victimLv * 18) * (isEliteOrBoss ? 4u : 1u);
        if ((uint)killerActorIndex < UnitStore.Capacity)
            ActorProgressionSystem.GrantUnitExp(world, killerActorIndex, killXp);
        else if (ActorBuffCooldownStore.IsCitizenActor(killerActorIndex))
            ActorProgressionSystem.GrantCitizenExp(world, ActorBuffCooldownStore.ActorToCitizenIndex(killerActorIndex), killXp);

        if (killerTeam < 0 || !world.SpatialGrid.HasCells) return;
        uint assistXp = Math.Max(8u, killXp / 4u);
        Span<int> allies = stackalloc int[16];
        int n = world.SpatialGrid.QueryRadius(world.Store, vx, vy, 220f, SpatialHashGrid.PlaneGround, allies);
        int granted = 0;
        for (int i = 0; i < n && granted < 6; i++)
        {
            int slot = allies[i];
            if (slot == killerActorIndex) continue;
            if ((world.Store.Flags[slot] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active) continue;
            if (AreTeamsHostile(world, killerTeam, world.Store.TeamId[slot])) continue;
            if (world.Actors.UnitProfiles[slot].Enabled != 0)
            {
                ActorProgressionSystem.GrantUnitExp(world, slot, assistXp);
                granted++;
            }
        }
    }
}
