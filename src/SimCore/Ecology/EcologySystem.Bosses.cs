using System;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class EcologySystem
{
    private int _telegraphCursor;

    public int SpawnWorldBoss(SimWorld world, WorldBossKind kind, float x, float y, int hiveId = -1)
    {
        if (world.Registry == null) return -1;
        int idx = -1;
        for (int i = 0; i < MaxBossEncounters; i++)
        {
            if (Bosses[i].Active == 0) { idx = i; break; }
        }
        if (idx < 0) return -1;

        ref readonly var spec = ref EcologyCatalogs.GetBossSpec(kind);
        RwUnitDef? def = world.Registry.GetUnit(spec.UnitDefName);
        if (def == null) return -1;

        UnitHandle uh = world.Economy.SpawnFromDef(world, def, x, y, AbyssalTeamId, builtInstant: true);
        if (!uh.IsValid) return -1;

        int s = uh.Index;
        world.Store.MaxHp[s] = spec.MaxHp;
        world.Store.Hp[s] = spec.MaxHp;
        world.Store.MaxShield[s] = spec.MaxShield;
        world.Store.Shield[s] = spec.MaxShield;
        UnitSlotToBossIdx[s] = (sbyte)idx;

        Bosses[idx] = new BossEncounterState
        {
            Active = 1,
            BossKind = kind,
            PhaseIndex = 0,
            IsGrounded = (byte)(spec.IsFlying ? 0 : 1),
            LeashResetting = 0,
            PhoenixEggActive = 0,
            BossSlot = s,
            BossGen = uh.Generation,
            HiveId = hiveId,
            AnchorX = x,
            AnchorY = y,
            WingBreakAccum = 0f,
            InterruptCooldownTicks = 600,  // 20s initial cooldown
            TelegraphCooldownTicks = 120   // 4s initial telegraph windup
        };
        Bosses[idx].ClearObjectives();
        ActiveBossCount++;
        return idx;
    }

    public int EmitTelegraph(
        TelegraphShape shape,
        int sourceSlot,
        uint sourceGen,
        byte bossKind,
        float cx,
        float cy,
        float angleRad,
        float radiusPx,
        float halfAngleRad,
        float lengthPx,
        float durationSec,
        float damage,
        DamageType dmgType,
        UnitStatusFlags applyStatus,
        uint colorPacked,
        float iceDmg = 0f,
        float moraleDrain = 0f)
    {
        int chosen = -1;
        for (int i = 0; i < MaxTelegraphs; i++)
        {
            int idx = (_telegraphCursor + i) % MaxTelegraphs;
            if (Telegraphs[idx].Active == 0) { chosen = idx; break; }
        }
        if (chosen < 0) chosen = _telegraphCursor;
        _telegraphCursor = (chosen + 1) % MaxTelegraphs;

        bool wasActive = Telegraphs[chosen].Active != 0;
        Telegraphs[chosen] = new TelegraphZone
        {
            Active = 1,
            Shape = shape,
            TeamId = AbyssalTeamId,
            BossKind = bossKind,
            SourceSlot = sourceSlot,
            SourceGen = sourceGen,
            CenterX = cx,
            CenterY = cy,
            AngleRad = angleRad,
            RadiusPx = radiusPx,
            HalfAngleRad = halfAngleRad,
            LengthPx = lengthPx,
            Damage = damage,
            DmgType = dmgType,
            ApplyStatus = applyStatus,
            ElapsedSec = 0f,
            DurationSec = MathF.Max(0.4f, durationSec),
            ColorPacked = colorPacked,
            IceIntegrityDamage = iceDmg,
            MoraleDrain = moraleDrain
        };
        if (!wasActive) ActiveTelegraphCount = Math.Min(MaxTelegraphs, ActiveTelegraphCount + 1);
        return chosen;
    }

    public bool TryInterruptBoss(SimWorld world, int bossIdx)
    {
        if ((uint)bossIdx >= MaxBossEncounters || Bosses[bossIdx].Active == 0) return false;
        ref var b = ref Bosses[bossIdx];
        if (b.InterruptRemainingTicks == 0) return false;

        b.InterruptRemainingTicks = 0;
        b.StaggeredTicks = 180; // 6.0s Staggered (+35% dmg + Grounded)
        b.IsGrounded = 1;
        b.GroundedRemainingTicks = Math.Max(b.GroundedRemainingTicks, (ushort)180);

        if (world.Store.IsAlive(new UnitHandle(b.BossSlot, b.BossGen)))
        {
            world.Combat.ApplyStatusEffect(world, b.BossSlot, UnitStatusFlags.Stagger, 6.0f);
            world.Store.Flags[b.BossSlot] &= ~UnitFlags.Air;
            world.Store.Height[b.BossSlot] = 2f;
            world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement,
                world.Store.PosX[b.BossSlot], world.Store.PosY[b.BossSlot],
                world.Store.PosX[b.BossSlot], world.Store.PosY[b.BossSlot], 90f, 0, 0.55f, 0xFFDD44FFu));
        }
        return true;
    }

    private void HandleBossDamaged(SimWorld world, int bossIdx, float rawDamage, DamageType dmgType, int attackerTeam, int attackerSlot, UnitStatusFlags appliedStatus)
    {
        ref var b = ref Bosses[bossIdx];
        ref readonly var spec = ref EcologyCatalogs.GetBossSpec(b.BossKind);

        if ((uint)attackerTeam < 8)
            b.AddTeamDamage(attackerTeam, rawDamage);

        // SkyPiercer fills Wing-Break (100% -> Grounded 15s = 450 ticks)
        if (spec.IsFlying && b.IsGrounded == 0 && dmgType == DamageType.SkyPiercer)
        {
            b.WingBreakAccum += Math.Clamp(rawDamage * 0.25f, 8f, 45f);
            if (b.WingBreakAccum >= 100f)
            {
                b.WingBreakAccum = 0f;
                b.IsGrounded = 1;
                b.GroundedRemainingTicks = 450;
                if (world.Store.IsAlive(new UnitHandle(b.BossSlot, b.BossGen)))
                {
                    world.Store.Flags[b.BossSlot] &= ~UnitFlags.Air;
                    world.Store.Height[b.BossSlot] = 2f;
                }
            }
        }

        // Interrupt check during 3.0s yellow charge window
        if (b.InterruptRemainingTicks > 0 &&
            ((appliedStatus & (UnitStatusFlags.Shock | UnitStatusFlags.Stagger)) != 0 ||
             (attackerSlot >= 0 && (world.Store.CustomFlags[attackerSlot] & UnitStore.CustomFlagCommander) != 0) ||
             rawDamage >= 220f))
        {
            TryInterruptBoss(world, bossIdx);
        }

        // Anti-cheese aggro: engage long-range attackers inside arena leash instead of standing idle
        if (b.LeashResetting == 0 && b.StaggeredTicks == 0 && b.PhoenixEggActive == 0 &&
            attackerSlot >= 0 && (uint)attackerSlot < UnitStore.Capacity &&
            (world.Store.Flags[attackerSlot] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active &&
            world.Store.IsAlive(new UnitHandle(b.BossSlot, b.BossGen)))
        {
            int bs = b.BossSlot;
            if (world.Store.Order[bs] == OrderType.None && world.Store.TargetSlot[bs] < 0)
            {
                float ax = world.Store.PosX[attackerSlot];
                float ay = world.Store.PosY[attackerSlot];
                float dx = ax - b.AnchorX, dy = ay - b.AnchorY;
                if (dx * dx + dy * dy <= (BossLeashRadiusPx - 60f) * (BossLeashRadiusPx - 60f))
                {
                    world.Store.Order[bs] = OrderType.AttackMove;
                    world.Store.TargetX[bs] = ax;
                    world.Store.TargetY[bs] = ay;
                }
            }
        }
    }

    private void StepBosses(SimWorld world, float dt)
    {
        if (ActiveBossCount == 0) return;
        UnitStore store = world.Store;
        int aliveCount = 0;

        for (int i = 0; i < MaxBossEncounters; i++)
        {
            ref var b = ref Bosses[i];
            if (b.Active == 0) continue;

            if (!store.IsAlive(new UnitHandle(b.BossSlot, b.BossGen)))
            {
                b.Active = 0;
                continue;
            }
            aliveCount++;

            int s = b.BossSlot;
            ref readonly var spec = ref EcologyCatalogs.GetBossSpec(b.BossKind);
            float bx = store.PosX[s];
            float by = store.PosY[s];
            float hpRatio = Math.Clamp(store.Hp[s] / MathF.Max(1f, store.MaxHp[s]), 0f, 1f);

            // 1. Leash check (55 tiles = 1100px)
            float dxA = bx - b.AnchorX;
            float dyA = by - b.AnchorY;
            float distSq = dxA * dxA + dyA * dyA;
            if (distSq > BossLeashRadiusPx * BossLeashRadiusPx)
            {
                b.LeashResetting = 1;
                world.IssueMoveOrder(new[] { s }, b.AnchorX, b.AnchorY);
            }
            if (b.LeashResetting != 0)
            {
                store.Hp[s] = MathF.Min(store.MaxHp[s], store.Hp[s] + store.MaxHp[s] * 0.10f * dt);
                if (distSq <= 140f * 140f) b.LeashResetting = 0;
                continue;
            }

            // 2. Sol-Aurex Phoenix Egg rebirth countdown
            if (b.PhoenixEggActive != 0)
            {
                if (b.ActiveObjectiveCount == 0)
                {
                    // Egg was destroyed! Boss dies for real!
                    b.PhoenixEggActive = 0;
                    store.Hp[s] = 0f;
                    world.Combat.ApplySingleHitForTest(world, world.Registry!, s, 99999f, 1f, 1f, 0, -1);
                    continue;
                }
                b.PhoenixEggTicksLeft--;
                if (b.PhoenixEggTicksLeft == 0)
                {
                    // Hatch rebirth at 45% HP!
                    b.PhoenixEggActive = 0;
                    ClearAllBossObjectives(world, ref b);
                    store.Hp[s] = store.MaxHp[s] * 0.45f;
                    store.Shield[s] = store.MaxShield[s] * 0.50f;
                }
                continue;
            }

            // 3. Stagger & Grounded timers
            if (b.StaggeredTicks > 0)
            {
                b.StaggeredTicks--;
                if (b.StaggeredTicks == 0 && spec.IsFlying && b.GroundedRemainingTicks == 0)
                {
                    b.IsGrounded = 0;
                    store.Flags[s] |= UnitFlags.Air;
                    store.Height[s] = 28f;
                }
            }
            if (b.GroundedRemainingTicks > 0)
            {
                b.GroundedRemainingTicks--;
                if (b.GroundedRemainingTicks == 0 && spec.IsFlying && b.StaggeredTicks == 0)
                {
                    b.IsGrounded = 0;
                    store.Flags[s] |= UnitFlags.Air;
                    store.Height[s] = 28f;
                }
            }

            // 4. Phase transitions (70% P2, 35% P3, <10% Vael-Nyx P4 Desperation)
            if (b.P2Triggered == 0 && hpRatio <= 0.70f)
            {
                b.P2Triggered = 1;
                b.PhaseIndex = 1;
                SpawnBossArenaObjectives(world, i, ref b, in spec);
            }
            if (b.P3Triggered == 0 && hpRatio <= 0.35f)
            {
                b.P3Triggered = 1;
                b.PhaseIndex = 2;
                SpawnBossArenaObjectives(world, i, ref b, in spec);
            }
            if (b.BossKind == WorldBossKind.VaelNyx && b.P4Triggered == 0 && hpRatio <= 0.10f)
            {
                b.P4Triggered = 1;
                b.PhaseIndex = 3;
                store.Shield[s] = 0f;
                store.MaxShield[s] = 0f;
                store.AttackCooldown[s] = 0f;
            }

            // 5. Interrupt window (3.0s = 90 ticks every ~35s)
            if (b.InterruptRemainingTicks > 0)
            {
                b.InterruptRemainingTicks--;
                if (b.InterruptRemainingTicks == 0)
                {
                    // Cast succeeded -> big radial blast around boss
                    EmitTelegraph(TelegraphShape.Circle, s, b.BossGen, (byte)b.BossKind, bx, by, 0f,
                        220f, 0f, 0f, 0.45f, spec.BaseDps * 2.1f, spec.DmgType, UnitStatusFlags.Shock, spec.TelegraphColorPacked,
                        iceDmg: b.BossKind == WorldBossKind.Glacirath ? 60f : 0f,
                        moraleDrain: b.BossKind == WorldBossKind.VaelNyx ? 15f : 0f);
                }
            }
            else if (b.StaggeredTicks == 0)
            {
                if (b.InterruptCooldownTicks > 0) b.InterruptCooldownTicks--;
                else
                {
                    b.InterruptRemainingTicks = 90; // 3.0s yellow interrupt bar
                    b.InterruptCooldownTicks = 1050; // 35s
                }
            }

            // 6. Periodic Skill Telegraphs (1.5s-2.5s windup)
            if (b.StaggeredTicks == 0)
            {
                if (b.TelegraphCooldownTicks > 0) b.TelegraphCooldownTicks--;
                else
                {
                    EmitBossSignatureTelegraph(world, ref b, in spec, bx, by);
                    b.TelegraphCooldownTicks = b.PhaseIndex >= 2 ? (ushort)165 : (ushort)225;
                }
            }
        }
        ActiveBossCount = aliveCount;
    }

    private void EmitBossSignatureTelegraph(SimWorld world, ref BossEncounterState b, in WorldBossSpec spec, float bx, float by)
    {
        float aim = world.Store.Heading[b.BossSlot];
        int tgt = world.Store.TargetSlot[b.BossSlot];
        if (tgt >= 0 && (uint)tgt < UnitStore.Capacity && (world.Store.Flags[tgt] & UnitFlags.Active) != 0)
            aim = MathF.Atan2(world.Store.PosY[tgt] - by, world.Store.PosX[tgt] - bx);

        world.Combat.RecentSounds.Add(new SoundEvent("boss_telegraph_horn", bx, by));

        switch (b.BossKind)
        {
            case WorldBossKind.IgnisVex:
                EmitTelegraph(TelegraphShape.Cone, b.BossSlot, b.BossGen, (byte)b.BossKind, bx, by, aim,
                    300f, MathF.PI / 6f, 300f, 2.0f, 220f, DamageType.Siege, UnitStatusFlags.Burn, spec.TelegraphColorPacked);
                break;
            case WorldBossKind.VaelNyx:
                EmitTelegraph(TelegraphShape.Line, b.BossSlot, b.BossGen, (byte)b.BossKind, bx, by, aim,
                    60f, 0f, 440f, 2.2f, 310f, DamageType.Arcane, UnitStatusFlags.Corrode, spec.TelegraphColorPacked, moraleDrain: 15f);
                break;
            case WorldBossKind.KragThul:
                EmitTelegraph(TelegraphShape.Line, b.BossSlot, b.BossGen, (byte)b.BossKind, bx, by, aim,
                    48f, 0f, 280f, 1.8f, 240f, DamageType.Siege, UnitStatusFlags.Stagger, spec.TelegraphColorPacked);
                break;
            case WorldBossKind.Glacirath:
                EmitTelegraph(TelegraphShape.Circle, b.BossSlot, b.BossGen, (byte)b.BossKind,
                    bx + MathF.Cos(aim) * 120f, by + MathF.Sin(aim) * 120f, aim,
                    110f, 0f, 0f, 1.8f, 185f, DamageType.Arcane, UnitStatusFlags.Chill, spec.TelegraphColorPacked, iceDmg: 60f);
                break;
            default:
                EmitTelegraph(TelegraphShape.Circle, b.BossSlot, b.BossGen, (byte)b.BossKind,
                    bx + MathF.Cos(aim) * 90f, by + MathF.Sin(aim) * 90f, aim,
                    125f, 0f, 0f, 1.7f, 195f, spec.DmgType, UnitStatusFlags.Corrode, spec.TelegraphColorPacked);
                break;
        }
    }

    private void SpawnBossArenaObjectives(SimWorld world, int bossIdx, ref BossEncounterState b, in WorldBossSpec spec)
    {
        if (world.Registry == null) return;
        RwUnitDef? objDef = world.Registry.GetUnit(spec.ObjectiveUnitName);
        if (objDef == null) return;

        ClearAllBossObjectives(world, ref b);
        int count = Math.Clamp((int)spec.ObjectiveCount, 1, 4);
        for (int k = 0; k < count; k++)
        {
            float ang = (k / (float)count) * MathF.Tau + 0.4f;
            float ox = b.AnchorX + MathF.Cos(ang) * 145f;
            float oy = b.AnchorY + MathF.Sin(ang) * 145f;
            UnitHandle oh = world.Economy.SpawnFromDef(world, objDef, ox, oy, AbyssalTeamId, builtInstant: true);
            if (oh.IsValid)
            {
                b.SetObjective(b.ActiveObjectiveCount, oh.Index, oh.Generation);
                UnitSlotToObjBossIdx[oh.Index] = (sbyte)bossIdx;
                b.ActiveObjectiveCount++;
            }
        }
    }

    private void ClearAllBossObjectives(SimWorld world, ref BossEncounterState b)
    {
        for (int k = 0; k < 4; k++)
        {
            var (slot, gen) = b.GetObjective(k);
            if (slot >= 0 && (uint)slot < UnitStore.Capacity)
            {
                UnitSlotToObjBossIdx[slot] = -1;
                if (world.Store.IsAlive(new UnitHandle(slot, gen)))
                    world.Store.Despawn(new UnitHandle(slot, gen));
            }
        }
        b.ClearObjectives();
    }

    private void HandleBossObjectiveDestroyed(SimWorld world, int bossIdx, int objSlot)
    {
        ref var b = ref Bosses[bossIdx];
        if (b.ActiveObjectiveCount > 0) b.ActiveObjectiveCount--;
        if (b.ActiveObjectiveCount == 0 && b.PhoenixEggActive == 0)
        {
            // All arena objectives cleared -> Boss staggered 6-8s!
            b.StaggeredTicks = b.BossKind == WorldBossKind.VaelNyx ? (ushort)240 : (ushort)180;
            b.IsGrounded = 1;
            b.GroundedRemainingTicks = Math.Max(b.GroundedRemainingTicks, b.StaggeredTicks);
            if (world.Store.IsAlive(new UnitHandle(b.BossSlot, b.BossGen)))
            {
                world.Store.Flags[b.BossSlot] &= ~UnitFlags.Air;
                world.Store.Height[b.BossSlot] = 2f;
                world.Combat.ApplyStatusEffect(world, b.BossSlot, UnitStatusFlags.Stagger, b.StaggeredTicks / 30f);
            }
        }
    }

    public bool TryTriggerPhoenixEggRebirth(SimWorld world, int bossSlot)
    {
        if ((uint)bossSlot >= UnitStore.Capacity) return false;
        sbyte bossIdx = UnitSlotToBossIdx[bossSlot];
        if (bossIdx < 0 || bossIdx >= MaxBossEncounters) return false;
        ref var b = ref Bosses[bossIdx];
        if (b.Active == 0 || b.BossKind != WorldBossKind.SolAurex || b.P4Triggered != 0) return false;

        b.P4Triggered = 1;
        b.PhoenixEggActive = 1;
        b.PhoenixEggTicksLeft = 360; // 12s
        world.Store.Hp[bossSlot] = 1f;
        if (world.Registry?.GetUnit("obj_phoenix_egg") is { } eggDef)
        {
            ClearAllBossObjectives(world, ref b);
            UnitHandle eh = world.Economy.SpawnFromDef(world, eggDef, world.Store.PosX[bossSlot], world.Store.PosY[bossSlot], AbyssalTeamId, builtInstant: true);
            if (eh.IsValid)
            {
                b.SetObjective(0, eh.Index, eh.Generation);
                UnitSlotToObjBossIdx[eh.Index] = bossIdx;
                b.ActiveObjectiveCount = 1;
            }
        }
        return true;
    }

    private void HandleBossDefeated(SimWorld world, int bossIdx, int killerTeam)
    {
        ref var b = ref Bosses[bossIdx];
        ClearAllBossObjectives(world, ref b);
        ref readonly var spec = ref EcologyCatalogs.GetBossSpec(b.BossKind);

        float totalDmg = MathF.Max(1f, b.GetTotalDamageDealt());
        for (int t = 0; t < 8; t++)
        {
            if (t == AbyssalTeamId) continue;
            bool contributed = (t == killerTeam) || (b.GetTeamDamage(t) / totalDmg >= 0.25f);
            if (!contributed) continue;

            ref var loot = ref TeamLoot[t];
            loot.GloryTokens += 6;
            loot.CrystalCores += 4;
            loot.RelicShards += 550;
            loot.MythicMaterials += 1;
            loot.EquipmentDrops += 1;
            loot.AddEgg(spec.RewardEgg, 1); // 100% Boss Dragon/Phoenix Egg!
            world.Economy.GetTeam(t).Credits += 900;
            GrantHuntRationsToTeam(world, t, 220f);
        }

        b.Active = 0;
        b.RespawnUnlockTick = (uint)(world.TickNumber + WorldBossRespawnLockTicks);
    }
}
