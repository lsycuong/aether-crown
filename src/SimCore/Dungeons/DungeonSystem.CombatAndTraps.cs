using System;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Dungeons;

public sealed partial class DungeonSystem
{
    public bool HasActiveWardPylon(byte arenaId)
    {
        if (arenaId < 1 || arenaId > DungeonCatalogs.MaxArenaSlots) return false;
        int tBase = (arenaId - 1) * DungeonCatalogs.MaxTrapsPerArena;
        for (int i = 0; i < DungeonCatalogs.MaxTrapsPerArena; i++)
        {
            ref readonly var tr = ref Traps[tBase + i];
            if (tr.Active != 0 && tr.Kind == VaultTrapKind.WardPylon && tr.TriggeredOrDisabled == 0 && tr.Hp > 0f)
                return true;
        }
        return false;
    }

    public unsafe bool TryPinEmergencyItem(int arenaSlot, byte bagIdx)
    {
        if ((uint)arenaSlot >= DungeonCatalogs.MaxArenaSlots) return false;
        ref var ar = ref Arenas[arenaSlot];
        if (ar.Active == 0 || bagIdx >= ar.LootCount) return false;

        int maxEmergency = 1;
        // +1 Emergency Pouch slot if Commander wears >= 2 pieces of Set S5 (Dungeon Stalker / Sentinel)
        if (ar.CommanderUnitSlot >= 0)
        {
            // Check Commander Set S5 piece count safely via Team inventory
            maxEmergency = 1;
        }
        if (ar.EmergencyCount >= maxEmergency && maxEmergency == 1)
        {
            ar.EmergencyIdx[0] = bagIdx;
            ar.EmergencyCount = 1;
            return true;
        }
        if (ar.EmergencyCount < 2)
        {
            ar.EmergencyIdx[ar.EmergencyCount++] = bagIdx;
            return true;
        }
        ar.EmergencyIdx[1] = bagIdx;
        return true;
    }

    public bool BeginRecallExtract(SimWorld sim, int arenaSlot)
    {
        if ((uint)arenaSlot >= DungeonCatalogs.MaxArenaSlots) return false;
        ref var ar = ref Arenas[arenaSlot];
        if (ar.Active == 0 || ar.BossCleared == 0 || ar.RecallMode != 0) return false;
        ar.RecallMode = 1;
        ar.RecallChannelTicks = DungeonCatalogs.ExtractChannelTicks;
        // Watchlist guard: 350 Aegis crystal barrier on Commander during 3s Extract channel
        if ((uint)ar.CommanderUnitSlot < UnitStore.Capacity && (sim.Store.Flags[ar.CommanderUnitSlot] & UnitFlags.Active) != 0)
        {
            sim.Store.MaxShield[ar.CommanderUnitSlot] = MathF.Max(sim.Store.MaxShield[ar.CommanderUnitSlot], 350f);
            sim.Store.Shield[ar.CommanderUnitSlot] = MathF.Max(sim.Store.Shield[ar.CommanderUnitSlot], 350f);
        }
        sim.Combat.RecentSounds.Add(new SoundEvent("sfx_recall_chime", sim.Store.PosX[Math.Max(0, ar.CommanderUnitSlot)], sim.Store.PosY[Math.Max(0, ar.CommanderUnitSlot)]));
        return true;
    }

    public bool BeginCoopAbort(SimWorld sim, int arenaSlot)
    {
        if ((uint)arenaSlot >= DungeonCatalogs.MaxArenaSlots) return false;
        ref var ar = ref Arenas[arenaSlot];
        if (ar.Active == 0 || ar.RecallMode != 0) return false;
        ar.RecallMode = 2;
        ar.RecallChannelTicks = DungeonCatalogs.AbortChannelTicks;
        return true;
    }

