using System;
using System.IO;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Terraforming;

public enum CataclysmKind : byte
{
    None = 0,
    CAT_01_TectonicFissure = 1,
    CAT_02_ElderDragonAshfall = 2,
    CAT_03_VoidAcidSquall = 3,
    CAT_04_GlacialMeltSurge = 4,
    CAT_05_GeomagneticSurge = 5,
    CAT_06_CinderMeteorShower = 6
}

public enum CataclysmPhase : byte
{
    Inactive = 0,
    Warning = 1,
    Active = 2
}

public enum TerraformKind : byte
{
    None = 0,
    TER_01_CausewayMat = 1,
    TER_02_ThermalBrazier = 2,
    TER_03_PontoonBridge = 3,
    TER_04_FloodLevee = 4,
    TER_05_StoneArchBridge = 5,
    TER_06_StormbreakShelter = 6,
    TER_07_IcebreakerPylon = 7,
    TER_08_HeatedGlasshouse = 8,
    TER_09_HydroAetherDam = 9,
    TER_10_DwarfTunnel = 10,
    TER_11_SmokescreenVent = 11,
    TER_12_GeoEngineSpire = 12
}

public enum GeoEngineMode : byte
{
    InstantThaw = 0,
    RainExtinguish = 1,
    EmpTempest = 2,
    WarmthDome = 3
}

[Flags]
public enum SeasonHazardMask : byte
{
    None = 0,
    BrittleIce = 1 << 0,
    FloodRisk = 1 << 1,
    CataclysmTelegraph = 1 << 2,
    WinterFreezeNoBrazier = 1 << 3
}

public enum PendingTerraDispatchKind : byte
{
    None = 0,
    CataclysmWarn = 1,     // DSP_28
    WinterRationWarn = 2,  // DSP_29
    BrittleIceCrack = 3,   // DSP_30
    DamFloodWarn = 4       // DSP_31
}

public struct PendingTerraDispatch
{
    public PendingTerraDispatchKind Kind;
    public byte TeamId;
    public short TargetId;
    public byte ExtraArg;
    public float WorldX;
    public float WorldY;
}

public readonly record struct CataclysmSpec(
    CataclysmKind Kind,
    string Code,
    string Name,
    ushort WarnSec,
    ushort DurationSec,
    byte RadiusTiles);

public readonly record struct TerraformSpec(
    TerraformKind Kind,
    string Code,
    string Name,
    byte MinEra,
    ushort AlloyCost,
    ushort FuelCost,
    ushort CrownsCost,
    float BuildSec,
    float MaxHp,
    byte RadiusTiles);

public struct ActiveCataclysmState
{
    public byte Active;
    public CataclysmKind Kind;
    public CataclysmPhase Phase;
    public ushort SectorId;
    public short TileX;
    public short TileY;
    public ushort WarnTicksLeft;
    public ushort ActiveTicksLeft;
    public ushort SubTimerTicks;
    public byte RadiusTiles;
}

public struct CataclysmRewardNode
{
    public byte Active;
    public CataclysmKind SourceKind;
    public short TileX;
    public short TileY;
    public float WorldX;
    public float WorldY;
    public ushort AlloyAmount;
    public ushort FuelAmount;
    public ushort ShardsAmount;
    public ushort ExpiryTicksLeft;
}

public struct TerraformStructure
{
    public byte Active;
    public byte Ruined;
    public TerraformKind Kind;
    public byte TeamId;
    public short TileX;
    public short TileY;
    public short ExitTileX;
    public short ExitTileY;
    public float WorldX;
    public float WorldY;
    public float Hp;
    public float MaxHp;
    public byte WaterLevel;         // 0..100 for Dam
    public ushort CooldownTicks;
    public ushort ActiveTicksLeft;
    public ushort FuseTicksLeft;    // 4s dam horn (120t) / 3s bridge blow (90t)
    public byte PendingActionKind;  // 1=DamSluice, 2=BlowBridge, 3=GeoMode
    public byte ActiveMode;
    public byte TunnelSupplyUsedMin;
    public ushort TunnelResetTicks;
    public sbyte RiverDirX;
    public sbyte RiverDirY;
}

public struct FloodWavefrontCell
{
    public byte Active;
    public byte SourceTeamId;
    public short TileX;
    public short TileY;
    public sbyte DirX;
    public sbyte DirY;
    public byte StepsLeft;
    public ushort AgeTicks;
    public byte StepAccumTicks;
}

