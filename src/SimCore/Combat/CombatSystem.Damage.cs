using System;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    private void ApplyDamage(
        SimWorld world, RwUnitRegistry registry, int directTargetSlot, float directDamage, float areaDamage,
        float areaRadius, float shieldMult, float buildingMult, bool hitsUnderwater, bool hitsAir,
        bool areaHitUnderwaterAlways, bool areaHitAirAndLandSameTime, Span<int> splashVictims,
        float? impactX = null, float? impactY = null, int attackerTeam = -1, int attackerSlot = -1)
    {
        UnitStore store = world.Store;
        if (directTargetSlot >= 0 && (uint)directTargetSlot < UnitStore.Capacity &&
            (store.Flags[directTargetSlot] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active &&
            directDamage > 0f &&
            CanProjectileHitUnit(store, directTargetSlot, hitsUnderwater, hitsAir))
        {
            ApplySingleHit(world, registry, directTargetSlot, directDamage, shieldMult, buildingMult, splashVictims, attackerTeam, attackerSlot);
        }

        if (areaDamage > 0f && areaRadius > 1f)
        {
            float cx = impactX ?? (directTargetSlot >= 0 ? store.PosX[directTargetSlot] : 0f);
            float cy = impactY ?? (directTargetSlot >= 0 ? store.PosY[directTargetSlot] : 0f);

            int groundCount = world.SpatialGrid.QueryRadius(store, cx, cy, areaRadius, SpatialHashGrid.PlaneGround, splashVictims);
            for (int i = 0; i < groundCount; i++)
            {
                int victim = splashVictims[i];
                if (victim == directTargetSlot) continue;
                if (!CanProjectileHitUnit(store, victim, hitsUnderwater || areaHitUnderwaterAlways, hitsAir)) continue;
                float d = MathF.Sqrt((store.PosX[victim] - cx) * (store.PosX[victim] - cx) + (store.PosY[victim] - cy) * (store.PosY[victim] - cy));
                if (d <= areaRadius)
                {
                    float falloff = MathF.Max(0.15f, 1f - (d / areaRadius));
                    ApplySingleHit(world, registry, victim, areaDamage * falloff, shieldMult, buildingMult, splashVictims, attackerTeam, attackerSlot);
                }
            }

            if (hitsAir || areaHitAirAndLandSameTime)
            {
                int airCount = world.SpatialGrid.QueryRadius(store, cx, cy, areaRadius, SpatialHashGrid.PlaneAir, splashVictims);
                for (int i = 0; i < airCount; i++)
                {
                    int victim = splashVictims[i];
                    if (victim == directTargetSlot) continue;
                    float d = MathF.Sqrt((store.PosX[victim] - cx) * (store.PosX[victim] - cx) + (store.PosY[victim] - cy) * (store.PosY[victim] - cy));
                    if (d <= areaRadius)
                    {
                        float falloff = MathF.Max(0.15f, 1f - (d / areaRadius));
                        ApplySingleHit(world, registry, victim, areaDamage * falloff, shieldMult, buildingMult, splashVictims, attackerTeam, attackerSlot);
                    }
                }
            }
        }
    }

    public void ApplySingleHitForTest(SimWorld world, RwUnitRegistry registry, int victimSlot, float rawDamage, float shieldMult, float buildingMult, int attackerTeam = -1, int attackerSlot = -1)
        => ApplySingleHit(world, registry, victimSlot, rawDamage, shieldMult, buildingMult, stackalloc int[16], attackerTeam, attackerSlot);

    private static bool CanProjectileHitUnit(UnitStore store, int victim, bool hitsUnderwater, bool hitsAir)
    {
        UnitFlags vf = store.Flags[victim];
        if ((vf & UnitFlags.Submerged) != 0 || store.Height[victim] <= -5.0f)
            return hitsUnderwater;
        if ((vf & UnitFlags.Air) != 0 || store.MoveType[victim] == MovementType.Air)
            return hitsAir;
        return true;
    }

    private void ApplySingleHit(
        SimWorld world, RwUnitRegistry registry, int victimSlot, float damage, float shieldMult,
        float buildingMult, Span<int> nukeChainScratch, int attackerTeam = -1, int attackerSlot = -1)
    {
        UnitStore store = world.Store;
        if ((store.Flags[victimSlot] & UnitFlags.Active) == 0) return;

        // Attachment damage redirection (redirectDamageToParent / redirectDamageToParent_shieldOnly)
        if ((store.Flags[victimSlot] & UnitFlags.AttachedToParent) != 0 &&
            world.Economy.TryGetAttachmentDefForChild(world, registry, victimSlot, out int attParentSlot, out AttachmentDef? attDef) &&
            attDef != null)
        {
            if (attDef.RedirectDamageToParentShieldOnly)
            {
                if (store.Shield[attParentSlot] > 0f)
                {
                    float pDmg = damage * shieldMult;
                    store.ShieldHitTimer[attParentSlot] = 0.25f;
                    if (store.Shield[attParentSlot] >= pDmg) { store.Shield[attParentSlot] -= pDmg; return; }
                    float absorbed = store.Shield[attParentSlot] / MathF.Max(0.01f, pDmg);
                    store.Shield[attParentSlot] = 0f;
                    damage *= (1f - absorbed);
                }
            }
            else if (attDef.RedirectDamageToParent)
            {
                victimSlot = attParentSlot;
            }
        }

        int victimTeam = store.TeamId[victimSlot];
        store.LastDamagedTick[victimSlot] = world.TickNumber;
        if (attackerSlot >= 0 && attackerTeam != victimTeam)
            store.LastAttackerSlot[victimSlot] = attackerSlot;
        if ((uint)victimTeam < (uint)_lastTeamDamagedTick.Length && attackerTeam != victimTeam)
            _lastTeamDamagedTick[victimTeam] = world.TickNumber;
        CombatIntensity = MathF.Min(10f, CombatIntensity + Math.Clamp(damage * 0.008f, 0.08f, 1.5f));

        bool isBld = (store.Flags[victimSlot] & UnitFlags.Building) != 0;
        float remaining = isBld ? damage * buildingMult : damage;

        // TR_01 Ward Pylon: Vault defenders take 90% reduced damage while Ward Pylon is alive
        if (store.ArenaId[victimSlot] > 0 && victimTeam == Ecology.EcologySystem.AbyssalTeamId &&
            world.Dungeons.HasActiveWardPylon(store.ArenaId[victimSlot]))
        {
            remaining *= 0.10f;
        }

        // Soft-capped Commander Aura / Veterancy damage reduction (max 60% DR)
        byte vDefTier = (byte)(store.BuffTierPacked[victimSlot] & 0xF);
        float dr = vDefTier > 0 ? (vDefTier / 15f) * 0.25f : 0f;
        if (store.VeterancyRank[victimSlot] >= 4) dr += 0.10f;
        if (dr > 0f) remaining *= (1f - MathF.Min(0.60f, dr));

        if (store.Shield[victimSlot] > 0f)
        {
            store.ShieldHitTimer[victimSlot] = 0.25f;
            RecentVfx.Add(new VfxEvent(VfxKind.ShieldHit, store.PosX[victimSlot], store.PosY[victimSlot], store.PosX[victimSlot], store.PosY[victimSlot], store.Radius[victimSlot] + 8f, store.TeamId[victimSlot], 0.24f));
            float sDmg = remaining * shieldMult;
            if (store.Shield[victimSlot] >= sDmg) { store.Shield[victimSlot] -= sDmg; return; }
            float absorbedRatio = store.Shield[victimSlot] / MathF.Max(0.01f, sDmg);
            store.Shield[victimSlot] = 0f;
            remaining *= (1f - absorbedRatio);
        }

        if (remaining > 0f)
        {
            if (world.TickNumber - store.HpDeltaTick[victimSlot] > 45L)
                store.HpDelta[victimSlot] = remaining;
            else
                store.HpDelta[victimSlot] += remaining;
            store.HpDeltaTick[victimSlot] = world.TickNumber;
        }
        store.Hp[victimSlot] -= remaining;
        RwUnitDef? vDef = registry.GetUnitById(store.TypeId[victimSlot]);
        if (remaining > 0f)
        {
            byte atkDmgCh = attackerSlot >= 0 && (uint)attackerSlot < UnitStore.Capacity
                ? (byte)(registry.GetUnitById(store.TypeId[attackerSlot])?.Core.DamageType ?? DamageType.Kinetic)
                : (byte)0;
            world.Mercenaries.RecordNemesisDamageByUnit(victimSlot, atkDmgCh, remaining);
        }
        if (store.Hp[victimSlot] > 0f)
        {
            if (remaining > 0f && world.Actors.UnitProfiles[victimSlot].Enabled != 0)
            {
                ref Actors.ActorMotionState vm = ref world.ActorMotions.UnitMotions[victimSlot];
                if (remaining >= MathF.Max(25f, store.MaxHp[victimSlot] * 0.14f))
                    Actors.ActorMotionSystem.TriggerKnockUp(ref vm, doubleJump: remaining >= store.MaxHp[victimSlot] * 0.25f);
                else
                    vm.HitFlashSec = Actors.ActorMotionSystem.HitFlashDurationSec;
            }
            world.Economy.DispatchEvent(world, registry, victimSlot, ActionEventType.TookDamage);
            return;
        }

        if (vDef != null && vDef.Core.DisableDeathOnZeroHp)
        {
            store.Hp[victimSlot] = 1f;
            world.Economy.DispatchEvent(world, registry, victimSlot, ActionEventType.TookDamage);
            return;
        }

        // Sol-Aurex first-0-HP Phoenix Egg Rebirth check
        if (world.Ecology.TryTriggerPhoenixEggRebirth(world, victimSlot))
        {
            return;
        }

        // Nemesis Emergency Recall / Kneeling Duel check before permanent death
        if (world.Mercenaries.HandleNemesisZeroHp(world, victimSlot, attackerTeam))
        {
            return;
        }

        // Commander Medevac protection (Watchlist #13 / PHASE_03 §2.1: never delete Commanders permanently)
        if ((store.CustomFlags[victimSlot] & UnitStore.CustomFlagCommander) != 0 &&
            world.Commanders.HandleCommanderZeroHp(world, victimSlot))
        {
            return;
        }

        {
            ushort vTypeId = store.TypeId[victimSlot];
            float vx = store.PosX[victimSlot];
            float vy = store.PosY[victimSlot];
            float vHead = store.Heading[victimSlot];
            int vTeam = store.TeamId[victimSlot];

            if (Wrecks.Count >= MaxWrecks) Wrecks.RemoveAt(0);
            Wrecks.Add(new WreckEvent(vTypeId, vx, vy, vHead, isBld, world.TickNumber));
            RecentSounds.Add(new SoundEvent(vDef?.Core.IsBug == true ? "bug_die" : (isBld ? "buiding_explode" : "unit_explode"), vx, vy));

            var handle = new UnitHandle(victimSlot, store.Gen[victimSlot]);
            world.Empire.OnCombatUnitKilled(world, victimSlot);
            world.Economy.OnUnitRemoved(world, handle, vDef);
            world.Actors.ClearUnitSlot(victimSlot);
            world.ActorMotions.ClearUnitSlot(victimSlot);
            store.Despawn(handle);
            world.Ecology.OnUnitKilled(world, victimSlot, vDef, attackerTeam, attackerSlot);
            KillCount++;
            if (attackerSlot >= 0 && (uint)attackerSlot < UnitStore.Capacity && (store.Flags[attackerSlot] & UnitFlags.Active) != 0)
            {
                world.Economy.DispatchEvent(world, registry, attackerSlot, ActionEventType.KilledAnyUnit);
                bool isEliteOrBoss = vDef != null && (vDef.Core.IsExperimental || vDef.Core.MaxHp >= 3000f);
                GrantKillVeterancyAndCommanderXp(world, store, attackerSlot, vDef?.Core.Price ?? 300f, isEliteOrBoss);
            }
            if (attackerTeam >= 0 && attackerTeam != vTeam)
            {
                TeamState kTeam = world.Economy.GetTeam(attackerTeam);
                if (isBld) kTeam.BuildingsKilled++;
                else kTeam.UnitsKilled++;
            }

            if (vDef != null && vDef.Core.NukeOnDeath)
            {
                RecentVfx.Add(new VfxEvent(VfxKind.NukeExplosion, vx, vy, vx, vy, vDef.Core.NukeOnDeathRange, vTeam, 1.3f));
                RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, vx, vy, vx, vy, MathF.Max(220f, vDef.Core.NukeOnDeathRange * 1.4f), vTeam, 1.0f));
                RecentSounds.Add(new SoundEvent("nuke_explode", vx, vy, AlwaysPlay: true));
                int hitCount = world.SpatialGrid.QueryRadius(store, vx, vy, vDef.Core.NukeOnDeathRange, SpatialHashGrid.PlaneGround, nukeChainScratch);
                for (int k = 0; k < hitCount; k++)
                {
                    int other = nukeChainScratch[k];
                    if ((store.Flags[other] & UnitFlags.Active) != 0)
                        store.Hp[other] -= vDef.Core.NukeOnDeathDamage * 0.5f;
                }
            }
        }
    }

    private static void GrantKillVeterancyAndCommanderXp(SimWorld world, UnitStore store, int attackerSlot, double victimCost, bool isEliteOrBoss = false)
    {
        uint xpGain = (uint)Math.Clamp(Math.Round(Math.Max(25.0, victimCost * 0.25)), 20, 600);
        uint actorXp = isEliteOrBoss ? xpGain * 4u : xpGain;
        if (world.Actors.UnitProfiles[attackerSlot].Enabled != 0)
            Actors.ActorProgressionSystem.GrantUnitExp(world, attackerSlot, actorXp);
        uint nextXp = Math.Min(65000u, (uint)store.VeterancyXp[attackerSlot] + xpGain);
        store.VeterancyXp[attackerSlot] = (ushort)nextXp;
        byte rank = nextXp switch
        {
            >= 4500 => 5,
            >= 2700 => 4,
            >= 1500 => 3,
            >= 750 => 2,
            >= 300 => 1,
            _ => 0
        };
        if (rank > store.VeterancyRank[attackerSlot])
            store.VeterancyRank[attackerSlot] = rank;

        ushort cid = store.CorpsId[attackerSlot];
        if (cid < world.Commanders.Store.CorpsCount && world.Commanders.Store.Corps[cid].Active != 0)
        {
            ref var corps = ref world.Commanders.Store.Corps[cid];
            corps.Morale = MathF.Min(100f, corps.Morale + 2.5f);
            short cmdId = corps.CommanderId;
            if (cmdId >= 0 && cmdId < world.Commanders.Store.CommanderCount && world.Commanders.Store.Commanders[cmdId].Active != 0)
            {
                world.Commanders.AddCommanderXp(cmdId, (float)(xpGain * 0.45));
                world.Commanders.Store.Commanders[cmdId].Energy = MathF.Min(100f, world.Commanders.Store.Commanders[cmdId].Energy + 2f);
            }
        }
        else if ((store.CustomFlags[attackerSlot] & UnitStore.CustomFlagCommander) != 0)
        {
            int cmdId = world.Commanders.Store.FindByUnitSlot(attackerSlot, store.Gen[attackerSlot]);
            if (cmdId >= 0)
            {
                world.Commanders.AddCommanderXp(cmdId, (float)(xpGain * 0.5));
                world.Commanders.Store.Commanders[cmdId].Energy = MathF.Min(100f, world.Commanders.Store.Commanders[cmdId].Energy + 2f);
            }
        }
    }
}
