using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.Net;

public static partial class AcSaveGame
{
    private static void ExportRealmWorldV15(
        BinaryWriter bw,
        SimWorld world,
        List<int> savedUnitSlots,
        Dictionary<int, int> unitSlotToIdx)
    {
        // Build monster slot -> dense index map before serializing cross-references
        var monsters = world.WorldEcology.Monsters;
        var monsterSlotToIdx = new Dictionary<int, int>(monsters.ActiveCount);
        for (int i = 0; i < monsters.ActiveCount; i++)
            monsterSlotToIdx[monsters.ActiveSlots[i]] = i;

        // 1. ContinentWorld metadata, weather & ZoneTilesetIdGrid (+ edited ground delta if needed)
        RwTmxMap? map = world.CurrentMap;
        bool isContinent = map != null && map.IsContinentWorld;
        bw.Write(isContinent);
        if (map != null)
        {
            bw.Write(map.DefaultWeatherTypeId);
            bw.Write(map.HasRuntimeTerrainEdits);
            bw.Write(map.WorldZones.Count);
            for (int i = 0; i < map.WorldZones.Count; i++)
                bw.Write(map.WorldZones[i].WeatherTypeId);

            if (isContinent)
            {
                WriteRleBytes(bw, map.ZoneTilesetIdGrid);
                bool writeEditedGrids = map.HasRuntimeTerrainEdits || !map.IsProcedural;
                bw.Write(writeEditedGrids);
                if (writeEditedGrids)
                {
                    WriteRleUShorts(bw, map.WorldGroundTileGrid);
                    WriteRleBytes(bw, map.TileVariantGrid);
                }
            }
        }
        else
        {
            bw.Write(0);
            bw.Write(false);
            bw.Write(0);
        }

        // 2. Citizen ActorProfileData, spawn serial + monster hunt-target remapping (HuntTargetKind == 3)
        bw.Write(world.Colony.CitizenSpawnSerial);
        bw.Write(world.Colony.LastWorldTick);
        bw.Write(world.Colony.StepTick);
        int citCount = Math.Clamp(world.Colony.VisualCitizenCount, 0, ColonySimulationSystem.MaxVisualCitizens);
        bw.Write(citCount);
        for (int i = 0; i < citCount; i++)
        {
            ref readonly VisualCitizenSlot c = ref world.Colony.Citizens[i];
            bw.Write(c.Alive);
            if (c.Alive != 0)
                WriteActorProfile(bw, in c.Profile);
            ref readonly ActorMotionState cm = ref world.Colony.Motions.CitizenMotions[i];
            short mappedMonsterTarget = cm.HuntTargetKind == 3 && cm.HuntTargetSlot >= 0 && monsterSlotToIdx.TryGetValue(cm.HuntTargetSlot, out int ms)
                ? (short)ms
                : (short)-1;
            bw.Write(cm.HuntTargetKind == 3);
            bw.Write(mappedMonsterTarget);
        }

        bw.Write(savedUnitSlots.Count);
        for (int i = 0; i < savedUnitSlots.Count; i++)
        {
            ref readonly ActorMotionState um = ref world.ActorMotions.UnitMotions[savedUnitSlots[i]];
            short mappedMonsterTarget = um.HuntTargetKind == 3 && um.HuntTargetSlot >= 0 && monsterSlotToIdx.TryGetValue(um.HuntTargetSlot, out int ms)
                ? (short)ms
                : (short)-1;
            bw.Write(um.HuntTargetKind == 3);
            bw.Write(mappedMonsterTarget);
        }

        // 3. Full WorldEcology (Monsters + NPCs runtime FSM, timers, knockup Physics, Gen, ActorRefs)
        world.WorldEcology.ExportV15Details(bw, world, unitSlotToIdx, monsterSlotToIdx);

        // 4. ActorSkillCombatSystem + ActorBuffCooldownStore + RealmProjectilePool + RealmVfxAndPopupStore
        ActorSkillCombatSystem? skillCombat = world.SkillCombatOrNull;
        bw.Write(skillCombat != null);
        skillCombat?.ExportV15(bw, world, savedUnitSlots, unitSlotToIdx, monsterSlotToIdx);
    }

