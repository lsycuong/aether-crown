using System;
using System.IO;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Empire;
using AetherCrown.SimCore.Titans;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Exploration;

/// <summary>
/// Phase 21 — Ancient Rune Waygates, WG_BEACON_T4, WG_SEAL, Archaeology Codex (24 fragments),
/// 8 Biome Dioramas &amp; 10 World Secrets (0-alloc 30Hz).
/// </summary>
public sealed partial class WaygateAndCodexSystem
{
    public const int MaxTeams = EconomyAndBuildSystem.MaxTeams;
    public int TilePx { get; private set; } = OpenWorldGenerator.TilePx;

    public readonly WaygateNode[] Waygates = new WaygateNode[WaygateAndSecretsCatalogs.MaxWaygates];
    public readonly SealPillarNode[] SealPillars = new SealPillarNode[WaygateAndSecretsCatalogs.MaxSealPillars];
    public readonly CodexMonolithOrDiorama[] CodexNodes = new CodexMonolithOrDiorama[WaygateAndSecretsCatalogs.MaxCodexNodes];
    public readonly SanctumSecretNode[] Sanctums = new SanctumSecretNode[WaygateAndSecretsCatalogs.MaxSanctums];
    public readonly CodexAndSecretState[] TeamProgress = new CodexAndSecretState[MaxTeams];
    public readonly PendingWaygateDispatch[] PendingDispatches = new PendingWaygateDispatch[16];

    public int WaygateCount { get; private set; }
    public int SealPillarCount { get; private set; }
    public int CodexNodeCount { get; private set; }
    public int SanctumCount { get; private set; }
    public int PendingDispatchCount { get; private set; }
    public int MatchSeed { get; private set; } = 4242;

    public WaygateAndCodexSystem()
    {
        Reset(4242);
    }

    public void Reset(int matchSeed)
    {
        MatchSeed = matchSeed;
        WaygateCount = 0;
        SealPillarCount = 0;
        CodexNodeCount = 0;
        SanctumCount = 0;
        PendingDispatchCount = 0;
        Array.Clear(Waygates);
        Array.Clear(SealPillars);
        Array.Clear(CodexNodes);
        Array.Clear(Sanctums);
        Array.Clear(TeamProgress);
        Array.Clear(PendingDispatches);
        for (int t = 0; t < MaxTeams; t++) TeamProgress[t].ScanningNodeIdx = -1;
    }

