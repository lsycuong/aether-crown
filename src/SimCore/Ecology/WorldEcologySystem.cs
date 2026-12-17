using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.SimCore.Ecology;

/// <summary>
/// Zero-alloc simulation driver for <see cref="WorldMonsterStore"/> and <see cref="WorldNpcStore"/>:
/// 30 Hz monster FSM (Idle -> Roam -> Chase -> Attack -> Dead -> Respawn), 1:1 20 Hz KnockZ &amp; HitFlash,
/// terrain slide / flying movement, Blood Eclipse frenzy integration, and XP/loot progression.
/// </summary>
public sealed partial class WorldEcologySystem
{
    public readonly WorldMonsterStore Monsters = new();
    public readonly WorldNpcStore Npcs = new();
    public readonly WorldCarcassStore Carcasses = new();

    public bool UseOriginalBossStats { get; set; }
    public bool Enabled { get; set; } = true;
    public long MonsterKillsTotal { get; private set; }
    public int BossKillsTotal { get; private set; }
    public int BloodEclipseWavesSpawned { get; private set; }

    private uint _rngState = 0x73D2_1049u;
    private int _lastEclipseCycleId = -1;

    public void Reset(int matchSeed)
    {
        Monsters.Clear();
        Npcs.Clear();
        Carcasses.Clear();
        MonsterKillsTotal = 0;
        BossKillsTotal = 0;
        BloodEclipseWavesSpawned = 0;
        WildSurgeWavesSpawned = 0;
        _wildSurgeTimerSec = 0f;
        _lastEclipseCycleId = -1;
        _rngState = (uint)(matchSeed ^ 0x4B1D_3291);
        if (_rngState == 0) _rngState = 0x9E37_79B9u;
    }

    public void PopulateFromCatalog(SimWorld world, RealmMasterCatalog? catalog, bool? useOriginalBossStats = null)
    {
        if (catalog == null || world.CurrentMap == null) return;
        if (useOriginalBossStats.HasValue)
            UseOriginalBossStats = useOriginalBossStats.Value;
        WorldEcologySpawner.PopulateWorld(world, catalog, Monsters, Npcs, world.MatchSeed, UseOriginalBossStats);
    }

