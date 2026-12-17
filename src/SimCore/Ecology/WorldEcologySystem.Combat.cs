using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class WorldEcologySystem
{
    public bool TryFindAggroTarget(
        SimWorld world,
        int monsterSlot,
        float mx,
        float my,
        float aggroRange,
        out int targetActorIndex,
        out uint targetGen)
    {
        targetActorIndex = -1;
        targetGen = 0;
        float bestDistSq = aggroRange * aggroRange;

        // 1. Scan citizens (normal unescorted monsters cannot aggro targets inside protective wards)
        int citCount = world.Colony.VisualCitizenCount;
        var citizens = world.Colony.Citizens;
        SettlementStore settlements = world.Colony.Settlements;
        bool canEnterWard = CanMonsterEnterWard(monsterSlot);
        for (int c = 0; c < citCount; c++)
        {
            if (citizens[c].Alive == 0) continue;
            float cx = citizens[c].PosX;
            float cy = citizens[c].PosY;
            if (MathF.Abs(cx - mx) > aggroRange || MathF.Abs(cy - my) > aggroRange) continue;

            if (!canEnterWard && settlements.IsPointInsideAnyWard(cx, cy, 0f))
                continue;

            // Keep villagers safe inside settlement plaza unless they stepped outside or aggro'd directly
            int sid = citizens[c].HomeSettlementId;
            if (!canEnterWard && (uint)sid < SettlementStore.MaxSettlements && settlements.Active[sid])
            {
                float sdx = cx - settlements.PosX[sid];
                float sdy = cy - settlements.PosY[sid];
                if (sdx * sdx + sdy * sdy < (WorldEcologySpawner.VillageSafeRadiusPx - 20f) * (WorldEcologySpawner.VillageSafeRadiusPx - 20f))
                    continue;
            }

            float dx = cx - mx;
            float dy = cy - my;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                targetActorIndex = ActorBuffCooldownStore.CitizenToActorIndex(c);
                targetGen = 0;
            }
        }

        // 2. Scan nearby military units (Units index < Capacity) on non-abyssal teams
        UnitStore store = world.Store;
        int cellR = (int)MathF.Ceiling(aggroRange / SpatialHashGrid.CellSize);
        if (cellR >= 1 && cellR <= 12 && world.SpatialGrid.HasCells)
        {
            Span<int> nearby = stackalloc int[64];
            int count = world.SpatialGrid.QueryRadius(store, mx, my, aggroRange, SpatialHashGrid.PlaneGround, nearby);
            for (int i = 0; i < count; i++)
            {
                int u = nearby[i];
                if ((store.Flags[u] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.Building)) != UnitFlags.Active) continue;
                if (store.TeamId[u] == WorldMonsterStore.AbyssalTeamId) continue;
                if (!canEnterWard && settlements.IsPointInsideAnyWard(store.PosX[u], store.PosY[u], 0f)) continue;
                float dx = store.PosX[u] - mx;
                float dy = store.PosY[u] - my;
                float d2 = dx * dx + dy * dy;
                if (d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    targetActorIndex = u;
                    targetGen = store.Gen[u];
                }
            }
        }

        return targetActorIndex >= 0;
    }

    public static bool TryGetTargetPos(SimWorld world, int actorIndex, uint expectedGen, out float x, out float y)
    {
        if ((uint)actorIndex < UnitStore.Capacity)
        {
            UnitStore st = world.Store;
            if (st.Gen[actorIndex] == expectedGen && (st.Flags[actorIndex] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active)
            {
                x = st.PosX[actorIndex];
                y = st.PosY[actorIndex];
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
                return true;
            }
        }
        x = 0f;
        y = 0f;
        return false;
    }

    /// <summary>
    /// Applies damage to a <see cref="WorldMonsterStore"/> slot with 1:1 hit-flash, crit knockup,
    /// threat aggregation, kill + 50% assist XP distribution, and RTS resource drops.
    /// </summary>
    public bool ApplyDamage(
        SimWorld world,
        int monsterSlot,
        double damage,
        int attackerActorIndex,
        uint attackerGen,
        int attackerTeam,
        bool isCrit,
        bool triggerKnockup = false)
    {
        if (!Monsters.IsAliveSlot(monsterSlot)) return false;

        double dmg = Math.Max(1.0, damage);
        Monsters.Hp[monsterSlot] = Math.Max(0.0, Monsters.Hp[monsterSlot] - dmg);
        Monsters.HitFlashTimerSec[monsterSlot] = 0.30f;
        Monsters.HurtTimerSec[monsterSlot] = MathF.Max(Monsters.HurtTimerSec[monsterSlot], 0.25f);

        if (isCrit || triggerKnockup)
            Monsters.TriggerKnockUp(monsterSlot, doubleJump: isCrit);

        // Retaliation aggro if idle/roam and attacker is non-abyssal
        if (attackerActorIndex >= 0 && attackerTeam != WorldMonsterStore.AbyssalTeamId)
        {
            RecordDamageThreat(monsterSlot, attackerActorIndex, attackerGen, attackerTeam, (float)dmg);
            if (Monsters.TargetActorIndex[monsterSlot] < 0)
            {
                Monsters.TargetActorIndex[monsterSlot] = attackerActorIndex;
                Monsters.TargetGen[monsterSlot] = attackerGen;
                Monsters.State[monsterSlot] = MonsterState.Chase;
            }
        }

        if (Monsters.Hp[monsterSlot] > 0.0)
            return false;

        HandleMonsterDeath(world, monsterSlot, attackerActorIndex, attackerGen, attackerTeam);
        return true;
    }

    private void RecordDamageThreat(int m, int actorIdx, uint gen, int team, float dmg)
    {
        Monsters.LastAttackerActorIndex[m] = actorIdx;
        Monsters.LastAttackerGen[m] = gen;
        Monsters.LastAttackerTeam[m] = (byte)Math.Clamp(team, 0, 255);

        if (Monsters.PrimaryDamageDealt[m] <= 0f || Monsters.LastAttackerActorIndex[m] == actorIdx)
        {
            Monsters.PrimaryDamageDealt[m] += dmg;
        }
        else if (Monsters.SecondAttackerActorIndex[m] < 0 || Monsters.SecondAttackerActorIndex[m] == actorIdx)
        {
            Monsters.SecondAttackerActorIndex[m] = actorIdx;
            Monsters.SecondAttackerGen[m] = gen;
            Monsters.SecondDamageDealt[m] += dmg;
        }
        else if (dmg > Monsters.SecondDamageDealt[m])
        {
            Monsters.SecondAttackerActorIndex[m] = actorIdx;
            Monsters.SecondAttackerGen[m] = gen;
            Monsters.SecondDamageDealt[m] = dmg;
        }
    }

    private void HandleMonsterDeath(SimWorld world, int m, int killerActorIndex, uint killerGen, int killerTeam)
    {
        Monsters.State[m] = MonsterState.Dead;
        Monsters.Hp[m] = 0.0;
        if (Monsters.AliveCount > 0) Monsters.AliveCount--;
        Monsters.IsSuspendedAirborne[m] = 0;
        Monsters.KnockZ[m] = 0f;
        Monsters.KnockDz[m] = 0f;
        Monsters.TargetActorIndex[m] = -1;
        Monsters.TargetGen[m] = 0;
        Monsters.TargetColonyBuildingIdx[m] = -1;
        Monsters.EscortBossSlot[m] = -1;
        Monsters.EscortBossGen[m] = 0;
        Monsters.BossEscortCount[m] = 0;
        Monsters.RespawnTimerSec[m] = Monsters.RespawnSec[m];

        MonsterKillsTotal++;
        bool isBoss = Monsters.IsBoss[m] != 0;
        if (isBoss) BossKillsTotal++;

        int monsterActorIdx = ActorBuffCooldownStore.WorldMonsterToActorIndex(m);
        world.SkillCombat.Buffs.ClearActor(monsterActorIdx);

        uint baseXp = ComputeMonsterKillXp(Monsters.Level[m], isBoss);
        if (killerActorIndex >= 0)
            GrantActorKillXp(world, killerActorIndex, killerGen, baseXp);

        int assistIdx = Monsters.SecondAttackerActorIndex[m];
        if (assistIdx >= 0 && assistIdx != killerActorIndex)
            GrantActorKillXp(world, assistIdx, Monsters.SecondAttackerGen[m], Math.Max(8u, baseXp / 2u));

        // Party / nearby hunter assist XP within 240 px (0-alloc scan across active settlement hunters)
        if (killerTeam >= 0 && killerTeam < EconomyAndBuildSystem.MaxTeams && killerTeam != WorldMonsterStore.AbyssalTeamId)
            DistributeNearbyPartyAssistXp(world, killerActorIndex, killerTeam, Monsters.PosX[m], Monsters.PosY[m], baseXp);

        // Grant RTS economic bounty & hunt rations
        if (killerTeam >= 0 && killerTeam < EconomyAndBuildSystem.MaxTeams && killerTeam != WorldMonsterStore.AbyssalTeamId)
        {
            TeamState ts = world.Economy.GetTeam(killerTeam);
            ts.Credits += isBoss ? 120.0 + Monsters.Level[m] * 3.0 : 8.0 + Monsters.Level[m] * 0.5;
            if (isBoss && world.Ecology.TeamLoot != null && killerTeam < world.Ecology.TeamLoot.Length)
                world.Ecology.TeamLoot[killerTeam].RelicShards += 15 + Monsters.Level[m] / 4;
        }

        if (ActorBuffCooldownStore.IsCitizenActor(killerActorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(killerActorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount)
            {
                int sid = world.Colony.Citizens[cIdx].HomeSettlementId;
                if ((uint)sid < SettlementStore.MaxSettlements && world.Colony.Settlements.Active[sid])
                    world.Colony.Settlements.StockRations[sid] += isBoss ? 12f : 1.5f;
            }
        }

        // Drop Meat carcass -> villagers harvest Meat into Rations -> transitions to Bones -> Alloy + Credits
        Carcasses.SpawnFromMonster(
            Monsters.TemplateId[m],
            Monsters.Level[m],
            isBoss,
            Monsters.PosX[m],
            Monsters.PosY[m],
            Monsters.FrameWidth[m]);

        RealmMasterCatalog? catalog = world.Actors.Catalog;
        if (catalog != null)
            world.SkillCombat.Vfx.SpawnClassicEffect(catalog, isBoss ? 10 : 12, Monsters.PosX[m], Monsters.PosY[m] - 8f, CombatEffectLayer.Low);
    }

    public bool TryHarvestCarcass(
        SimWorld world,
        int carcassSlot,
        uint expectedGen,
        float drainAmount,
        int settlementId,
        int harvesterTeamId,
        out CarcassStage harvestedStage,
        out float drainedAmount,
        out bool transitionedToBones,
        out bool depleted)
    {
        bool wasBoss = (uint)carcassSlot < WorldCarcassStore.Capacity && Carcasses.IsBoss[carcassSlot] != 0;
        if (!Carcasses.TryHarvest(carcassSlot, expectedGen, drainAmount,
                out harvestedStage, out drainedAmount, out transitionedToBones, out depleted))
            return false;

        if ((uint)settlementId < SettlementStore.MaxSettlements && world.Colony.Settlements.Active[settlementId])
        {
            if (harvestedStage == CarcassStage.Meat)
            {
                world.Colony.Settlements.StockRations[settlementId] += drainedAmount * 0.90f;
            }
            else if (harvestedStage == CarcassStage.Bones)
            {
                world.Colony.Settlements.StockAlloy[settlementId] += drainedAmount * 0.70f;
            }
        }

        if (harvestedStage == CarcassStage.Bones &&
            harvesterTeamId >= 0 && harvesterTeamId < EconomyAndBuildSystem.MaxTeams)
        {
            world.Economy.GetTeam(harvesterTeamId).Credits += drainedAmount * (wasBoss ? 1.8 : 0.75);
            if (wasBoss && world.Ecology.TeamLoot != null && harvesterTeamId < world.Ecology.TeamLoot.Length)
                world.Ecology.TeamLoot[harvesterTeamId].RelicShards += Math.Max(1, (int)(drainedAmount * 0.12f));
        }

        return true;
    }

    public static uint ComputeMonsterKillXp(int monsterLevel, bool isBoss)
    {
        uint baseXp = (uint)Math.Max(36, 48 + monsterLevel * 18);
        return isBoss ? baseXp * 8u : baseXp;
    }

    private static void DistributeNearbyPartyAssistXp(
        SimWorld world,
        int killerActorIndex,
        int killerTeam,
        float kx,
        float ky,
        uint baseXp)
    {
        uint assistXp = Math.Max(12u, baseXp / 2u);
        const float radiusSq = 240f * 240f;
        int granted = 0;

        int citCount = world.Colony.VisualCitizenCount;
        VisualCitizenSlot[] cits = world.Colony.Citizens;
        for (int c = 0; c < citCount && granted < 8; c++)
        {
            if (cits[c].Alive == 0 || cits[c].TeamId != killerTeam) continue;
            int actorIdx = ActorBuffCooldownStore.CitizenToActorIndex(c);
            if (actorIdx == killerActorIndex) continue;
            float dx = cits[c].PosX - kx;
            float dy = cits[c].PosY - ky;
            if (dx * dx + dy * dy <= radiusSq)
            {
                ActorProgressionSystem.GrantCitizenExp(world, c, assistXp);
                granted++;
            }
        }
    }

    private static void GrantActorKillXp(SimWorld world, int actorIndex, uint expectedGen, uint xp)
    {
        if (xp == 0) return;
        if ((uint)actorIndex < UnitStore.Capacity)
        {
            if (world.Store.Gen[actorIndex] == expectedGen && (world.Store.Flags[actorIndex] & UnitFlags.Active) != 0)
                ActorProgressionSystem.GrantUnitExp(world, actorIndex, xp);
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount && world.Colony.Citizens[cIdx].Alive != 0)
                ActorProgressionSystem.GrantCitizenExp(world, cIdx, xp);
        }
    }

    private void ApplyMonsterAttackHit(SimWorld world, int m, int targetActorIndex)
    {
        int mobActorIdx = ActorBuffCooldownStore.WorldMonsterToActorIndex(m);
        ActorBuffModifiers mobMods = world.SkillCombat.Buffs.GetModifiers(mobActorIdx);
        ActorBuffModifiers tgtMods = world.SkillCombat.Buffs.GetModifiers(targetActorIndex);

        if (mobMods.IsBlinded)
        {
            world.SkillCombat.Vfx.SpawnPopup(RealmPopupLabelKind.Damage, DamagePopupKind.Miss, Monsters.PosX[m], Monsters.PosY[m] - 24f, 0);
            return;
        }

        float atk = Monsters.Attack[m] * MathF.Max(0.2f, 1f + mobMods.AttackPercent / 100f);
        bool isCrit = NextFloat() * 100f < (Monsters.CritChancePct[m] + mobMods.CritPercent);
        float raw = atk * (isCrit ? 1.85f : 1.0f);

        float def = 0f;
        float dodge = tgtMods.DodgePercent;
        if (ActorBuffCooldownStore.IsCitizenActor(targetActorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(targetActorIndex);
            if ((uint)cIdx >= (uint)world.Colony.VisualCitizenCount || world.Colony.Citizens[cIdx].Alive == 0) return;
            ref readonly ActorProfileData cp = ref world.Colony.Citizens[cIdx].Profile;
            def = cp.Defense;
            dodge += cp.DodgeChancePct;
        }
        else if ((uint)targetActorIndex < UnitStore.Capacity)
        {
            if ((world.Store.Flags[targetActorIndex] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active) return;
            if (world.Actors.UnitProfiles[targetActorIndex].Enabled != 0)
            {
                def = world.Actors.UnitProfiles[targetActorIndex].Defense;
                dodge += world.Actors.UnitProfiles[targetActorIndex].DodgeChancePct;
            }
            else
            {
                def = MathF.Max(2f, world.Store.MaxHp[targetActorIndex] * 0.025f);
            }
        }

        if (NextFloat() * 100f < Math.Clamp(dodge * 0.55f + 6.0f, 6f, 45f))
            return;

        float pierceMult = 1f - Math.Clamp(Monsters.ArmorPiercePct[m], 0f, 55f) / 100f;
        float effDef = MathF.Max(0f, def * (1f + (tgtMods.DefensePercent - tgtMods.ArmorReductionPercent) / 100f) * pierceMult);
        double mit = Math.Max(1.0, raw - effDef);
        if (tgtMods.DamageReductionPercent > 0f)
            mit *= Math.Max(0.15, 1.0 - tgtMods.DamageReductionPercent / 100.0);

        float dmg = (float)Math.Max(1.0, Math.Round(mit * (0.85 + NextFloat() * 0.30)));
        ApplyDamageToVictimActor(world, targetActorIndex, dmg, isCrit);
    }

    private static void ApplyDamageToVictimActor(SimWorld world, int targetActorIndex, float dmg, bool isCrit)
    {
        if (ActorBuffCooldownStore.IsCitizenActor(targetActorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(targetActorIndex);
            if ((uint)cIdx >= (uint)world.Colony.VisualCitizenCount || world.Colony.Citizens[cIdx].Alive == 0) return;
            ref VisualCitizenSlot c = ref world.Colony.Citizens[cIdx];
            c.Hp = MathF.Max(0f, c.Hp - dmg);
            world.SkillCombat.Buffs.LastDamagedTimeSec[targetActorIndex] = world.SkillCombat.Buffs.ElapsedSec;
            ActorMotionSystem.TriggerKnockUp(ref world.ActorMotions.CitizenMotions[cIdx], doubleJump: isCrit);
            world.SkillCombat.Vfx.SpawnPopup(RealmPopupLabelKind.Damage, isCrit ? DamagePopupKind.Crit : DamagePopupKind.Normal, c.PosX, c.PosY - 24f, (int)dmg);
            if (c.Hp <= 0f)
                c.Alive = 0;
        }
        else if ((uint)targetActorIndex < UnitStore.Capacity)
        {
            UnitStore st = world.Store;
            if ((st.Flags[targetActorIndex] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active) return;
            st.Hp[targetActorIndex] = MathF.Max(0f, st.Hp[targetActorIndex] - dmg);
            world.SkillCombat.Buffs.LastDamagedTimeSec[targetActorIndex] = world.SkillCombat.Buffs.ElapsedSec;
            ActorMotionSystem.TriggerKnockUp(ref world.ActorMotions.UnitMotions[targetActorIndex], doubleJump: isCrit);
            world.SkillCombat.Vfx.SpawnPopup(RealmPopupLabelKind.Damage, isCrit ? DamagePopupKind.Crit : DamagePopupKind.Normal, st.PosX[targetActorIndex], st.PosY[targetActorIndex] - 24f, (int)dmg);
            if (st.Hp[targetActorIndex] <= 0f)
            {
                world.SkillCombat.Buffs.ClearActor(targetActorIndex);
                world.Actors.ClearUnitSlot(targetActorIndex);
                world.ActorMotions.ClearUnitSlot(targetActorIndex);
                world.DespawnUnit(new UnitHandle(targetActorIndex, st.Gen[targetActorIndex]));
                world.Combat.KillCount++;
            }
        }
    }

    private void SpawnBloodEclipseSurgePack(SimWorld world)
    {
        RealmMasterCatalog? catalog = world.Actors.Catalog;
        if (catalog == null || world.CurrentMap == null || Monsters.ActiveCount >= WorldMonsterStore.Capacity - 24)
            return;

        SettlementStore s = world.Colony.Settlements;
        float hx = s.SettlementCount > 0 && s.Active[0] ? s.PosX[0] : world.CurrentMap.Width * 12f;
        float hy = s.SettlementCount > 0 && s.Active[0] ? s.PosY[0] : world.CurrentMap.Height * 12f;

        var allMobs = catalog.AllMonsters;
        if (allMobs.Length == 0) return;

        int spawned = 0;
        float wardHalf = s.SettlementCount > 0 && s.Active[0]
            ? MathF.Max(WorldEcologySpawner.VillageSafeRadiusPx, SettlementStore.GetMainHallWardHalfExtentPx(s.MainHallLevel[0]))
            : WorldEcologySpawner.VillageSafeRadiusPx;
        for (int attempt = 0; attempt < 96 && spawned < 16 && Monsters.ActiveCount < WorldMonsterStore.Capacity; attempt++)
        {
            int tplIdx = (int)(NextFloat() * allMobs.Length) % allMobs.Length;
            MonsterTemplate tpl = allMobs[tplIdx];
            if (tpl.IsBoss || WorldMonsterStore.IsAmbientNonThreat(tpl) || WorldMonsterStore.ResolveEffectiveLevel(tpl) > 30)
                continue;

            float ang = spawned * (MathF.Tau / 16f) + NextFloat() * 0.4f;
            float dist = wardHalf + WorldEcologySpawner.WardSpawnBufferPx + 45f + NextFloat() * 190f;
            float px = Math.Clamp(hx + MathF.Cos(ang) * dist, 48f, (world.CurrentMap.Width - 2) * world.CurrentMap.TileWidth);
            float py = Math.Clamp(hy + MathF.Sin(ang) * dist, 48f, (world.CurrentMap.Height - 2) * world.CurrentMap.TileHeight);
            if (s.IsPointInsideAnyWard(px, py, WorldEcologySpawner.WardSpawnBufferPx * 0.85f)) continue;

            int slot = Monsters.Spawn(tpl, px, py, zoneId: 0, ringTier: 1, UseOriginalBossStats, NextFloat() < 0.5f ? -1f : 1f, (byte)(tpl.Id % 5));
            if (slot >= 0)
            {
                Monsters.IsEliteVariant[slot] = 1;
                Monsters.MoveSpeed[slot] *= 1.15f;
                Monsters.Grid.InsertSlot(Monsters, slot);
                spawned++;
            }
        }
        if (spawned > 0)
            BloodEclipseWavesSpawned++;
    }
}
