using System;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    private const int TicksPerSec = 30;
    private const int MaxActiveHazards = 128;

    private struct TerrainHazard
    {
        public byte Active;
        public byte Kind; // 0 = ScorchedFire (25 DPS), 1 = TarInferno (35 DPS + -2 Morale/s)
        public int TeamId;
        public float X, Y, Radius;
        public float RemainingSec;
        public float TickAccSec;
    }

    private readonly TerrainHazard[] _hazards = new TerrainHazard[MaxActiveHazards];
    private int _hazardCursor;
    public int ActiveHazardCount { get; private set; }
    public int CombosTriggeredCount { get; private set; }
    public int TerrainScarsCount { get; private set; }

    // Exact 5x5 Counter Matrix (CATALOG_UNITS.md §1): [DamageType, ArmorClass]
    public static readonly float[,] DamageMultiplierMatrix =
    {
        // Light, Medium, Heavy, Fortified, Aegis
        { 1.20f, 1.00f, 0.70f, 0.55f, 0.75f }, // Kinetic
        { 1.00f, 1.25f, 1.15f, 0.60f, 0.85f }, // Pierce
        { 0.85f, 1.00f, 1.35f, 1.60f, 0.90f }, // Siege
        { 1.10f, 1.05f, 1.10f, 0.75f, 1.55f }, // Arcane
        { 0.65f, 1.35f, 0.85f, 0.50f, 1.10f }  // SkyPiercer
    };

    private void ResetMeleeRingAndSynergies()
    {
        ResetMeleeRingState();
        Array.Clear(_hazards);
        _hazardCursor = 0;
        ActiveHazardCount = 0;
        CombosTriggeredCount = 0;
        TerrainScarsCount = 0;
    }

    private void SpawnHazard(byte kind, int teamId, float x, float y, float radius, float durationSec)
    {
        for (int i = 0; i < MaxActiveHazards; i++)
        {
            int idx = (_hazardCursor + i) % MaxActiveHazards;
            if (_hazards[idx].Active == 0)
            {
                _hazards[idx] = new TerrainHazard
                {
                    Active = 1,
                    Kind = kind,
                    TeamId = teamId,
                    X = x,
                    Y = y,
                    Radius = radius,
                    RemainingSec = durationSec,
                    TickAccSec = 0f
                };
                _hazardCursor = (idx + 1) % MaxActiveHazards;
                ActiveHazardCount++;
                return;
            }
        }
        int rep = _hazardCursor;
        _hazards[rep] = new TerrainHazard { Active = 1, Kind = kind, TeamId = teamId, X = x, Y = y, Radius = radius, RemainingSec = durationSec };
        _hazardCursor = (rep + 1) % MaxActiveHazards;
    }

    private void StepStatusesAndHazards(SimWorld world, RwUnitRegistry registry, float dt)
    {
        UnitStore store = world.Store;
        int activeCount = store.ActiveCount;
        long tick = world.TickNumber;
        Span<int> scratch = stackalloc int[48];

        // 1. Tick active fire/tar hazards (0.5s pulse)
        if (ActiveHazardCount > 0)
        {
            int live = 0;
            for (int h = 0; h < MaxActiveHazards; h++)
            {
                ref var hz = ref _hazards[h];
                if (hz.Active == 0) continue;
                hz.RemainingSec -= dt;
                if (hz.RemainingSec <= 0f) { hz.Active = 0; continue; }
                live++;
                hz.TickAccSec += dt;
                if (hz.TickAccSec >= 0.5f)
                {
                    hz.TickAccSec -= 0.5f;
                    float dmg = (hz.Kind == 1 ? 35f : 25f) * 0.5f;
                    int n = world.SpatialGrid.QueryRadius(store, hz.X, hz.Y, hz.Radius, SpatialHashGrid.PlaneGround, scratch);
                    for (int k = 0; k < n; k++)
                    {
                        int v = scratch[k];
                        if ((store.Flags[v] & UnitFlags.Active) == 0) continue;
                        if (hz.TeamId >= 0 && store.TeamId[v] == hz.TeamId) continue;
                        ApplySingleHit(world, registry, v, dmg, 1f, 1.5f, scratch, hz.TeamId, -1);
                        if (hz.Kind == 1 && store.CorpsId[v] < world.Commanders.Store.CorpsCount)
                            world.Commanders.Store.Corps[store.CorpsId[v]].Morale = MathF.Max(0f, world.Commanders.Store.Corps[store.CorpsId[v]].Morale - 1.0f);
                    }
                }
            }
            ActiveHazardCount = live;
        }

        // 2. Tick unit StatusMask, ShieldRegen, Grounded restore & SmartGate proximity lock
        bool doBurnPulse = (tick % 15L) == 0L; // 2Hz DoT pulse
        for (int i = 0; i < activeCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.Active) == 0) continue;

            if (store.ShieldRegenDelayTicks[s] > 0)
                store.ShieldRegenDelayTicks[s]--;

            byte mask = store.StatusMask[s];
            if (mask != 0)
            {
                if ((mask & (byte)UnitStatusFlags.Burn) != 0)
                {
                    if (IsTouchingWater(world, store, s, store.MoveType[s]) || --store.StatusBurnTicks[s] == 0)
                        store.StatusMask[s] &= unchecked((byte)~(byte)UnitStatusFlags.Burn);
                    else if (doBurnPulse)
                    {
                        RwUnitDef? vDef = registry.GetUnitById(store.TypeId[s]);
                        float burnDmg = 9f * (vDef != null && vDef.Core.IsPalisade ? 2.0f : 1.0f);
                        ApplySingleHit(world, registry, s, burnDmg, 1f, 1f, scratch, store.TeamId[s] ^ 1, store.StatusLastBurnAttacker[s]);
                        if ((store.Flags[s] & UnitFlags.Active) == 0) continue;
                    }
                }

                if ((mask & (byte)UnitStatusFlags.Chill) != 0 && --store.StatusChillTicks[s] == 0)
                    store.StatusMask[s] &= unchecked((byte)~(byte)UnitStatusFlags.Chill);

                if ((mask & (byte)UnitStatusFlags.Shock) != 0 && --store.StatusShockTicks[s] == 0)
                    store.StatusMask[s] &= unchecked((byte)~(byte)UnitStatusFlags.Shock);

                if ((mask & (byte)UnitStatusFlags.Corrode) != 0)
                {
                    if (--store.StatusCorrodeTicks[s] == 0)
                        store.StatusMask[s] &= unchecked((byte)~(byte)UnitStatusFlags.Corrode);
                    else if (doBurnPulse)
                    {
                        ApplySingleHit(world, registry, s, 6f, 1f, 1f, scratch, -1, -1);
                        if ((store.Flags[s] & UnitFlags.Active) == 0) continue;
                    }
                }

                if ((mask & (byte)UnitStatusFlags.Stagger) != 0 && --store.StatusStaggerTicks[s] == 0)
                {
                    store.StatusMask[s] &= unchecked((byte)~(byte)UnitStatusFlags.Stagger);
                    if (store.GroundedActive[s] != 0)
                    {
                        store.GroundedActive[s] = 0;
                        store.Height[s] = store.GroundedSavedHeight[s] > 2f ? store.GroundedSavedHeight[s] : 24f;
                        store.Flags[s] |= UnitFlags.Air;
                    }
                }

                if ((mask & (byte)UnitStatusFlags.Sanctified) != 0 && --store.StatusSanctifiedTicks[s] == 0)
                    store.StatusMask[s] &= unchecked((byte)~(byte)UnitStatusFlags.Sanctified);
            }

            if (store.MaxShield[s] > 0f && store.Shield[s] < store.MaxShield[s] &&
                store.ShieldRegenDelayTicks[s] == 0 && (store.StatusMask[s] & (byte)UnitStatusFlags.Shock) == 0)
            {
                RwUnitDef? sDef = registry.GetUnitById(store.TypeId[s]);
                float regen = sDef != null && sDef.Core.ShieldRegen > 0f ? sDef.Core.ShieldRegen * 60f : 8f;
                store.Shield[s] = MathF.Min(store.MaxShield[s], store.Shield[s] + regen * dt);
            }

            // Support Healer & Sanctified Rally (Combo #8): 1Hz heal & cleanse Burn/Corrode + Morale + temp Shield
            if (((s + tick) % 30L) == 0L && (store.TacticalTagMask[s] & (ushort)TacticalTagMask.Support) != 0 &&
                (store.Flags[s] & UnitFlags.UnderConstruction) == 0)
            {
                RwUnitDef? supDef = registry.GetUnitById(store.TypeId[s]);
                if (supDef != null && supDef.Projectiles.Count > 0 && (supDef.Projectiles[0].HealAmount > 0f || supDef.Projectiles[0].SanctifiesAllies))
                {
                    float healAmt = supDef.Projectiles[0].HealAmount > 0f ? supDef.Projectiles[0].HealAmount : 22f;
                    int myTeam = store.TeamId[s];
                    int myAlly = (uint)myTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[myTeam] : world.Economy.GetTeam(myTeam).Alliance;
                    int n = world.SpatialGrid.QueryRadius(store, store.PosX[s], store.PosY[s], MathF.Max(140f, store.AttackRange[s]), SpatialHashGrid.PlaneGround, scratch);
                    int healed = 0;
                    for (int k = 0; k < n && healed < 2; k++)
                    {
                        int a = scratch[k];
                        if (a == s || (store.Flags[a] & UnitFlags.Active) == 0) continue;
                        int aTeam = store.TeamId[a];
                        int aAlly = (uint)aTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[aTeam] : world.Economy.GetTeam(aTeam).Alliance;
                        if (aTeam != myTeam && aAlly != myAlly) continue;

                        bool needsHeal = store.Hp[a] < store.MaxHp[a];
                        bool hasDebuff = (store.StatusMask[a] & (byte)(UnitStatusFlags.Burn | UnitStatusFlags.Corrode)) != 0;
                        bool lowMorale = store.CorpsId[a] < world.Commanders.Store.CorpsCount && world.Commanders.Store.Corps[store.CorpsId[a]].Morale < 35f;
                        if (!needsHeal && !hasDebuff && !lowMorale) continue;

                        if (needsHeal)
                            store.Hp[a] = MathF.Min(store.MaxHp[a], store.Hp[a] + healAmt);
                        if (supDef.Projectiles[0].SanctifiesAllies && (hasDebuff || lowMorale) &&
                            CanTriggerCombo(store, a, ComboKind.SanctifiedRally, (int)tick, 15))
                        {
                            ApplyStatusEffect(world, a, UnitStatusFlags.Sanctified, 6.0f, s);
                            store.Shield[a] = MathF.Min(store.MaxShield[a] + 120f, store.Shield[a] + 120f);
                            if (store.CorpsId[a] < world.Commanders.Store.CorpsCount)
                            {
                                ref var c = ref world.Commanders.Store.Corps[store.CorpsId[a]];
                                if (c.Active != 0) c.Morale = MathF.Min(100f, c.Morale + 12f);
                            }
                            RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, store.PosX[s], store.PosY[s], store.PosX[a], store.PosY[a], 24f, myTeam, 0.45f, 0xFFDD77FFu));
                        }
                        healed++;
                    }
                }
            }

            // SmartGate auto-close/open on enemy within 10 tiles (200px)
            if ((store.Flags[s] & UnitFlags.Building) != 0 && world.CurrentMap != null && ((s + tick) & 7) == 0)
            {
                RwUnitDef? bDef = registry.GetUnitById(store.TypeId[s]);
                if (bDef != null && (bDef.Attack.CachedFlags & UnitCombatCacheFlags.SmartGate) != 0)
                {
                    bool enemyNear = false;
                    int n = world.SpatialGrid.QueryRadius(store, store.PosX[s], store.PosY[s], 200f, SpatialHashGrid.PlaneGround, scratch);
                    int gateAlly = world.Economy.GetTeam(store.TeamId[s]).Alliance;
                    for (int k = 0; k < n; k++)
                    {
                        int u = scratch[k];
                        if ((store.Flags[u] & UnitFlags.Building) == 0 && world.Economy.GetTeam(store.TeamId[u]).Alliance != gateAlly)
                        {
                            enemyNear = true;
                            break;
                        }
                    }
                    int tx = world.Pathing.WorldToTileX(store.PosX[s]);
                    int ty = world.Pathing.WorldToTileY(store.PosY[s]);
                    var landLayer = world.Pathing.GetLayer(MovementType.Land);
                    // When enemy is near (>locked), block Land passability; when safe, open gate for movement
                    if (landLayer.IsPassable(tx, ty) == enemyNear)
                        landLayer.SetBuildingRect(tx, ty, 1, 1, blocked: enemyNear);
                }
            }
        }
    }

    public void ApplyStatusEffect(SimWorld world, int targetSlot, UnitStatusFlags status, float durationSec, int attackerSlot = -1)
    {
        if ((uint)targetSlot >= UnitStore.Capacity || (world.Store.Flags[targetSlot] & UnitFlags.Active) == 0) return;
        UnitStore store = world.Store;
        int tick = (int)world.TickNumber;

        if (status == UnitStatusFlags.Sanctified)
        {
            store.StatusMask[targetSlot] &= unchecked((byte)~((byte)UnitStatusFlags.Burn | (byte)UnitStatusFlags.Corrode));
            store.StatusBurnTicks[targetSlot] = 0;
            store.StatusCorrodeTicks[targetSlot] = 0;
            ushort ticks = (ushort)Math.Clamp((int)MathF.Round((durationSec > 0f ? durationSec : 6.0f) * TicksPerSec), 1, 600);
            store.StatusMask[targetSlot] |= (byte)UnitStatusFlags.Sanctified;
            store.StatusSanctifiedTicks[targetSlot] = Math.Max(store.StatusSanctifiedTicks[targetSlot], ticks);
            return;
        }

        if ((store.StatusMask[targetSlot] & (byte)UnitStatusFlags.Sanctified) != 0 &&
            (status == UnitStatusFlags.Chill || status == UnitStatusFlags.Shock))
        {
            durationSec *= 0.70f;
        }

        if (status == UnitStatusFlags.Burn)
        {
            if (IsTouchingWater(world, store, targetSlot, store.MoveType[targetSlot])) return;
            ushort t = (ushort)Math.Clamp((int)MathF.Round((durationSec > 0f ? durationSec : 5.0f) * TicksPerSec), 1, 600);
            store.StatusMask[targetSlot] |= (byte)UnitStatusFlags.Burn;
            store.StatusBurnTicks[targetSlot] = Math.Max(store.StatusBurnTicks[targetSlot], t);
            store.StatusLastBurnAttacker[targetSlot] = attackerSlot;
        }
        else if (status == UnitStatusFlags.Chill)
        {
            ushort t = (ushort)Math.Clamp((int)MathF.Round((durationSec > 0f ? durationSec : 4.5f) * TicksPerSec), 1, 135);
            store.StatusMask[targetSlot] |= (byte)UnitStatusFlags.Chill;
            store.StatusChillTicks[targetSlot] = Math.Min((ushort)135, Math.Max(store.StatusChillTicks[targetSlot], t));
        }
        else if (status == UnitStatusFlags.Shock)
        {
            if (tick < store.ShockIcdUntilTick[targetSlot]) return;
            ushort t = (ushort)Math.Clamp((int)MathF.Round((durationSec > 0f ? durationSec : 3.5f) * TicksPerSec), 1, 300);
            store.StatusMask[targetSlot] |= (byte)UnitStatusFlags.Shock;
            store.StatusShockTicks[targetSlot] = Math.Max(store.StatusShockTicks[targetSlot], t);
            store.ShieldRegenDelayTicks[targetSlot] = Math.Max(store.ShieldRegenDelayTicks[targetSlot], t);
            store.ShockIcdUntilTick[targetSlot] = tick + t + 10 * TicksPerSec; // 10s ICD anti-perma-stun
        }
        else if (status == UnitStatusFlags.Corrode)
        {
            ushort t = (ushort)Math.Clamp((int)MathF.Round((durationSec > 0f ? durationSec : 6.0f) * TicksPerSec), 1, 600);
            store.StatusMask[targetSlot] |= (byte)UnitStatusFlags.Corrode;
            store.StatusCorrodeTicks[targetSlot] = Math.Max(store.StatusCorrodeTicks[targetSlot], t);
        }
        else if (status == UnitStatusFlags.Stagger)
        {
            if (tick < store.StaggerIcdUntilTick[targetSlot]) return;
            ushort t = (ushort)Math.Clamp((int)MathF.Round((durationSec > 0f ? durationSec : 3.0f) * TicksPerSec), 1, 300);
            store.StatusMask[targetSlot] |= (byte)UnitStatusFlags.Stagger;
            store.StatusStaggerTicks[targetSlot] = Math.Max(store.StatusStaggerTicks[targetSlot], t);
            store.StaggerIcdUntilTick[targetSlot] = tick + t + 14 * TicksPerSec; // 14s ICD anti-perma-stun
        }
    }

    private bool CanTriggerCombo(UnitStore store, int victimSlot, ComboKind kind, int tick, int icdSec)
    {
        int idx = victimSlot * 12 + (int)kind;
        if (tick - store.LastComboTick[idx] < icdSec * TicksPerSec)
            return false;
        store.LastComboTick[idx] = tick;
        CombosTriggeredCount++;
        return true;
    }
}
