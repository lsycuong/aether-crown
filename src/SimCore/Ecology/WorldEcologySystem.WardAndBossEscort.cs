using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class WorldEcologySystem
{
    public const float BossEscortLeadRangePx = 420f;
    public const float BossRallyRadiusPx = 340f;
    public const float BossBuildingAggroRangePx = 380f;
    public const int MaxEscortsPerBoss = 6;

    public float WildSurgeIntervalSec { get; set; } = 32f;
    public int WildSurgeWavesSpawned { get; private set; }
    private float _wildSurgeTimerSec;

    /// <summary>
    /// Returns true if monster slot <paramref name="m"/> is allowed inside protective square wards:
    /// Bosses are always allowed; normal monsters are allowed ONLY while actively led by an alive Boss within lead range.
    /// </summary>
    public bool CanMonsterEnterWard(int m)
    {
        if ((uint)m >= WorldMonsterStore.Capacity || Monsters.Active[m] == 0) return false;
        if (Monsters.IsBoss[m] != 0) return true;
        return IsLedByAliveBoss(m);
    }

    public bool IsLedByAliveBoss(int m)
    {
        if ((uint)m >= WorldMonsterStore.Capacity || Monsters.IsBoss[m] != 0) return false;
        int bossSlot = Monsters.EscortBossSlot[m];
        if (bossSlot < 0) return false;
        if (!Monsters.IsAliveSlot(bossSlot, Monsters.EscortBossGen[m]) || Monsters.IsBoss[bossSlot] == 0)
        {
            Monsters.EscortBossSlot[m] = -1;
            Monsters.EscortBossGen[m] = 0;
            return false;
        }
        float dx = Monsters.PosX[bossSlot] - Monsters.PosX[m];
        float dy = Monsters.PosY[bossSlot] - Monsters.PosY[m];
        if (dx * dx + dy * dy > BossEscortLeadRangePx * BossEscortLeadRangePx)
            return false;
        return true;
    }

    public bool AssignMonsterToBossEscort(int minionSlot, int bossSlot)
    {
        if (!Monsters.IsAliveSlot(minionSlot) || !Monsters.IsAliveSlot(bossSlot)) return false;
        if (Monsters.IsBoss[minionSlot] != 0 || Monsters.IsBoss[bossSlot] == 0) return false;
        Monsters.EscortBossSlot[minionSlot] = bossSlot;
        Monsters.EscortBossGen[minionSlot] = Monsters.Gen[bossSlot];
        return true;
    }

    /// <summary>
    /// Forces unescorted normal monsters out of any protective ward (e.g. after ward expansion or boss death).
    /// Returns true if the monster was inside a ward and repelled.
    /// </summary>
    private bool EnforceWardExclusionIfUnescorted(SimWorld world, int m, float maxBoundX, float maxBoundY, int tileW, int tileH)
    {
        if (CanMonsterEnterWard(m)) return false;

        SettlementStore ss = world.Colony.Settlements;
        if (!ss.IsPointInsideAnyWard(Monsters.PosX[m], Monsters.PosY[m], 2f, out _, out float pushX, out float pushY))
            return false;

        Monsters.PosX[m] = Math.Clamp(pushX, tileW * 1.25f, maxBoundX);
        Monsters.PosY[m] = Math.Clamp(pushY, tileH * 1.25f, maxBoundY);

        // Drop any target located inside a protective ward
        int tb = Monsters.TargetColonyBuildingIdx[m];
        if (tb >= 0)
        {
            Monsters.TargetColonyBuildingIdx[m] = -1;
        }
        int ta = Monsters.TargetActorIndex[m];
        if (ta >= 0 && TryGetTargetPos(world, ta, Monsters.TargetGen[m], out float tx, out float ty) &&
            ss.IsPointInsideAnyWard(tx, ty, 0f))
        {
            ClearTargetAndReturnHome(m);
        }
        return true;
    }

    /// <summary>
    /// When a Boss attacks or raids near/inside a protective ward, it rallies nearby normal monsters
    /// (and can summon up to 2..3 fresh escorts) to accompany it into the ward and attack structures inside.
    /// </summary>
    private void StepBossEscortLeadership(SimWorld world, int bossSlot, float dt)
    {
        if (Monsters.IsBoss[bossSlot] == 0 || Monsters.State[bossSlot] == MonsterState.Dead) return;
        if (Monsters.BossRallyCooldownSec[bossSlot] > 0f)
            Monsters.BossRallyCooldownSec[bossSlot] = MathF.Max(0f, Monsters.BossRallyCooldownSec[bossSlot] - dt);

        // Staggered every 15 ticks per boss (0-alloc)
        if (((world.TickNumber + bossSlot) % 15) != 0) return;

        float bx = Monsters.PosX[bossSlot];
        float by = Monsters.PosY[bossSlot];
        bool attackingOrNearWard = Monsters.TargetActorIndex[bossSlot] >= 0 ||
                                   Monsters.TargetColonyBuildingIdx[bossSlot] >= 0 ||
                                   world.Colony.Settlements.IsPointInsideAnyWard(bx, by, 140f);
        if (!attackingOrNearWard) return;

        // 1. Rally nearby alive normal monsters into this Boss's escort pack
        Span<int> nearby = stackalloc int[24];
        int found = Monsters.Grid.QueryRadius(Monsters, bx, by, BossRallyRadiusPx, nearby);
        int escortCount = 0;
        uint bossGen = Monsters.Gen[bossSlot];

        for (int i = 0; i < found; i++)
        {
            int c = nearby[i];
            if (c == bossSlot || Monsters.IsBoss[c] != 0 || !Monsters.IsAliveSlot(c)) continue;
            if (Monsters.EscortBossSlot[c] == bossSlot && Monsters.EscortBossGen[c] == bossGen)
            {
                escortCount++;
                continue;
            }
            if (escortCount >= MaxEscortsPerBoss) continue;
            if (Monsters.EscortBossSlot[c] < 0 || !IsLedByAliveBoss(c))
            {
                Monsters.EscortBossSlot[c] = bossSlot;
                Monsters.EscortBossGen[c] = bossGen;
                if (Monsters.TargetColonyBuildingIdx[bossSlot] >= 0)
                    Monsters.TargetColonyBuildingIdx[c] = Monsters.TargetColonyBuildingIdx[bossSlot];
                else if (Monsters.TargetActorIndex[bossSlot] >= 0)
                {
                    Monsters.TargetActorIndex[c] = Monsters.TargetActorIndex[bossSlot];
                    Monsters.TargetGen[c] = Monsters.TargetGen[bossSlot];
                }
                escortCount++;
            }
        }

        // 2. If boss is actively assaulting a ward/building and has few escorts, spawn 2..3 minion escorts
        if (escortCount < 3 && Monsters.BossRallyCooldownSec[bossSlot] <= 0f &&
            Monsters.ActiveCount < WorldMonsterStore.Capacity - 32 &&
            world.Actors.Catalog != null && world.CurrentMap != null)
        {
            int toSpawn = Math.Min(3 - escortCount, 3);
            var allMobs = world.Actors.Catalog.AllMonsters;
            if (allMobs.Length > 0)
            {
                int bossLv = Monsters.Level[bossSlot];
                float mapW = world.CurrentMap.WorldWidth;
                float mapH = world.CurrentMap.WorldHeight;
                int spawned = 0;
                for (int attempt = 0; attempt < 24 && spawned < toSpawn && Monsters.ActiveCount < WorldMonsterStore.Capacity; attempt++)
                {
                    int idx = (int)(NextFloat() * allMobs.Length) % allMobs.Length;
                    MonsterTemplate tpl = allMobs[idx];
                    if (tpl.IsBoss || WorldMonsterStore.IsAmbientNonThreat(tpl)) continue;
                    int effLv = WorldMonsterStore.ResolveEffectiveLevel(tpl);
                    if (Math.Abs(effLv - Math.Max(1, bossLv - 4)) > Math.Max(14, bossLv / 2)) continue;

                    float ang = spawned * (MathF.Tau / Math.Max(1, toSpawn)) + NextFloat() * 0.6f;
                    float px = Math.Clamp(bx + MathF.Cos(ang) * 42f, 48f, mapW - 48f);
                    float py = Math.Clamp(by + MathF.Sin(ang) * 42f, 48f, mapH - 48f);
                    int mSlot = Monsters.Spawn(tpl, px, py, Monsters.ZoneId[bossSlot], Monsters.RingTier[bossSlot], UseOriginalBossStats, Monsters.Facing[bossSlot], Monsters.Element[bossSlot]);
                    if (mSlot >= 0)
                    {
                        Monsters.EscortBossSlot[mSlot] = bossSlot;
                        Monsters.EscortBossGen[mSlot] = bossGen;
                        Monsters.TargetColonyBuildingIdx[mSlot] = Monsters.TargetColonyBuildingIdx[bossSlot];
                        Monsters.TargetActorIndex[mSlot] = Monsters.TargetActorIndex[bossSlot];
                        Monsters.TargetGen[mSlot] = Monsters.TargetGen[bossSlot];
                        Monsters.Grid.InsertSlot(Monsters, mSlot);
                        spawned++;
                        escortCount++;
                    }
                }
            }
            Monsters.BossRallyCooldownSec[bossSlot] = 20f;
        }

        Monsters.BossEscortCount[bossSlot] = (byte)Math.Min(255, escortCount);
    }

    private bool TryFindTargetColonyBuilding(SimWorld world, int m, float mx, float my, float searchRange, out int buildingIdx)
    {
        buildingIdx = -1;
        SettlementStore ss = world.Colony.Settlements;
        bool canEnterWard = CanMonsterEnterWard(m);
        float bestD2 = searchRange * searchRange;

        for (int i = 0; i < ss.BuildingCount; i++)
        {
            ref readonly var b = ref ss.Buildings[i];
            if (b.Active == 0 || b.Kind == ColonyBuildingKind.FlowerBush) continue;
            if (b.TeamId == WorldMonsterStore.AbyssalTeamId) continue;

            // Normal unescorted monsters CANNOT attack buildings inside any protective ward!
            if (!canEnterWard && ss.IsPointInsideAnyWard(b.PosX, b.PosY, 0f))
                continue;

            float dx = b.PosX - mx;
            float dy = b.PosY - my;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                buildingIdx = i;
            }
        }
        return buildingIdx >= 0;
    }

    private bool StepMonsterColonyBuildingAttack(
        SimWorld world,
        int m,
        float x,
        float y,
        float dt,
        float moveMult,
        PathLayerGrid? land,
        int mapW,
        int mapH,
        int tileW,
        int tileH,
        float maxBoundX,
        float maxBoundY)
    {
        int bIdx = Monsters.TargetColonyBuildingIdx[m];
        if (bIdx < 0) return false;

        SettlementStore ss = world.Colony.Settlements;
        if ((uint)bIdx >= (uint)ss.BuildingCount || ss.Buildings[bIdx].Active == 0)
        {
            Monsters.TargetColonyBuildingIdx[m] = -1;
            return false;
        }

        ref readonly var b = ref ss.Buildings[bIdx];
        if (!CanMonsterEnterWard(m) && ss.IsPointInsideAnyWard(b.PosX, b.PosY, 0f))
        {
            Monsters.TargetColonyBuildingIdx[m] = -1;
            return false;
        }

        float dx = b.PosX - x;
        float dy = b.PosY - y;
        float distSq = dx * dx + dy * dy;
        float atkRange = MathF.Max(Monsters.AttackRange[m], 42f);

        if (MathF.Abs(dx) > 0.5f)
            Monsters.Facing[m] = dx >= 0f ? 1f : -1f;

        if (distSq <= atkRange * atkRange)
        {
            Monsters.State[m] = MonsterState.Attack;
            if (Monsters.AttackCooldownTimerSec[m] <= 0f)
            {
                Monsters.AttackCooldownTimerSec[m] = Monsters.AttackCooldownSec[m];
                float dmg = MathF.Max(6f, Monsters.Attack[m] * (Monsters.IsBoss[m] != 0 ? 1.15f : 0.70f));
                world.Colony.DamageColonyBuilding(world, bIdx, dmg);
                world.SkillCombat.Vfx.SpawnPopup(
                    Combat.RealmPopupLabelKind.Damage,
                    Monsters.IsBoss[m] != 0 ? DamagePopupKind.Crit : DamagePopupKind.Normal,
                    b.PosX, b.PosY - 32f, (int)dmg);
            }
            return true;
        }

        if (Monsters.CanMove[m] != 0)
        {
            Monsters.State[m] = MonsterState.Chase;
            MoveMonsterStep(world, m, x, y, dx, dy, Monsters.MoveSpeed[m] * moveMult * dt, land, mapW, mapH, tileW, tileH, maxBoundX, maxBoundY);
            return true;
        }

        return false;
    }

    private void StepPeriodicWildSurge(SimWorld world, float dt)
    {
        if (WildSurgeIntervalSec <= 0f || world.Actors.Catalog == null || world.CurrentMap == null) return;
        _wildSurgeTimerSec += dt;
        if (_wildSurgeTimerSec < WildSurgeIntervalSec) return;
        _wildSurgeTimerSec -= WildSurgeIntervalSec;

        if (Monsters.ActiveCount >= WorldMonsterStore.Capacity - 128) return;
        SpawnWildSurgePack(world, countTarget: 8);
    }

    public int SpawnWildSurgePack(SimWorld world, int countTarget = 8)
    {
        RealmMasterCatalog? catalog = world.Actors.Catalog;
        RwTmxMap? map = world.CurrentMap;
        if (catalog == null || map == null || Monsters.ActiveCount >= WorldMonsterStore.Capacity - 16)
            return 0;

        var allMobs = catalog.AllMonsters;
        if (allMobs.Length == 0) return 0;

        SettlementStore ss = world.Colony.Settlements;
        float anchorX = map.WorldWidth * 0.5f;
        float anchorY = map.WorldHeight * 0.5f;
        float wardHalf = WorldEcologySpawner.VillageSafeRadiusPx;
        if (ss.SettlementCount > 0 && ss.Active[0])
        {
            anchorX = ss.PosX[0];
            anchorY = ss.PosY[0];
            wardHalf = MathF.Max(wardHalf, SettlementStore.GetMainHallWardHalfExtentPx(ss.MainHallLevel[0]));
        }

        PathLayerGrid land = world.Pathing.GetLayer(MovementType.Land);
        int spawned = 0;
        for (int attempt = 0; attempt < countTarget * 8 && spawned < countTarget && Monsters.ActiveCount < WorldMonsterStore.Capacity - 8; attempt++)
        {
            int tplIdx = (int)(NextFloat() * allMobs.Length) % allMobs.Length;
            MonsterTemplate tpl = allMobs[tplIdx];
            if (tpl.IsBoss || WorldMonsterStore.IsAmbientNonThreat(tpl)) continue;
            int effLv = WorldMonsterStore.ResolveEffectiveLevel(tpl);
            if (effLv > 36) continue;

            float ang = NextFloat() * MathF.Tau;
            float dist = wardHalf + WorldEcologySpawner.WardSpawnBufferPx + 60f + NextFloat() * 260f;
            float px = Math.Clamp(anchorX + MathF.Cos(ang) * dist, map.TileWidth * 2f, map.WorldWidth - map.TileWidth * 2f);
            float py = Math.Clamp(anchorY + MathF.Sin(ang) * dist, map.TileHeight * 2f, map.WorldHeight - map.TileHeight * 2f);

            if (!tpl.Ai.IsFlying)
            {
                int tx = world.Pathing.WorldToTileX(px);
                int ty = world.Pathing.WorldToTileY(py);
                if (!land.IsPassable(tx, ty))
                {
                    if (!PathingWorld.TryFindNearestPassableTile(land, tx, ty, 12, out tx, out ty))
                        continue;
                    px = (tx + 0.5f) * map.TileWidth;
                    py = (ty + 0.5f) * map.TileHeight;
                }
            }

            // Keep a wide clean breathing buffer outside any protective ward
            if (ss.IsPointInsideAnyWard(px, py, WorldEcologySpawner.WardSpawnBufferPx)) continue;

            byte ring = WorldEcologySpawner.ClassifyRingTier(effLv);
            int slot = Monsters.Spawn(tpl, px, py, zoneId: 0, ringTier: ring, UseOriginalBossStats, NextFloat() < 0.5f ? -1f : 1f, (byte)(tpl.Id % 5));
            if (slot >= 0)
            {
                Monsters.Grid.InsertSlot(Monsters, slot);
                spawned++;
            }
        }
        if (spawned > 0) WildSurgeWavesSpawned++;
        return spawned;
    }
}