    public void Step(SimWorld world, float dt)
    {
        if (!Enabled || dt <= 0f) return;

        // 1. Rebuild 0-alloc 64 px spatial grid before AI/Colony/Skill lookups
        Monsters.Grid.Rebuild(Monsters);

        // 2. Step NPC animation clocks & carcass decay timers
        int npcCount = Npcs.ActiveCount;
        for (int i = 0; i < npcCount; i++)
        {
            int s = Npcs.ActiveSlots[i];
            if (Npcs.Active[s] != 0)
                Npcs.AnimTimeSec[s] += dt;
        }
        Carcasses.StepDecay(dt);

        // 3. Blood Eclipse wave surge hook + periodic wild monster surges
        bool eclipseActive = world.Ecology.IsBloodEclipseActive;
        if (eclipseActive && world.Ecology.Eclipse.EclipseCount != _lastEclipseCycleId)
        {
            _lastEclipseCycleId = world.Ecology.Eclipse.EclipseCount;
            SpawnBloodEclipseSurgePack(world);
        }
        StepPeriodicWildSurge(world, dt);

        float eclipseSpeedMult = eclipseActive ? 1.20f : 1.0f;
        float eclipseAggroMult = eclipseActive ? 1.25f : 1.0f;
        RwTmxMap? map = world.CurrentMap;
        PathLayerGrid? land = map != null ? world.Pathing.GetLayer(MovementType.Land) : null;
        int mapW = map?.Width ?? 256;
        int mapH = map?.Height ?? 256;
        int tileW = map?.TileWidth ?? 24;
        int tileH = map?.TileHeight ?? 24;
        float maxBoundX = MathF.Max(48f, (mapW - 1) * tileW - 12f);
        float maxBoundY = MathF.Max(48f, (mapH - 1) * tileH - 12f);

        int count = Monsters.ActiveCount;
        for (int i = 0; i < count; i++)
        {
            int m = Monsters.ActiveSlots[i];
            if (Monsters.Active[m] == 0) continue;

            Monsters.AnimTimeSec[m] += dt;

            if (Monsters.State[m] == MonsterState.Dead)
            {
                Monsters.RespawnTimerSec[m] -= dt;
                if (Monsters.RespawnTimerSec[m] <= 0f)
                    RespawnMonster(world, m);
                continue;
            }

            // Hit flash + hurt timers (1:1 20Hz slice behavior)
            if (Monsters.HitFlashTimerSec[m] > 0f)
                Monsters.HitFlashTimerSec[m] = MathF.Max(0f, Monsters.HitFlashTimerSec[m] - dt);
            if (Monsters.HurtTimerSec[m] > 0f)
                Monsters.HurtTimerSec[m] = MathF.Max(0f, Monsters.HurtTimerSec[m] - dt);
            if (Monsters.AttackCooldownTimerSec[m] > 0f)
                Monsters.AttackCooldownTimerSec[m] = MathF.Max(0f, Monsters.AttackCooldownTimerSec[m] - dt);

            // 1:1 20Hz normalized KnockZ arc
            if (Monsters.IsSuspendedAirborne[m] == 0 && (Monsters.KnockZ[m] < 0f || Monsters.KnockDz[m] != 0f))
            {
                float tickFrac = dt / 0.05f;
                Monsters.KnockZ[m] += Monsters.KnockDz[m] * tickFrac;
                Monsters.KnockDz[m] += 2.0f * tickFrac;
                if (Monsters.KnockZ[m] >= 0f)
                {
                    Monsters.KnockZ[m] = 0f;
                    Monsters.KnockDz[m] = 0f;
                }
            }

            // Buff CC lock check (Stun, Petrify, Freeze, Cung5 airborne lift)
            int actorIdx = ActorBuffCooldownStore.WorldMonsterToActorIndex(m);
            ActorBuffModifiers mods = world.SkillCombat.Buffs.GetModifiers(actorIdx);
            if (mods.IsCrowdControlled || Monsters.IsSuspendedAirborne[m] != 0)
                continue;

            if (Monsters.IsBoss[m] != 0)
                StepBossEscortLeadership(world, m, dt);
            else
                EnforceWardExclusionIfUnescorted(world, m, maxBoundX, maxBoundY, tileW, tileH);

            StepMonsterAi(world, m, dt, in mods, eclipseSpeedMult, eclipseAggroMult, land, mapW, mapH, tileW, tileH, maxBoundX, maxBoundY);
        }
    }

    private void RespawnMonster(SimWorld world, int m)
    {
        WorldEcologySpawner.RelocateMonsterOnRespawn(world, Monsters, m, ref _rngState);
        Monsters.PosX[m] = Monsters.SpawnX[m];
        Monsters.PosY[m] = Monsters.SpawnY[m];
        Monsters.RoamTargetX[m] = Monsters.SpawnX[m];
        Monsters.RoamTargetY[m] = Monsters.SpawnY[m];
        Monsters.Hp[m] = Monsters.MaxHp[m];
        Monsters.State[m] = MonsterState.Idle;
        Monsters.StateTimerSec[m] = 1.0f + NextFloat() * 1.4f;
        Monsters.AttackCooldownTimerSec[m] = 0f;
        Monsters.HurtTimerSec[m] = 0f;
        Monsters.HitFlashTimerSec[m] = 0f;
        Monsters.RespawnTimerSec[m] = 0f;
        Monsters.KnockZ[m] = 0f;
        Monsters.KnockDz[m] = 0f;
        Monsters.IsSuspendedAirborne[m] = 0;
        Monsters.TargetActorIndex[m] = -1;
        Monsters.TargetGen[m] = 0;
        Monsters.TargetColonyBuildingIdx[m] = -1;
        Monsters.EscortBossSlot[m] = -1;
        Monsters.EscortBossGen[m] = 0;
        Monsters.BossRallyCooldownSec[m] = 0f;
        Monsters.BossEscortCount[m] = 0;
        Monsters.LastAttackerActorIndex[m] = -1;
        Monsters.LastAttackerGen[m] = 0;
        Monsters.SecondAttackerActorIndex[m] = -1;
        Monsters.SecondAttackerGen[m] = 0;
        Monsters.PrimaryDamageDealt[m] = 0f;
        Monsters.SecondDamageDealt[m] = 0f;
        Monsters.AliveCount++;
    }

