using System;
using System.IO;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Dungeons;

public sealed partial class DungeonSystem
{
    private void PushLootEntry(int bagBase, ref VaultInstanceState ar, VaultLootKind k, byte sub, ushort amt, ushort cat = 0)
    {
        if (ar.LootCount >= DungeonCatalogs.MaxLootBagSlots) return;
        LootBags[bagBase + ar.LootCount++] = new VaultLootEntry { Kind = k, SubId = sub, Amount = amt, CatalogId = cat };
    }

    private void RollFloorLoot(SimWorld sim, int slot)
    {
        ref var ar = ref Arenas[slot];
        int bagBase = slot * DungeonCatalogs.MaxLootBagSlots;
        uint r = Hash(ar.InstanceSeed, ar.CurrentFloor, 0x517CC1B7u);

        // Watchlist #1 HARD GUARD: Floor 1 = 0% Relic Core, 0% Glory Token, 0% Dragon Egg!
        if (ar.CurrentFloor == 1)
        {
            PushLootEntry(bagBase, ref ar, VaultLootKind.RelicShards, 0, (ushort)(15 + (r % 21)));
            PushLootEntry(bagBase, ref ar, VaultLootKind.Alloy, 0, (ushort)(80 + ((r >> 5) % 71)));
            PushLootEntry(bagBase, ref ar, VaultLootKind.Herbs, 0, 20);
            PushLootEntry(bagBase, ref ar, VaultLootKind.Equipment, (byte)ItemRarity.Common, 1, 1);
            if ((r % 100) < 12) PushLootEntry(bagBase, ref ar, VaultLootKind.BeastEgg, (byte)BeastSpeciesId.Wolf, 1);
            return;
        }

        PushLootEntry(bagBase, ref ar, VaultLootKind.RelicShards, 0, (ushort)(30 * ar.CurrentFloor));
        PushLootEntry(bagBase, ref ar, VaultLootKind.RelicCore, 0, (ushort)(ar.CurrentFloor >= 5 ? 3 : (ar.CurrentFloor >= 3 ? 2 : 1)));
        if (ar.CurrentFloor >= 3) PushLootEntry(bagBase, ref ar, VaultLootKind.GloryToken, 0, (ushort)(ar.CurrentFloor >= 5 ? 2 : 1));
        PushLootEntry(bagBase, ref ar, VaultLootKind.Equipment, (byte)(ar.CurrentFloor >= 4 ? ItemRarity.Mythic : ItemRarity.Epic), 1, (ushort)(19 + (r % 5)));

        int poiIdx = Math.Clamp(ar.VaultPoiId - 1, 0, VaultPoiCount - 1);
        BiomeId biome = (BiomeId)VaultPois[poiIdx].BiomeId;
        int dragonRoll = (int)(r % 100);
        int dragonChance = ar.CurrentFloor switch { 2 => 6, 3 => 18, 4 => 35, _ => 100 };
        if (dragonRoll < dragonChance)
        {
            BeastSpeciesId eggSp = DungeonCatalogs.ResolveElementalDragonEgg(ar.Archetype, biome);
            PushLootEntry(bagBase, ref ar, VaultLootKind.DragonEgg, (byte)eggSp, 1);
        }
    }

