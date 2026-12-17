using System;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Titans;

public sealed partial class TitanAndRailSystem
{
    public static unsafe bool HasModule(ref TitanRuntimeState t, TitanModuleId mod)
    {
        byte id = (byte)mod;
        for (int i = 0; i < 12; i++)
            if (t.ModuleIds[i] == id) return true;
        return false;
    }

    public unsafe void GetBudgetUsage(SimWorld world, int titanIdx, out int usedSlots, out int maxSlots, out int usedPower, out int maxPower, out int usedWeight, out int maxWeight)
    {
        usedSlots = usedPower = usedWeight = 0;
        maxSlots = maxPower = maxWeight = 0;
        if ((uint)titanIdx >= MaxTitans || Titans[titanIdx].Active == 0) return;

        ref var t = ref Titans[titanIdx];
        ref readonly TitanArchetypeSpec spec = ref TitanCatalogs.GetArchetype(t.Archetype);
        maxSlots = spec.DeckSlotCount;
        maxPower = spec.PowerCap;
        maxWeight = spec.WeightCap + (world.Empire.GetTeamPrimaryRace(t.TeamId) == 2 ? 10 : 0);

        for (int i = 0; i < maxSlots; i++)
        {
            byte mid = t.ModuleIds[i];
            if (mid == 0 || !TitanCatalogs.TryGetModule((TitanModuleId)mid, out var ms)) continue;
            usedSlots++;
            usedPower += ms.PowerDraw;
            usedWeight += ms.Weight;
            if (ms.Id == TitanModuleId.TM_A05_AetherCapacitor) maxPower += 25;
        }
    }

    public unsafe bool TryMountModule(SimWorld world, int titanIdx, int deckSlot, TitanModuleId moduleId, bool fieldRefit = false)
    {
        if ((uint)titanIdx >= MaxTitans || Titans[titanIdx].Active == 0) return false;
        ref var t = ref Titans[titanIdx];
        ref readonly TitanArchetypeSpec arch = ref TitanCatalogs.GetArchetype(t.Archetype);
        if ((uint)deckSlot >= arch.DeckSlotCount) return false;
        if (!TitanCatalogs.TryGetModule(moduleId, out var modSpec)) return false;
        if ((modSpec.AllowedMask & TitanCatalogs.ToMask(t.Archetype)) == 0) return false;

        // Hard cap 1 Group E Boss Core per Titan (Watchlist #9)
        if (modSpec.Group == TitanModuleGroup.E_BossCore)
        {
            for (int i = 0; i < arch.DeckSlotCount; i++)
            {
                if (i == deckSlot || t.ModuleIds[i] == 0) continue;
                if (TitanCatalogs.TryGetModule((TitanModuleId)t.ModuleIds[i], out var existing) && existing.Group == TitanModuleGroup.E_BossCore)
                    return false;
            }
        }

        if (fieldRefit && t.DeployState != TitanDeployState.Deployed)
            return false;

        byte prev = t.ModuleIds[deckSlot];
        t.ModuleIds[deckSlot] = (byte)moduleId;
        GetBudgetUsage(world, titanIdx, out _, out _, out int pwr, out int maxPwr, out int wgt, out int maxWgt);
        if (pwr > maxPwr || wgt > maxWgt)
        {
            t.ModuleIds[deckSlot] = prev;
            return false;
        }

        RecomputeTitanStats(world, titanIdx);
        return true;
    }

    public unsafe bool TryApplyPreset(SimWorld world, int titanIdx, int presetIdx)
    {
        if ((uint)titanIdx >= MaxTitans || Titans[titanIdx].Active == 0) return false;
        ref var t = ref Titans[titanIdx];
        Span<byte> buf = stackalloc byte[12];
        int count = TitanCatalogs.GetPresetModules(presetIdx, t.Archetype, buf);
        for (int i = 0; i < 12; i++) t.ModuleIds[i] = i < count ? buf[i] : (byte)0;
        RecomputeTitanStats(world, titanIdx);
        return true;
    }

    public unsafe string ExportLoadoutShareCode(SimWorld world, int titanIdx)
    {
        if ((uint)titanIdx >= MaxTitans || Titans[titanIdx].Active == 0) return "";
        ref var t = ref Titans[titanIdx];
        Span<byte> mods = stackalloc byte[12];
        for (int i = 0; i < 12; i++) mods[i] = t.ModuleIds[i];
        byte race = world.Empire.GetTeamPrimaryRace(t.TeamId);
        return TitanCatalogs.EncodeShareCode(t.Archetype, race, mods);
    }

