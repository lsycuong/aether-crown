using System;
using System.Collections.Generic;

namespace AetherCrown.RealmData;

public sealed partial class RealmMasterCatalog
{
    public MapIndexEntry[] AllMapIndexEntries { get; private set; } = Array.Empty<MapIndexEntry>();
    public MapIndexEntry?[] MapIndexById { get; private set; } = Array.Empty<MapIndexEntry?>();

    public TileInfo[] AllTilesets { get; private set; } = Array.Empty<TileInfo>();
    public TileInfo?[] TilesetsById { get; private set; } = Array.Empty<TileInfo?>();

    public BackgroundAssetDef[] AllBackgrounds { get; private set; } = Array.Empty<BackgroundAssetDef>();

    /// <summary>O(1) flat lookup: <c>PropsById[propId]</c>.</summary>
    public MapObjectProp[] AllProps { get; private set; } = Array.Empty<MapObjectProp>();
    public MapObjectProp?[] PropsById { get; private set; } = Array.Empty<MapObjectProp?>();

    public WeatherEffect[] AllWeatherPresets { get; private set; } = Array.Empty<WeatherEffect>();
    public WeatherEffect?[] WeatherPresetsByTypeId { get; private set; } = Array.Empty<WeatherEffect?>();
    public AmbientConfig AmbientConfig { get; private set; } = null!;

    /// <summary>O(1) flat lookup: <c>MonstersById[monsterId]</c>.</summary>
    public MonsterTemplate[] AllMonsters { get; private set; } = Array.Empty<MonsterTemplate>();
    public MonsterTemplate?[] MonstersById { get; private set; } = Array.Empty<MonsterTemplate?>();
    public int[] BossMonsterIds { get; private set; } = Array.Empty<int>();
    public MonsterAttachedEffect[] AllMonsterEffects { get; private set; } = Array.Empty<MonsterAttachedEffect>();
    public MonsterAttachedEffect?[] MonsterEffectsById { get; private set; } = Array.Empty<MonsterAttachedEffect?>();

    /// <summary>O(1) flat lookup: <c>GetNpc(npcId)</c> uses <c>NpcsByOffsetId[npcId - NpcMinId]</c> (world NPC IDs are negative).</summary>
    public NpcTemplate[] AllNpcs { get; private set; } = Array.Empty<NpcTemplate>();
    public NpcTemplate?[] NpcsByOffsetId { get; private set; } = Array.Empty<NpcTemplate?>();
    public int NpcMinId { get; private set; }