    private static void ImportRealmWorldV15(
        BinaryReader br,
        SimWorld world,
        UnitHandle[] spawnedHandles,
        List<int> spawnedMonsterSlots,
        List<int> spawnedNpcSlots,
        int version = FormatVersion)
    {
        int[] mSlots = spawnedMonsterSlots.ToArray();
        int[] nSlots = spawnedNpcSlots.ToArray();

        // 1. ContinentWorld metadata, weather & ZoneTilesetIdGrid
        bool isContinent = br.ReadBoolean();
        int defWeather = br.ReadInt32();
        bool hasTerrainEdits = br.ReadBoolean();
        int zoneCount = br.ReadInt32();
        RwTmxMap? map = world.CurrentMap;
        if (map != null)
        {
            map.DefaultWeatherTypeId = defWeather;
            map.HasRuntimeTerrainEdits |= hasTerrainEdits;
        }
        for (int i = 0; i < zoneCount; i++)
        {
            int zWeather = br.ReadInt32();
            if (map != null && i < map.WorldZones.Count)
                map.WorldZones[i].WeatherTypeId = zWeather;
        }
        if (isContinent)
        {
            ReadRleBytes(br, map?.ZoneTilesetIdGrid ?? Array.Empty<byte>());
            bool readEditedGrids = br.ReadBoolean();
            if (readEditedGrids)
            {
                ReadRleUShorts(br, map?.WorldGroundTileGrid ?? Array.Empty<ushort>());
                ReadRleBytes(br, map?.TileVariantGrid ?? Array.Empty<byte>());
            }
        }

        // 2. Citizen ActorProfileData, spawn serial + monster hunt targets
        world.Colony.CitizenSpawnSerial = br.ReadInt32();
        world.Colony.LastWorldTick = br.ReadInt64();
        world.Colony.StepTick = br.ReadInt64();
        int citCount = br.ReadInt32();
        for (int i = 0; i < citCount; i++)
        {
            byte alive = br.ReadByte();
            ActorProfileData prof = alive != 0 ? ReadActorProfile(br, version) : default;
            bool isMonsterHunt = br.ReadBoolean();
            short rawMonsterIdx = br.ReadInt16();

            if ((uint)i < (uint)ColonySimulationSystem.MaxVisualCitizens)
            {
                if (alive != 0)
                    world.Colony.Citizens[i].Profile = prof;
                if (isMonsterHunt)
                {
                    ref ActorMotionState cm = ref world.Colony.Motions.CitizenMotions[i];
                    cm.HuntTargetSlot = (uint)rawMonsterIdx < (uint)mSlots.Length && mSlots[rawMonsterIdx] >= 0
                        ? (short)mSlots[rawMonsterIdx]
                        : (short)-1;
                    if (cm.HuntTargetSlot < 0) cm.HuntTargetKind = 0;
                }
            }
        }

        int unitCount = br.ReadInt32();
        for (int i = 0; i < unitCount; i++)
        {
            bool isMonsterHunt = br.ReadBoolean();
            short rawMonsterIdx = br.ReadInt16();
            if (isMonsterHunt && (uint)i < (uint)spawnedHandles.Length && spawnedHandles[i].IsValid)
            {
                ref ActorMotionState um = ref world.ActorMotions.UnitMotions[spawnedHandles[i].Index];
                um.HuntTargetSlot = (uint)rawMonsterIdx < (uint)mSlots.Length && mSlots[rawMonsterIdx] >= 0
                    ? (short)mSlots[rawMonsterIdx]
                    : (short)-1;
                if (um.HuntTargetSlot < 0) um.HuntTargetKind = 0;
            }
        }

        // 3. Full WorldEcology details
        world.WorldEcology.ImportV15Details(br, world, spawnedHandles, mSlots, nSlots);

        // 4. ActorSkillCombatSystem
        bool hasSkillCombat = br.ReadBoolean();
        if (hasSkillCombat)
            world.SkillCombat.ImportV15(br, world, spawnedHandles, mSlots);
        else
            world.SkillCombatOrNull?.Reset(world.MatchSeed);
    }

    private static void WriteRleBytes(BinaryWriter bw, byte[] data)
    {
        int len = data?.Length ?? 0;
        bw.Write(len);
        if (len == 0) return;

        int runStart = 0;
        while (runStart < len)
        {
            byte val = data![runStart];
            int count = 1;
            while (runStart + count < len && count < ushort.MaxValue && data[runStart + count] == val)
                count++;
            bw.Write((ushort)count);
            bw.Write(val);
            runStart += count;
        }
    }

    private static void ReadRleBytes(BinaryReader br, byte[] dest)
    {
        int len = br.ReadInt32();
        int idx = 0;
        while (idx < len)
        {
            ushort count = br.ReadUInt16();
            byte val = br.ReadByte();
            int end = Math.Min(len, idx + count);
            if (idx < dest.Length)
            {
                int copyEnd = Math.Min(dest.Length, end);
                for (int k = idx; k < copyEnd; k++) dest[k] = val;
            }
            idx = end;
        }
    }

    private static void WriteRleUShorts(BinaryWriter bw, ushort[] data)
    {
        int len = data?.Length ?? 0;
        bw.Write(len);
        if (len == 0) return;

        int runStart = 0;
        while (runStart < len)
        {
            ushort val = data![runStart];
            int count = 1;
            while (runStart + count < len && count < ushort.MaxValue && data[runStart + count] == val)
                count++;
            bw.Write((ushort)count);
            bw.Write(val);
            runStart += count;
        }
    }

    private static void ReadRleUShorts(BinaryReader br, ushort[] dest)
    {
        int len = br.ReadInt32();
        int idx = 0;
        while (idx < len)
        {
            ushort count = br.ReadUInt16();
            ushort val = br.ReadUInt16();
            int end = Math.Min(len, idx + count);
            if (idx < dest.Length)
            {
                int copyEnd = Math.Min(dest.Length, end);
                for (int k = idx; k < copyEnd; k++) dest[k] = val;
            }
            idx = end;
        }
    }
}