    private unsafe void CompleteVaultExtraction(SimWorld sim, int slot, bool isAbort)
    {
        ref var ar = ref Arenas[slot];
        byte arenaId = (byte)(slot + 1);
        int teamId = ar.OwnerTeamId;
        int bagBase = slot * DungeonCatalogs.MaxLootBagSlots;
        int count = isAbort ? Math.Max(1, ar.LootCount / 2) : ar.LootCount;

        for (int i = 0; i < count; i++)
            GrantLootEntryToTeam(sim, teamId, in LootBags[bagBase + i]);

        if (isAbort)
        {
            for (int e = 0; e < ar.EmergencyCount; e++)
            {
                byte idx = ar.EmergencyIdx[e];
                if (idx >= count && idx < ar.LootCount)
                    GrantLootEntryToTeam(sim, teamId, in LootBags[bagBase + idx]);
            }
        }

        int poiIdx = ar.VaultPoiId - 1;
        if ((uint)poiIdx < (uint)VaultPoiCount)
        {
            ref var poi = ref VaultPois[poiIdx];
            if (!isAbort && ar.CurrentFloor == ar.TotalFloors && (poi.FirstClearMask & (1u << teamId)) == 0)
            {
                poi.FirstClearMask |= 1u << teamId;
                sim.Ecology.TeamLoot[teamId].RelicShards += 40;
                sim.Ecology.TeamLoot[teamId].GloryTokens += 1;
            }
            poi.ClearCount++;
            poi.LockoutUntilTick = (uint)sim.TickNumber + (uint)(poi.Tier <= 2 ? DungeonCatalogs.LockoutTicksT12 : DungeonCatalogs.LockoutTicksT35);
        }

        RestoreSquadToOverworld(sim, slot, arenaId, aliveOnly: true, woundCommanders: false);
        ar.Active = 0;
    }

    private unsafe void HandleVaultFailure(SimWorld sim, int slot)
    {
        ref var ar = ref Arenas[slot];
        byte arenaId = (byte)(slot + 1);
        int teamId = ar.OwnerTeamId;
        int bagBase = slot * DungeonCatalogs.MaxLootBagSlots;

        // Watchlist #13: Emergency Pouch survives Total Wipe!
        for (int e = 0; e < ar.EmergencyCount; e++)
        {
            byte idx = ar.EmergencyIdx[e];
            if (idx < ar.LootCount)
                GrantLootEntryToTeam(sim, teamId, in LootBags[bagBase + idx]);
        }

        int poiIdx = ar.VaultPoiId - 1;
        if ((uint)poiIdx < (uint)VaultPoiCount)
        {
            ref var poi = ref VaultPois[poiIdx];
            poi.LockoutUntilTick = (uint)sim.TickNumber + (uint)(poi.Tier <= 2 ? DungeonCatalogs.LockoutTicksT12 : DungeonCatalogs.LockoutTicksT35);
        }

        RestoreSquadToOverworld(sim, slot, arenaId, aliveOnly: false, woundCommanders: true);
        ar.Active = 0;
    }

