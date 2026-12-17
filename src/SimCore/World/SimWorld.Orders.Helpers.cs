using System;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    private bool IsSingleSlotTargetOccupied(int selfSlot, float tx, float ty, float radiusPx, int plane, Span<int> nearbyBuf)
    {
        float radSq = radiusPx * radiusPx;
        int limit = Math.Min(_recentSingleWriteIdx, RecentSingleTargetCapacity);
        for (int k = 0; k < limit; k++)
        {
            int other = _recentSingleSlots[k];
            if (other == selfSlot || (uint)other >= UnitStore.Capacity) continue;
            if (Store.Gen[other] != _recentSingleGens[k]) continue;
            if ((Store.Flags[other] & UnitFlags.Active) == 0 || (Store.Flags[other] & UnitFlags.Dead) != 0) continue;
            OrderType ord = Store.Order[other];
            if (ord == OrderType.None || ord == OrderType.HoldPosition || ord == OrderType.Stop) continue;

            float dx = Store.TargetX[other] - tx;
            float dy = Store.TargetY[other] - ty;
            if (dx * dx + dy * dy < radSq)
                return true;
        }

        int n = SpatialGrid.QueryRadius(Store, tx, ty, radiusPx, plane, nearbyBuf);
        for (int i = 0; i < n; i++)
        {
            int other = nearbyBuf[i];
            if (other == selfSlot) continue;
            float dx = Store.PosX[other] - tx;
            float dy = Store.PosY[other] - ty;
            if (dx * dx + dy * dy < radSq)
                return true;
        }

        return false;
    }
}
