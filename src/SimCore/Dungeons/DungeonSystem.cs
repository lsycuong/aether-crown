using System;
using System.IO;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.SimCore.Titans;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Dungeons;

/// <summary>
/// Phase 14 — Tactical Extraction Vaults (0-alloc 30Hz):
/// - 4 Archetypes (Rune, Dragon, Warren, Spire), 128x128 / 192x192 deterministic sub-maps
/// - Tactical Stasis (0.0x Overworld) in Single-Player vs Lockstep Co-op Iron Bastion
/// - Entry Supply Lock (12..24, <=7/unit, Ban Titans/Water/Convoy) & Lockout (3-5 days)
/// - Extraction vs Delve Deeper, Alert 1..5, Emergency Pouch & Watchlist #1/#2/#13 guards.
/// </summary>
public sealed partial class DungeonSystem
{
    public const int MaxTeams = EconomyAndBuildSystem.MaxTeams;
    public const int GridTilePx = 20;

    public readonly VaultPoiNode[] VaultPois = new VaultPoiNode[DungeonCatalogs.MaxVaultPois];
    public readonly VaultInstanceState[] Arenas = new VaultInstanceState[DungeonCatalogs.MaxArenaSlots];
    public readonly VaultLootEntry[] LootBags = new VaultLootEntry[DungeonCatalogs.MaxArenaSlots * DungeonCatalogs.MaxLootBagSlots];
    public readonly VaultTrapProp[] Traps = new VaultTrapProp[DungeonCatalogs.MaxArenaSlots * DungeonCatalogs.MaxTrapsPerArena];
    public readonly VaultUnitBackup[] SquadBackups = new VaultUnitBackup[DungeonCatalogs.MaxArenaSlots * DungeonCatalogs.MaxSquadUnitsPerArena];
    public readonly byte[] SquadBackupCounts = new byte[DungeonCatalogs.MaxArenaSlots];
    public readonly byte[] ArenaGrid = new byte[DungeonCatalogs.MaxArenaSlots * DungeonCatalogs.MaxArenaGridDim * DungeonCatalogs.MaxArenaGridDim];
    public readonly byte[] VaultKeys = new byte[MaxTeams]; // Ấn Khai Môn (Vault Sigil-Key)
    public readonly PendingDungeonDispatch[] PendingDispatches = new PendingDungeonDispatch[16];

    public int VaultPoiCount { get; private set; }
    public int PendingDispatchCount { get; private set; }
    public bool IsCoopMode { get; set; }
    public int MatchSeed { get; private set; } = 4242;

    public bool HasAnyActiveVault
    {
        get
        {
            for (int i = 0; i < DungeonCatalogs.MaxArenaSlots; i++)
                if (Arenas[i].Active != 0) return true;
            return false;
        }
    }

    public bool IsOverworldStasisActive => !IsCoopMode && HasAnyActiveVault;

    public DungeonSystem()
    {
        Reset(4242);
    }

    public void Reset(int matchSeed)
    {
        MatchSeed = matchSeed;
        VaultPoiCount = 0;
        PendingDispatchCount = 0;
        IsCoopMode = false;
        Array.Clear(VaultPois);
        Array.Clear(Arenas);
        Array.Clear(LootBags);
        Array.Clear(Traps);
        Array.Clear(SquadBackups);
        Array.Clear(SquadBackupCounts);
        Array.Clear(ArenaGrid);
        Array.Clear(VaultKeys);
        Array.Clear(PendingDispatches);
    }

    public void Initialize(RwTmxMap map, int matchSeed)
    {
        Reset(matchSeed);
        if (map.Regions.Count == 0)
        {
            // Minimal test map fallback: place 1 T1 Rune Vault near center-east
            int tx = Math.Clamp(map.Width / 2 + 12, 8, map.Width - 9);
            int ty = Math.Clamp(map.Height / 2, 8, map.Height - 9);
            AddVaultPoi(tx, ty, VaultArchetypeId.Rune, 1, (byte)BiomeId.WindmillHeartlands);
            return;
        }

        for (int r = 0; r < map.Regions.Count && VaultPoiCount < DungeonCatalogs.MaxVaultPois; r++)
        {
            var reg = map.Regions[r];
            uint h = Hash((uint)matchSeed, (uint)r, 0x91E10DA5u);
            var (arch, tier) = DungeonCatalogs.ResolveForBiome(reg.Biome, h);
            if (r == 0) { arch = VaultArchetypeId.Rune; tier = 1; }

            int offsetAngleIdx = (int)(h & 7);
            int ox = offsetAngleIdx switch { 0 => 22, 1 => -22, 2 => 18, 3 => -18, 4 => 24, 5 => -24, 6 => 14, _ => -14 };
            int oy = offsetAngleIdx switch { 0 => 14, 1 => -14, 2 => -20, 3 => 20, 4 => -8, 5 => 8, 6 => 22, _ => -22 };
            int tx = Math.Clamp(reg.CenterTileX + ox, 8, map.Width - 9);
            int ty = Math.Clamp(reg.CenterTileY + oy, 8, map.Height - 9);
            if (!TryFindNearbyDryTile(map, ref tx, ref ty, 12)) continue;
            AddVaultPoi(tx, ty, arch, tier, (byte)reg.Biome);
        }
    }