    public void Initialize(RwTmxMap map, int matchSeed)
    {
        Reset(matchSeed);
        TilePx = map.TileWidth > 0 ? map.TileWidth : OpenWorldGenerator.TilePx;

        // 1. Place Natural Waygates (4 on <=1024, 6-8 on 2048, 10-12 on 4096; >= 24 tiles from Center/Spawn)
        int area = map.Width * map.Height;
        int targetGates = area >= 3600 * 3600 ? 12 : (area >= 1800 * 1800 ? 8 : 4);
        if (map.Regions.Count > 0)
        {
            for (int i = 0; i < map.Regions.Count && WaygateCount < targetGates; i++)
            {
                var reg = map.Regions[i];
                int tx = Math.Clamp(reg.CenterTileX + ((i & 1) == 0 ? 26 : -26), 8, map.Width - 9);
                int ty = Math.Clamp(reg.CenterTileY + ((i & 2) == 0 ? -18 : 18), 8, map.Height - 9);
                if (!TrySnapDryTile(map, ref tx, ref ty, 12)) continue;
                AddNaturalWaygate(tx, ty, reg.RingTier >= 4 ? WaygateTier.CitadelT2 : WaygateTier.AncientT1);
            }
        }
        else
        {
            AddNaturalWaygate(Math.Clamp(map.Width / 2 - 20, 6, map.Width - 7), Math.Clamp(map.Height / 2, 6, map.Height - 7), WaygateTier.AncientT1);
            AddNaturalWaygate(Math.Clamp(map.Width / 2 + 20, 6, map.Width - 7), Math.Clamp(map.Height / 2, 6, map.Height - 7), WaygateTier.AncientT1);
        }

        // 2. Place 24 Codex Nodes (16 Monoliths + 8 Dioramas across 8 Biomes)
        for (int i = 0; i < WaygateAndSecretsCatalogs.MaxCodexNodes; i++)
        {
            int regIdx = map.Regions.Count > 0 ? (i % map.Regions.Count) : 0;
            int baseX = map.Regions.Count > 0 ? map.Regions[regIdx].CenterTileX : map.Width / 2;
            int baseY = map.Regions.Count > 0 ? map.Regions[regIdx].CenterTileY : map.Height / 2;
            uint h = Hash((uint)matchSeed, (uint)i, 0xC0DE0021u);
            int tx = Math.Clamp(baseX + (int)((h % 33) - 16), 6, map.Width - 7);
            int ty = Math.Clamp(baseY + (int)(((h >> 6) % 33) - 16), 6, map.Height - 7);
            if (!TrySnapDryTile(map, ref tx, ref ty, 10)) continue;

            bool isDio = i >= 16;
            CodexNodes[CodexNodeCount++] = new CodexMonolithOrDiorama
            {
                Active = 1,
                NodeId = (ushort)(i + 1),
                TileX = (short)tx,
                TileY = (short)ty,
                BiomeId = map.Regions.Count > 0 ? (byte)map.Regions[regIdx].Biome : (byte)BiomeId.WindmillHeartlands,
                SetIndex = (byte)(i / 4),
                FragmentBit = (byte)i,
                IsDiorama = (byte)(isDio ? 1 : 0),
                DioramaId = (byte)(isDio ? (i - 15) : 0)
            };
        }

        // 3. Pick 3 deterministic World Secrets across Rings 1..4
        WorldSecretId[] ring12 = { WorldSecretId.Sec01SunkenLakeSanctum, WorldSecretId.Sec02HeartForge, WorldSecretId.Sec03MireAirship };
        WorldSecretId[] ring23 = { WorldSecretId.Sec04TidalBellIsland, WorldSecretId.Sec05FrozenCavalry, WorldSecretId.Sec07SingingMushroom, WorldSecretId.Sec09HauntedRailStation, WorldSecretId.Sec10HallOfPantheon };
        WorldSecretId[] ring34 = { WorldSecretId.Sec06EclipseOasis, WorldSecretId.Sec08BloodEclipseGate };

        uint hs = (uint)matchSeed ^ 0x5EC7E701u;
        WorldSecretId s0 = ring12[hs % (uint)ring12.Length];
        WorldSecretId s1 = ring23[(hs >> 5) % (uint)ring23.Length];
        WorldSecretId s2 = ring34[(hs >> 11) % (uint)ring34.Length];

        WorldSecretId[] chosen = { s0, s1, s2 };
        for (int k = 0; k < 3; k++)
        {
            int rIdx = map.Regions.Count > 0 ? Math.Min(map.Regions.Count - 1, k * 2 + 1) : 0;
            int tx = map.Regions.Count > 0 ? map.Regions[rIdx].CenterTileX + 14 : Math.Clamp(map.Width / 2 + 16 * (k + 1), 8, map.Width - 9);
            int ty = map.Regions.Count > 0 ? map.Regions[rIdx].CenterTileY - 12 : Math.Clamp(map.Height / 2, 8, map.Height - 9);
            tx = Math.Clamp(tx, 6, map.Width - 7);
            ty = Math.Clamp(ty, 6, map.Height - 7);
            TrySnapDryTile(map, ref tx, ref ty, 12);

            var spec = WaygateAndSecretsCatalogs.WorldSecrets[(int)chosen[k] - 1];
            Sanctums[SanctumCount++] = new SanctumSecretNode
            {
                Active = 1,
                SanctumId = (ushort)(k + 1),
                SecretId = chosen[k],
                TileX = (short)tx,
                TileY = (short)ty,
                BiomeId = (byte)spec.PreferredBiome,
                RingTier = spec.RingTier
            };
        }
    }

    private void AddNaturalWaygate(int tx, int ty, WaygateTier tier)
    {
        if (WaygateCount >= WaygateAndSecretsCatalogs.MaxNaturalWaygates) return;
        ref readonly var spec = ref WaygateAndSecretsCatalogs.GetTierSpec(tier);
        int idx = WaygateCount++;
        Waygates[idx] = new WaygateNode
        {
            ActiveSlot = 1,
            GateId = (ushort)(idx + 1),
            TileX = (short)tx,
            TileY = (short)ty,
            OwnerFactionId = 255,
            Tier = tier,
            Hp = spec.MaxHp,
            MaxHp = spec.MaxHp,
            FuelBuffer = 120f
        };
    }

