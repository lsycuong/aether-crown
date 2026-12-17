using System;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    public void ApplySingleHitWithSynergyForTest(
        SimWorld world, RwUnitRegistry registry, int victimSlot, float rawDamage, float shieldMult, float buildingMult,
        int attackerTeam, int attackerSlot, DamageType dmgType, UnitStatusFlags statusApply = UnitStatusFlags.None, float statusDurationSec = 4f)
    {
        Span<int> scratch = stackalloc int[32];
        float ix = (uint)victimSlot < UnitStore.Capacity ? world.Store.PosX[victimSlot] : 0f;
        float iy = (uint)victimSlot < UnitStore.Capacity ? world.Store.PosY[victimSlot] : 0f;
        ApplySingleHitWithSynergy(world, registry, victimSlot, rawDamage, shieldMult, buildingMult, scratch, attackerTeam, attackerSlot, dmgType, statusApply, statusDurationSec, groundsFlying: false, isDirectHit: true, ix, iy);
    }

    private void ApplySingleHitWithSynergy(
        SimWorld world, RwUnitRegistry registry, int victimSlot, float rawDamage, float shieldMult, float buildingMult,
        Span<int> scratch, int attackerTeam, int attackerSlot,
        DamageType dmgType, UnitStatusFlags statusApply, float statusDurationSec, bool groundsFlying,
        bool isDirectHit, float impactX, float impactY)
    {
        UnitStore store = world.Store;
        if ((store.Flags[victimSlot] & UnitFlags.Active) == 0) return;

        RwUnitDef? vDef = registry.GetUnitById(store.TypeId[victimSlot]);
        RwUnitDef? aDef = (uint)attackerSlot < UnitStore.Capacity ? registry.GetUnitById(store.TypeId[attackerSlot]) : null;
        int tick = (int)world.TickNumber;

        // [1] 5x5 Counter Matrix + Flying SkyPiercer cap + Siege/Palisade/SmartGate multipliers
        ArmorClass armor = (ArmorClass)(store.ArmorAndDmgClass[victimSlot] >> 4);
        if (store.Shield[victimSlot] > 0f && vDef != null && vDef.Core.MaxShield >= vDef.Core.MaxHp * 0.4f)
            armor = ArmorClass.Aegis;
        float counterMult = DamageMultiplierMatrix[(int)dmgType, (int)armor];
        bool victimFlying = (store.Flags[victimSlot] & UnitFlags.Air) != 0 && store.GroundedActive[victimSlot] == 0;
        if (victimFlying && dmgType == DamageType.SkyPiercer)
            counterMult = MathF.Min(1.85f, counterMult * 1.55f);
        if (vDef != null && vDef.Core.IsSmartGate && aDef != null && aDef.Core.IsSiegeRam)
            counterMult *= 2.0f;
        if (vDef != null && vDef.Core.IsPalisade && (statusApply & UnitStatusFlags.Burn) != 0)
            counterMult *= 2.0f;

        float modDamage = rawDamage * counterMult;

        // [2] Positional (Front / Flank / Rear), ShieldWall, HeightMod, Cover / Crater Dug-In
        float posMod = 1.0f;
        float ax = (uint)attackerSlot < UnitStore.Capacity ? store.PosX[attackerSlot] : impactX;
        float ay = (uint)attackerSlot < UnitStore.Capacity ? store.PosY[attackerSlot] : impactY;
        float toAtkX = ax - store.PosX[victimSlot];
        float toAtkY = ay - store.PosY[victimSlot];
        float dSq = toAtkX * toAtkX + toAtkY * toAtkY;
        float moraleShock = 0f;
        if (dSq > 1f && (store.Flags[victimSlot] & UnitFlags.Building) == 0)
        {
            float invD = 1f / MathF.Sqrt(dSq);
            float dot = MathF.Cos(store.Heading[victimSlot]) * (toAtkX * invD) + MathF.Sin(store.Heading[victimSlot]) * (toAtkY * invD);
            bool hasShieldWall = vDef != null && (vDef.Attack.CachedFlags & UnitCombatCacheFlags.ShieldWall) != 0;
            if (dot >= 0.5f)
            {
                if (hasShieldWall && isDirectHit) posMod *= 0.75f;
            }
            else if (dot >= -0.707f)
            {
                posMod *= 1.15f;
                if (hasShieldWall && isDirectHit) posMod *= 0.875f;
                moraleShock = 1.5f;
            }
            else
            {
                posMod *= 1.25f;
                moraleShock = 2.5f;
                if (store.CorpsId[victimSlot] < world.Commanders.Store.CorpsCount &&
                    world.Commanders.Store.Corps[store.CorpsId[victimSlot]].RetreatTimerSec > 0f)
                    posMod *= 0.85f;
            }
        }

        if (world.CurrentMap != null)
        {
            int vtx = world.Pathing.WorldToTileX(store.PosX[victimSlot]);
            int vty = world.Pathing.WorldToTileY(store.PosY[victimSlot]);
            byte vDyn = world.CurrentMap.GetDynamicFlags(vtx, vty);
            if (!victimFlying && isDirectHit)
            {
                if (TileDynamicFlagsHelper.HasCover(vDyn)) posMod *= 0.75f;
                else if (TileDynamicFlagsHelper.GetSurfaceState(vDyn) == TileSurfaceState.Crater &&
                         armor == ArmorClass.Light && store.StationaryTicks[victimSlot] >= 60)
                {
                    posMod *= 0.80f;
                    CanTriggerCombo(store, victimSlot, ComboKind.CraterDugIn, tick, 8);
                }
            }
            if ((uint)attackerSlot < UnitStore.Capacity && !victimFlying && (store.Flags[attackerSlot] & UnitFlags.Air) == 0)
            {
                int atx = world.Pathing.WorldToTileX(ax);
                int aty = world.Pathing.WorldToTileY(ay);
                int dH = TileDynamicFlagsHelper.GetHeightTier(world.CurrentMap.GetDynamicFlags(atx, aty)) -
                         TileDynamicFlagsHelper.GetHeightTier(vDyn);
                if (dH >= 1) posMod *= 1.10f;
                else if (dH <= -1 && isDirectHit) posMod *= 0.80f;
            }
        }

        // [3] Corrode / Acid Meltdown & Stagger vulnerability
        byte vMask = store.StatusMask[victimSlot];
        if ((vMask & (byte)UnitStatusFlags.Corrode) != 0)
            posMod *= (tick < store.AcidMeltdownUntilTick[victimSlot] ? 1.30f : 1.15f);
        if ((vMask & (byte)UnitStatusFlags.Stagger) != 0)
            posMod *= 1.35f;

        // Combo #11: Timberline Ambush (Stealth + SoftCover first strike)
        if ((uint)attackerSlot < UnitStore.Capacity && aDef != null && aDef.Core.IsStealth &&
            world.CurrentMap != null && TileDynamicFlagsHelper.HasCover(world.CurrentMap.GetDynamicFlags(
                world.Pathing.WorldToTileX(ax), world.Pathing.WorldToTileY(ay))) &&
            CanTriggerCombo(store, victimSlot, ComboKind.TimberlineAmbush, tick, 12))
        {
            posMod *= 1.35f;
            moraleShock += 5f;
        }

        modDamage *= posMod;

        // [4] Aegis Wall Load Sharing & Melee Reflection
        if (vDef != null && (vDef.Attack.CachedFlags & UnitCombatCacheFlags.AegisLoadSharing) != 0 &&
            (vMask & (byte)UnitStatusFlags.Shock) == 0 && store.Shield[victimSlot] < modDamage * 0.5f)
        {
            int n = world.SpatialGrid.QueryRadius(store, store.PosX[victimSlot], store.PosY[victimSlot], 64f, SpatialHashGrid.PlaneGround, scratch);
            for (int k = 0; k < n && modDamage > 0f; k++)
            {
                int ally = scratch[k];
                if (ally == victimSlot || store.TeamId[ally] != store.TeamId[victimSlot] || store.Shield[ally] <= 0f) continue;
                RwUnitDef? allyDef = registry.GetUnitById(store.TypeId[ally]);
                if (allyDef == null || (allyDef.Attack.CachedFlags & UnitCombatCacheFlags.AegisLoadSharing) == 0) continue;
                float share = MathF.Min(store.Shield[ally], modDamage * 0.4f);
                store.Shield[ally] -= share;
                store.ShieldHitTimer[ally] = 0.25f;
                modDamage -= share;
            }
        }

        if (vDef != null && vDef.Core.HasLoadSharingShield && aDef != null && aDef.Attack.IsMelee && (uint)attackerSlot < UnitStore.Capacity)
            ApplySingleHit(world, registry, attackerSlot, modDamage * 0.15f, 1f, 1f, scratch, store.TeamId[victimSlot], victimSlot);

        // Apply main hit (handles Commander soft-cap DR, Shield, Hp, Medevac, Wreck, KillCount)
        bool isMeleeHit = aDef != null && aDef.Attack.IsMelee;
        modDamage *= world.Ecology.GetIncomingDamageMultiplier(victimSlot, dmgType, isMeleeHit);
        modDamage = world.Titans.ModifyIncomingDamage(world, victimSlot, modDamage, dmgType, attackerSlot);
        if (isDirectHit && world.Titans.IsProtectedByAegisDome(world, victimSlot))
            modDamage *= 0.75f;
        world.Ecology.OnUnitDamaged(world, victimSlot, modDamage, dmgType, attackerTeam, attackerSlot, statusApply);
        ApplySingleHit(world, registry, victimSlot, modDamage, shieldMult, buildingMult, scratch, attackerTeam, attackerSlot);
        if ((store.Flags[victimSlot] & UnitFlags.Active) == 0) return;

        // [5] Apply Statuses & Check Combos
        if (statusApply != UnitStatusFlags.None)
        {
            for (int bit = 0; bit < 6; bit++)
            {
                UnitStatusFlags sf = (UnitStatusFlags)(1 << bit);
                if ((statusApply & sf) != 0)
                    ApplyStatusEffect(world, victimSlot, sf, statusDurationSec, attackerSlot);
            }
        }

        EvaluateCombatCombos(world, registry, victimSlot, attackerSlot, attackerTeam, dmgType, statusApply, groundsFlying, modDamage, scratch);

        // [6] Corps Morale shock
        if (moraleShock > 0f && store.CorpsId[victimSlot] < world.Commanders.Store.CorpsCount)
        {
            ref var corps = ref world.Commanders.Store.Corps[store.CorpsId[victimSlot]];
            if (corps.Active != 0) corps.Morale = MathF.Max(0f, corps.Morale - moraleShock);
        }
    }

    private void EvaluateCombatCombos(
        SimWorld world, RwUnitRegistry registry, int victimSlot, int attackerSlot, int attackerTeam,
        DamageType dmgType, UnitStatusFlags statusApply, bool groundsFlying, float modDamage, Span<int> scratch)
    {
        UnitStore store = world.Store;
        int tick = (int)world.TickNumber;
        byte vMask = store.StatusMask[victimSlot];
        float vx = store.PosX[victimSlot];
        float vy = store.PosY[victimSlot];

        // Combo #1: Shatter Detonation (Chill + Siege or Heavy Kinetic)
        if ((vMask & (byte)UnitStatusFlags.Chill) != 0 && (dmgType == DamageType.Siege || (dmgType == DamageType.Kinetic && modDamage >= 45f)) &&
            CanTriggerCombo(store, victimSlot, ComboKind.ShatterDetonation, tick, 8))
        {
            store.StatusMask[victimSlot] &= unchecked((byte)~(byte)UnitStatusFlags.Chill);
            store.StatusChillTicks[victimSlot] = 0;
            RecentVfx.Add(new VfxEvent(VfxKind.FrostShatter, vx, vy, vx, vy, 50f, attackerTeam, 0.42f, 0x88DDFFFFu));
            int n = world.SpatialGrid.QueryRadius(store, vx, vy, 50f, SpatialHashGrid.PlaneGround, scratch);
            for (int k = 0; k < n; k++)
                if (store.TeamId[scratch[k]] != attackerTeam)
                    ApplySingleHit(world, registry, scratch[k], modDamage * 0.45f, 1f, 1f, scratch, attackerTeam, attackerSlot);
        }

        // Combo #2: Conductive Arc (Water/Flooded + Shock)
        if (((statusApply & UnitStatusFlags.Shock) != 0 || (vMask & (byte)UnitStatusFlags.Shock) != 0) &&
            IsTouchingWater(world, store, victimSlot, store.MoveType[victimSlot]) &&
            CanTriggerCombo(store, victimSlot, ComboKind.ConductiveArc, tick, 6))
        {
            int n = world.SpatialGrid.QueryRadius(store, vx, vy, 90f, SpatialHashGrid.PlaneGround, scratch);
            int jumps = 0;
            for (int k = 0; k < n && jumps < 4; k++)
            {
                int u = scratch[k];
                if (u == victimSlot || store.TeamId[u] == attackerTeam) continue;
                RecentVfx.Add(new VfxEvent(VfxKind.Lightning, vx, vy, store.PosX[u], store.PosY[u], 3f, attackerTeam, 0.25f, 0x88CCFFFFu));
                ApplySingleHit(world, registry, u, modDamage * 0.55f, 1.5f, 1f, scratch, attackerTeam, attackerSlot);
                jumps++;
            }
        }

        // Combo #3: Inferno Tar-Ignite (OilTrench + Burn)
        if ((statusApply & UnitStatusFlags.Burn) != 0)
        {
            int n = world.SpatialGrid.QueryRadius(store, vx, vy, 60f, SpatialHashGrid.PlaneGround, scratch);
            for (int k = 0; k < n; k++)
            {
                RwUnitDef? nd = registry.GetUnitById(store.TypeId[scratch[k]]);
                if (nd != null && (nd.Attack.CachedFlags & UnitCombatCacheFlags.OilTrench) != 0 &&
                    CanTriggerCombo(store, victimSlot, ComboKind.InfernoTarIgnite, tick, 12))
                {
                    SpawnHazard(1, attackerTeam, store.PosX[scratch[k]], store.PosY[scratch[k]], 58f, 12f);
                    RecentVfx.Add(new VfxEvent(VfxKind.FireBurst, store.PosX[scratch[k]], store.PosY[scratch[k]], store.PosX[scratch[k]], store.PosY[scratch[k]], 58f, attackerTeam, 0.55f, 0xFF7722FFu));
                    break;
                }
            }
        }

        // Combo #4: Aether Overload (Shock + Arcane on Aegis Shield)
        if ((vMask & (byte)UnitStatusFlags.Shock) != 0 && dmgType == DamageType.Arcane && store.Shield[victimSlot] > 0f &&
            CanTriggerCombo(store, victimSlot, ComboKind.AetherOverload, tick, 8))
        {
            float burnShield = MathF.Min(store.Shield[victimSlot], store.MaxShield[victimSlot] * 0.18f);
            store.Shield[victimSlot] -= burnShield;
            store.ShieldRegenDelayTicks[victimSlot] = Math.Max(store.ShieldRegenDelayTicks[victimSlot], (ushort)(4 * TicksPerSec));
            RecentVfx.Add(new VfxEvent(VfxKind.AetherOverload, vx, vy, vx, vy, 60f, attackerTeam, 0.45f, 0x8877FFFFu));
        }

        // Combo #5: Acid Meltdown (Corrode + Pierce)
        if ((vMask & (byte)UnitStatusFlags.Corrode) != 0 && dmgType == DamageType.Pierce &&
            CanTriggerCombo(store, victimSlot, ComboKind.AcidMeltdown, tick, 8))
        {
            store.AcidMeltdownUntilTick[victimSlot] = tick + 5 * TicksPerSec;
            RecentVfx.Add(new VfxEvent(VfxKind.AcidSplash, vx, vy, vx, vy, 28f, attackerTeam, 0.35f, 0x66EE44FFu));
        }

        // Combo #7: High-Ground Volley & Grounded 4s (2 SkyPiercer hits within 4s on Flying <60% HP, or Sky-Spear Spire)
        if ((store.Flags[victimSlot] & UnitFlags.Air) != 0 && store.GroundedActive[victimSlot] == 0 &&
            (dmgType == DamageType.SkyPiercer || groundsFlying))
        {
            if (tick - store.SkyPiercerStackTick[victimSlot] <= 4 * TicksPerSec)
                store.SkyPiercerStackCount[victimSlot]++;
            else
                store.SkyPiercerStackCount[victimSlot] = 1;
            store.SkyPiercerStackTick[victimSlot] = tick;

            if ((groundsFlying || (store.SkyPiercerStackCount[victimSlot] >= 2 && store.Hp[victimSlot] < store.MaxHp[victimSlot] * 0.60f)) &&
                CanTriggerCombo(store, victimSlot, ComboKind.HighGroundVolley, tick, 14))
            {
                store.GroundedSavedHeight[victimSlot] = store.Height[victimSlot];
                store.GroundedActive[victimSlot] = 1;
                store.Height[victimSlot] = 0f;
                store.Flags[victimSlot] &= ~UnitFlags.Air;
                ApplyStatusEffect(world, victimSlot, UnitStatusFlags.Stagger, 4.0f, attackerSlot);
            }
        }

        // Combo #9: Steam-Vent Flash (Overheat + Chill/Water)
        if (store.OverheatStacks[victimSlot] > 0 && ((statusApply & UnitStatusFlags.Chill) != 0 || IsTouchingWater(world, store, victimSlot, store.MoveType[victimSlot])) &&
            CanTriggerCombo(store, victimSlot, ComboKind.SteamVentFlash, tick, 10))
        {
            store.OverheatStacks[victimSlot] = 0;
            int n = world.SpatialGrid.QueryRadius(store, vx, vy, 50f, SpatialHashGrid.PlaneGround, scratch);
            for (int k = 0; k < n; k++)
                if (store.TeamId[scratch[k]] != store.TeamId[victimSlot])
                    ApplyKnockbackImpulse(world, scratch[k], vx, vy, 35f);
        }
    }

    private void ApplyTerrainScarOnImpact(
        SimWorld world, float x, float y, DamageType dmgType, UnitStatusFlags statusApply,
        bool createsCrater, float craterRadius, float totalDmg, int attackerTeam)
    {
        if (world.CurrentMap == null) return;
        RwTmxMap map = world.CurrentMap;
        int tx = world.Pathing.WorldToTileX(x);
        int ty = world.Pathing.WorldToTileY(y);
        int idx = ty * map.Width + tx;
        if ((uint)idx >= (uint)map.TerrainDynamicGrid.Length) return;

        byte dyn = map.TerrainDynamicGrid[idx];
        TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(dyn);

        // Broken Ice -> BrokenWater (Siege >= 150 dmg on Frozen tile)
        if (surf == TileSurfaceState.Frozen && dmgType == DamageType.Siege && totalDmg >= 150f)
        {
            map.TerrainGrid[idx] |= TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.BlockBuildings;
            map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.TidalWater, coverIntact: false);
            map.PassabilityGrid[idx] = OpenWorldGenerator.ComputePassabilityMask(map.TerrainGrid[idx]);
            world.Pathing.RefreshTilePassabilityFromMask(tx, ty, map.PassabilityGrid[idx]);
            map.HasRuntimeTerrainEdits = true;
            TerrainScarsCount++;
            RecentVfx.Add(new VfxEvent(VfxKind.BrokenIceScar, x, y, x, y, 28f, attackerTeam, 9999f));
            return;
        }

        // BridgeRuined (Siege >= 120 dmg on WaterBridge)
        if ((map.TerrainGrid[idx] & TileTerrainFlags.WaterBridge) != 0 && dmgType == DamageType.Siege && totalDmg >= 120f)
        {
            map.TerrainGrid[idx] &= ~TileTerrainFlags.WaterBridge;
            if (map.TileVariantGrid.Length > idx) map.TileVariantGrid[idx] &= unchecked((byte)~OpenWorldGenerator.VariantBridgeFlag);
            map.PassabilityGrid[idx] = OpenWorldGenerator.ComputePassabilityMask(map.TerrainGrid[idx]);
            world.Pathing.RefreshTilePassabilityFromMask(tx, ty, map.PassabilityGrid[idx]);
            map.HasRuntimeTerrainEdits = true;
            TerrainScarsCount++;
            return;
        }

        // Scorched forest cover (Burn on HasCover)
        if ((statusApply & UnitStatusFlags.Burn) != 0 && TileDynamicFlagsHelper.HasCover(dyn))
        {
            map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(TileDynamicFlagsHelper.GetHeightTier(dyn), TileSurfaceState.Scorched, coverIntact: false);
            map.HasRuntimeTerrainEdits = true;
            TerrainScarsCount++;
            SpawnHazard(0, attackerTeam, x, y, 42f, 12f);
            if (MaxScorchMarks == 0 || ScorchMarks.Count < MaxScorchMarks)
                ScorchMarks.Add(new VfxEvent(VfxKind.ScorchedScar, x, y, x, y, 36f, attackerTeam, 9999f));
        }

        // Crater (Siege heavy blast / createsCrater)
        if (createsCrater || (dmgType == DamageType.Siege && craterRadius >= 40f))
        {
            map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(TileDynamicFlagsHelper.GetHeightTier(dyn), TileSurfaceState.Crater, coverIntact: false);
            map.HasRuntimeTerrainEdits = true;
            TerrainScarsCount++;
            if (MaxScorchMarks == 0 || ScorchMarks.Count < MaxScorchMarks)
                ScorchMarks.Add(new VfxEvent(VfxKind.CraterScar, x, y, x, y, MathF.Max(26f, craterRadius * 0.7f), attackerTeam, 9999f));
        }
    }
}
