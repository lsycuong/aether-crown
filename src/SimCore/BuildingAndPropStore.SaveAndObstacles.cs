using System.IO;
using AetherCrown.Map;

namespace AetherCrown.SimCore;

public sealed partial class BuildingAndPropStore
{
    public void SyncAllPropObstacles(SimWorld world)
    {
        if (world.CurrentMap == null) return;
        RwTmxMap map = world.CurrentMap;
        for (int i = 0; i < ActiveCount; i++)
        {
            int s = ActiveIndices[i];
            if (!IsPropBlocking(s)) continue;
            int tx = TileX[s], ty = TileY[s];
            if (!map.InBounds(tx, ty)) continue;
            TileTerrainFlags propFlag = Kind[s] switch
            {
                PropKind.Tree or PropKind.MushroomTree => TileTerrainFlags.Tree,
                PropKind.Rock => TileTerrainFlags.LargeRock,
                _ => TileTerrainFlags.None
            };
            if (propFlag == TileTerrainFlags.None) continue;
            int idx = ty * map.Width + tx;
            if ((map.TerrainGrid[idx] & propFlag) != 0) continue;
            bool prevEditFlag = map.HasRuntimeTerrainEdits;
            SetTileObstacleState(world, tx, ty, Kind[s], blocked: true);
            map.HasRuntimeTerrainEdits = prevEditFlag;
        }
    }

    private static void SetTileObstacleState(SimWorld world, int tx, int ty, PropKind kind, bool blocked)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null || !map.InBounds(tx, ty)) return;
        int idx = ty * map.Width + tx;

        TileTerrainFlags propFlag = kind switch
        {
            PropKind.Tree or PropKind.MushroomTree => TileTerrainFlags.Tree,
            PropKind.Rock => TileTerrainFlags.LargeRock,
            _ => TileTerrainFlags.None
        };
        if (propFlag == TileTerrainFlags.None) return;

        if (blocked)
            map.TerrainGrid[idx] |= propFlag;
        else
            map.TerrainGrid[idx] &= ~propFlag;

        byte mask = map.PassabilityGrid[idx];
        bool hardCliff = (map.TerrainGrid[idx] & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.LavaCliff | TileTerrainFlags.CliffSoft)) != 0;
        bool water = (map.TerrainGrid[idx] & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0;
        bool lava = (map.TerrainGrid[idx] & TileTerrainFlags.Lava) != 0;
        bool bridge = (map.TerrainGrid[idx] & TileTerrainFlags.WaterBridge) != 0;

        if (blocked)
        {
            mask &= unchecked((byte)~((1 << (int)MovementType.Land) | (1 << (int)MovementType.Building)));
            if ((propFlag & TileTerrainFlags.LargeRock) != 0)
                mask &= unchecked((byte)~(1 << (int)MovementType.Hover));
        }
        else if (!hardCliff && !lava)
        {
            if (!water || bridge)
            {
                mask |= (1 << (int)MovementType.Land);
                if ((map.TerrainGrid[idx] & TileTerrainFlags.BlockBuildings) == 0)
                    mask |= (1 << (int)MovementType.Building);
            }
            mask |= (1 << (int)MovementType.Hover);
        }
        map.PassabilityGrid[idx] = mask;
        map.HasRuntimeTerrainEdits = true;
        world.Pathing.RefreshTilePassabilityFromMask(tx, ty, mask);
    }

    public void ExportRuntimeDelta(BinaryWriter bw)
    {
        bw.Write(ActiveCount);
        int modCount = 0;
        for (int i = 0; i < Capacity; i++)
        {
            if (_activeToDense[i] >= 0 &&
                (VisualState[i] != ResourceNodeState.Full || Amount[i] != MaxAmount[i] || RegrowTimer[i] > 0f))
                modCount++;
        }
        bw.Write(modCount);
        for (int i = 0; i < Capacity; i++)
        {
            if (_activeToDense[i] >= 0 &&
                (VisualState[i] != ResourceNodeState.Full || Amount[i] != MaxAmount[i] || RegrowTimer[i] > 0f))
            {
                bw.Write(TileX[i]);
                bw.Write(TileY[i]);
                bw.Write((byte)VisualState[i]);
                bw.Write(Amount[i]);
                bw.Write(RegrowTimer[i]);
                bw.Write(BlocksLand[i]);
            }
        }
    }

    public void ImportRuntimeDelta(BinaryReader br, SimWorld world)
    {
        _ = br.ReadInt32();
        int modCount = br.ReadInt32();
        for (int k = 0; k < modCount; k++)
        {
            int tx = br.ReadInt32();
            int ty = br.ReadInt32();
            var vst = (ResourceNodeState)br.ReadByte();
            float amt = br.ReadSingle();
            float regrow = br.ReadSingle();
            bool blk = br.ReadBoolean();
            int s = FindPropAtTile(tx, ty);
            if (s < 0) continue;
            bool wasBlocking = BlocksLand[s];
            VisualState[s] = vst;
            Amount[s] = amt;
            RegrowTimer[s] = regrow;
            BlocksLand[s] = blk;
            if (!blk && vst == ResourceNodeState.Depleted)
                RegrowDuration[s] = 0f;
            if ((vst == ResourceNodeState.Depleted || vst == ResourceNodeState.Regrowing) && regrow > 0f && !_inRegrowList[s])
            {
                _inRegrowList[s] = true;
                _regrowingSlots[_regrowingCount++] = s;
            }
            if ((wasBlocking || blk) && (vst == ResourceNodeState.Depleted || vst == ResourceNodeState.Regrowing))
                SetTileObstacleState(world, tx, ty, Kind[s], blocked: false);
        }
        if (modCount > 0) Version++;
    }
}
