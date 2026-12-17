using System;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Progression;

public sealed partial class ProgressionAndChronicleSystem
{
    public void CaptureDailyTimelapseSnapshot(SimWorld world, ushort dayIndex)
    {
        if (world.CurrentMap == null || DailySampleCount >= MaxDailySamples) return;

        Span<byte> curGrid = stackalloc byte[TimelapseSectorBytes];
        curGrid.Clear();
        RwTmxMap map = world.CurrentMap;
        var ss = world.Colony.Settlements;
        ushort playerSectors = 0;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid]) continue;
            int sx = Math.Clamp((int)(ss.PosX[sid] / MathF.Max(1f, map.WorldWidth) * TimelapseGridDim), 0, TimelapseGridDim - 1);
            int sy = Math.Clamp((int)(ss.PosY[sid] / MathF.Max(1f, map.WorldHeight) * TimelapseGridDim), 0, TimelapseGridDim - 1);
            int cell = sy * TimelapseGridDim + sx;
            int byteIdx = cell >> 1;
            byte nib = (byte)(ss.OwnerTeam[sid] & 0x0F);
            if ((cell & 1) == 0) curGrid[byteIdx] = (byte)((curGrid[byteIdx] & 0xF0) | nib);
            else curGrid[byteIdx] = (byte)((curGrid[byteIdx] & 0x0F) | (nib << 4));
            if (ss.OwnerTeam[sid] == 0) playerSectors++;
        }

        if (!HasTimelapseKeyframe)
        {
            curGrid.CopyTo(TimelapseKeyframe);
            curGrid.CopyTo(TimelapsePrevGrid);
            HasTimelapseKeyframe = true;
            TimelapseDayOffsets[DailySampleCount] = 0;
        }
        else
        {
            TimelapseDayOffsets[DailySampleCount] = TimelapseDeltaBytesUsed;
            int runSkip = 0;
            for (int i = 0; i < TimelapseSectorBytes; i++)
            {
                byte diff = (byte)(curGrid[i] ^ TimelapsePrevGrid[i]);
                if (diff == 0 && runSkip < 255)
                {
                    runSkip++;
                    continue;
                }
                if (TimelapseDeltaBytesUsed + 2 <= TimelapseDeltaStream.Length)
                {
                    TimelapseDeltaStream[TimelapseDeltaBytesUsed++] = (byte)runSkip;
                    TimelapseDeltaStream[TimelapseDeltaBytesUsed++] = diff;
                }
                runSkip = 0;
            }
            curGrid.CopyTo(TimelapsePrevGrid);
        }

        int pop = 0;
        int happySum = 0, happyN = 0;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != 0) continue;
            pop += ss.Cohorts[sid].TotalPopulation;
            happySum += ss.Cohorts[sid].AvgMood;
            happyN++;
        }
        DailyStats[DailySampleCount++] = new DailyStatSample
        {
            DayIndex = dayIndex,
            SectorCount = playerSectors,
            TotalPop = (uint)Math.Max(0, pop),
            CrownsPerMin = (int)world.Economy.GetTeam(0).Credits,
            SupplyCount = (ushort)Math.Min(65535, world.Store.ActiveCount),
            HappinessAvg = (byte)(happyN > 0 ? happySum / happyN : 75)
        };
    }

    public bool ReconstructTimelapseDay(int daySlot, Span<byte> outGrid2048)
    {
        if (!HasTimelapseKeyframe || outGrid2048.Length < TimelapseSectorBytes || (uint)daySlot >= (uint)DailySampleCount)
            return false;
        TimelapseKeyframe.CopyTo(outGrid2048);
        if (daySlot == 0) return true;

        for (int d = 1; d <= daySlot; d++)
        {
            int start = TimelapseDayOffsets[d];
            int end = d + 1 < DailySampleCount ? TimelapseDayOffsets[d + 1] : TimelapseDeltaBytesUsed;
            int cursor = 0;
            for (int p = start; p + 1 < end && cursor < TimelapseSectorBytes; p += 2)
            {
                cursor += TimelapseDeltaStream[p];
                if (cursor < TimelapseSectorBytes)
                {
                    outGrid2048[cursor] ^= TimelapseDeltaStream[p + 1];
                    cursor++;
                }
            }
        }
        return true;
    }
}