    private void AddVaultPoi(int tx, int ty, VaultArchetypeId arch, byte tier, byte biomeId)
    {
        if (VaultPoiCount >= DungeonCatalogs.MaxVaultPois) return;
        int idx = VaultPoiCount++;
        VaultPois[idx] = new VaultPoiNode
        {
            VaultId = (ushort)(idx + 1),
            TileX = (short)tx,
            TileY = (short)ty,
            Archetype = arch,
            Tier = tier,
            BiomeId = biomeId
        };
    }

    private static bool TryFindNearbyDryTile(RwTmxMap map, ref int tx, ref int ty, int radius)
    {
        for (int r = 0; r <= radius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = tx + dx, y = ty + dy;
                    if ((uint)x >= (uint)map.Width || (uint)y >= (uint)map.Height) continue;
                    var tf = map.GetTerrainFlags(x, y);
                    if ((tf & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.Cliff | TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff)) == 0)
                    {
                        tx = x; ty = y;
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public bool IsArenaPassable(byte arenaId, int tx, int ty)
    {
        if (arenaId < 1 || arenaId > DungeonCatalogs.MaxArenaSlots) return false;
        int slot = arenaId - 1;
        int dim = Arenas[slot].SubMapTiles;
        if ((uint)tx >= (uint)dim || (uint)ty >= (uint)dim) return false;
        int off = slot * DungeonCatalogs.MaxArenaGridDim * DungeonCatalogs.MaxArenaGridDim + ty * DungeonCatalogs.MaxArenaGridDim + tx;
        return ArenaGrid[off] == 1;
    }

    public int FindActiveArenaForTeam(int teamId)
    {
        for (int i = 0; i < DungeonCatalogs.MaxArenaSlots; i++)
            if (Arenas[i].Active != 0 && Arenas[i].OwnerTeamId == teamId) return i;
        return -1;
    }

    public bool TryForgeVaultKey(SimWorld sim, int teamId)
    {
        if ((uint)teamId >= MaxTeams) return false;
        if (!sim.InstantBuildEnabled)
        {
            EmpireProgressionSystem.GetTeamSettlementStocks(sim, teamId, out float alloy, out float fuel);
            if (alloy < 120f || fuel < 40f || sim.Ecology.TeamLoot[teamId].RelicShards < 60)
                return false;
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.Alloy, 120f);
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.AetherFuel, 40f);
            sim.Ecology.TeamLoot[teamId].RelicShards -= 60;
        }
        VaultKeys[teamId]++;
        return true;
    }

    public bool TryBuyVaultKeyBlackMarket(SimWorld sim, int teamId)
    {
        if ((uint)teamId >= MaxTeams) return false;
        TeamState ts = sim.Economy.GetTeam(teamId);
        if (!sim.InstantBuildEnabled)
        {
            EmpireProgressionSystem.GetTeamSettlementStocks(sim, teamId, out float alloy, out _);
            if (ts.Credits < 600.0 || alloy < 100f) return false;
            ts.Credits -= 600.0;
            EmpireProgressionSystem.DeductTeamSettlementStock(sim, teamId, ColonyResourceKind.Alloy, 100f);
        }
        VaultKeys[teamId]++;
        return true;
    }

    public static bool IsUnitEligibleForVault(SimWorld sim, int unitSlot, out int effectiveSupply)
    {
        effectiveSupply = 0;
        UnitStore store = sim.Store;
        if ((uint)unitSlot >= UnitStore.Capacity || (store.Flags[unitSlot] & UnitFlags.Active) == 0)
            return false;
        if ((store.Flags[unitSlot] & UnitFlags.Building) != 0)
            return false;
        if ((store.CustomFlags[unitSlot] & UnitStore.CustomFlagTitan) != 0 || TitanAndRailSystem.IsTitanUnit(store, unitSlot))
            return false;
        if (store.MoveType[unitSlot] == MovementType.Water)
            return false;

        bool isCmd = (store.CustomFlags[unitSlot] & UnitStore.CustomFlagCommander) != 0;
        if (isCmd)
        {
            effectiveSupply = 0; // 1 Commander is a required slot, does not consume troop cap (PHASE_14 §2.1: 1 Tướng + 12..24 Supply)
            return true;
        }

        RwUnitDef? def = sim.Registry?.GetUnitById(store.TypeId[unitSlot]);
        if (def != null && def.Core.Name.Contains("convoy", StringComparison.OrdinalIgnoreCase))
            return false;
        int sup = def != null ? Math.Max(1, (int)def.Core.SupplyCost) : 2;
        if (sup > 7) return false; // Watchlist #4/#9: Ban Capstone T4 (14 Supply) & >7 Supply dragons
        effectiveSupply = sup;
        return true;
    }