    private void RestoreSquadToOverworld(SimWorld sim, int slot, byte arenaId, bool aliveOnly, bool woundCommanders)
    {
        for (int i = sim.Store.ActiveCount - 1; i >= 0; i--)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.ArenaId[s] != arenaId) continue;
            if (sim.Store.TeamId[s] == EcologySystem.AbyssalTeamId)
                sim.DespawnUnit(new UnitHandle(s, sim.Store.Gen[s]));
        }

        int bBase = slot * DungeonCatalogs.MaxSquadUnitsPerArena;
        int bCount = SquadBackupCounts[slot];
        for (int i = 0; i < bCount; i++)
        {
            ref readonly var bk = ref SquadBackups[bBase + i];
            var h = new UnitHandle(bk.UnitSlot, bk.UnitGen);
            if (!sim.Store.IsAlive(h)) continue;

            if (bk.WasCommander != 0 && woundCommanders)
            {
                // Watchlist #13: Commander NEVER permanently dies — returns Wounded (300s, -40% if HealingShrine in sector)
                sim.Store.ArenaId[bk.UnitSlot] = 0;
                sim.Store.PosX[bk.UnitSlot] = bk.SavedX;
                sim.Store.PosY[bk.UnitSlot] = bk.SavedY;
                sim.Store.PrevPosX[bk.UnitSlot] = bk.SavedX;
                sim.Store.PrevPosY[bk.UnitSlot] = bk.SavedY;
                sim.Store.Hp[bk.UnitSlot] = MathF.Max(1f, sim.Store.MaxHp[bk.UnitSlot] * 0.25f);
                sim.Store.Order[bk.UnitSlot] = OrderType.None;
                int cIdx = sim.Commanders.Store.FindByUnitSlot(bk.UnitSlot, bk.UnitGen);
                if (cIdx >= 0)
                {
                    sim.Commanders.Store.Commanders[cIdx].RoleMode = CommanderRoleMode.Wounded;
                    bool hasClinic = HasMedicalSanctumForTeam(sim, Arenas[slot].OwnerTeamId);
                    sim.Commanders.Store.Commanders[cIdx].WoundedTimerSec = hasClinic ? 180f : 300f;
                }
            }
            else if (!aliveOnly && bk.WasCommander == 0)
            {
                sim.DespawnUnit(h);
            }
            else
            {
                sim.Store.ArenaId[bk.UnitSlot] = 0;
                sim.Store.PosX[bk.UnitSlot] = bk.SavedX;
                sim.Store.PosY[bk.UnitSlot] = bk.SavedY;
                sim.Store.PrevPosX[bk.UnitSlot] = bk.SavedX;
                sim.Store.PrevPosY[bk.UnitSlot] = bk.SavedY;
                sim.Store.Order[bk.UnitSlot] = OrderType.None;
            }
        }
        SquadBackupCounts[slot] = 0;
    }

    private static bool HasMedicalSanctumForTeam(SimWorld sim, int teamId)
    {
        var ss = sim.Colony.Settlements;
        for (int b = 0; b < ss.BuildingCount; b++)
            if (ss.Buildings[b].Active != 0 && ss.Buildings[b].TeamId == teamId && ss.Buildings[b].Kind == ColonyBuildingKind.HospitalSanctum)
                return true;
        return false;
    }

    private static void GrantLootEntryToTeam(SimWorld sim, int teamId, in VaultLootEntry entry)
    {
        switch (entry.Kind)
        {
            case VaultLootKind.Alloy:
                for (int sid = 0; sid < sim.Colony.Settlements.SettlementCount; sid++)
                {
                    if (sim.Colony.Settlements.Active[sid] && sim.Colony.Settlements.OwnerTeam[sid] == teamId)
                    {
                        sim.Colony.Settlements.StockAlloy[sid] += entry.Amount;
                        break;
                    }
                }
                break;
            case VaultLootKind.RelicShards:
                sim.Ecology.TeamLoot[teamId].RelicShards += entry.Amount;
                break;
            case VaultLootKind.RelicCore:
                sim.Ecology.TeamLoot[teamId].CrystalCores += entry.Amount;
                break;
            case VaultLootKind.GloryToken:
                sim.Ecology.TeamLoot[teamId].GloryTokens += entry.Amount;
                break;
            case VaultLootKind.Equipment:
                sim.Empire.GrantItem(sim, teamId, entry.CatalogId, (ItemRarity)entry.SubId);
                break;
            case VaultLootKind.BeastEgg:
            case VaultLootKind.DragonEgg:
                sim.Empire.GrantEgg(teamId, (BeastSpeciesId)entry.SubId, entry.Amount);
                break;
        }
    }

    private static void DamageUnitsInRadius(SimWorld sim, byte arenaId, float cx, float cy, float rad, float dmg, bool hitAllTeams)
    {
        float r2 = rad * rad;
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.ArenaId[s] != arenaId) continue;
            if (!hitAllTeams && sim.Store.TeamId[s] != EcologySystem.AbyssalTeamId) continue;
            float dx = sim.Store.PosX[s] - cx, dy = sim.Store.PosY[s] - cy;
            if (dx * dx + dy * dy <= r2)
                sim.Store.Hp[s] = MathF.Max(1f, sim.Store.Hp[s] - dmg);
        }
    }

    private static void StripAegisInRadius(SimWorld sim, byte arenaId, float cx, float cy, float rad)
    {
        float r2 = rad * rad;
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.ArenaId[s] != arenaId) continue;
            float dx = sim.Store.PosX[s] - cx, dy = sim.Store.PosY[s] - cy;
            if (dx * dx + dy * dy <= r2)
            {
                sim.Store.Shield[s] = 0f;
                sim.Store.ShieldRegenDelayTicks[s] = 120;
            }
        }
    }

    private static void HealTeamInArena(SimWorld sim, byte arenaId, int teamId, float hpFrac, float energyAmt)
    {
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.ArenaId[s] != arenaId || sim.Store.TeamId[s] != teamId) continue;
            sim.Store.Hp[s] = MathF.Min(sim.Store.MaxHp[s], sim.Store.Hp[s] + sim.Store.MaxHp[s] * hpFrac);
            sim.Store.Energy[s] = MathF.Min(sim.Store.MaxEnergy[s], sim.Store.Energy[s] + energyAmt);
        }
    }

    private static bool HasTeamUnitNear(SimWorld sim, byte arenaId, int teamId, float cx, float cy, float rad, out int firstSlot)
    {
        firstSlot = -1;
        float r2 = rad * rad;
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.ArenaId[s] != arenaId || sim.Store.TeamId[s] != teamId) continue;
            float dx = sim.Store.PosX[s] - cx, dy = sim.Store.PosY[s] - cy;
            if (dx * dx + dy * dy <= r2) { firstSlot = s; return true; }
        }
        return false;
    }

    private static bool HasDetectorUnitNear(SimWorld sim, byte arenaId, int teamId, float cx, float cy, float rad)
    {
        float r2 = rad * rad;
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.ArenaId[s] != arenaId || sim.Store.TeamId[s] != teamId) continue;
            float dx = sim.Store.PosX[s] - cx, dy = sim.Store.PosY[s] - cy;
            if (dx * dx + dy * dy > r2) continue;
            RwUnitDef? def = sim.Registry?.GetUnitById(sim.Store.TypeId[s]);
            if (def != null && (def.Core.IsDetector || def.Core.Name.Contains("scout") || def.Core.Name.Contains("bore")))
                return true;
        }
        return false;
    }

    public unsafe void ExportState(BinaryWriter bw, System.Collections.Generic.IReadOnlyDictionary<int, int>? slotToIdx = null)
    {
        bw.Write(IsCoopMode);
        bw.Write(VaultPoiCount);
        for (int i = 0; i < VaultPoiCount; i++)
        {
            ref readonly var p = ref VaultPois[i];
            bw.Write(p.VaultId);
            bw.Write(p.TileX);
            bw.Write(p.TileY);
            bw.Write((byte)p.Archetype);
            bw.Write(p.Tier);
            bw.Write(p.BiomeId);
            bw.Write(p.LockoutUntilTick);
            bw.Write(p.FirstClearMask);
            bw.Write(p.ClearCount);
        }
        for (int t = 0; t < MaxTeams; t++) bw.Write(VaultKeys[t]);
        for (int a = 0; a < DungeonCatalogs.MaxArenaSlots; a++)
        {
            ref readonly var ar = ref Arenas[a];
            bw.Write(ar.Active);
            if (ar.Active == 0) continue;
            bw.Write(ar.OwnerTeamId);
            bw.Write(ar.VaultPoiId);
            bw.Write((byte)ar.Archetype);
            bw.Write(ar.Tier);
            bw.Write(ar.CurrentFloor);
            bw.Write(ar.TotalFloors);
            bw.Write(ar.SubMapTiles);
            bw.Write(ar.BossCleared);
            bw.Write(ar.WardenSpawnedMask);
            bw.Write(ar.RecallMode);
            bw.Write(ar.EmergencyCount);
            bw.Write(ar.LootCount);
            bw.Write(ar.AlertScore);
            bw.Write(ar.CollapseTicksLeft);
            bw.Write(ar.RecallChannelTicks);
            bw.Write(ar.InstanceSeed);
            bw.Write(slotToIdx != null && ar.BossUnitSlot >= 0 && slotToIdx.TryGetValue(ar.BossUnitSlot, out int bIdx) ? bIdx : -1);
            bw.Write(slotToIdx != null && ar.CommanderUnitSlot >= 0 && slotToIdx.TryGetValue(ar.CommanderUnitSlot, out int cIdx) ? cIdx : -1);
            bw.Write(ar.EmergencyIdx[0]);
            bw.Write(ar.EmergencyIdx[1]);
            bw.Write(ar.RoomCount);
            bw.Write(ar.FloorElapsedSec);

            int lBase = a * DungeonCatalogs.MaxLootBagSlots;
            for (int l = 0; l < Math.Min(ar.LootCount, (byte)DungeonCatalogs.MaxLootBagSlots); l++)
            {
                ref readonly var lt = ref LootBags[lBase + l];
                bw.Write((byte)lt.Kind);
                bw.Write(lt.SubId);
                bw.Write(lt.Amount);
                bw.Write(lt.CatalogId);
            }

            int tBase = a * DungeonCatalogs.MaxTrapsPerArena;
            for (int t = 0; t < DungeonCatalogs.MaxTrapsPerArena; t++)
            {
                ref readonly var tr = ref Traps[tBase + t];
                bw.Write(tr.Active);
                if (tr.Active == 0) continue;
                bw.Write((byte)tr.Kind);
                bw.Write(tr.OwnerTeam);
                bw.Write(tr.RoomIndex);
                bw.Write(tr.Revealed);
                bw.Write(tr.TriggeredOrDisabled);
                bw.Write(tr.WorldX);
                bw.Write(tr.WorldY);
                bw.Write(tr.Hp);
                bw.Write(tr.MaxHp);
                bw.Write(tr.CycleTimerSec);
                bw.Write(tr.ActiveEffectSec);
                bw.Write(tr.InteractProgressSec);
            }

            byte bCount = SquadBackupCounts[a];
            bw.Write(bCount);
            int sBase = a * DungeonCatalogs.MaxSquadUnitsPerArena;
            for (int sb = 0; sb < Math.Min((int)bCount, DungeonCatalogs.MaxSquadUnitsPerArena); sb++)
            {
                ref readonly var bk = ref SquadBackups[sBase + sb];
                bw.Write(slotToIdx != null && bk.UnitSlot >= 0 && slotToIdx.TryGetValue(bk.UnitSlot, out int sbIdx) ? sbIdx : -1);
                bw.Write(bk.SavedX);
                bw.Write(bk.SavedY);
                bw.Write(bk.WasCommander);
            }

            int dim = Math.Clamp((int)ar.SubMapTiles, 0, DungeonCatalogs.MaxArenaGridDim);
            int gridBase = a * DungeonCatalogs.MaxArenaGridDim * DungeonCatalogs.MaxArenaGridDim;
            for (int y = 0; y < dim; y++)
                bw.Write(ArenaGrid, gridBase + y * DungeonCatalogs.MaxArenaGridDim, dim);
        }
    }

    public unsafe void ImportState(BinaryReader br, UnitHandle[]? spawnedHandles = null)
    {
        IsCoopMode = br.ReadBoolean();
        VaultPoiCount = Math.Clamp(br.ReadInt32(), 0, DungeonCatalogs.MaxVaultPois);
        for (int i = 0; i < VaultPoiCount; i++)
        {
            VaultPois[i] = new VaultPoiNode
            {
                VaultId = br.ReadUInt16(),
                TileX = br.ReadInt16(),
                TileY = br.ReadInt16(),
                Archetype = (VaultArchetypeId)br.ReadByte(),
                Tier = br.ReadByte(),
                BiomeId = br.ReadByte(),
                LockoutUntilTick = br.ReadUInt32(),
                FirstClearMask = br.ReadUInt32(),
                ClearCount = br.ReadUInt32()
            };
        }
        for (int t = 0; t < MaxTeams; t++) VaultKeys[t] = br.ReadByte();
        Array.Clear(LootBags);
        Array.Clear(Traps);
        Array.Clear(SquadBackups);
        Array.Clear(SquadBackupCounts);
        Array.Clear(ArenaGrid);
        for (int a = 0; a < DungeonCatalogs.MaxArenaSlots; a++)
        {
            byte act = br.ReadByte();
            Arenas[a] = default;
            Arenas[a].Active = act;
            if (act == 0) continue;
            ref var ar = ref Arenas[a];
            ar.OwnerTeamId = br.ReadByte();
            ar.VaultPoiId = br.ReadUInt16();
            ar.Archetype = (VaultArchetypeId)br.ReadByte();
            ar.Tier = br.ReadByte();
            ar.CurrentFloor = br.ReadByte();
            ar.TotalFloors = br.ReadByte();
            ar.SubMapTiles = br.ReadByte();
            ar.BossCleared = br.ReadByte();
            ar.WardenSpawnedMask = br.ReadByte();
            ar.RecallMode = br.ReadByte();
            ar.EmergencyCount = br.ReadByte();
            ar.LootCount = br.ReadByte();
            ar.AlertScore = br.ReadSingle();
            ar.CollapseTicksLeft = br.ReadUInt16();
            ar.RecallChannelTicks = br.ReadUInt16();
            ar.InstanceSeed = br.ReadUInt32();
            int bIdx = br.ReadInt32();
            int cIdx = br.ReadInt32();
            ar.BossUnitSlot = spawnedHandles != null && (uint)bIdx < (uint)spawnedHandles.Length && spawnedHandles[bIdx].IsValid ? spawnedHandles[bIdx].Index : bIdx;
            ar.CommanderUnitSlot = spawnedHandles != null && (uint)cIdx < (uint)spawnedHandles.Length && spawnedHandles[cIdx].IsValid ? spawnedHandles[cIdx].Index : cIdx;
            ar.EmergencyIdx[0] = br.ReadByte();
            ar.EmergencyIdx[1] = br.ReadByte();
            ar.RoomCount = br.ReadByte();
            ar.FloorElapsedSec = br.ReadSingle();

            int lBase = a * DungeonCatalogs.MaxLootBagSlots;
            for (int l = 0; l < Math.Min(ar.LootCount, (byte)DungeonCatalogs.MaxLootBagSlots); l++)
            {
                LootBags[lBase + l] = new VaultLootEntry
                {
                    Kind = (VaultLootKind)br.ReadByte(),
                    SubId = br.ReadByte(),
                    Amount = br.ReadUInt16(),
                    CatalogId = br.ReadUInt16()
                };
            }

            int tBase = a * DungeonCatalogs.MaxTrapsPerArena;
            for (int t = 0; t < DungeonCatalogs.MaxTrapsPerArena; t++)
            {
                byte tact = br.ReadByte();
                if (tact == 0) continue;
                Traps[tBase + t] = new VaultTrapProp
                {
                    Active = 1,
                    Kind = (VaultTrapKind)br.ReadByte(),
                    OwnerTeam = br.ReadByte(),
                    RoomIndex = br.ReadByte(),
                    Revealed = br.ReadByte(),
                    TriggeredOrDisabled = br.ReadByte(),
                    WorldX = br.ReadSingle(),
                    WorldY = br.ReadSingle(),
                    Hp = br.ReadSingle(),
                    MaxHp = br.ReadSingle(),
                    CycleTimerSec = br.ReadSingle(),
                    ActiveEffectSec = br.ReadSingle(),
                    InteractProgressSec = br.ReadSingle()
                };
            }

            byte bCount = br.ReadByte();
            SquadBackupCounts[a] = Math.Min(bCount, (byte)DungeonCatalogs.MaxSquadUnitsPerArena);
            int sBase = a * DungeonCatalogs.MaxSquadUnitsPerArena;
            for (int sb = 0; sb < Math.Min((int)bCount, DungeonCatalogs.MaxSquadUnitsPerArena); sb++)
            {
                int sbIdx = br.ReadInt32();
                UnitHandle sbh = spawnedHandles != null && (uint)sbIdx < (uint)spawnedHandles.Length ? spawnedHandles[sbIdx] : UnitHandle.Invalid;
                SquadBackups[sBase + sb] = new VaultUnitBackup
                {
                    UnitSlot = sbh.IsValid ? sbh.Index : -1,
                    UnitGen = sbh.IsValid ? sbh.Generation : 0u,
                    SavedX = br.ReadSingle(),
                    SavedY = br.ReadSingle(),
                    WasCommander = br.ReadByte()
                };
            }

            int dim = Math.Clamp((int)ar.SubMapTiles, 0, DungeonCatalogs.MaxArenaGridDim);
            int gridBase = a * DungeonCatalogs.MaxArenaGridDim * DungeonCatalogs.MaxArenaGridDim;
            for (int y = 0; y < dim; y++)
                _ = br.Read(ArenaGrid, gridBase + y * DungeonCatalogs.MaxArenaGridDim, dim);
        }
    }
}
