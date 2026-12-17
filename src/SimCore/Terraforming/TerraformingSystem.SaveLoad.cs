using System.IO;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Terraforming;

public sealed partial class TerraformingSystem
{
    public void ExportState(BinaryWriter bw, RwTmxMap? map)
    {
        bw.Write(MatchSeed);
        bw.Write(RngState);
        bw.Write(CataclysmSpacingCdTicks);
        bw.Write(TotalFloodHits);
        bw.Write(TotalTunnelTransfers);

        for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
            bw.Write(GeoSpireCdTicks[t]);

        for (int i = 0; i < MaxCataclysms; i++)
        {
            ref readonly var c = ref Cataclysms[i];
            bw.Write(c.Active);
            bw.Write((byte)c.Kind);
            bw.Write((byte)c.Phase);
            bw.Write(c.SectorId);
            bw.Write(c.TileX);
            bw.Write(c.TileY);
            bw.Write(c.WarnTicksLeft);
            bw.Write(c.ActiveTicksLeft);
            bw.Write(c.SubTimerTicks);
            bw.Write(c.RadiusTiles);
        }

        bw.Write(StructureCount);
        for (int i = 0; i < StructureCount; i++)
        {
            ref readonly var s = ref Structures[i];
            bw.Write(s.Active);
            bw.Write(s.Ruined);
            bw.Write((byte)s.Kind);
            bw.Write(s.TeamId);
            bw.Write(s.TileX);
            bw.Write(s.TileY);
            bw.Write(s.ExitTileX);
            bw.Write(s.ExitTileY);
            bw.Write(s.WorldX);
            bw.Write(s.WorldY);
            bw.Write(s.Hp);
            bw.Write(s.MaxHp);
            bw.Write(s.WaterLevel);
            bw.Write(s.CooldownTicks);
            bw.Write(s.ActiveTicksLeft);
            bw.Write(s.FuseTicksLeft);
            bw.Write(s.PendingActionKind);
            bw.Write(s.ActiveMode);
            bw.Write(s.TunnelSupplyUsedMin);
            bw.Write(s.TunnelResetTicks);
            bw.Write(s.RiverDirX);
            bw.Write(s.RiverDirY);
        }

        bw.Write(RewardCount);
        for (int i = 0; i < RewardCount; i++)
        {
            ref readonly var r = ref Rewards[i];
            bw.Write(r.Active);
            bw.Write((byte)r.SourceKind);
            bw.Write(r.TileX);
            bw.Write(r.TileY);
            bw.Write(r.WorldX);
            bw.Write(r.WorldY);
            bw.Write(r.AlloyAmount);
            bw.Write(r.FuelAmount);
            bw.Write(r.ShardsAmount);
            bw.Write(r.ExpiryTicksLeft);
        }

        if (map != null)
            TerrainDeltaMaskCodec.WriteRleDelta(bw, map, BaselineDynamicGrid, BaselineTerrainGrid);
        else
        {
            bw.Write(0);
            bw.Write(0);
        }
    }

    public void ImportState(BinaryReader br, SimWorld world)
    {
        MatchSeed = br.ReadInt32();
        RngState = br.ReadUInt64();
        CataclysmSpacingCdTicks = br.ReadUInt16();
        TotalFloodHits = br.ReadInt32();
        TotalTunnelTransfers = br.ReadInt32();

        for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
            GeoSpireCdTicks[t] = br.ReadUInt16();

        for (int i = 0; i < MaxCataclysms; i++)
        {
            Cataclysms[i] = new ActiveCataclysmState
            {
                Active = br.ReadByte(),
                Kind = (CataclysmKind)br.ReadByte(),
                Phase = (CataclysmPhase)br.ReadByte(),
                SectorId = br.ReadUInt16(),
                TileX = br.ReadInt16(),
                TileY = br.ReadInt16(),
                WarnTicksLeft = br.ReadUInt16(),
                ActiveTicksLeft = br.ReadUInt16(),
                SubTimerTicks = br.ReadUInt16(),
                RadiusTiles = br.ReadByte()
            };
        }

        StructureCount = System.Math.Clamp(br.ReadInt32(), 0, MaxStructures);
        for (int i = 0; i < StructureCount; i++)
        {
            Structures[i] = new TerraformStructure
            {
                Active = br.ReadByte(),
                Ruined = br.ReadByte(),
                Kind = (TerraformKind)br.ReadByte(),
                TeamId = br.ReadByte(),
                TileX = br.ReadInt16(),
                TileY = br.ReadInt16(),
                ExitTileX = br.ReadInt16(),
                ExitTileY = br.ReadInt16(),
                WorldX = br.ReadSingle(),
                WorldY = br.ReadSingle(),
                Hp = br.ReadSingle(),
                MaxHp = br.ReadSingle(),
                WaterLevel = br.ReadByte(),
                CooldownTicks = br.ReadUInt16(),
                ActiveTicksLeft = br.ReadUInt16(),
                FuseTicksLeft = br.ReadUInt16(),
                PendingActionKind = br.ReadByte(),
                ActiveMode = br.ReadByte(),
                TunnelSupplyUsedMin = br.ReadByte(),
                TunnelResetTicks = br.ReadUInt16(),
                RiverDirX = br.ReadSByte(),
                RiverDirY = br.ReadSByte()
            };
        }

        RewardCount = System.Math.Clamp(br.ReadInt32(), 0, MaxRewardNodes);
        for (int i = 0; i < RewardCount; i++)
        {
            Rewards[i] = new CataclysmRewardNode
            {
                Active = br.ReadByte(),
                SourceKind = (CataclysmKind)br.ReadByte(),
                TileX = br.ReadInt16(),
                TileY = br.ReadInt16(),
                WorldX = br.ReadSingle(),
                WorldY = br.ReadSingle(),
                AlloyAmount = br.ReadUInt16(),
                FuelAmount = br.ReadUInt16(),
                ShardsAmount = br.ReadUInt16(),
                ExpiryTicksLeft = br.ReadUInt16()
            };
        }

        if (world.CurrentMap != null)
        {
            int runs = TerrainDeltaMaskCodec.ReadAndApplyRleDelta(br, world.CurrentMap, world);
            if (runs > 0)
            {
                // Refresh passability for modified tiles & dirty HPA sectors
                for (int i = 0; i < StructureCount; i++)
                {
                    if (Structures[i].Active != 0 && Structures[i].Ruined == 0)
                        ApplyStructureTerrainFootprint(world, i, added: true);
                }
                MarkDirtyTiles(world, 0, 0, world.CurrentMap.Width - 1, world.CurrentMap.Height - 1);
            }
        }
        else
        {
            _ = br.ReadInt32();
            int dummyRuns = br.ReadInt32();
            for (int r = 0; r < dummyRuns; r++)
            {
                _ = br.ReadInt32();
                _ = br.ReadUInt16();
                _ = br.ReadByte();
                _ = br.ReadUInt16();
            }
        }
        PendingDispatchCount = 0;
    }
}
