using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.Rendering.Rig;

namespace AetherCrown.Rendering;

public sealed partial class RwMegaAtlas
{
    public const int RigCharCols = 10;
    public const int RigCharRows = 5;
    public const int RigWeaponCols = 4;
    public const int RigWeaponRows = 4;
    public const int RigVehicleCols = 4;
    public const int RigVehicleRows = 5;
    public const int RigFxCols = 4;
    public const int RigFxRows = 4;
    public const int RigMonsterCols = 4;
    public const int RigMonsterRows = 4;
    public const int RigHiveCols = 4;
    public const int RigHiveRows = 4;

    private readonly int[] _rigVehicleCells = new int[RigVehicleCols * RigVehicleRows];
    private readonly int[] _rigFxCells = new int[RigFxCols * RigFxRows];
    private readonly int[] _rigMonsterCells = new int[RigMonsterCols * RigMonsterRows];
    private readonly int[] _rigHiveCells = new int[RigHiveCols * RigHiveRows];
    private readonly int[] _rigBeastDragonCells = new int[16];
    private readonly int[] _rigEmpireBldCells = new int[16];
    private readonly int[] _rigTitanCells = new int[16];
    private readonly int[] _rigNavalSkyCells = new int[16];
    private readonly int[] _rigWarForgeChassisCells = new int[16];
    private readonly int[] _rigWarForgeWeaponsCells = new int[16];
    private readonly int[] _rigMercScarsCells = new int[16];
    private readonly int[] _rigTradeMercIconsCells = new int[16];

    public bool HasModularRigParts { get; private set; }

    private void ClearModularRigAssets()
    {
        Array.Clear(_rigVehicleCells);
        Array.Clear(_rigFxCells);
        Array.Clear(_rigMonsterCells);
        Array.Clear(_rigHiveCells);
        Array.Clear(_rigBeastDragonCells);
        Array.Clear(_rigEmpireBldCells);
        Array.Clear(_rigTitanCells);
        Array.Clear(_rigNavalSkyCells);
        Array.Clear(_rigWarForgeChassisCells);
        Array.Clear(_rigWarForgeWeaponsCells);
        Array.Clear(_rigMercScarsCells);
        Array.Clear(_rigTradeMercIconsCells);
        HasModularRigParts = false;
    }

    private void PackModularRigParts(RwAssetVfs vfs)
    {
        DragonBonesCurveBank.LoadFromVfs(vfs);
        bool ok3 = PackGridSheet(vfs, "assets/rig_parts/vehicle_parts_atlas.png", RigVehicleCols, RigVehicleRows, _rigVehicleCells);
        bool ok4 = PackGridSheet(vfs, "assets/rig_parts/dynamic_fx_atlas.png", RigFxCols, RigFxRows, _rigFxCells);
        PackGridSheet(vfs, "assets/rig_parts/monster_parts_atlas.png", RigMonsterCols, RigMonsterRows, _rigMonsterCells);
        PackGridSheet(vfs, "assets/rig_parts/hive_parts_atlas.png", RigHiveCols, RigHiveRows, _rigHiveCells);
        PackGridSheet(vfs, "assets/rig_parts/beast_dragon_parts_atlas.png", 4, 4, _rigBeastDragonCells);
        PackGridSheet(vfs, "assets/settlements/empire_buildings_atlas.png", 4, 4, _rigEmpireBldCells);
        PackGridSheet(vfs, "assets/rig_parts/titan_parts_atlas.png", 4, 4, _rigTitanCells);
        PackGridSheet(vfs, "assets/rig_parts/naval_sky_parts_atlas.png", 4, 4, _rigNavalSkyCells);
        PackGridSheet(vfs, "assets/rig_parts/warforge_chassis_atlas.png", 4, 4, _rigWarForgeChassisCells);
        PackGridSheet(vfs, "assets/rig_parts/warforge_weapons_atlas.png", 4, 4, _rigWarForgeWeaponsCells);
        PackGridSheet(vfs, "assets/rig_parts/merc_scars_atlas.png", 4, 4, _rigMercScarsCells);
        PackGridSheet(vfs, "assets/ui/aether_crown/trade_merc_icons_atlas.png", 4, 4, _rigTradeMercIconsCells);
        HasModularRigParts = ok3 && ok4;
    }