    public unsafe bool TryImportLoadoutShareCode(SimWorld world, int titanIdx, string code)
    {
        if ((uint)titanIdx >= MaxTitans || Titans[titanIdx].Active == 0) return false;
        Span<byte> mods = stackalloc byte[12];
        if (!TitanCatalogs.TryDecodeShareCode(code, out TitanArchetypeId arch, out _, mods))
            return false;
        ref var t = ref Titans[titanIdx];
        if (t.Archetype != arch) return false;
        for (int i = 0; i < 12; i++) t.ModuleIds[i] = 0;
        for (int i = 0; i < 12; i++)
        {
            if (mods[i] != 0) TryMountModule(world, titanIdx, i, (TitanModuleId)mods[i]);
        }
        return true;
    }

    public unsafe void RecomputeTitanStats(SimWorld world, int titanIdx)
    {
        ref var t = ref Titans[titanIdx];
        ref readonly TitanArchetypeSpec arch = ref TitanCatalogs.GetArchetype(t.Archetype);
        UnitStore store = world.Store;
        int s = t.UnitSlot;
        if ((uint)s >= UnitStore.Capacity) return;

        float bonusHp = 0f, bonusShield = 0f;
        uint tags = (uint)TacticalTagMask.MythicCap | (uint)TacticalTagMask.Frontline;
        byte count = 0;
        for (int i = 0; i < arch.DeckSlotCount; i++)
        {
            byte mid = t.ModuleIds[i];
            if (mid == 0 || !TitanCatalogs.TryGetModule((TitanModuleId)mid, out var ms)) continue;
            count++;
            tags |= (uint)ms.TacticalTags;
            if (ms.Id == TitanModuleId.TM_B01_AegisWardDome) bonusShield += 3500f;
            if (ms.Id == TitanModuleId.TM_B04_ReactiveRunePlating) bonusHp += 3200f;
            if (ms.Id == TitanModuleId.TM_E02_GlacirathMirrorArray) bonusShield += 2000f;
        }
        t.ModuleCount = count;
        t.CompositeTacticalTag = tags;
        store.TacticalTagMask[s] = (ushort)(tags & 0xFFFF);

        float raceHpMult = world.Empire.GetTeamPrimaryRace(t.TeamId) == 2 ? 1.12f : 1.0f;
        float targetMaxHp = arch.BaseHp * raceHpMult + bonusHp;
        float hpDelta = targetMaxHp - store.MaxHp[s];
        store.MaxHp[s] = targetMaxHp;
        if (hpDelta > 0f) store.Hp[s] = MathF.Min(targetMaxHp, store.Hp[s] + hpDelta);

        float targetMaxShield = arch.BaseShield + bonusShield;
        float shDelta = targetMaxShield - store.MaxShield[s];
        store.MaxShield[s] = targetMaxShield;
        if (shDelta > 0f) store.Shield[s] = MathF.Min(targetMaxShield, store.Shield[s] + shDelta);
    }