    private void StepMonsterAi(
        SimWorld world,
        int m,
        float dt,
        in ActorBuffModifiers mods,
        float eclipseSpeedMult,
        float eclipseAggroMult,
        PathLayerGrid? land,
        int mapW,
        int mapH,
        int tileW,
        int tileH,
        float maxBoundX,
        float maxBoundY)
    {
        float x = Monsters.PosX[m];
        float y = Monsters.PosY[m];
        float sx = Monsters.SpawnX[m];
        float sy = Monsters.SpawnY[m];
        bool isEscortingBoss = IsLedByAliveBoss(m);
        float leashSq = Monsters.LeashRange[m] * Monsters.LeashRange[m];
        float distSpawnSq = (x - sx) * (x - sx) + (y - sy) * (y - sy);

        // Enforce leash when chasing/attacking away from home tether (bypassed while actively escorting a Boss)
        int targetIdx = Monsters.TargetActorIndex[m];
        if (!isEscortingBoss && targetIdx >= 0 && distSpawnSq > leashSq)
        {
            ClearTargetAndReturnHome(m);
            targetIdx = -1;
        }
        else if (targetIdx >= 0)
        {
            if (!TryGetTargetPos(world, targetIdx, Monsters.TargetGen[m], out float tx, out float ty))
            {
                ClearTargetAndReturnHome(m);
                targetIdx = -1;
            }
            else if (!CanMonsterEnterWard(m) && world.Colony.Settlements.IsPointInsideAnyWard(tx, ty, 0f))
            {
                ClearTargetAndReturnHome(m);
                targetIdx = -1;
            }
            else if (!isEscortingBoss)
            {
                float tSpawnSq = (tx - sx) * (tx - sx) + (ty - sy) * (ty - sy);
                if (tSpawnSq > leashSq * 1.25f)
                {
                    ClearTargetAndReturnHome(m);
                    targetIdx = -1;
                }
            }
        }

        // Staggered aggro acquisition every 8 ticks per monster (0-alloc)
        if (targetIdx < 0 && Monsters.TargetColonyBuildingIdx[m] < 0 && Monsters.AggroRange[m] > 0f && (((world.TickNumber + m) & 7) == 0))
        {
            float effAggro = Monsters.AggroRange[m] * eclipseAggroMult;
            if (TryFindAggroTarget(world, m, x, y, effAggro, out int foundIdx, out uint foundGen))
            {
                Monsters.TargetActorIndex[m] = foundIdx;
                Monsters.TargetGen[m] = foundGen;
                targetIdx = foundIdx;
            }
            else if (Monsters.IsBoss[m] != 0 || isEscortingBoss)
            {
                float bldRange = Monsters.IsBoss[m] != 0 ? MathF.Max(effAggro, BossBuildingAggroRangePx) : effAggro;
                if (TryFindTargetColonyBuilding(world, m, x, y, bldRange, out int bldIdx))
                    Monsters.TargetColonyBuildingIdx[m] = bldIdx;
            }
            else
            {
                // Unescorted normal monster can only target buildings OUTSIDE any protective ward
                if (TryFindTargetColonyBuilding(world, m, x, y, effAggro, out int bldIdx))
                    Monsters.TargetColonyBuildingIdx[m] = bldIdx;
            }
        }

        float moveMult = eclipseSpeedMult;

        if (targetIdx >= 0 && TryGetTargetPos(world, targetIdx, Monsters.TargetGen[m], out float targetX, out float targetY))
        {
            float dx = targetX - x;
            float dy = targetY - y;
            float distSq = dx * dx + dy * dy;
            float atkRange = Monsters.AttackRange[m];

            if (MathF.Abs(dx) > 0.5f)
                Monsters.Facing[m] = dx >= 0f ? 1f : -1f;

            if (distSq <= atkRange * atkRange)
            {
                Monsters.State[m] = MonsterState.Attack;
                if (Monsters.AttackCooldownTimerSec[m] <= 0f)
                {
                    Monsters.AttackCooldownTimerSec[m] = Monsters.AttackCooldownSec[m];
                    ApplyMonsterAttackHit(world, m, targetIdx);
                }
                return;
            }

            if (Monsters.CanMove[m] != 0)
            {
                Monsters.State[m] = MonsterState.Chase;
                MoveMonsterStep(world, m, x, y, dx, dy, Monsters.MoveSpeed[m] * moveMult * dt, land, mapW, mapH, tileW, tileH, maxBoundX, maxBoundY);
                return;
            }
        }

        // Colony building siege attack (Bosses & Boss-led escorts can siege inside wards; unescorted only outside wards)
        if (Monsters.TargetColonyBuildingIdx[m] >= 0 &&
            StepMonsterColonyBuildingAttack(world, m, x, y, dt, moveMult, land, mapW, mapH, tileW, tileH, maxBoundX, maxBoundY))
        {
            return;
        }

        // Boss-led escort follows its Boss closely if currently idle
        if (isEscortingBoss && Monsters.CanMove[m] != 0)
        {
            int bossSlot = Monsters.EscortBossSlot[m];
            float bdx = Monsters.PosX[bossSlot] - x;
            float bdy = Monsters.PosY[bossSlot] - y;
            if (bdx * bdx + bdy * bdy > 52f * 52f)
            {
                Monsters.State[m] = MonsterState.Chase;
                MoveMonsterStep(world, m, x, y, bdx, bdy, Monsters.MoveSpeed[m] * 1.10f * moveMult * dt, land, mapW, mapH, tileW, tileH, maxBoundX, maxBoundY);
                return;
            }
        }

        // Idle <-> Roam cycle
        Monsters.StateTimerSec[m] -= dt;
        if (Monsters.State[m] == MonsterState.Roam && Monsters.CanMove[m] != 0)
        {
            float dx = Monsters.RoamTargetX[m] - x;
            float dy = Monsters.RoamTargetY[m] - y;
            if (dx * dx + dy * dy <= 36f || Monsters.StateTimerSec[m] <= 0f)
            {
                Monsters.State[m] = MonsterState.Idle;
                Monsters.StateTimerSec[m] = 0.25f + NextFloat() * 0.65f;
                return;
            }

            bool moved = MoveMonsterStep(world, m, x, y, dx, dy, Monsters.MoveSpeed[m] * 0.72f * moveMult * dt, land, mapW, mapH, tileW, tileH, maxBoundX, maxBoundY);
            if (!moved)
            {
                Monsters.State[m] = MonsterState.Idle;
                Monsters.StateTimerSec[m] = 0.25f + NextFloat() * 0.55f;
            }
        }
        else
        {
            Monsters.State[m] = MonsterState.Idle;
            if (Monsters.StateTimerSec[m] <= 0f)
            {
                if (Monsters.CanMove[m] != 0 && Monsters.PatrolRadius[m] > 4f)
                {
                    float ang = NextFloat() * MathF.Tau;
                    float rad = (0.35f + NextFloat() * 0.65f) * Monsters.PatrolRadius[m];
                    Monsters.RoamTargetX[m] = Math.Clamp(sx + MathF.Cos(ang) * rad, tileW * 1.5f, maxBoundX);
                    Monsters.RoamTargetY[m] = Math.Clamp(sy + MathF.Sin(ang) * rad, tileH * 1.5f, maxBoundY);
                    Monsters.State[m] = MonsterState.Roam;
                    Monsters.StateTimerSec[m] = 2.0f + NextFloat() * 2.4f;
                }
                else
                {
                    Monsters.StateTimerSec[m] = 0.6f + NextFloat() * 0.8f;
                }
            }
        }
    }