    private void LoadWorldDomain(RealmVfsBridge bridge)
    {
        List<MapIndexEntry> mapsIndex = bridge.ReadWorldJson<List<MapIndexEntry>>("maps/maps_index.json");
        Dictionary<string, TileInfo> tilesetsDict = bridge.ReadWorldJson<Dictionary<string, TileInfo>>("maps/tiles/tilesets.json");
        List<BackgroundAssetDef> backgrounds = bridge.ReadWorldJson<List<BackgroundAssetDef>>("maps/bg/backgrounds.json");
        List<MapObjectProp> tableItems = bridge.ReadWorldJson<List<MapObjectProp>>("objects/table_item.json");
        List<WeatherEffect> weatherPresets = bridge.ReadWorldJson<List<WeatherEffect>>("ambient/weather_presets.json");
        AmbientConfig = bridge.ReadWorldJson<AmbientConfig>("ambient/ambient.json");
        List<MonsterTemplate> monsters = bridge.ReadWorldJson<List<MonsterTemplate>>("monsters/monsters.json");
        List<MonsterAttachedEffect> monsterEffects = bridge.ReadWorldJson<List<MonsterAttachedEffect>>("monsters/monster_effects.json");
        List<NpcTemplate> npcs = bridge.ReadWorldJson<List<NpcTemplate>>("npcs/npcs.json");

        // 1. Maps index flat lookup
        AllMapIndexEntries = mapsIndex.ToArray();
        int maxMapId = 0;
        for (int i = 0; i < AllMapIndexEntries.Length; i++)
            if (AllMapIndexEntries[i].Id > maxMapId) maxMapId = AllMapIndexEntries[i].Id;
        MapIndexById = new MapIndexEntry?[maxMapId + 1];
        for (int i = 0; i < AllMapIndexEntries.Length; i++)
            if (AllMapIndexEntries[i].Id >= 0)
                MapIndexById[AllMapIndexEntries[i].Id] = AllMapIndexEntries[i];

        // 2. Tilesets flat lookup
        int maxTsId = 0;
        var tsList = new List<TileInfo>(tilesetsDict.Count);
        foreach (TileInfo ti in tilesetsDict.Values)
        {
            tsList.Add(ti);
            if (ti.TilesetId > maxTsId) maxTsId = ti.TilesetId;
        }
        tsList.Sort(static (a, b) => a.TilesetId.CompareTo(b.TilesetId));
        AllTilesets = tsList.ToArray();
        TilesetsById = new TileInfo?[maxTsId + 1];
        for (int i = 0; i < AllTilesets.Length; i++)
            if (AllTilesets[i].TilesetId >= 0)
                TilesetsById[AllTilesets[i].TilesetId] = AllTilesets[i];

        // 3. Backgrounds
        AllBackgrounds = backgrounds.ToArray();

        // 4. Props (table_item.json) flat lookup
        AllProps = tableItems.ToArray();
        int maxPropId = 0;
        for (int i = 0; i < AllProps.Length; i++)
            if (AllProps[i].Id > maxPropId) maxPropId = AllProps[i].Id;
        PropsById = new MapObjectProp?[maxPropId + 1];
        for (int i = 0; i < AllProps.Length; i++)
            if (AllProps[i].Id >= 0)
                PropsById[AllProps[i].Id] = AllProps[i];

        // 5. Weather presets flat lookup
        AllWeatherPresets = weatherPresets.ToArray();
        int maxWeatherId = 0;
        for (int i = 0; i < AllWeatherPresets.Length; i++)
            if (AllWeatherPresets[i].TypeId > maxWeatherId) maxWeatherId = AllWeatherPresets[i].TypeId;
        WeatherPresetsByTypeId = new WeatherEffect?[maxWeatherId + 1];
        for (int i = 0; i < AllWeatherPresets.Length; i++)
            if (AllWeatherPresets[i].TypeId >= 0)
                WeatherPresetsByTypeId[AllWeatherPresets[i].TypeId] = AllWeatherPresets[i];

        // 6. Monsters flat lookup + boss index array
        AllMonsters = monsters.ToArray();
        int maxMobId = 0;
        var bossIds = new List<int>(40);
        for (int i = 0; i < AllMonsters.Length; i++)
        {
            MonsterTemplate m = AllMonsters[i];
            if (m.Id > maxMobId) maxMobId = m.Id;
            if (m.IsBoss) bossIds.Add(m.Id);
        }
        MonstersById = new MonsterTemplate?[maxMobId + 1];
        for (int i = 0; i < AllMonsters.Length; i++)
            if (AllMonsters[i].Id >= 0)
                MonstersById[AllMonsters[i].Id] = AllMonsters[i];
        BossMonsterIds = bossIds.ToArray();

        // 7. Monster attached effects flat lookup
        AllMonsterEffects = monsterEffects.ToArray();
        int maxMeId = 0;
        for (int i = 0; i < AllMonsterEffects.Length; i++)
            if (AllMonsterEffects[i].EffectId > maxMeId) maxMeId = AllMonsterEffects[i].EffectId;
        MonsterEffectsById = new MonsterAttachedEffect?[maxMeId + 1];
        for (int i = 0; i < AllMonsterEffects.Length; i++)
            if (AllMonsterEffects[i].EffectId >= 0)
                MonsterEffectsById[AllMonsterEffects[i].EffectId] = AllMonsterEffects[i];

        // 8. NPCs flat lookup (supports negative world NPC IDs via NpcMinId offset)
        AllNpcs = npcs.ToArray();
        if (AllNpcs.Length > 0)
        {
            int minId = int.MaxValue;
            int maxId = int.MinValue;
            for (int i = 0; i < AllNpcs.Length; i++)
            {
                int id = AllNpcs[i].Id;
                if (id < minId) minId = id;
                if (id > maxId) maxId = id;
            }
            NpcMinId = minId;
            NpcsByOffsetId = new NpcTemplate?[maxId - minId + 1];
            for (int i = 0; i < AllNpcs.Length; i++)
                NpcsByOffsetId[AllNpcs[i].Id - minId] = AllNpcs[i];
        }
    }

    public MapIndexEntry? GetMapIndex(int mapId)
        => (uint)mapId < (uint)MapIndexById.Length ? MapIndexById[mapId] : null;

    public TileInfo? GetTileset(int tilesetId)
        => (uint)tilesetId < (uint)TilesetsById.Length ? TilesetsById[tilesetId] : null;

    public MapObjectProp? GetProp(int propId)
        => (uint)propId < (uint)PropsById.Length ? PropsById[propId] : null;

    public WeatherEffect? GetWeatherPreset(int typeId)
        => (uint)typeId < (uint)WeatherPresetsByTypeId.Length ? WeatherPresetsByTypeId[typeId] : null;

    public MonsterTemplate? GetMonster(int monsterId)
        => (uint)monsterId < (uint)MonstersById.Length ? MonstersById[monsterId] : null;

    public MonsterAttachedEffect? GetMonsterEffect(int effectId)
        => (uint)effectId < (uint)MonsterEffectsById.Length ? MonsterEffectsById[effectId] : null;

    public NpcTemplate? GetNpc(int npcId)
    {
        int idx = npcId - NpcMinId;
        return (uint)idx < (uint)NpcsByOffsetId.Length ? NpcsByOffsetId[idx] : null;
    }

    /// <summary>Loads an individual world map JSON (<c>maps/map_{mapId}.json</c>) via VFS (used by map generator at match setup).</summary>
    public WorldMapData LoadMapData(int mapId)
        => Bridge.ReadWorldJson<WorldMapData>($"maps/map_{mapId}.json");
}