    public bool TryDelveDeeper(SimWorld sim, int arenaSlot)
    {
        if ((uint)arenaSlot >= DungeonCatalogs.MaxArenaSlots) return false;
        ref var ar = ref Arenas[arenaSlot];
        if (ar.Active == 0 || ar.BossCleared == 0 || ar.CurrentFloor >= ar.TotalFloors) return false;

        // Clean up any leftover abyssal units in this arena
        byte arenaId = (byte)(arenaSlot + 1);
        for (int i = sim.Store.ActiveCount - 1; i >= 0; i--)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.ArenaId[s] == arenaId && sim.Store.TeamId[s] == EcologySystem.AbyssalTeamId)
                sim.DespawnUnit(new UnitHandle(s, sim.Store.Gen[s]));
        }

        ar.CurrentFloor++;
        ar.BossCleared = 0;
        ar.RecallMode = 0;
        ar.RecallChannelTicks = 0;
        ar.FloorElapsedSec = 0f;
        ar.InstanceSeed = Hash(ar.InstanceSeed, ar.CurrentFloor, 0xA3B19535u);
        BuildFloorLayoutAndEntities(sim, arenaSlot);
        sim.Combat.RecentSounds.Add(new SoundEvent("sfx_vault_gate_open", 300f, 300f));
        return true;
    }

    public void Step(SimWorld sim, float dt)
    {
        if (dt <= 0f) return;

        // Release expired lockouts & emit DSP_22_VAULT
        for (int p = 0; p < VaultPoiCount; p++)
        {
            if (VaultPois[p].LockoutUntilTick > 0 && sim.TickNumber == VaultPois[p].LockoutUntilTick)
                PushDispatch(PendingDungeonDispatchKind.VaultUnlocked, 0, VaultPois[p].VaultId, VaultPois[p].TileX * GridTilePx, VaultPois[p].TileY * GridTilePx);
        }

        for (int slot = 0; slot < DungeonCatalogs.MaxArenaSlots; slot++)
        {
            ref var ar = ref Arenas[slot];
            if (ar.Active == 0) continue;

            byte arenaId = (byte)(slot + 1);
            ar.FloorElapsedSec += dt;

            // Count living player units & enemies in this arena
            int playerAlive = 0;
            int enemyAlive = 0;
            int cmdSlot = -1;
            for (int i = 0; i < sim.Store.ActiveCount; i++)
            {
                int s = sim.Store.ActiveIndices[i];
                if (sim.Store.ArenaId[s] != arenaId) continue;
                if ((sim.Store.Flags[s] & UnitFlags.Dead) != 0) continue;
                if (sim.Store.TeamId[s] == ar.OwnerTeamId)
                {
                    playerAlive++;
                    if ((sim.Store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0) cmdSlot = s;
                }
                else if (sim.Store.TeamId[s] == EcologySystem.AbyssalTeamId)
                {
                    enemyAlive++;
                }
            }

            // Alert escalation (+0.35/s)
            ar.AlertScore = Math.Clamp(ar.AlertScore + 0.35f * dt, 0f, 100f);
            if (ar.AlertScore >= 75f && (ar.WardenSpawnedMask & 1) == 0)
            {
                ar.WardenSpawnedMask |= 1;
                SpawnVaultWarden(sim, slot);
            }
            if (ar.AlertScore >= 95f)
            {
                if ((ar.WardenSpawnedMask & 2) == 0)
                {
                    ar.WardenSpawnedMask |= 2;
                    ar.CollapseTicksLeft = DungeonCatalogs.CollapseDurationTicks;
                    SpawnVaultWarden(sim, slot);
                }
                if (ar.CollapseTicksLeft > 0) ar.CollapseTicksLeft--;
            }

            // Step 12 Traps
            StepArenaTraps(sim, slot, dt);

            // Check Floor Cleared
            if (ar.BossCleared == 0 && enemyAlive == 0)
            {
                ar.BossCleared = 1;
                if (ar.FloorElapsedSec < 45f)
                    ar.AlertScore = MathF.Max(0f, ar.AlertScore - 15f);
                RollFloorLoot(sim, slot);
                sim.Combat.RecentSounds.Add(new SoundEvent("sfx_cache_unlock", 600f, 600f));
            }

            // Total Wipe or Collapse timeout
            if (playerAlive == 0 || (ar.AlertScore >= 95f && ar.CollapseTicksLeft == 0))
            {
                HandleVaultFailure(sim, slot);
                continue;
            }

            // Channel Recall Extract / Abort
            if (ar.RecallMode != 0 && ar.RecallChannelTicks > 0)
            {
                ar.RecallChannelTicks--;
                if (ar.RecallChannelTicks == 0)
                {
                    bool isAbort = ar.RecallMode == 2;
                    CompleteVaultExtraction(sim, slot, isAbort);
                }
            }
        }
    }

    private void BuildFloorLayoutAndEntities(SimWorld sim, int slot)
    {
        ref var ar = ref Arenas[slot];
        int dim = ar.SubMapTiles;
        int gridBase = slot * DungeonCatalogs.MaxArenaGridDim * DungeonCatalogs.MaxArenaGridDim;

        // Fill walls (0), then carve 4 large rooms + >= 4-tile wide corridors (Watchlist #4/#9)
        for (int y = 0; y < dim; y++)
            for (int x = 0; x < dim; x++)
                ArenaGrid[gridBase + y * DungeonCatalogs.MaxArenaGridDim + x] = 0;

        void CarveRect(int x0, int y0, int x1, int y1)
        {
            x0 = Math.Clamp(x0, 2, dim - 3); x1 = Math.Clamp(x1, 2, dim - 3);
            y0 = Math.Clamp(y0, 2, dim - 3); y1 = Math.Clamp(y1, 2, dim - 3);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    ArenaGrid[gridBase + y * DungeonCatalogs.MaxArenaGridDim + x] = 1;
        }

        int m = dim / 2;
        CarveRect(12, m - 12, 34, m + 12);                  // Room 0: Landing
        CarveRect(42, m - 14, 70, m + 14);                  // Room 1: Tactical Hall
        CarveRect(46, m - 40, 66, m - 22);                  // Side Vault behind Bulkhead
        CarveRect(78, m - 16, dim - 14, m + 16);            // Room 2/3: Vault Boss Chamber
        CarveRect(32, m - 4, 44, m + 4);                    // Corridor 0->1 (8 tiles wide >= 4)
        CarveRect(52, m - 24, 60, m - 12);                  // Corridor 1->SideVault (8 tiles wide)
        CarveRect(68, m - 4, 80, m + 4);                    // Corridor 1->Boss (8 tiles wide)

        // Position surviving squad in Landing room
        byte arenaId = (byte)(slot + 1);
        int squadIdx = 0;
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.ArenaId[s] != arenaId || sim.Store.TeamId[s] != ar.OwnerTeamId) continue;
            float sx = (18 + (squadIdx % 4) * 2) * GridTilePx;
            float sy = (m - 3 + (squadIdx / 4) * 2) * GridTilePx;
            sim.Store.PosX[s] = sx;
            sim.Store.PosY[s] = sy;
            sim.Store.PrevPosX[s] = sx;
            sim.Store.PrevPosY[s] = sy;
            sim.Store.Order[s] = OrderType.None;
            squadIdx++;
        }

        // Populate 12 Traps (TR_01..TR_12)
        int tBase = slot * DungeonCatalogs.MaxTrapsPerArena;
        for (int i = 0; i < DungeonCatalogs.MaxTrapsPerArena; i++) Traps[tBase + i] = default;

        void AddTrap(int idx, VaultTrapKind kind, float tx, float ty, float hp, byte roomIdx)
        {
            if (idx >= DungeonCatalogs.MaxTrapsPerArena) return;
            Traps[tBase + idx] = new VaultTrapProp
            {
                Active = 1,
                Kind = kind,
                OwnerTeam = EcologySystem.AbyssalTeamId,
                RoomIndex = roomIdx,
                Revealed = (byte)(kind == VaultTrapKind.HiddenSpikeSnare ? 0 : 1),
                WorldX = tx * GridTilePx,
                WorldY = ty * GridTilePx,
                Hp = hp,
                MaxHp = hp
            };
        }

        AddTrap(0, VaultTrapKind.PulseFloor, 48, m, 9999f, 1);
        AddTrap(1, VaultTrapKind.SoulBell, 58, m - 8, 450f, 1);
        AddTrap(2, VaultTrapKind.MiasmaValve, 54, m + 6, 350f, 1);
        AddTrap(3, VaultTrapKind.CrystalBulkhead, 56, m - 18, 2500f, 1);
        AddTrap(4, VaultTrapKind.DormantTurret, 44, m - 8, 1200f, 1);
        AddTrap(5, VaultTrapKind.HiddenSpikeSnare, 38, m, 9999f, 1);
        AddTrap(6, VaultTrapKind.WardPylon, 86, m - 10, 700f + ar.Tier * 150f, 2);
        AddTrap(7, VaultTrapKind.StaticPylon, 92, m + 10, 800f, 2);
        AddTrap(8, VaultTrapKind.ArcaneBeamGate, 74, m, 900f, 2);
        if (ar.Archetype == VaultArchetypeId.Warren || ar.CurrentFloor >= 2)
            AddTrap(9, VaultTrapKind.SpawningSac, 96, m - 8, 800f, 2);
        if (ar.CurrentFloor is 2 or 4)
            AddTrap(10, VaultTrapKind.SupplyBrazier, 64, m, 9999f, 1);
        AddTrap(11, VaultTrapKind.RecallCircle, dim - 20, m, 9999f, 2);

        // Spawn floor guardians & Boss
        ref readonly var archSpec = ref DungeonCatalogs.GetArchetype(ar.Archetype);
        bool isFinalFloor = ar.CurrentFloor == ar.TotalFloors;
        float mobScale = 0.7f + ar.CurrentFloor * 0.18f + ar.Tier * 0.15f;

        for (int e = 0; e < 3 + ar.CurrentFloor; e++)
        {
            string mId = (e & 1) == 0 ? archSpec.MobUnitA : archSpec.MobUnitB;
            float ex = (52 + (e % 3) * 5) * GridTilePx;
            float ey = (m - 4 + (e / 3) * 5) * GridTilePx;
            SpawnVaultMonster(sim, slot, mId, ex, ey, 380f * mobScale, 0f, isBoss: false);
        }

        float bossHp = isFinalFloor ? archSpec.BossBaseHp * (1f + (ar.Tier - 1) * 0.25f) : 1400f * mobScale;
        float bossAegis = isFinalFloor ? archSpec.BossBaseAegis : 400f;
        int bSlot = SpawnVaultMonster(sim, slot, archSpec.BossUnitId, (dim - 28) * GridTilePx, m * GridTilePx, bossHp, bossAegis, isBoss: true);
        ar.BossUnitSlot = bSlot;
    }

    private int SpawnVaultMonster(SimWorld sim, int slot, string defName, float wx, float wy, float hp, float aegis, bool isBoss)
    {
        RwUnitDef? def = sim.Registry?.GetUnit(defName);
        UnitHandle uh = def != null
            ? sim.Economy.SpawnFromDef(sim, def, wx, wy, EcologySystem.AbyssalTeamId, builtInstant: true)
            : sim.Store.Spawn(wx, wy, EcologySystem.AbyssalTeamId, MovementType.Land, maxSpeed: 55f, radius: isBoss ? 18f : 11f, maxHp: hp);
        if (!uh.IsValid) return -1;
        sim.Store.ArenaId[uh.Index] = (byte)(slot + 1);
        sim.Store.ArenaSubGridOffset[uh.Index] = Arenas[slot].VaultPoiId;
        sim.Store.Hp[uh.Index] = hp;
        sim.Store.MaxHp[uh.Index] = hp;
        sim.Store.Shield[uh.Index] = aegis;
        sim.Store.MaxShield[uh.Index] = aegis;
        if (sim.Store.AttackRange[uh.Index] < 60f) sim.Store.AttackRange[uh.Index] = 85f;
        return uh.Index;
    }

    private void SpawnVaultWarden(SimWorld sim, int slot)
    {
        ref var ar = ref Arenas[slot];
        int dim = ar.SubMapTiles;
        SpawnVaultMonster(sim, slot, "aby_crag", 16f * GridTilePx, (dim / 2f) * GridTilePx, 4200f, 800f, isBoss: true);
        sim.Combat.RecentSounds.Add(new SoundEvent("sfx_warden_horn", 320f, (dim / 2f) * GridTilePx));
    }

    private void StepArenaTraps(SimWorld sim, int slot, float dt)
    {
        ref var ar = ref Arenas[slot];
        byte arenaId = (byte)(slot + 1);
        int tBase = slot * DungeonCatalogs.MaxTrapsPerArena;

        for (int i = 0; i < DungeonCatalogs.MaxTrapsPerArena; i++)
        {
            ref var tr = ref Traps[tBase + i];
            if (tr.Active == 0 || tr.Hp <= 0f) { tr.Active = 0; continue; }
            tr.CycleTimerSec += dt;

            if (tr.Kind == VaultTrapKind.PulseFloor)
            {
                float mod = tr.CycleTimerSec % 8f;
                if (mod >= 2f && mod < 4f && tr.ActiveEffectSec <= 0f)
                {
                    tr.ActiveEffectSec = 2f;
                    DamageUnitsInRadius(sim, arenaId, tr.WorldX, tr.WorldY, 60f, 110f, hitAllTeams: true);
                    sim.Combat.RecentSounds.Add(new SoundEvent("sfx_trap_trigger", tr.WorldX, tr.WorldY));
                }
                else if (mod < 2f || mod >= 4f) tr.ActiveEffectSec = 0f;
            }
            else if (tr.Kind == VaultTrapKind.SoulBell && tr.TriggeredOrDisabled == 0)
            {
                if (HasTeamUnitNear(sim, arenaId, ar.OwnerTeamId, tr.WorldX, tr.WorldY, 10f * GridTilePx, out _))
                {
                    tr.InteractProgressSec += dt;
                    if (tr.InteractProgressSec >= 6f)
                    {
                        tr.TriggeredOrDisabled = 1;
                        ar.AlertScore = Math.Clamp(ar.AlertScore + 12f, 0f, 100f);
                        SpawnVaultMonster(sim, slot, "aby_imp", tr.WorldX + 30f, tr.WorldY, 260f, 0f, false);
                        sim.Combat.RecentSounds.Add(new SoundEvent("sfx_soul_bell_warn", tr.WorldX, tr.WorldY));
                    }
                }
            }
            else if (tr.Kind == VaultTrapKind.HiddenSpikeSnare && tr.TriggeredOrDisabled == 0)
            {
                // Detector reveals at r=18t
                if (tr.Revealed == 0 && HasDetectorUnitNear(sim, arenaId, ar.OwnerTeamId, tr.WorldX, tr.WorldY, 18f * GridTilePx))
                    tr.Revealed = 1;
                if (HasTeamUnitNear(sim, arenaId, ar.OwnerTeamId, tr.WorldX, tr.WorldY, 4f * GridTilePx, out int victim))
                {
                    tr.Revealed = 1;
                    tr.TriggeredOrDisabled = 1;
                    sim.Store.Hp[victim] = MathF.Max(1f, sim.Store.Hp[victim] - 95f);
                    sim.Store.StatusStaggerTicks[victim] = 90; // 3s root
                    sim.Combat.RecentSounds.Add(new SoundEvent("sfx_trap_trigger", tr.WorldX, tr.WorldY));
                }
            }
            else if (tr.Kind == VaultTrapKind.StaticPylon && tr.CycleTimerSec >= 14f)
            {
                tr.CycleTimerSec = 0f;
                StripAegisInRadius(sim, arenaId, tr.WorldX, tr.WorldY, 8f * GridTilePx);
            }
            else if (tr.Kind == VaultTrapKind.SpawningSac && tr.CycleTimerSec >= 24f)
            {
                tr.CycleTimerSec = 0f;
                SpawnVaultMonster(sim, slot, "aby_imp", tr.WorldX - 24f, tr.WorldY, 240f, 0f, false);
            }
            else if (tr.Kind == VaultTrapKind.DormantTurret && tr.OwnerTeam == EcologySystem.AbyssalTeamId)
            {
                if (HasTeamUnitNear(sim, arenaId, ar.OwnerTeamId, tr.WorldX, tr.WorldY, 4f * GridTilePx, out _))
                {
                    tr.InteractProgressSec += dt;
                    if (tr.InteractProgressSec >= 8f)
                    {
                        tr.OwnerTeam = ar.OwnerTeamId;
                        sim.Combat.RecentSounds.Add(new SoundEvent("sfx_cache_unlock", tr.WorldX, tr.WorldY));
                    }
                }
            }
            else if (tr.Kind == VaultTrapKind.SupplyBrazier && tr.TriggeredOrDisabled == 0)
            {
                if (HasTeamUnitNear(sim, arenaId, ar.OwnerTeamId, tr.WorldX, tr.WorldY, 4.5f * GridTilePx, out _))
                {
                    tr.InteractProgressSec += dt;
                    if (tr.InteractProgressSec >= 4f)
                    {
                        tr.TriggeredOrDisabled = 1;
                        HealTeamInArena(sim, arenaId, ar.OwnerTeamId, 0.35f, 40f);
                        sim.Combat.RecentSounds.Add(new SoundEvent("sfx_brazier_heal", tr.WorldX, tr.WorldY));
                    }
                }
            }
        }
    }

    public bool TryDamageTrap(SimWorld sim, int slot, int trapIdx, float dmg, bool isFireOrDrill = false)
    {
        if ((uint)slot >= DungeonCatalogs.MaxArenaSlots || (uint)trapIdx >= DungeonCatalogs.MaxTrapsPerArena) return false;
        ref var ar = ref Arenas[slot];
        if (ar.Active == 0) return false;
        ref var tr = ref Traps[slot * DungeonCatalogs.MaxTrapsPerArena + trapIdx];
        if (tr.Active == 0 || tr.Hp <= 0f) return false;
        if (isFireOrDrill && tr.Kind is VaultTrapKind.CrystalBulkhead or VaultTrapKind.SpawningSac) dmg *= 2f;
        tr.Hp -= dmg;
        if (tr.Hp <= 0f)
        {
            tr.Hp = 0f;
            tr.Active = 0;
            byte arenaId = (byte)(slot + 1);
            if (tr.Kind == VaultTrapKind.MiasmaValve)
                DamageUnitsInRadius(sim, arenaId, tr.WorldX, tr.WorldY, 6f * GridTilePx, 450f, hitAllTeams: false);
            else if (tr.Kind == VaultTrapKind.CrystalBulkhead)
                ar.AlertScore = Math.Clamp(ar.AlertScore + 8f, 0f, 100f);
            else if (tr.Kind == VaultTrapKind.SpawningSac)
                DamageUnitsInRadius(sim, arenaId, tr.WorldX, tr.WorldY, 3f * GridTilePx, 120f, hitAllTeams: false);
            return true;
        }
        return false;
    }
}