    public int BuildStrikeTeamForPreset(SimWorld sim, int poiIdx, int teamId, VaultStrikePreset preset, Span<int> outSlots)
    {
        if ((uint)poiIdx >= (uint)VaultPoiCount || outSlots.Length == 0) return 0;
        ref readonly var poi = ref VaultPois[poiIdx];
        float px = (poi.TileX + 0.5f) * GridTilePx;
        float py = (poi.TileY + 0.5f) * GridTilePx;
        float maxDistSq = 12f * GridTilePx * 12f * GridTilePx;
        int cap = DungeonCatalogs.GetSupplyCapForTier(poi.Tier);

        int count = 0;
        int usedSupply = 0;
        bool hasCommander = false;

        // Pass 1: find 1 Commander within 12 tiles
        for (int i = 0; i < sim.Store.ActiveCount && count < outSlots.Length; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.TeamId[s] != teamId || sim.Store.ArenaId[s] != 0) continue;
            if ((sim.Store.CustomFlags[s] & UnitStore.CustomFlagCommander) == 0) continue;
            float dx = sim.Store.PosX[s] - px, dy = sim.Store.PosY[s] - py;
            if (dx * dx + dy * dy > maxDistSq) continue;
            outSlots[count++] = s;
            hasCommander = true;
            break;
        }
        if (!hasCommander) return 0;

        // Pass 2: pick eligible troops up to Supply Cap
        for (int pass = 0; pass < 2 && count < outSlots.Length; pass++)
        {
            for (int i = 0; i < sim.Store.ActiveCount && count < outSlots.Length; i++)
            {
                int s = sim.Store.ActiveIndices[i];
                if (sim.Store.TeamId[s] != teamId || sim.Store.ArenaId[s] != 0) continue;
                if ((sim.Store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0) continue;
                float dx = sim.Store.PosX[s] - px, dy = sim.Store.PosY[s] - py;
                if (dx * dx + dy * dy > maxDistSq) continue;
                if (!IsUnitEligibleForVault(sim, s, out int sup)) continue;
                if (usedSupply + sup > cap) continue;

                string nm = sim.Registry?.GetUnitById(sim.Store.TypeId[s])?.Core.Name ?? "";
                bool preferred = preset switch
                {
                    VaultStrikePreset.VanguardBreachers => nm.Contains("dwf_") || nm.Contains("knight") || nm.Contains("cleric"),
                    VaultStrikePreset.MistwoodRaiders => nm.Contains("elf_") || nm.Contains("scout") || nm.Contains("spear"),
                    _ => nm.Contains("astral") || nm.Contains("paladin") || nm.Contains("cleric") || nm.Contains("scout")
                };
                if (pass == 0 && !preferred) continue;
                bool already = false;
                for (int k = 0; k < count; k++) if (outSlots[k] == s) { already = true; break; }
                if (already) continue;

                outSlots[count++] = s;
                usedSupply += sup;
            }
        }
        return count;
    }

