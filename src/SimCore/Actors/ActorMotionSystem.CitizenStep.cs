using System;
using System.Runtime.CompilerServices;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Actors;

public static partial class ActorMotionSystem
{
    /// <summary>
    /// Standalone 0-alloc entry point stepping all citizens' AI, 1:1 motion, JumpZ,
    /// 20Hz animation FSM, mounts, and pets.
    /// </summary>
    public static void StepCitizens(SimWorld world, float dt)
    {
        if (world.CurrentMap == null || dt <= 0f) return;
        world.Colony.StepCitizensStandalone(world, dt);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SyncLegacyCitizenFacing(byte direction, byte charFrame, ref VisualCitizenSlot u)
    {
        switch (direction)
        {
            case (byte)CharacterDirection.Up:
                u.Dir5 = 0;
                u.FlipX = 0;
                break;
            case (byte)CharacterDirection.Left:
                u.Dir5 = 2;
                u.FlipX = 1;
                break;
            case (byte)CharacterDirection.Right:
                u.Dir5 = 2;
                u.FlipX = 0;
                break;
            default:
                u.Dir5 = 4;
                u.FlipX = 0;
                break;
        }
        u.AnimFrame = (byte)(charFrame & 3);
    }

    /// <summary>
    /// Checks 4-corner terrain passability for an actor box `[x ± 8f, y ± 6f]` on <see cref="RwTmxMap.TerrainGrid"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTerrainBoxBlockedForCitizen(RwTmxMap map, float x, float y, float halfW = CollisionHalfWidth, float halfH = CollisionHalfHeight)
    {
        float invW = 1f / map.TileWidth;
        float invH = 1f / map.TileHeight;
        int minTx = Math.Clamp((int)((x - halfW) * invW), 0, map.Width - 1);
        int maxTx = Math.Clamp((int)((x + halfW) * invW), 0, map.Width - 1);
        int minTy = Math.Clamp((int)((y - halfH) * invH), 0, map.Height - 1);
        int maxTy = Math.Clamp((int)((y + halfH) * invH), 0, map.Height - 1);
        var grid = map.TerrainGrid;
        int w = map.Width;
        for (int ty = minTy; ty <= maxTy; ty++)
        {
            int row = ty * w;
            for (int tx = minTx; tx <= maxTx; tx++)
            {
                var tf = grid[row + tx];
                bool hardTerrain = (tf & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.LavaCliff | TileTerrainFlags.CliffSoft | TileTerrainFlags.Lava)) != 0;
                bool waterNoBridge = (tf & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0 &&
                                     (tf & TileTerrainFlags.WaterBridge) == 0;
                if (hardTerrain || waterNoBridge)
                    return true;
            }
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float ResolveCitizenMoveSpeedFast(RealmMasterCatalog? catalog, in ActorProfileData actor, float absDx, float absDy)
    {
        _ = absDx;
        _ = absDy;
        float baseSpd = DefaultBaseWalkSpeedPxPerSec;
        if (actor.MountKind != (byte)MountCategory.None && actor.MountIndex >= 0)
        {
            ResolveMountMeta(catalog, in actor, out _, out _, out _, out int speedBonusLevel);
            baseSpd += speedBonusLevel * MountSpeedBonusPxPerLevel;
        }
        return baseSpd;
    }

    internal static void StepCitizenVisualAndPet(
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        RealmMasterCatalog? catalog,
        float lastMoveSpdPxPerSec,
        bool movedThisTick,
        float dt)
    {
        StepJumpAndHitFlash(ref m, dt);
        AdvanceAnimationAndMount(ref m, in u.Profile, catalog, movedThisTick, dt);
        if (u.Profile.PetIndex >= 0)
            StepPetFollower(ref m, in u.Profile, catalog, u.PosX, u.PosY, lastMoveSpdPxPerSec, movedThisTick, dt);
        else
            m.PetInitialized = 0;
        SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
    }
}