    private void ResupplyNearCitadel(SimWorld world, ref TitanRuntimeState t, float wx, float wy, float dt)
    {
        ref readonly TitanArchetypeSpec spec = ref TitanCatalogs.GetArchetype(t.Archetype);
        var ss = world.Colony.Settlements;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (!ss.Active[i] || ss.OwnerTeam[i] != t.TeamId || ss.Tier[i] < SettlementTier.CitadelT3) continue;
            float dx = ss.PosX[i] - wx, dy = ss.PosY[i] - wy;
            if (dx * dx + dy * dy <= 720f * 720f)
            {
                t.StoredFuel = MathF.Min(spec.FuelCap, t.StoredFuel + 24f * dt);
                t.StoredAlloy = MathF.Min(spec.AlloyCap, t.StoredAlloy + 30f * dt);
                t.StoredRations = MathF.Min(spec.RationsCap, t.StoredRations + 20f * dt);
                return;
            }
        }
    }

    private unsafe void StepUpkeepAndFuel(SimWorld world, ref TitanRuntimeState t, in TitanArchetypeSpec spec, float dt)
    {
        float crownsPerMin = spec.UpkeepCrownsPerMin;
        float fuelPerMin = spec.UpkeepFuelPerMin;
        for (int i = 0; i < 12; i++)
        {
            byte mid = t.ModuleIds[i];
            if (mid != 0 && TitanCatalogs.TryGetModule((TitanModuleId)mid, out var ms))
            {
                crownsPerMin += ms.UpkeepCrownsPerMin;
                fuelPerMin += ms.UpkeepFuelPerMin;
            }
        }
        if (HasModule(ref t, TitanModuleId.TM_A05_AetherCapacitor)) fuelPerMin *= 0.85f;
        if (t.Archetype == TitanArchetypeId.Sky)
            fuelPerMin *= world.Naval.GetJetstreamFuelMultiplier(world.Store.PosX[t.UnitSlot], world.Store.PosY[t.UnitSlot], world.Store.Heading[t.UnitSlot]);

        TeamState ts = world.Economy.GetTeam(t.TeamId);
        float cCost = (crownsPerMin / 60f) * dt;
        if (ts.Credits >= cCost) ts.Credits -= cCost;

        float fCost = (fuelPerMin / 60f) * dt;
        if (t.StoredFuel > 0f)
        {
            t.StoredFuel = MathF.Max(0f, t.StoredFuel - fCost);
            t.FuelStarved = 0;
        }
        else
        {
            t.FuelStarved = 1;
        }
    }

    private unsafe void StepRailCarriageAndRepair(SimWorld world, ref TitanRuntimeState t, float dt)
    {
        UnitStore store = world.Store;
        int s = t.UnitSlot;
        float ux = store.PosX[s], uy = store.PosY[s], uh = store.Heading[s];
        int lastIdx = t.CarHistoryHead;
        float dx = ux - t.RailHistoryX[lastIdx];
        float dy = uy - t.RailHistoryY[lastIdx];
        if (dx * dx + dy * dy >= 14f * 14f)
        {
            byte nextHead = (byte)((lastIdx + 1) & 31);
            t.RailHistoryX[nextHead] = ux;
            t.RailHistoryY[nextHead] = uy;
            t.RailHistoryHeading[nextHead] = uh;
            t.CarHistoryHead = nextHead;
        }

        if (world.CurrentMap != null && t.DeployState == TitanDeployState.Transit)
        {
            int tx = world.Pathing.WorldToTileX(ux);
            int ty = world.Pathing.WorldToTileY(uy);
            float spd = MathF.Sqrt(store.VelX[s] * store.VelX[s] + store.VelY[s] * store.VelY[s]);
            if (IsRailBrokenAt(tx, ty) && t.EmergencyBrakeTicksLeft == 0)
            {
                t.EmergencyBrakeTicksLeft = 45; // 1.5s Emergency Brake
                store.Flags[s] |= UnitFlags.CannotMove;
                store.MaxSpeed[s] = 0f;
                store.VelX[s] = 0f;
                store.VelY[s] = 0f;
                if (spd > 100f) // > 5 tiles/s derailment shock
                    store.Hp[s] = MathF.Max(1f, store.Hp[s] - store.MaxHp[s] * 0.12f);
            }
        }

        // Autonomous onboard engineers repair 1 broken rail tile every 6s (180 ticks) using StoredAlloy
        if (BrokenRailCount > 0 && t.StoredAlloy >= 18f)
        {
            t.RailRepairTicks++;
            if (t.RailRepairTicks >= 180)
            {
                t.RailRepairTicks = 0;
                int myTx = world.Pathing.WorldToTileX(ux);
                int myTy = world.Pathing.WorldToTileY(uy);
                for (int i = 0; i < BrokenRailCount; i++)
                {
                    if (BrokenRails[i].Active == 0) continue;
                    int ddx = BrokenRails[i].TileX - myTx;
                    int ddy = BrokenRails[i].TileY - myTy;
                    if (ddx * ddx + ddy * ddy <= 14 * 14 && world.CurrentMap != null)
                    {
                        int rtx = BrokenRails[i].TileX, rty = BrokenRails[i].TileY;
                        int idx = rty * world.CurrentMap.Width + rtx;
                        byte dyn = world.CurrentMap.TerrainDynamicGrid[idx];
                        world.CurrentMap.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(
                            TileDynamicFlagsHelper.GetHeightTier(dyn),
                            TileDynamicFlagsHelper.GetSurfaceState(dyn),
                            TileDynamicFlagsHelper.HasCover(dyn),
                            hasRail: true,
                            crushableProp: false);
                        world.CurrentMap.HasRuntimeTerrainEdits = true;
                        BrokenRails[i].Active = 0;
                        t.StoredAlloy -= 18f;
                        break;
                    }
                }
            }
        }
    }

    private void StepCrushableProps(SimWorld world, float wx, float wy, float radius)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null || map.TerrainDynamicGrid.Length == 0) return;
        int cx = world.Pathing.WorldToTileX(wx);
        int cy = world.Pathing.WorldToTileY(wy);
        int radTiles = Math.Clamp((int)MathF.Ceiling(radius / map.TileWidth), 1, 3);
        for (int ty = Math.Max(0, cy - radTiles); ty <= Math.Min(map.Height - 1, cy + radTiles); ty++)
        {
            int row = ty * map.Width;
            for (int tx = Math.Max(0, cx - radTiles); tx <= Math.Min(map.Width - 1, cx + radTiles); tx++)
            {
                byte dyn = map.TerrainDynamicGrid[row + tx];
                if (!TileDynamicFlagsHelper.IsCrushableProp(dyn)) continue;
                map.TerrainDynamicGrid[row + tx] = TileDynamicFlagsHelper.Pack(
                    TileDynamicFlagsHelper.GetHeightTier(dyn),
                    TileDynamicFlagsHelper.GetSurfaceState(dyn),
                    coverIntact: false,
                    hasRail: TileDynamicFlagsHelper.HasRail(dyn),
                    crushableProp: false);
                map.HasRuntimeTerrainEdits = true;
                TotalPropsCrushed++;
            }
        }

        // Also crush tree/wooden props in BuildingAndPropStore within footprint
        float crushR = radius + 12f;
        float crushRSq = crushR * crushR;
        var props = world.Props;
        for (int i = 0; i < props.ActiveCount; i++)
        {
            if (props.VisualState[i] == ResourceNodeState.Depleted) continue;
            if (props.Kind[i] != PropKind.Tree && props.Kind[i] != PropKind.MushroomTree) continue;
            float dx = props.WorldX[i] - wx, dy = props.WorldY[i] - wy;
            if (dx * dx + dy * dy <= crushRSq)
            {
                props.Amount[i] = 0f;
                props.VisualState[i] = ResourceNodeState.Depleted;
                props.BlocksLand[i] = false;
                TotalPropsCrushed++;
            }
        }
    }

    private unsafe void StepActiveModules(SimWorld world, ref TitanRuntimeState t, in TitanArchetypeSpec spec, float dt)
    {
        UnitStore store = world.Store;
        int s = t.UnitSlot;
        bool deployed = t.DeployState == TitanDeployState.Deployed;
        float ux = store.PosX[s], uy = store.PosY[s];

        if (HasModule(ref t, TitanModuleId.TM_B01_AegisWardDome) && t.FuelStarved == 0)
        {
            float regen = (deployed ? 55f : 33f) * (world.Empire.GetTeamPrimaryRace(t.TeamId) == 1 ? 1.20f : 1.0f);
            if (store.Shield[s] < store.MaxShield[s])
                store.Shield[s] = MathF.Min(store.MaxShield[s], store.Shield[s] + regen * dt);
        }

        if (HasModule(ref t, TitanModuleId.TM_A06_RepairMuleDock) && deployed && t.StoredAlloy >= 2f && store.Hp[s] < store.MaxHp[s])
        {
            float heal = MathF.Min(35f * dt, store.MaxHp[s] - store.Hp[s]);
            store.Hp[s] += heal;
            t.StoredAlloy = MathF.Max(0f, t.StoredAlloy - heal * 0.10f);
        }

        if (HasModule(ref t, TitanModuleId.TM_B02_ScryingSpire))
        {
            store.SightRange[s] = deployed ? 34f : 24f;
        }

        if (HasModule(ref t, TitanModuleId.TM_A03_FieldKitchen) && deployed && t.StoredRations > 0f)
        {
            float auraR = world.Empire.GetTeamPrimaryRace(t.TeamId) == 0 ? 500f : 440f; // 25t / 22t
            Span<int> allies = stackalloc int[24];
            int n = world.SpatialGrid.QueryRadius(store, ux, uy, auraR, SpatialHashGrid.PlaneGround, allies);
            for (int i = 0; i < n; i++)
            {
                int a = allies[i];
                if (store.TeamId[a] != t.TeamId) continue;
                store.ActiveBuffMask[a] |= 0x40; // Supplied + No Am (+8 Morale)
                if (world.TickNumber - store.LastDamagedTick[a] > 90 && store.Hp[a] < store.MaxHp[a])
                    store.Hp[a] = MathF.Min(store.MaxHp[a], store.Hp[a] + store.MaxHp[a] * 0.02f * dt);
            }
            t.StoredRations = MathF.Max(0f, t.StoredRations - 1.2f * dt);
        }

        if (HasModule(ref t, TitanModuleId.TM_A04_ReclaimForge) && deployed)
        {
            float alloyCap = spec.AlloyCap;
            t.StoredAlloy = MathF.Min(alloyCap, t.StoredAlloy + 4.5f * dt);
        }
    }

    public unsafe float ModifyIncomingDamage(SimWorld world, int victimSlot, float dmg, DamageType dmgType, int attackerSlot)
    {
        int idx = FindTitanIndexByUnit(victimSlot);
        if (idx < 0) return dmg;
        ref var t = ref Titans[idx];
        UnitStore store = world.Store;

        // Directional armor
        if ((uint)attackerSlot < UnitStore.Capacity)
        {
            float dx = store.PosX[attackerSlot] - store.PosX[victimSlot];
            float dy = store.PosY[attackerSlot] - store.PosY[victimSlot];
            float d = MathF.Sqrt(dx * dx + dy * dy);
            if (d > 1f)
            {
                float dot = MathF.Cos(store.Heading[victimSlot]) * (dx / d) + MathF.Sin(store.Heading[victimSlot]) * (dy / d);
                if (t.Archetype == TitanArchetypeId.Strider)
                {
                    if (dot >= 0.5f) dmg *= 0.75f;       // Front -25%
                    else if (dot <= -0.5f) dmg *= 1.20f; // Rear +20%
                }
                else if (t.Archetype == TitanArchetypeId.Rail)
                {
                    if (MathF.Abs(dot) < 0.5f) dmg *= 0.85f; // Broadside -15%
                    else dmg *= 1.15f;                       // Nose/Tail +15%
                }
            }
        }

        // TM_B04 Reactive Rune Plating (-25% Siege when Deployed and not Shocked)
        if (dmgType == DamageType.Siege && t.DeployState == TitanDeployState.Deployed &&
            HasModule(ref t, TitanModuleId.TM_B04_ReactiveRunePlating) &&
            (store.StatusMask[victimSlot] & (byte)UnitStatusFlags.Shock) == 0)
        {
            dmg *= 0.75f;
        }

        // Low-Altitude Stall for Sky-Citadel (Watchlist #13)
        if (t.Archetype == TitanArchetypeId.Sky)
        {
            if (t.LowAltitudeStallTicksLeft > 0 && dmgType == DamageType.Siege)
                dmg *= 1.25f;

            if (dmgType == DamageType.SkyPiercer && store.Hp[victimSlot] < store.MaxHp[victimSlot] * 0.60f &&
                t.LowAltitudeStallTicksLeft == 0 && t.LowAltitudeStallIcdTicks == 0)
            {
                t.SkyPiercerHitsOnLowHp++;
                if (t.SkyPiercerHitsOnLowHp >= 2)
                {
                    t.SkyPiercerHitsOnLowHp = 0;
                    t.LowAltitudeStallTicksLeft = 120; // 4s @ 30Hz
                    t.LowAltitudeStallIcdTicks = 540;  // 18s ICD
                    store.Height[victimSlot] = 0f;
                    store.GroundedActive[victimSlot] = 1;
                }
            }
        }

        return dmg;
    }

    public bool IsProtectedByAegisDome(SimWorld world, int unitSlot)
    {
        UnitStore store = world.Store;
        int team = store.TeamId[unitSlot];
        float ux = store.PosX[unitSlot], uy = store.PosY[unitSlot];
        for (int i = 0; i < MaxTitans; i++)
        {
            ref var t = ref Titans[i];
            if (t.Active == 0 || t.TeamId != team || t.DeployState != TitanDeployState.Deployed || t.FuelStarved != 0) continue;
            if (!HasModule(ref t, TitanModuleId.TM_B01_AegisWardDome)) continue;
            float dx = store.PosX[t.UnitSlot] - ux, dy = store.PosY[t.UnitSlot] - uy;
            if (dx * dx + dy * dy <= 240f * 240f) return true; // 12 tiles
        }
        return false;
    }

    public float GetProductionSpeedMultiplier(int unitSlot)
    {
        int idx = FindTitanIndexByUnit(unitSlot);
        if (idx < 0) return 1f;
        return Titans[idx].DeployState == TitanDeployState.Deployed ? 1.0f : 0.50f;
    }

    public bool GetRailCarriagePose(int unitSlot, int carIndex, out float wx, out float wy, out float heading)
    {
        wx = wy = heading = 0f;
        int idx = FindTitanIndexByUnit(unitSlot);
        if (idx < 0 || Titans[idx].Archetype != TitanArchetypeId.Rail) return false;
        unsafe
        {
            ref var t = ref Titans[idx];
            int step = Math.Clamp(carIndex * 3, 0, 31);
            int ringIdx = (t.CarHistoryHead - step + 32) & 31;
            wx = t.RailHistoryX[ringIdx];
            wy = t.RailHistoryY[ringIdx];
            heading = t.RailHistoryHeading[ringIdx];
            return true;
        }
    }
}
