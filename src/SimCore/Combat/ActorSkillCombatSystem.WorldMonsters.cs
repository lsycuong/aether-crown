using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Combat;

public sealed partial class ActorSkillCombatSystem
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetWorldMonsterGen(SimWorld world, int actorIndex)
    {
        int m = ActorBuffCooldownStore.ActorToWorldMonsterIndex(actorIndex);
        return (uint)m < WorldMonsterStore.Capacity ? world.WorldEcology.Monsters.Gen[m] : 0u;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWorldMonsterAlive(SimWorld world, int actorIndex, uint expectedGen)
    {
        int m = ActorBuffCooldownStore.ActorToWorldMonsterIndex(actorIndex);
        return world.WorldEcology.Monsters.IsAliveSlot(m, expectedGen);
    }

    private static bool TryGetWorldMonsterPosition(
        SimWorld world,
        int actorIndex,
        out float x,
        out float y,
        out int height,
        out float knockZ)
    {
        int m = ActorBuffCooldownStore.ActorToWorldMonsterIndex(actorIndex);
        WorldMonsterStore ms = world.WorldEcology.Monsters;
        if (ms.IsAliveSlot(m))
        {
            x = ms.PosX[m];
            y = ms.PosY[m];
            height = Math.Max(24, (int)ms.FrameHeight[m]);
            knockZ = ms.KnockZ[m];
            return true;
        }
        x = y = knockZ = 0f;
        height = 28;
        return false;
    }

    private static bool TryGetWorldMonsterState(
        SimWorld world,
        int actorIndex,
        out float x,
        out float y,
        out byte dir,
        out uint gen,
        out bool isDead,
        out int teamId,
        out CombatantStats stats)
    {
        int m = ActorBuffCooldownStore.ActorToWorldMonsterIndex(actorIndex);
        WorldMonsterStore ms = world.WorldEcology.Monsters;
        if ((uint)m < WorldMonsterStore.Capacity && ms.Active[m] != 0)
        {
            x = ms.PosX[m];
            y = ms.PosY[m];
            dir = ms.Facing[m] >= 0f ? (byte)CharacterDirection.Right : (byte)CharacterDirection.Left;
            gen = ms.Gen[m];
            isDead = ms.State[m] == MonsterState.Dead || ms.Hp[m] <= 0.0;
            teamId = WorldMonsterStore.AbyssalTeamId;
            int maxHp = (int)Math.Clamp(Math.Round(ms.MaxHp[m]), 1.0, int.MaxValue);
            int curHp = (int)Math.Clamp(Math.Round(ms.Hp[m]), 0.0, int.MaxValue);
            stats = new CombatantStats(
                (int)MathF.Round(ms.Attack[m]),
                (int)MathF.Round(ms.Defense[m]),
                (int)MathF.Round(ms.MagicDefense[m]),
                maxHp,
                curHp,
                0,
                0,
                ms.CritChancePct[m],
                0f,
                ms.ArmorPiercePct[m],
                ms.DodgeChancePct[m],
                IsEliteOrBoss: ms.IsBoss[m] != 0);
            return true;
        }

        x = y = 0f;
        dir = 0;
        gen = 0u;
        isDead = true;
        teamId = -1;
        stats = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetWorldMonsterAirborne(SimWorld world, int actorIndex, float knockZ, bool suspended)
    {
        int m = ActorBuffCooldownStore.ActorToWorldMonsterIndex(actorIndex);
        world.WorldEcology.Monsters.SetAirborneKnockZ(m, knockZ, suspended);
    }

    private static bool ApplyDamageToWorldMonster(
        SimWorld world,
        int victimActorIndex,
        int amount,
        int attackerActorIndex,
        int attackerTeam,
        bool isCrit)
    {
        int m = ActorBuffCooldownStore.ActorToWorldMonsterIndex(victimActorIndex);
        uint atkGen = GetActorGen(world, attackerActorIndex);
        bool killed = world.WorldEcology.ApplyDamage(world, m, amount, attackerActorIndex, atkGen, attackerTeam, isCrit, triggerKnockup: isCrit);
        return !killed;
    }

    private static int FindNearestHostileWorldMonster(
        SimWorld world,
        int myTeam,
        float px,
        float py,
        float radius,
        Span<int> scratch)
    {
        if (myTeam == WorldMonsterStore.AbyssalTeamId) return -1;
        WorldMonsterStore ms = world.WorldEcology.Monsters;
        if (ms.AliveCount <= 0) return -1;

        int n = ms.Grid.QueryRadius(ms, px, py, radius, scratch);
        int best = -1;
        float bestDistSq = radius * radius;
        for (int i = 0; i < n; i++)
        {
            int m = scratch[i];
            float dx = ms.PosX[m] - px;
            float dy = ms.PosY[m] - py;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                best = m;
            }
        }
        return best >= 0 ? ActorBuffCooldownStore.WorldMonsterToActorIndex(best) : -1;
    }

    private static int CountWorldMonstersNear(SimWorld world, int myTeam, float cx, float cy, float radius, Span<int> scratch)
    {
        if (myTeam == WorldMonsterStore.AbyssalTeamId) return 0;
        WorldMonsterStore ms = world.WorldEcology.Monsters;
        return ms.AliveCount > 0 ? ms.Grid.QueryRadius(ms, cx, cy, radius, scratch) : 0;
    }

    private static void AppendAoeWorldMonsters(
        SimWorld world,
        int casterTeam,
        int primaryTargetActorIdx,
        float px,
        float py,
        float aoeRadius,
        Span<int> dest,
        ref int count)
    {
        if (casterTeam == WorldMonsterStore.AbyssalTeamId || count >= dest.Length) return;
        WorldMonsterStore ms = world.WorldEcology.Monsters;
        if (ms.AliveCount <= 0) return;

        Span<int> nearby = stackalloc int[32];
        int n = ms.Grid.QueryRadius(ms, px, py, aoeRadius, nearby);
        for (int i = 0; i < n && count < dest.Length; i++)
        {
            int actorIdx = ActorBuffCooldownStore.WorldMonsterToActorIndex(nearby[i]);
            if (actorIdx == primaryTargetActorIdx) continue;
            dest[count++] = actorIdx;
        }
    }
}
