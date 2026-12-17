using System;
using System.Collections.Generic;
using System.IO;

namespace AetherCrown.SimCore;

public sealed partial class FogOfWarSystem
{
    public void ExportState(BinaryWriter bw)
    {
        bw.Write((byte)Mode);
        bw.Write(_width);
        bw.Write(_height);
        bw.Write(_tickCounter);

        if (_sparseMode)
        {
            ExportSparseAlliances(bw);
        }
        else
        {
            bw.Write(_allianceGrids.Count);
            foreach (var kv in _allianceGrids)
            {
                bw.Write(kv.Key);
                bw.Write(kv.Value.Length);
                bw.Write(kv.Value);
            }
        }

        bw.Write(_exploredBuildings.Count);
        foreach (var kv in _exploredBuildings)
        {
            bw.Write(kv.Key);
            bw.Write(kv.Value.Count);
            foreach (ExploredBuildingSnapshot snap in kv.Value.Values)
            {
                bw.Write(snap.UnitKey);
                bw.Write(snap.TypeId);
                bw.Write(snap.TeamId);
                bw.Write(snap.PosX);
                bw.Write(snap.PosY);
                bw.Write(snap.ColorMode);
                bw.Write(snap.UnderConstruction);
                bw.Write(snap.BuildProgress);
            }
        }
    }

    public void ImportState(BinaryReader br, IReadOnlyDictionary<ulong, ulong>? unitKeyRemap = null)
    {
        Mode = (FogMode)br.ReadByte();
        int w = br.ReadInt32();
        int h = br.ReadInt32();
        _width = Math.Max(1, w);
        _height = Math.Max(1, h);
        _tickCounter = br.ReadInt32();

        _allianceGrids.Clear();
        InitSparse(_width, _height);
        int gridCount = br.ReadInt32();
        if (gridCount < 0)
        {
            _sparseMode = true;
            ImportSparseAlliances(br, gridCount);
        }
        else
        {
            for (int i = 0; i < gridCount; i++)
            {
                int alliance = br.ReadInt32();
                int len = br.ReadInt32();
                byte[] data = br.ReadBytes(len);
                if (len == _width * _height)
                    _allianceGrids[alliance] = data;
            }
        }

        _exploredBuildings.Clear();
        int expCount = br.ReadInt32();
        for (int i = 0; i < expCount; i++)
        {
            int alliance = br.ReadInt32();
            int snapCount = br.ReadInt32();
            var dict = new Dictionary<ulong, ExploredBuildingSnapshot>(snapCount);
            for (int k = 0; k < snapCount; k++)
            {
                ulong key = br.ReadUInt64();
                if (unitKeyRemap != null && unitKeyRemap.TryGetValue(key, out ulong mapped))
                    key = mapped;
                ushort typeId = br.ReadUInt16();
                int teamId = br.ReadInt32();
                float px = br.ReadSingle();
                float py = br.ReadSingle();
                byte colMode = br.ReadByte();
                bool underConst = br.ReadBoolean();
                float prog = br.ReadSingle();
                dict[key] = new ExploredBuildingSnapshot(key, typeId, teamId, px, py, colMode, underConst, prog);
            }
            _exploredBuildings[alliance] = dict;
        }
        Version++;
    }
}
