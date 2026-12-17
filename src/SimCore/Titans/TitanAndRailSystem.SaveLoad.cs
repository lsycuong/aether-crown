using System;
using System.Collections.Generic;
using System.IO;

namespace AetherCrown.SimCore.Titans;

public sealed partial class TitanAndRailSystem
{
    public unsafe void ExportState(BinaryWriter bw, IReadOnlyDictionary<int, int> slotToIdx)
    {
        bw.Write(TitanCount);
        bw.Write(WreckCount);
        bw.Write(BrokenRailCount);
        bw.Write(SwitchCount);
        bw.Write(TotalRailsLaid);
        bw.Write(TotalRailBridgesLaid);
        bw.Write(TotalPropsCrushed);

        for (int i = 0; i < TitanCount; i++)
        {
            ref readonly var tr = ref Titans[i];
            bw.Write(tr.Active);
            if (tr.Active == 0) continue;
            bw.Write(tr.TeamId);
            bw.Write((byte)tr.Archetype);
            bw.Write((byte)tr.DeployState);
            bw.Write(tr.UnitSlot >= 0 && slotToIdx.TryGetValue(tr.UnitSlot, out int uIdx) ? uIdx : -1);
            bw.Write(tr.TransitionTicksLeft);
            bw.Write(tr.EmergencyBrakeTicksLeft);
            bw.Write(tr.LowAltitudeStallTicksLeft);
            bw.Write(tr.LowAltitudeStallIcdTicks);
            bw.Write(tr.RailRepairTicks);
            bw.Write(tr.OverdriveActiveTicks);
            bw.Write(tr.OverdriveCdTicks);
            bw.Write(tr.ModuleCount);
            bw.Write(tr.FuelStarved);
            bw.Write(tr.SkyPiercerHitsOnLowHp);
            bw.Write(tr.CarHistoryHead);
            bw.Write(tr.CarHistoryCount);
            bw.Write(tr.CompositeTacticalTag);
            bw.Write(tr.StoredAlloy);
            bw.Write(tr.StoredFuel);
            bw.Write(tr.StoredRations);
            bw.Write(tr.BaseSpeedPx);
            bw.Write(tr.UpkeepAccumSec);
            for (int m = 0; m < 12; m++) { bw.Write(tr.ModuleIds[m]); bw.Write(tr.ModuleIcd[m]); }
            for (int r = 0; r < 32; r++)
            {
                bw.Write(tr.RailHistoryX[r]);
                bw.Write(tr.RailHistoryY[r]);
                bw.Write(tr.RailHistoryHeading[r]);
            }
        }

        for (int i = 0; i < WreckCount; i++)
        {
            ref readonly var w = ref Wrecks[i];
            bw.Write(w.Active);
            if (w.Active == 0) continue;
            bw.Write(w.OwnerTeamId);
            bw.Write((byte)w.Archetype);
            bw.Write(w.BossCoreModuleId);
            bw.Write(w.Claimed);
            bw.Write(w.RemainingTicks);
            bw.Write(w.RaceTicksLeft);
            bw.Write(w.WorldX);
            bw.Write(w.WorldY);
            bw.Write(w.SalvageAlloy);
            bw.Write(w.SalvageFuel);
            bw.Write(w.ModuleRefundValue);
        }

        for (int i = 0; i < BrokenRailCount; i++)
        {
            ref readonly var brk = ref BrokenRails[i];
            bw.Write(brk.Active);
            bw.Write(brk.WasBridge);
            bw.Write(brk.TileX);
            bw.Write(brk.TileY);
        }

        for (int i = 0; i < SwitchCount; i++)
        {
            bw.Write(SwitchTileX[i]);
            bw.Write(SwitchTileY[i]);
        }

        for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
        {
            bw.Write(HasLastBlueprint[t]);
            bw.Write(ReverseEngProgress[t]);
            if (HasLastBlueprint[t] != 0)
            {
                bw.Write(LastBlueprints[t].ArchetypeId);
                bw.Write(LastBlueprints[t].FactionStyle);
                for (int m = 0; m < 12; m++) bw.Write(LastBlueprints[t].ModuleIds[m]);
                bw.Write(LastBlueprints[t].Checksum);
            }
        }
    }

