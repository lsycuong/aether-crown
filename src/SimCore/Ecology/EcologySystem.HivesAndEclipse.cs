using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class EcologySystem
{
    private int _carrionCursor;
    private int _hiveTimeSliceCursor;

    public void AddCarrion(float x, float y, float supply)
    {
        for (int i = 0; i < MaxCarrion; i++)
        {
            if (Carrion[i].Active != 0)
            {
                float dx = Carrion[i].PosX - x;
                float dy = Carrion[i].PosY - y;
                if (dx * dx + dy * dy <= 160f * 160f)
                {
                    Carrion[i].SupplyRemaining = MathF.Min(40f, Carrion[i].SupplyRemaining + supply);
                    Carrion[i].TicksLeft = 5400; // 180s
                    return;
                }
            }
        }

        int idx = _carrionCursor;
        _carrionCursor = (_carrionCursor + 1) % MaxCarrion;
        bool wasActive = Carrion[idx].Active != 0;
        Carrion[idx] = new BattlefieldCarrion
        {
            Active = 1,
            PosX = x,
            PosY = y,
            SupplyRemaining = supply,
            TicksLeft = 5400
        };
        if (!wasActive) CarrionCount = Math.Min(MaxCarrion, CarrionCount + 1);
    }

    private void StepCarrion(float dt)
    {
        if (CarrionCount == 0) return;
        int alive = 0;
        for (int i = 0; i < MaxCarrion; i++)
        {
            if (Carrion[i].Active == 0) continue;
            if (Carrion[i].TicksLeft <= 1)
            {
                Carrion[i].Active = 0;
                continue;
            }
            Carrion[i].TicksLeft--;
            alive++;
        }
        CarrionCount = alive;
    }

    public int SpawnHive(SimWorld world, HiveArchetypeKind kind, float x, float y, byte initialTier = 0, byte regionId = 0)
    {
        if (world.Registry == null || world.CurrentMap == null) return -1;
        int slotIdx = -1;
        for (int i = 0; i < MaxHives; i++)
        {
            if (Hives[i].Active == 0) { slotIdx = i; break; }
        }
        if (slotIdx < 0) return -1;

        ref readonly var spec = ref EcologyCatalogs.GetHiveSpec(kind);
        byte tier = initialTier > 0 ? Math.Clamp(initialTier, spec.MinTier, spec.MaxTier) : spec.MinTier;
        float startBiomass = EcologyCatalogs.BiomassTierThresholds[Math.Clamp(tier - 1, 0, 4)];

        RwUnitDef? def = world.Registry.GetUnit(spec.UnitDefName);
        int unitSlot = -1;
        uint unitGen = 0;
        if (def != null)
        {
            UnitHandle h = world.Economy.SpawnFromDef(world, def, x, y, AbyssalTeamId, builtInstant: true);
            if (h.IsValid)
            {
                unitSlot = h.Index;
                unitGen = h.Generation;
                float hp = EcologyCatalogs.GetHiveHpForTier(in spec, tier);
                world.Store.MaxHp[unitSlot] = hp;
                world.Store.Hp[unitSlot] = hp;
                UnitSlotToHiveIdx[unitSlot] = (sbyte)slotIdx;
            }
        }

        int tx = Math.Clamp((int)(x / world.CurrentMap.TileWidth), 0, world.CurrentMap.Width - 1);
        int ty = Math.Clamp((int)(y / world.CurrentMap.TileHeight), 0, world.CurrentMap.Height - 1);
        byte biomeId = world.CurrentMap.BiomeGrid.Length > ty * world.CurrentMap.Width + tx
            ? world.CurrentMap.BiomeGrid[ty * world.CurrentMap.Width + tx]
            : (byte)0;

        float maxHp = EcologyCatalogs.GetHiveHpForTier(in spec, tier);
        Hives[slotIdx] = new HiveState
        {
            Active = 1,
            HiveId = (ushort)(slotIdx + 1),
            TeamId = AbyssalTeamId,
            UnitSlot = unitSlot,
            UnitGen = unitGen,
            Archetype = kind,
            BiomeId = biomeId,
            Tier = tier,
            RegionId = regionId,
            MutationMask = MonsterMutationMask.None,
            LodTier = 0,
            PosX = x,
            PosY = y,
            Hp = maxHp,
            MaxHp = maxHp,
            Biomass = startBiomass,
            SpawnCharge01 = 0f,
            NextSpawnTick = (uint)(world.TickNumber + 180)
        };
        if (slotIdx >= HiveCount) HiveCount = slotIdx + 1;
        return slotIdx;
    }

    public void SpawnInitialMapHives(SimWorld world)
    {
        if (world.CurrentMap == null || world.Registry == null) return;
        RwTmxMap map = world.CurrentMap;
        var landLayer = world.Pathing.GetLayer(MovementType.Land);

        for (int r = 1; r < map.Regions.Count && HiveCount < MaxHives - 8; r++)
        {
            ProceduralRegionInfo reg = map.Regions[r];
            int capForRing = reg.RingTier switch { 1 => 1, 2 => 2, 3 => 3, _ => 4 };
            int spawned = 0;

            HiveArchetypeKind kind = reg.Biome switch
            {
                BiomeId.WindmillHeartlands => HiveArchetypeKind.Pack,
                BiomeId.IronspineCanyons => HiveArchetypeKind.Warren,
                BiomeId.BrimstoneMarshes => HiveArchetypeKind.Warren,
                BiomeId.TempestArchipelago => HiveArchetypeKind.DragonLair,
                BiomeId.PrismfrostTundra => HiveArchetypeKind.DragonLair,
                BiomeId.CinderforgeWastes => HiveArchetypeKind.DragonLair,
                BiomeId.MycelialCanopy => HiveArchetypeKind.Mycelium,
                _ => HiveArchetypeKind.AbyssalRift
            };

            for (int a = 0; a < capForRing; a++)
            {
                int ox = reg.CenterTileX + (int)((NextU32() % 33u) - 16);
                int oy = reg.CenterTileY + (int)((NextU32() % 33u) - 16);
                ox = Math.Clamp(ox, 16, map.Width - 16);
                oy = Math.Clamp(oy, 16, map.Height - 16);
                if (!PathingWorld.TryFindNearestPassableTile(landLayer, ox, oy, 24, out int tx, out int ty))
                    continue;
                float wx = (tx + 0.5f) * map.TileWidth;
                float wy = (ty + 0.5f) * map.TileHeight;
                byte tier = reg.RingTier >= 4 ? (byte)3 : (reg.RingTier == 3 ? (byte)2 : (byte)1);
                if (SpawnHive(world, kind, wx, wy, tier, (byte)reg.RegionId) >= 0)
                    spawned++;
                if (spawned >= capForRing) break;
            }
        }
    }

    public void AddHiveBiomass(SimWorld world, int hiveIdx, float delta)
    {
        if ((uint)hiveIdx >= MaxHives || Hives[hiveIdx].Active == 0) return;
        ref var h = ref Hives[hiveIdx];
        ref readonly var spec = ref EcologyCatalogs.GetHiveSpec(h.Archetype);

        h.Biomass = MathF.Max(0f, h.Biomass + delta);
        byte newTier = GetTierFromBiomass(h.Biomass, spec.MinTier, spec.MaxTier);
        if (newTier > h.Tier)
        {
            h.Tier = newTier;
            float newMaxHp = EcologyCatalogs.GetHiveHpForTier(in spec, newTier);
            float ratio = h.MaxHp > 1f ? Math.Clamp(h.Hp / h.MaxHp, 0.2f, 1f) : 1f;
            h.MaxHp = newMaxHp;
            h.Hp = newMaxHp * ratio;
            if (h.UnitSlot >= 0 && world.Store.IsAlive(new UnitHandle(h.UnitSlot, h.UnitGen)))
            {
                world.Store.MaxHp[h.UnitSlot] = newMaxHp;
                world.Store.Hp[h.UnitSlot] = newMaxHp * ratio;
            }

            // Tier 5 Lair/Rift awakens regional World Boss if none active!
            if (newTier == 5 && ActiveBossCount < MaxBossEncounters - 1 && !HasActiveBossForHive(hiveIdx))
            {
                WorldBossKind bk = h.Archetype == HiveArchetypeKind.AbyssalRift
                    ? WorldBossKind.VaelNyx
                    : ResolveBossKindForBiome(h.BiomeId);
                SpawnWorldBoss(world, bk, h.PosX + 48f, h.PosY + 32f, hiveIdx);
            }
        }
    }

    private void StepHives(SimWorld world, float dt)
    {
        if (HiveCount == 0) return;
        long tick = world.TickNumber;
        bool isNight = world.Clock.CurrentPhase is DayPhase.Night or DayPhase.Dusk;
        float seasonMod = Season.CurrentSeason == SeasonKind.Winter ? 1.15f : 1.0f;

        // 1. Update active Hive biomass, adaptive resistance, spawn charge & night raids
        int checkedCount = 0;
        for (int i = 0; i < HiveCount && checkedCount < MaxHives; i++)
        {
            int idx = (_hiveTimeSliceCursor + i) % HiveCount;
            ref var h = ref Hives[idx];
            if (h.Active == 0) continue;
            checkedCount++;

            // Sync HP from UnitStore if hive unit exists
            if (h.UnitSlot >= 0)
            {
                if (!world.Store.IsAlive(new UnitHandle(h.UnitSlot, h.UnitGen)))
                {
                    h.Active = 0;
                    continue;
                }
                h.Hp = world.Store.Hp[h.UnitSlot];
                h.MaxHp = world.Store.MaxHp[h.UnitSlot];
                h.PosX = world.Store.PosX[h.UnitSlot];
                h.PosY = world.Store.PosY[h.UnitSlot];
            }

            // 1Hz ecological growth & mutation tick
            if (((tick + idx) % 30L) == 0L)
            {
                float biomeMod = h.BiomeId == (byte)BiomeId.MycelialCanopy ? 1.35f :
                                 (h.BiomeId == (byte)BiomeId.AbyssalScar ? 1.25f : 1.00f);
                float dBiomassPerSec = (6.0f / 60f) * biomeMod * seasonMod;
                AddHiveBiomass(world, idx, dBiomassPerSec);

                // Scavenge nearby carrion -> gain Biomass + MutationMask!
                TryScavengeNearbyCarrion(ref h);

                // Adaptive Resistance calculation (Tier >= 3, max +20% on dominant dmg >45%)
                if (h.Tier >= 3)
                    UpdateHiveAdaptiveResistance(ref h);
            }

            // Spawn Charge animation (shakes Hive right before wave emerges!)
            if (h.NextSpawnTick > (uint)tick)
            {
                float remSec = (h.NextSpawnTick - (uint)tick) / 30f;
                h.SpawnCharge01 = remSec <= 3.0f ? Math.Clamp(1f - remSec / 3.0f, 0f, 1f) : 0f;
            }
            else
            {
                h.SpawnCharge01 = 1f;
                int patrolCap = 3 + h.Tier * 2;
                if (h.SpawnedAliveCount < patrolCap)
                {
                    SpawnHivePatrolUnit(world, idx, isRaid: isNight || Season.CurrentSeason == SeasonKind.Winter);
                }
                h.NextSpawnTick = (uint)(tick + (isNight ? 360 : 600));
            }
        }
        _hiveTimeSliceCursor = (_hiveTimeSliceCursor + 4) % Math.Max(1, HiveCount);
    }

    private void TryScavengeNearbyCarrion(ref HiveState h)
    {
        for (int c = 0; c < MaxCarrion; c++)
        {
            if (Carrion[c].Active == 0) continue;
            float dx = Carrion[c].PosX - h.PosX;
            float dy = Carrion[c].PosY - h.PosY;
            if (dx * dx + dy * dy <= 700f * 700f)
            {
                float eat = MathF.Min(Carrion[c].SupplyRemaining, 4f);
                Carrion[c].SupplyRemaining -= eat;
                if (Carrion[c].SupplyRemaining <= 0.1f) Carrion[c].Active = 0;
                h.Biomass += eat * 1.5f;

                // Grant mutation (max 1 at T2, max 2 at T3+)
                int maxMut = h.Tier >= 3 ? 2 : (h.Tier >= 2 ? 1 : 0);
                if (maxMut > 0 && PopCount((byte)h.MutationMask) < maxMut)
                {
                    int bit = (int)(NextU32() % 6u);
                    h.MutationMask |= (MonsterMutationMask)(1 << bit);
                }
                return;
            }
        }
    }

    private static void UpdateHiveAdaptiveResistance(ref HiveState h)
    {
        float total = 0f;
        for (int d = 0; d < 5; d++) total += h.GetRecordedDamage(d);
        if (total < 150f) return;

        for (int d = 0; d < 5; d++)
        {
            float ratio = h.GetRecordedDamage(d) / total;
            byte targetRes = ratio > 0.45f
                ? (byte)Math.Clamp((int)MathF.Round((ratio - 0.35f) * 40f), 5, 20)
                : (byte)0;
            h.SetResistPct((DamageType)d, targetRes);
        }
        h.DecayRecordedDamage(0.96f);
    }

    private UnitHandle SpawnHivePatrolUnit(SimWorld world, int hiveIdx, bool isRaid, string? unitOverride = null, float spawnX = float.NaN, float spawnY = float.NaN)
    {
        if (world.Registry == null) return UnitHandle.Invalid;
        ref var h = ref Hives[hiveIdx];
        ref readonly var spec = ref EcologyCatalogs.GetHiveSpec(h.Archetype);

        string unitName = unitOverride ?? (h.Tier switch
        {
            1 => spec.SpawnT1Unit,
            2 => (NextU32() & 1) == 0 ? spec.SpawnT1Unit : spec.SpawnT2Unit,
            3 => (NextU32() & 1) == 0 ? spec.SpawnT2Unit : spec.SpawnT3Unit,
            _ => (NextU32() & 1) == 0 ? spec.SpawnT3Unit : spec.SpawnT4Unit
        });

        RwUnitDef? def = world.Registry.GetUnit(unitName);
        if (def == null) return UnitHandle.Invalid;

        float sx = float.IsNaN(spawnX) ? h.PosX + ((NextFloat01() - 0.5f) * 60f) : spawnX;
        float sy = float.IsNaN(spawnY) ? h.PosY + 42f + (NextFloat01() * 24f) : spawnY;
        UnitHandle uh = world.Economy.SpawnFromDef(world, def, sx, sy, AbyssalTeamId, builtInstant: true);
        if (!uh.IsValid) return UnitHandle.Invalid;

        int s = uh.Index;
        UnitSlotSpawnedByHiveIdx[s] = (sbyte)hiveIdx;
        h.SpawnedAliveCount++;
        h.TotalUnitsSpawned++;

        // Apply MutationMask traits directly to SoA unit fields
        if ((h.MutationMask & MonsterMutationMask.AegisShell) != 0)
        {
            float bonusShield = world.Store.MaxHp[s] * 0.25f;
            world.Store.MaxShield[s] += bonusShield;
            world.Store.Shield[s] += bonusShield;
        }
        if ((h.MutationMask & MonsterMutationMask.Stonehide) != 0)
        {
            byte packed = world.Store.ArmorAndDmgClass[s];
            world.Store.ArmorAndDmgClass[s] = (byte)(((int)ArmorClass.Heavy << 4) | (packed & 0xF));
        }

        // Night/Winter/Eclipse Forage Raid toward nearest settlement or convoy
        if (isRaid && TryPickRaidTarget(world, h.PosX, h.PosY, h.LureTargetFactionId, out float tx, out float ty))
        {
            world.IssueAttackMoveOrder(new[] { s }, tx, ty);
        }
        return uh;
    }

    private void HandleHiveCleared(SimWorld world, int hiveIdx, int attackerTeam)
    {
        ref var h = ref Hives[hiveIdx];
        h.Active = 0;

        if ((uint)attackerTeam < EconomyAndBuildSystem.MaxTeams && attackerTeam != AbyssalTeamId)
        {
            ref var loot = ref TeamLoot[attackerTeam];
            int glory = h.Tier >= 3 ? 2 + (h.Tier - 2) : 1;
            int cores = h.Tier >= 3 ? (h.Tier >= 4 ? 2 : 1) : 0;
            int shards = h.Tier >= 3 ? 120 + h.Tier * 30 : 40;
            loot.GloryTokens += glory;
            loot.CrystalCores += cores;
            loot.RelicShards += shards;
            loot.EquipmentDrops++;

            TeamState ts = world.Economy.GetTeam(attackerTeam);
            ts.Credits += 250 + h.Tier * 150;
            GrantHuntRationsToTeam(world, attackerTeam, 80f + h.Tier * 40f);

            ref readonly var spec = ref EcologyCatalogs.GetHiveSpec(h.Archetype);
            if (h.Tier >= 3)
            {
                world.Empire.ErasAndFaith[attackerTeam].MilestoneFlags |= 1 << 3; // Unlocks OuroborosZul
                TryRollAndGrantEgg(attackerTeam, h.BiomeId, spec.RareDragonEgg, 0.35f + (h.Tier - 3) * 0.15f, isHiveClear: true, world: world);
            }
            else
                TryRollAndGrantEgg(attackerTeam, h.BiomeId, spec.PrimaryBeastEgg, 0.30f, isHiveClear: h.Tier >= 2, world: world);
        }
    }

    private static bool TryPickRaidTarget(SimWorld world, float ox, float oy, ushort lureTeam, out float tx, out float ty)
    {
        var ss = world.Colony.Settlements;
        float bestD2 = float.MaxValue;
        tx = ox; ty = oy;
        bool found = false;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid]) continue;
            if (lureTeam > 0 && ss.OwnerTeam[sid] != lureTeam - 1) continue;
            float dx = ss.PosX[sid] - ox;
            float dy = ss.PosY[sid] - oy;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                tx = ss.PosX[sid];
                ty = ss.PosY[sid];
                found = true;
            }
        }
        return found;
    }

    private void TriggerBlightBurstDeathExplosion(SimWorld world, float x, float y, int sourceTeam)
    {
        Span<int> victims = stackalloc int[24];
        int n = world.SpatialGrid.QueryRadius(world.Store, x, y, 70f, SpatialHashGrid.PlaneGround, victims);
        for (int i = 0; i < n; i++)
        {
            int v = victims[i];
            if ((world.Store.Flags[v] & UnitFlags.Active) == 0) continue;
            if (world.Store.TeamId[v] == sourceTeam) continue;
            world.Combat.ApplySingleHitForTest(world, world.Registry!, v, 120f, 1.55f, 1.0f, sourceTeam, -1);
        }
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, x, y, x, y, 42f, sourceTeam, 0.45f, 0xCC44FFFFu));
    }

    private static WorldBossKind ResolveBossKindForBiome(byte biomeId) => (BiomeId)biomeId switch
    {
        BiomeId.CinderforgeWastes => WorldBossKind.IgnisVex,
        BiomeId.PrismfrostTundra => WorldBossKind.Glacirath,
        BiomeId.MycelialCanopy => WorldBossKind.MyceliaKor,
        BiomeId.TempestArchipelago => WorldBossKind.Thalassor,
        BiomeId.IronspineCanyons => WorldBossKind.KragThul,
        BiomeId.AbyssalScar => WorldBossKind.VaelNyx,
        _ => WorldBossKind.IgnisVex
    };

    private bool HasActiveBossForHive(int hiveIdx)
    {
        for (int i = 0; i < MaxBossEncounters; i++)
            if (Bosses[i].Active != 0 && Bosses[i].HiveId == hiveIdx) return true;
        return false;
    }

    private static int PopCount(byte v)
    {
        int c = 0;
        for (int b = 0; b < 8; b++) if ((v & (1 << b)) != 0) c++;
        return c;
    }
}