/// <summary>
/// Compact RLE Delta-Mask codec for TerrainGrid + TerrainDynamicGrid mutations (Watchlist #3).
/// Stores only contiguous runs of modified tiles so 4096x4096 open-world saves stay &lt; 2 MB.
/// </summary>
public static class TerrainDeltaMaskCodec
{
    public static int WriteRleDelta(
        BinaryWriter bw,
        RwTmxMap map,
        byte[]? baselineDynamic,
        TileTerrainFlags[]? baselineTerrain)
    {
        int total = Math.Min(map.Width * map.Height, map.TerrainDynamicGrid.Length);
        bw.Write(total);
        if (total == 0)
        {
            bw.Write(0);
            return 0;
        }

        int runCount = CountRleRuns(total, map, baselineDynamic, baselineTerrain);
        bw.Write(runCount);

        int i = 0;
        while (i < total)
        {
            byte dyn = map.TerrainDynamicGrid[i];
            TileTerrainFlags tf = map.TerrainGrid[i];
            byte baseDyn = baselineDynamic != null && i < baselineDynamic.Length ? baselineDynamic[i] : (byte)0;
            TileTerrainFlags baseTf = baselineTerrain != null && i < baselineTerrain.Length ? baselineTerrain[i] : tf;

            if (dyn == baseDyn && tf == baseTf)
            {
                i++;
                continue;
            }

            int start = i;
            ushort runLen = 1;
            i++;
            while (i < total && runLen < ushort.MaxValue)
            {
                byte nd = map.TerrainDynamicGrid[i];
                TileTerrainFlags ntf = map.TerrainGrid[i];
                byte nbd = baselineDynamic != null && i < baselineDynamic.Length ? baselineDynamic[i] : (byte)0;
                TileTerrainFlags nbtf = baselineTerrain != null && i < baselineTerrain.Length ? baselineTerrain[i] : ntf;
                if (nd != dyn || ntf != tf || (nd == nbd && ntf == nbtf))
                    break;
                runLen++;
                i++;
            }

            bw.Write(start);
            bw.Write(runLen);
            bw.Write(dyn);
            bw.Write((ushort)tf);
        }

        return runCount;
    }

    private static int CountRleRuns(
        int total,
        RwTmxMap map,
        byte[]? baselineDynamic,
        TileTerrainFlags[]? baselineTerrain)
    {
        int runCount = 0;
        int i = 0;
        while (i < total)
        {
            byte dyn = map.TerrainDynamicGrid[i];
            TileTerrainFlags tf = map.TerrainGrid[i];
            byte baseDyn = baselineDynamic != null && i < baselineDynamic.Length ? baselineDynamic[i] : (byte)0;
            TileTerrainFlags baseTf = baselineTerrain != null && i < baselineTerrain.Length ? baselineTerrain[i] : tf;
            if (dyn == baseDyn && tf == baseTf) { i++; continue; }

            ushort runLen = 1;
            i++;
            while (i < total && runLen < ushort.MaxValue)
            {
                byte nd = map.TerrainDynamicGrid[i];
                TileTerrainFlags ntf = map.TerrainGrid[i];
                byte nbd = baselineDynamic != null && i < baselineDynamic.Length ? baselineDynamic[i] : (byte)0;
                TileTerrainFlags nbtf = baselineTerrain != null && i < baselineTerrain.Length ? baselineTerrain[i] : ntf;
                if (nd != dyn || ntf != tf || (nd == nbd && ntf == nbtf)) break;
                runLen++;
                i++;
            }
            runCount++;
        }
        return runCount;
    }

    public static int ReadAndApplyRleDelta(BinaryReader br, RwTmxMap map, SimWorld? world = null)
    {
        int savedTotal = br.ReadInt32();
        int runCount = br.ReadInt32();
        int mapTotal = Math.Min(map.Width * map.Height, map.TerrainDynamicGrid.Length);
        int w = map.Width;
        for (int r = 0; r < runCount; r++)
        {
            int start = br.ReadInt32();
            ushort len = br.ReadUInt16();
            byte dyn = br.ReadByte();
            var tf = (TileTerrainFlags)br.ReadUInt16();
            if (savedTotal <= 0 || mapTotal <= 0) continue;

            int end = Math.Min(mapTotal, start + len);
            for (int idx = Math.Max(0, start); idx < end; idx++)
            {
                byte oldDyn = map.TerrainDynamicGrid[idx];
                map.TerrainDynamicGrid[idx] = dyn;
                if (idx < map.TerrainGrid.Length)
                {
                    TileTerrainFlags oldTf = map.TerrainGrid[idx];
                    map.TerrainGrid[idx] = tf;
                    if (oldTf != tf && world != null && idx < map.PassabilityGrid.Length)
                    {
                        if ((oldTf & TileTerrainFlags.WaterBridge) != 0 && (tf & TileTerrainFlags.WaterBridge) == 0 &&
                            map.TileVariantGrid.Length > idx)
                            map.TileVariantGrid[idx] &= unchecked((byte)~OpenWorldGenerator.VariantBridgeFlag);
                        byte mask = OpenWorldGenerator.ComputePassabilityMask(tf);
                        map.PassabilityGrid[idx] = mask;
                        world.Pathing.RefreshTilePassabilityFromMask(idx % w, idx / w, mask);
                    }
                }
                if (oldDyn != dyn && world != null)
                {
                    TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(dyn);
                    if (surf == TileSurfaceState.FissureHazard)
                        world.Pathing.GetLayer(MovementType.Land).SetBuildingRect(idx % w, idx / w, 1, 1, blocked: true);
                    else if ((surf is TileSurfaceState.Frozen or TileSurfaceState.CrackedIce) &&
                        (tf & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0)
                    {
                        world.Pathing.GetLayer(MovementType.Land).SetBuildingRect(idx % w, idx / w, 1, 1, blocked: false);
                        world.Pathing.GetLayer(MovementType.Hover).SetBuildingRect(idx % w, idx / w, 1, 1, blocked: false);
                    }
                }
            }
        }
        if (runCount > 0) map.HasRuntimeTerrainEdits = true;
        return runCount;
    }
}