    private void ClearTargetAndReturnHome(int m)
    {
        Monsters.TargetActorIndex[m] = -1;
        Monsters.TargetGen[m] = 0;
        Monsters.TargetColonyBuildingIdx[m] = -1;
        if (Monsters.CanMove[m] != 0)
        {
            Monsters.RoamTargetX[m] = Monsters.SpawnX[m];
            Monsters.RoamTargetY[m] = Monsters.SpawnY[m];
            Monsters.State[m] = MonsterState.Roam;
            Monsters.StateTimerSec[m] = 2.5f;
        }
        else
        {
            Monsters.State[m] = MonsterState.Idle;
            Monsters.StateTimerSec[m] = 1.0f;
        }
    }

    private bool MoveMonsterStep(
        SimWorld world,
        int m,
        float x,
        float y,
        float dx,
        float dy,
        float stepPx,
        PathLayerGrid? land,
        int mapW,
        int mapH,
        int tileW,
        int tileH,
        float maxBoundX,
        float maxBoundY)
    {
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len <= 0.001f || stepPx <= 0f) return false;
        float scale = MathF.Min(1f, stepPx / len);
        float vx = dx * scale;
        float vy = dy * scale;

        if (MathF.Abs(vx) > 0.05f)
            Monsters.Facing[m] = vx >= 0f ? 1f : -1f;

