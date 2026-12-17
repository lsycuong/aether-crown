using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Ecology;

public static partial class WorldEcologySpawner
{
    /// <summary>
    /// Dynamically shifts a monster's spawn anchor inside its ring tier on respawn so monsters
    /// never repeatedly camp or respawn at one fixed tile.
    /// </summary>
    public static void RelocateMonsterOnRespawn(SimWorld world, WorldMonsterStore monsters, int slot, ref uint rng)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null || (uint)slot >= WorldMonsterStore.Capacity) return;

        float mapW = map.WorldWidth;
        float mapH = map.WorldHeight;
        float marginX = map.TileWidth * 2f;
        float marginY = map.TileHeight * 2f;
        if (mapW <= marginX * 2f || mapH <= marginY * 2f) return;

        bool isFlying = monsters.IsFlying[slot] != 0;
        PathLayerGrid land = world.Pathing.GetLayer(MovementType.Land);

        var ss = world.Colony.Settlements;
        if (ss.SettlementCount == 0 || ss.Active[0] == false)
        {
            float baseAng = NextFloat(ref rng) * MathF.Tau;
            float baseDist = 60f + NextFloat(ref rng) * 140f;
            float nx = Math.Clamp(monsters.SpawnX[slot] + MathF.Cos(baseAng) * baseDist, marginX, mapW - marginX);
            float ny = Math.Clamp(monsters.SpawnY[slot] + MathF.Sin(baseAng) * baseDist, marginY, mapH - marginY);
            if (!isFlying) SnapToWalkableOutsideVillages(world, land, map, ref nx, ref ny);
            monsters.SpawnX[slot] = nx;
            monsters.SpawnY[slot] = ny;
            return;
        }

        float homeX = ss.PosX[0];
        float homeY = ss.PosY[0];
        float homeWardHalf = SettlementStore.GetMainHallWardHalfExtentPx(ss.MainHallLevel[0]);
        ComputeRingRadii(homeX, homeY, mapW, mapH, homeWardHalf, out float r0Min, out float r1, out float r2, out float r3, out float rMax);
        byte ring = monsters.RingTier[slot];
        (float minD, float maxD) = GetBandRadii(ring, r0Min, r1, r2, r3, rMax);
        float settleGuard = MathF.Max(VillageSafeRadiusPx, ring >= 1 ? r1 * 0.85f : VillageSafeRadiusPx);

        for (int attempt = 0; attempt < 8; attempt++)
        {
            float ang = NextFloat(ref rng) * MathF.Tau;
            float rad = minD + NextFloat(ref rng) * MathF.Max(40f, maxD - minD);
            float candX = Math.Clamp(homeX + MathF.Cos(ang) * rad, marginX, mapW - marginX);
            float candY = Math.Clamp(homeY + MathF.Sin(ang) * rad, marginY, mapH - marginY);
            if (!isFlying) SnapToWalkableOutsideVillages(world, land, map, ref candX, ref candY);

            if (IsInsideAnyVillageSafeZone(ss, candX, candY, settleGuard))
                continue;

            monsters.SpawnX[slot] = candX;
            monsters.SpawnY[slot] = candY;
            return;
        }
    }
}