    public unsafe bool TryEnterVault(SimWorld sim, int poiIdx, int teamId, ReadOnlySpan<int> squadSlots)
    {
        if ((uint)poiIdx >= (uint)VaultPoiCount || (uint)teamId >= MaxTeams) return false;
        if (FindActiveArenaForTeam(teamId) >= 0) return false; // 1 active vault per team

        ref var poi = ref VaultPois[poiIdx];
        if (sim.TickNumber < poi.LockoutUntilTick) return false;
        if (poi.Tier >= 2 && !sim.InstantBuildEnabled && VaultKeys[teamId] == 0) return false;

        int freeSlot = IsCoopMode ? -1 : 0;
        if (IsCoopMode)
        {
            for (int i = 0; i < DungeonCatalogs.MaxArenaSlots; i++)
                if (Arenas[i].Active == 0) { freeSlot = i; break; }
        }
        else if (Arenas[0].Active != 0)
        {
            return false;
        }
        if (freeSlot < 0) return false;

        int cap = DungeonCatalogs.GetSupplyCapForTier(poi.Tier);
        int usedSupply = 0;
        int cmdSlot = -1;
        int validCount = 0;

        for (int i = 0; i < squadSlots.Length && validCount < DungeonCatalogs.MaxSquadUnitsPerArena; i++)
        {
            int s = squadSlots[i];
            if (sim.Store.TeamId[s] != teamId || sim.Store.ArenaId[s] != 0) continue;
            if (!IsUnitEligibleForVault(sim, s, out int sup)) return false;
            if ((sim.Store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0)
            {
                if (cmdSlot >= 0) return false; // Max 1 Commander per raid
                cmdSlot = s;
            }
            else
            {
                if (usedSupply + sup > cap) return false;
                usedSupply += sup;
            }
            validCount++;
        }
        if (cmdSlot < 0) return false;

        if (poi.Tier >= 2 && !sim.InstantBuildEnabled)
            VaultKeys[teamId]--;

        byte dim = poi.Tier <= 2 ? (byte)128 : (byte)192;
        uint seed = Hash((uint)MatchSeed, poi.VaultId, poi.ClearCount + 1u);

        ref var arena = ref Arenas[freeSlot];
        arena = default;
        arena.Active = 1;
        arena.OwnerTeamId = (byte)teamId;
        arena.VaultPoiId = poi.VaultId;
        arena.Archetype = poi.Archetype;
        arena.Tier = poi.Tier;
        arena.CurrentFloor = 1;
        arena.TotalFloors = DungeonCatalogs.GetTotalFloorsForTier(poi.Tier);
        arena.SubMapTiles = dim;
        arena.RoomCount = 4;
        arena.InstanceSeed = seed;
        arena.CommanderUnitSlot = cmdSlot;
        arena.BossUnitSlot = -1;
        arena.EmergencyIdx[0] = 255;
        arena.EmergencyIdx[1] = 255;

        int backupBase = freeSlot * DungeonCatalogs.MaxSquadUnitsPerArena;
        SquadBackupCounts[freeSlot] = 0;
        byte arenaId = (byte)(freeSlot + 1);
        for (int i = 0; i < squadSlots.Length && SquadBackupCounts[freeSlot] < DungeonCatalogs.MaxSquadUnitsPerArena; i++)
        {
            int s = squadSlots[i];
            int bIdx = backupBase + SquadBackupCounts[freeSlot]++;
            SquadBackups[bIdx] = new VaultUnitBackup
            {
                UnitSlot = s,
                UnitGen = sim.Store.Gen[s],
                SavedX = sim.Store.PosX[s],
                SavedY = sim.Store.PosY[s],
                WasCommander = (byte)((sim.Store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0 ? 1 : 0)
            };
            sim.Store.ArenaId[s] = arenaId;
            sim.Store.ArenaSubGridOffset[s] = poi.VaultId;
        }

        BuildFloorLayoutAndEntities(sim, freeSlot);

        // Co-op Watchlist #2: Active commanders hold Iron Bastion + DSP_21_VAULT
        if (IsCoopMode)
        {
            for (int c = 0; c < sim.Commanders.Store.CommanderCount; c++)
            {
                ref readonly var cmd = ref sim.Commanders.Store.Commanders[c];
                if (cmd.Active != 0 && cmd.TeamId == teamId)
                    sim.Commanders.SetCommanderStandingOrder(c, SimCore.Command.StandingOrderStance.IronBastion, cmd.AutoToggles);
            }
            PushDispatch(PendingDungeonDispatchKind.CoopAllyEntered, (byte)teamId, poi.VaultId, poi.TileX * GridTilePx, poi.TileY * GridTilePx);
        }

        sim.Combat.RecentSounds.Add(new SoundEvent("sfx_vault_gate_open", poi.TileX * GridTilePx, poi.TileY * GridTilePx));
        return true;
    }

    private void PushDispatch(PendingDungeonDispatchKind kind, byte teamId, ushort poiId, float wx, float wy)
    {
        if (PendingDispatchCount >= PendingDispatches.Length)
        {
            for (int i = 1; i < PendingDispatches.Length; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = PendingDispatches.Length - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingDungeonDispatch
        {
            Kind = kind,
            TeamId = teamId,
            VaultPoiId = poiId,
            WorldX = wx,
            WorldY = wy
        };
    }

    public int DrainPendingDispatches(Span<PendingDungeonDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++) dest[i] = PendingDispatches[i];
        PendingDispatchCount = 0;
        return n;
    }

    private static uint Hash(uint a, uint b, uint c)
    {
        uint h = a * 374761393u + b * 668265263u + c * 2147483647u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }
}