    private bool PackGridSheet(RwAssetVfs vfs, string path, int cols, int rows, int[] outCells)
    {
        if (!vfs.Exists(path)) return false;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(path)) != Error.Ok) return false;
        if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);

        int cw = img.GetWidth() / cols;
        int ch = img.GetHeight() / rows;
        if (cw <= 0 || ch <= 0) return false;

        byte[] cellRgba = new byte[cw * ch * 4];
        byte[] sheetData = img.GetData();
        int sheetStride = img.GetWidth() * 4;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int srcX0 = c * cw;
                int srcY0 = r * ch;
                for (int y = 0; y < ch; y++)
                {
                    Buffer.BlockCopy(sheetData, (srcY0 + y) * sheetStride + srcX0 * 4, cellRgba, y * cw * 4, cw * 4);
                }
                if (_packer.TryPackSingleRgba(cellRgba, cw, ch, out int slot, out _, out _, out _))
                {
                    outCells[r * cols + c] = slot;
                }
            }
        }
        return true;
    }

    public int ResolveRigPartSlot(PartAtlasSheet sheet, int col, int row, out float cellScaleToAtlas)
    {
        cellScaleToAtlas = 1f;
        switch (sheet)
        {
            case PartAtlasSheet.VehicleParts:
            {
                int idx = Math.Clamp(row, 0, RigVehicleRows - 1) * RigVehicleCols + Math.Clamp(col, 0, RigVehicleCols - 1);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 48f; // 128 / 48
                return _rigVehicleCells[idx];
            }
            case PartAtlasSheet.DynamicFx:
            {
                int idx = Math.Clamp(row, 0, RigFxRows - 1) * RigFxCols + Math.Clamp(col, 0, RigFxCols - 1);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 32f; // 128 / 32 = 4.0f
                return _rigFxCells[idx];
            }
            case PartAtlasSheet.MonsterParts:
            {
                int idx = Math.Clamp(row, 0, RigMonsterRows - 1) * RigMonsterCols + Math.Clamp(col, 0, RigMonsterCols - 1);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 64f; // 128 / 64 = 2.0f
                return _rigMonsterCells[idx];
            }
            case PartAtlasSheet.HiveParts:
            {
                int idx = Math.Clamp(row, 0, RigHiveRows - 1) * RigHiveCols + Math.Clamp(col, 0, RigHiveCols - 1);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 64f; // 128 / 64 = 2.0f
                return _rigHiveCells[idx];
            }
            case PartAtlasSheet.BeastDragonParts:
            {
                int idx = Math.Clamp(row, 0, 3) * 4 + Math.Clamp(col, 0, 3);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 48f;
                return _rigBeastDragonCells[idx];
            }
            case PartAtlasSheet.EmpireBuildings:
            {
                int idx = Math.Clamp(row, 0, 3) * 4 + Math.Clamp(col, 0, 3);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 96f;
                return _rigEmpireBldCells[idx];
            }
            case PartAtlasSheet.TitanParts:
            {
                int idx = Math.Clamp(row, 0, 3) * 4 + Math.Clamp(col, 0, 3);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 96f;
                return _rigTitanCells[idx];
            }
            case PartAtlasSheet.NavalSkyParts:
            {
                int idx = Math.Clamp(row, 0, 3) * 4 + Math.Clamp(col, 0, 3);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 64f;
                return _rigNavalSkyCells[idx];
            }
            case PartAtlasSheet.WarForgeChassis:
            {
                int idx = Math.Clamp(row, 0, 3) * 4 + Math.Clamp(col, 0, 3);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 64f;
                return _rigWarForgeChassisCells[idx];
            }
            case PartAtlasSheet.WarForgeWeapons:
            {
                int idx = Math.Clamp(row, 0, 3) * 4 + Math.Clamp(col, 0, 3);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 32f;
                return _rigWarForgeWeaponsCells[idx];
            }
            case PartAtlasSheet.MercScars:
            {
                int idx = Math.Clamp(row, 0, 3) * 4 + Math.Clamp(col, 0, 3);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 24f;
                return _rigMercScarsCells[idx];
            }
            case PartAtlasSheet.TradeMercIcons:
            {
                int idx = Math.Clamp(row, 0, 3) * 4 + Math.Clamp(col, 0, 3);
                cellScaleToAtlas = RwMegaAtlasPacker.StandardCellSize / 32f;
                return _rigTradeMercIconsCells[idx];
            }
            default:
                return 0;
        }
    }

    private static byte ResolveModularRigKindPlusOne(Units.RwUnitDef def)
    {
        if (def.Core.WarForgeChassisId > 0)
            return (byte)(1 + (byte)RigArchetypeKind.WarForgeCustom);
        string name = def.Core.Name;
        if (string.IsNullOrEmpty(name)) return 0;

        RigArchetypeKind? kind = name.ToLowerInvariant() switch
        {
            "t1_raft" => RigArchetypeKind.VehicleRaft,
            "hum_frigate" => RigArchetypeKind.VehicleFrigate,
            "hum_solaris" => RigArchetypeKind.SkyGalleon,
            "bst_wolf" => RigArchetypeKind.BeastWolf,
            "bst_ox" => RigArchetypeKind.BeastOx,
            "bst_ibex" => RigArchetypeKind.BeastIbex,
            "bst_gator" => RigArchetypeKind.BeastGator,
            "bst_hawk" => RigArchetypeKind.BeastHawk,
            "bst_bear" => RigArchetypeKind.BeastBear,
            "bst_scorpion" => RigArchetypeKind.BeastScorpion,
            "bst_stag" => RigArchetypeKind.BeastStag,
            "drg_fire" => RigArchetypeKind.TamedDragonFire,
            "drg_frost" => RigArchetypeKind.TamedDragonFrost,
            "drg_verdant" => RigArchetypeKind.TamedDragonVerdant,
            "drg_storm" => RigArchetypeKind.TamedDragonStorm,
            "drg_void" => RigArchetypeKind.TamedDragonVoid,
            "myt_phoenix" => RigArchetypeKind.TamedPhoenix,
            "hum_catapult" => RigArchetypeKind.VehicleCatapult,
            "hum_steamwagon" => RigArchetypeKind.VehicleSteamWagon,
            "hum_mortar" => RigArchetypeKind.VehicleMortar,
            "hum_skyclipper" => RigArchetypeKind.VehicleSkyClipper,
            "titan_strider" => RigArchetypeKind.TitanStrider,
            "titan_rail" => RigArchetypeKind.TitanRail,
            "titan_sky" => RigArchetypeKind.TitanSky,
            "nav_landing_barge" => RigArchetypeKind.NavalLandingBarge,
            "nav_sonar_cutter" => RigArchetypeKind.NavalSonarCutter,
            "nav_mine_skiff" => RigArchetypeKind.NavalMineSkiff,
            "dwf_nautilus" => RigArchetypeKind.NavalSubmarine,
            "sky_scout_balloon" => RigArchetypeKind.SkyScoutBalloon,
            "hum_sky_galleon" => RigArchetypeKind.SkyGalleon,
            "orc_sky_krak" => RigArchetypeKind.OrcSkyKrak,
            "elf_wind_frigate" => RigArchetypeKind.ElfWindFrigate,
            "nav_dread_monitor" => RigArchetypeKind.NavalDreadMonitor,
            "sky_carrier_ark" => RigArchetypeKind.SkyCarrierArk,
            "cor_moon_brig" => RigArchetypeKind.CorsairMoonBrig,
            "cor_cloud_phantom" => RigArchetypeKind.CorsairCloudPhantom,
            "bld_command_citadel" => RigArchetypeKind.BuildingCommandCitadel,
            "bld_barracks" => RigArchetypeKind.BuildingBarracks,
            "bld_foundry" => RigArchetypeKind.BuildingFoundry,
            "bld_aether_sanctum" => RigArchetypeKind.BuildingAetherSanctum,
            "bld_watchtower" => RigArchetypeKind.BuildingWatchtower,
            "bld_sky_spear" => RigArchetypeKind.BuildingSkySpear,
            "bld_inferno_tower" => RigArchetypeKind.BuildingInferno,
            "bld_extractor" => RigArchetypeKind.BuildingExtractor,
            "aby_imp" => RigArchetypeKind.MonsterImp,
            "aby_stalker" => RigArchetypeKind.MonsterStalker,
            "aby_spitter" => RigArchetypeKind.MonsterSpitter,
            "aby_drake" => RigArchetypeKind.MonsterDrake,
            "aby_knight" => RigArchetypeKind.MonsterKnight,
            "aby_crag" => RigArchetypeKind.MonsterCrag,
            "aby_wyrm" => RigArchetypeKind.MonsterWyrm,
            "boss_ignis_vex" => RigArchetypeKind.BossIgnisVex,
            "boss_glacirath" => RigArchetypeKind.BossGlacirath,
            "boss_mycelia_kor" => RigArchetypeKind.BossMyceliaKor,
            "boss_thalassor" => RigArchetypeKind.BossThalassor,
            "boss_krag_thul" => RigArchetypeKind.BossKragThul,
            "aby_sovereign" => RigArchetypeKind.BossVaelNyx,
            "boss_sol_aurex" => RigArchetypeKind.BossSolAurex,
            "hive_pack" => RigArchetypeKind.HivePack,
            "hive_warren" => RigArchetypeKind.HiveWarren,
            "hive_mycelium" => RigArchetypeKind.HiveMycelium,
            "hive_lair" => RigArchetypeKind.HiveLair,
            "hive_rift" => RigArchetypeKind.HiveRift,
            "obj_lava_chimney" or "obj_frost_prism" or "obj_spore_cocoon" or "obj_storm_pylon" or "obj_stone_crystal" or "obj_void_pylon" or "obj_phoenix_egg" => RigArchetypeKind.ArenaObjectivePillar,
            _ => def.Core.IsBuilding ? RigArchetypeKind.BuildingSettlementHall : null
        };
        return kind.HasValue ? (byte)(1 + (byte)kind.Value) : (byte)0;
    }
}