    public unsafe void ImportState(BinaryReader br, UnitHandle[] spawnedHandles)
    {
        Reset();
        TitanCount = Math.Clamp(br.ReadInt32(), 0, MaxTitans);
        WreckCount = Math.Clamp(br.ReadInt32(), 0, MaxWrecks);
        BrokenRailCount = Math.Clamp(br.ReadInt32(), 0, MaxBrokenRails);
        SwitchCount = Math.Clamp(br.ReadInt32(), 0, MaxRailSwitches);
        TotalRailsLaid = br.ReadInt32();
        TotalRailBridgesLaid = br.ReadInt32();
        TotalPropsCrushed = br.ReadInt32();

        for (int i = 0; i < TitanCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            byte team = br.ReadByte();
            var arch = (TitanArchetypeId)br.ReadByte();
            var dep = (TitanDeployState)br.ReadByte();
            int uIdx = br.ReadInt32();
            UnitHandle uh = (uint)uIdx < (uint)spawnedHandles.Length ? spawnedHandles[uIdx] : UnitHandle.Invalid;
            ref var tr = ref Titans[i];
            tr.Active = 1;
            tr.TeamId = team;
            tr.Archetype = arch;
            tr.DeployState = dep;
            tr.UnitSlot = uh.IsValid ? uh.Index : -1;
            tr.UnitGen = uh.IsValid ? uh.Generation : 0u;
            tr.TransitionTicksLeft = br.ReadUInt16();
            tr.EmergencyBrakeTicksLeft = br.ReadUInt16();
            tr.LowAltitudeStallTicksLeft = br.ReadUInt16();
            tr.LowAltitudeStallIcdTicks = br.ReadUInt16();
            tr.RailRepairTicks = br.ReadUInt16();
            tr.OverdriveActiveTicks = br.ReadUInt16();
            tr.OverdriveCdTicks = br.ReadUInt16();
            tr.ModuleCount = br.ReadByte();
            tr.FuelStarved = br.ReadByte();
            tr.SkyPiercerHitsOnLowHp = br.ReadByte();
            tr.CarHistoryHead = br.ReadByte();
            tr.CarHistoryCount = br.ReadByte();
            tr.CompositeTacticalTag = br.ReadUInt32();
            tr.StoredAlloy = br.ReadSingle();
            tr.StoredFuel = br.ReadSingle();
            tr.StoredRations = br.ReadSingle();
            tr.BaseSpeedPx = br.ReadSingle();
            tr.UpkeepAccumSec = br.ReadSingle();
            for (int m = 0; m < 12; m++) { tr.ModuleIds[m] = br.ReadByte(); tr.ModuleIcd[m] = br.ReadUInt16(); }
            for (int r = 0; r < 32; r++)
            {
                tr.RailHistoryX[r] = br.ReadSingle();
                tr.RailHistoryY[r] = br.ReadSingle();
                tr.RailHistoryHeading[r] = br.ReadSingle();
            }
        }

        for (int i = 0; i < WreckCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            Wrecks[i] = new TitanWreckState
            {
                Active = 1,
                OwnerTeamId = br.ReadByte(),
                Archetype = (TitanArchetypeId)br.ReadByte(),
                BossCoreModuleId = br.ReadByte(),
                Claimed = br.ReadByte(),
                RemainingTicks = br.ReadUInt16(),
                RaceTicksLeft = br.ReadUInt16(),
                WorldX = br.ReadSingle(),
                WorldY = br.ReadSingle(),
                SalvageAlloy = br.ReadSingle(),
                SalvageFuel = br.ReadSingle(),
                ModuleRefundValue = br.ReadSingle()
            };
        }

        for (int i = 0; i < BrokenRailCount; i++)
        {
            BrokenRails[i] = new BrokenRailTile
            {
                Active = br.ReadByte(),
                WasBridge = br.ReadByte(),
                TileX = br.ReadUInt16(),
                TileY = br.ReadUInt16()
            };
        }

        for (int i = 0; i < SwitchCount; i++)
        {
            SwitchTileX[i] = br.ReadUInt16();
            SwitchTileY[i] = br.ReadUInt16();
        }

        for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
        {
            HasLastBlueprint[t] = br.ReadByte();
            ReverseEngProgress[t] = br.ReadSingle();
            if (HasLastBlueprint[t] != 0)
            {
                var bp = new TitanLoadoutCode
                {
                    ArchetypeId = br.ReadByte(),
                    FactionStyle = br.ReadByte()
                };
                for (int m = 0; m < 12; m++) bp.ModuleIds[m] = br.ReadByte();
                bp.Checksum = br.ReadUInt16();
                LastBlueprints[t] = bp;
            }
        }
    }
}