    public int FindWaygateAtWorldPoint(float wx, float wy, float radiusPx = 46f)
    {
        int best = -1;
        float bestD2 = radiusPx * radiusPx;
        for (int i = 0; i < WaygateCount; i++)
        {
            ref readonly var g = ref Waygates[i];
            if (g.ActiveSlot == 0) continue;
            float gx = (g.TileX + 0.5f) * TilePx;
            float gy = (g.TileY + 0.5f) * TilePx;
            float dx = wx - gx, dy = wy - gy;
            float d2 = dx * dx + dy * dy;
            if (d2 <= bestD2)
            {
                bestD2 = d2;
                best = i;
            }
        }
        return best;
    }

    public bool TryRefuelWaygate(SimWorld sim, int gateIdx, int teamId)
    {
        if ((uint)gateIdx >= (uint)WaygateCount || (uint)teamId >= MaxTeams) return false;
        ref var g = ref Waygates[gateIdx];
        if (g.ActiveSlot == 0 || g.OwnerFactionId != teamId) return false;
        if (!sim.InstantBuildEnabled)
        {
            EmpireProgressionSystem.GetTeamSettlementStocks(sim, teamId, out _, out float fuel);
            if (fuel < 60f) return false;
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.AetherFuel, 60f);
        }
        g.FuelBuffer = MathF.Min(240f, g.FuelBuffer + 60f);
        g.StateFlags = (g.StateFlags & ~WaygateFlags.DormantNoFuel) | WaygateFlags.Active;
        return true;
    }

    public bool TryActivateWaygate(SimWorld sim, int gateIdx, int teamId)
    {
        if ((uint)gateIdx >= (uint)WaygateCount || (uint)teamId >= MaxTeams) return false;
        ref var g = ref Waygates[gateIdx];
        if (g.ActiveSlot == 0 || g.OwnerFactionId == teamId) return false;
        ref readonly var spec = ref WaygateAndSecretsCatalogs.GetTierSpec(WaygateTier.AncientT1);
        if (!sim.InstantBuildEnabled)
        {
            EmpireProgressionSystem.GetTeamSettlementStocks(sim, teamId, out float alloy, out float fuel);
            if (alloy < spec.AlloyCost || fuel < spec.FuelCost) return false;
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.Alloy, spec.AlloyCost);
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.AetherFuel, spec.FuelCost);
        }
        g.OwnerFactionId = (byte)teamId;
        g.StateFlags = WaygateFlags.Active;
        g.FuelBuffer = 120f;
        return true;
    }

    public bool TryUpgradeWaygate(SimWorld sim, int gateIdx, int teamId)
    {
        if ((uint)gateIdx >= (uint)WaygateCount || (uint)teamId >= MaxTeams) return false;
        ref var g = ref Waygates[gateIdx];
        if (g.ActiveSlot == 0 || g.OwnerFactionId != teamId) return false;
        if (g.Tier is not (WaygateTier.AncientT1 or WaygateTier.CitadelT2)) return false;

        WaygateTier next = g.Tier == WaygateTier.AncientT1 ? WaygateTier.CitadelT2 : WaygateTier.AstralT3;
        byte era = sim.Empire.GetTeamEra(teamId);
        if (!sim.InstantBuildEnabled && ((next == WaygateTier.CitadelT2 && era < 3) || (next == WaygateTier.AstralT3 && era < 4)))
            return false;

        ref readonly var spec = ref WaygateAndSecretsCatalogs.GetTierSpec(next);
        if (!sim.InstantBuildEnabled)
        {
            EmpireProgressionSystem.GetTeamSettlementStocks(sim, teamId, out float alloy, out float fuel);
            if (alloy < spec.AlloyCost || fuel < spec.FuelCost || sim.Ecology.TeamLoot[teamId].RelicShards < spec.ShardsCost)
                return false;
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.Alloy, spec.AlloyCost);
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.AetherFuel, spec.FuelCost);
            sim.Ecology.TeamLoot[teamId].RelicShards -= spec.ShardsCost;
        }
        g.Tier = next;
        g.MaxHp = spec.MaxHp;
        g.Hp = spec.MaxHp;
        return true;
    }

    public bool TryDeployBeaconT4(SimWorld sim, int teamId, int tileX, int tileY)
    {
        if ((uint)teamId >= MaxTeams || WaygateCount >= WaygateAndSecretsCatalogs.MaxWaygates) return false;
        if (!sim.InstantBuildEnabled && sim.Empire.GetTeamEra(teamId) < 4) return false;

        int maxBeacons = (sim.Empire.ForgeStates[teamId].BlueprintUnlockedMask & (1 << (int)BlueprintId.RescueWaypad)) != 0 ? 2 : 1;
        int ownedBeacons = 0;
        for (int i = 0; i < WaygateCount; i++)
            if (Waygates[i].ActiveSlot != 0 && Waygates[i].Tier == WaygateTier.BeaconT4 && Waygates[i].OwnerFactionId == teamId)
                ownedBeacons++;
        if (ownedBeacons >= maxBeacons) return false;

        if (IsInsideEnemySealPillar(sim, teamId, tileX, tileY)) return false;

        // Ban within 18 tiles of enemy Citadels (Watchlist #11)
        var ss = sim.Colony.Settlements;
        int myAlliance = sim.Economy.GetTeam(teamId).Alliance;
        for (int s = 0; s < ss.SettlementCount; s++)
        {
            if (!ss.Active[s] || sim.Economy.GetTeam(ss.OwnerTeam[s]).Alliance == myAlliance) continue;
            float dx = ss.TileX[s] - tileX, dy = ss.TileY[s] - tileY;
            if (dx * dx + dy * dy <= 18f * 18f) return false;
        }

        ref readonly var spec = ref WaygateAndSecretsCatalogs.GetTierSpec(WaygateTier.BeaconT4);
        if (!sim.InstantBuildEnabled)
        {
            EmpireProgressionSystem.GetTeamSettlementStocks(sim, teamId, out float alloy, out float fuel);
            if (alloy < spec.AlloyCost || fuel < spec.FuelCost || sim.Ecology.TeamLoot[teamId].RelicShards < spec.ShardsCost)
                return false;
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.Alloy, spec.AlloyCost);
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.AetherFuel, spec.FuelCost);
            sim.Ecology.TeamLoot[teamId].RelicShards -= spec.ShardsCost;
        }

        int idx = WaygateCount++;
        Waygates[idx] = new WaygateNode
        {
            ActiveSlot = 1,
            GateId = (ushort)(idx + 1),
            TileX = (short)tileX,
            TileY = (short)tileY,
            OwnerFactionId = (byte)teamId,
            Tier = WaygateTier.BeaconT4,
            StateFlags = WaygateFlags.Active,
            Hp = spec.MaxHp,
            MaxHp = spec.MaxHp,
            FuelBuffer = 120f,
            BeaconExpireTick = (uint)sim.TickNumber + (uint)WaygateAndSecretsCatalogs.BeaconLifetimeTicks
        };
        return true;
    }

    public bool TryBuildSealPillar(SimWorld sim, int teamId, int tileX, int tileY)
    {
        if ((uint)teamId >= MaxTeams || SealPillarCount >= WaygateAndSecretsCatalogs.MaxSealPillars) return false;
        if (!sim.InstantBuildEnabled)
        {
            if (sim.Empire.GetTeamEra(teamId) < 3) return false;
            EmpireProgressionSystem.GetTeamSettlementStocks(sim, teamId, out float alloy, out float fuel);
            if (alloy < 450f || fuel < 220f) return false;
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.Alloy, 450f);
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.AetherFuel, 220f);
        }
        int idx = SealPillarCount++;
        SealPillars[idx] = new SealPillarNode
        {
            Active = 1,
            PillarId = (ushort)(idx + 1),
            TileX = (short)tileX,
            TileY = (short)tileY,
            OwnerFactionId = (byte)teamId,
            Hp = 2200f,
            MaxHp = 2200f
        };
        return true;
    }

    public bool TryPulseSealPillar(SimWorld sim, int pillarIdx, int teamId)
    {
        if ((uint)pillarIdx >= (uint)SealPillarCount) return false;
        ref var pil = ref SealPillars[pillarIdx];
        if (pil.Active == 0 || pil.OwnerFactionId != teamId || sim.TickNumber < pil.CooldownExpireTick) return false;

        pil.CooldownExpireTick = (uint)sim.TickNumber + (uint)WaygateAndSecretsCatalogs.SealPulseCdTicks;
        pil.NemesisLockUntilTick = (uint)sim.TickNumber + 5 * 30;
        float r2 = WaygateAndSecretsCatalogs.SealRadiusTiles * WaygateAndSecretsCatalogs.SealRadiusTiles;

        // Abort any hostile Waygates channeling within 28 tiles & deal 12% shock to queued units
        int myAlliance = sim.Economy.GetTeam(teamId).Alliance;
        for (int g = 0; g < WaygateCount; g++)
        {
            ref var wg = ref Waygates[g];
            if (wg.ActiveSlot == 0 || sim.Economy.GetTeam(wg.OwnerFactionId).Alliance == myAlliance) continue;
            float dx = wg.TileX - pil.TileX, dy = wg.TileY - pil.TileY;
            if (dx * dx + dy * dy > r2) continue;

            if ((wg.StateFlags & WaygateFlags.Channeling) != 0)
            {
                wg.StateFlags &= ~WaygateFlags.Channeling;
                wg.CooldownExpireTick = (uint)sim.TickNumber + (uint)WaygateAndSecretsCatalogs.SealAbortLockTicks;
                unsafe
                {
                    for (int u = 0; u < wg.PendingUnitCount; u++)
                    {
                        int us = wg.PendingUnitIds[u];
                        if ((uint)us < UnitStore.Capacity && (sim.Store.Flags[us] & UnitFlags.Active) != 0)
                            sim.Store.Hp[us] = MathF.Max(1f, sim.Store.Hp[us] * 0.88f);
                    }
                }
                wg.PendingUnitCount = 0;
            }
        }
        return true;
    }

    public bool IsInsideEnemySealPillar(SimWorld sim, int travelerTeam, int tileX, int tileY)
    {
        float r2 = WaygateAndSecretsCatalogs.SealRadiusTiles * WaygateAndSecretsCatalogs.SealRadiusTiles;
        int travelerAlliance = sim.Economy.GetTeam(travelerTeam).Alliance;
        for (int i = 0; i < SealPillarCount; i++)
        {
            ref readonly var p = ref SealPillars[i];
            if (p.Active == 0 || sim.Economy.GetTeam(p.OwnerFactionId).Alliance == travelerAlliance) continue;
            float dx = p.TileX - tileX, dy = p.TileY - tileY;
            if (dx * dx + dy * dy <= r2) return true;
        }
        return false;
    }

    public static bool TryComputeWaygateUnitWeight(SimWorld sim, int unitSlot, out int effectiveSupply, out bool isDragon)
    {
        effectiveSupply = 0;
        isDragon = false;
        UnitStore store = sim.Store;
        if ((uint)unitSlot >= UnitStore.Capacity || (store.Flags[unitSlot] & UnitFlags.Active) == 0)
            return false;
        if ((store.Flags[unitSlot] & UnitFlags.Building) != 0 || store.ArenaId[unitSlot] != 0)
            return false;

        // Watchlist #5 & #11: 100% BAN on Convoys, Titans, and Water Ships!
        if ((store.CustomFlags[unitSlot] & UnitStore.CustomFlagTitan) != 0 || TitanAndRailSystem.IsTitanUnit(store, unitSlot)) return false;
        if (store.MoveType[unitSlot] == MovementType.Water) return false;

        if ((store.CustomFlags[unitSlot] & UnitStore.CustomFlagCommander) != 0)
        {
            effectiveSupply = 4;
            return true;
        }

        RwUnitDef? def = sim.Registry?.GetUnitById(store.TypeId[unitSlot]);
        string nm = def?.Core.Name ?? "";
        if (nm.Contains("convoy", StringComparison.OrdinalIgnoreCase)) return false;
        int rawSup = def != null ? Math.Max(1, (int)def.Core.SupplyCost) : 2;
        isDragon = nm.StartsWith("drg_", StringComparison.OrdinalIgnoreCase) || nm.StartsWith("myt_", StringComparison.OrdinalIgnoreCase);
        if (isDragon)
        {
            effectiveSupply = rawSup * 2;
            return true;
        }
        if (rawSup >= 5)
        {
            effectiveSupply = (int)MathF.Ceiling(rawSup * 1.5f);
            return true;
        }
        effectiveSupply = rawSup;
        return true;
    }

    public bool TryBeginWaygateJump(SimWorld sim, int srcIdx, int dstIdx, int teamId, ReadOnlySpan<int> candidateUnits)
    {
        if ((uint)srcIdx >= (uint)WaygateCount || (uint)dstIdx >= (uint)WaygateCount || srcIdx == dstIdx) return false;
        ref var src = ref Waygates[srcIdx];
        ref var dst = ref Waygates[dstIdx];
        if (src.ActiveSlot == 0 || dst.ActiveSlot == 0) return false;
        int teamAlliance = sim.Economy.GetTeam(teamId).Alliance;
        if (sim.Economy.GetTeam(src.OwnerFactionId).Alliance != teamAlliance || sim.Economy.GetTeam(dst.OwnerFactionId).Alliance != teamAlliance) return false;
        if (sim.TickNumber < src.CooldownExpireTick || sim.TickNumber < dst.CooldownExpireTick) return false;
        if ((src.StateFlags & (WaygateFlags.DormantNoFuel | WaygateFlags.Channeling | WaygateFlags.CataclysmLock)) != 0) return false;
        if ((dst.StateFlags & (WaygateFlags.DormantNoFuel | WaygateFlags.CataclysmLock)) != 0) return false;
        if (IsInsideEnemySealPillar(sim, teamId, dst.TileX, dst.TileY)) return false;

        // WG_BEACON_T4 only pairs with WG_T2/T3
        if (dst.Tier == WaygateTier.BeaconT4 && src.Tier < WaygateTier.CitadelT2) return false;
        if (src.Tier == WaygateTier.BeaconT4 && dst.Tier < WaygateTier.CitadelT2) return false;

        int massCap = WaygateAndSecretsCatalogs.GetTierSpec(src.Tier).SupplyCap;
        float sx = (src.TileX + 0.5f) * TilePx, sy = (src.TileY + 0.5f) * TilePx;
        float r2 = 8f * TilePx * 8f * TilePx;

        int usedMass = 0;
        int dragonCount = 0;
        int queued = 0;
        unsafe
        {
            for (int i = 0; i < candidateUnits.Length && queued < 24; i++)
            {
                int u = candidateUnits[i];
                if ((uint)u >= UnitStore.Capacity || sim.Store.TeamId[u] != teamId) continue;
                float dx = sim.Store.PosX[u] - sx, dy = sim.Store.PosY[u] - sy;
                if (dx * dx + dy * dy > r2) continue;
                if (!TryComputeWaygateUnitWeight(sim, u, out int wt, out bool isDrg)) continue;
                if (isDrg && dragonCount >= 2) continue;
                if (usedMass + wt > massCap) continue;
                src.PendingUnitIds[queued++] = u;
                usedMass += wt;
                if (isDrg) dragonCount++;
            }
            if (queued == 0) return false;
            src.PendingUnitCount = (ushort)queued;
        }

        src.StateFlags |= WaygateFlags.Channeling;
        src.TargetGateIdx = (byte)dstIdx;
        src.AlertEmitted = 0;
        src.ChannelStartTick = (uint)sim.TickNumber;
        src.ChannelCompleteTick = (uint)sim.TickNumber + (uint)WaygateAndSecretsCatalogs.ChannelDurationTicks;
        sim.Combat.RecentSounds.Add(new SoundEvent("waygate_channel_hum", sx, sy));
        return true;
    }

    public void Step(SimWorld sim, float dt)
    {
        if (dt <= 0f || sim.CurrentMap == null) return;
        StepWaygates(sim, dt);
        StepCodexAndSecrets(sim);
    }
}