        float nx, ny;
        bool moved;
        if (Monsters.IsFlying[m] != 0 || land == null)
        {
            nx = Math.Clamp(x + vx, tileW * 1.25f, maxBoundX);
            ny = Math.Clamp(y + vy, tileH * 1.25f, maxBoundY);
            moved = MathF.Abs(nx - x) + MathF.Abs(ny - y) > 0.01f;
        }
        else
        {
            moved = ActorMotionSystem.TrySlideMove(land, x, y, vx, vy, tileW, tileH, out float ox, out float oy, 8f, 6f);
            nx = Math.Clamp(ox, tileW * 1.25f, maxBoundX);
            ny = Math.Clamp(oy, tileH * 1.25f, maxBoundY);
        }

        // Enforce Protective Formation Ward boundary for normal unescorted monsters (axis-slide along outer wall)
        if (!CanMonsterEnterWard(m))
        {
            SettlementStore ss = world.Colony.Settlements;
            if (ss.IsPointInsideAnyWard(nx, ny, 4f))
            {
                bool xOk = !ss.IsPointInsideAnyWard(nx, y, 4f);
                bool yOk = !ss.IsPointInsideAnyWard(x, ny, 4f);
                if (xOk)
                {
                    ny = y;
                }
                else if (yOk)
                {
                    nx = x;
                }
                else
                {
                    return false;
                }
                moved = MathF.Abs(nx - x) + MathF.Abs(ny - y) > 0.01f;
            }
        }

        Monsters.PosX[m] = nx;
        Monsters.PosY[m] = ny;
        return moved;
    }

    private float NextFloat()
    {
        _rngState ^= _rngState << 13;
        _rngState ^= _rngState >> 17;
        _rngState ^= _rngState << 5;
        return (_rngState & 0x00FF_FFFFu) / 16777216f;
    }
}
