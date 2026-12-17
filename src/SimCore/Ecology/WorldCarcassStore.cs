using System;
using System.Runtime.CompilerServices;

namespace AetherCrown.SimCore.Ecology;

public enum CarcassStage : byte
{
    Empty = 0,
    Meat = 1,
    Bones = 2
}

/// <summary>
/// Deterministic 0-alloc SoA store for harvested monster remains:
/// dropped on death in <see cref="CarcassStage.Meat"/> (yielding Rations), transitioning automatically to
/// <see cref="CarcassStage.Bones"/> (yielding Alloy, Credits, and RelicShards) once all meat is harvested,
/// and disappearing cleanly once bones are depleted or decayed.
/// </summary>
public sealed class WorldCarcassStore
{
    public const int Capacity = 2048;

    public readonly byte[] Active = new byte[Capacity];
    public readonly uint[] Gen = new uint[Capacity];
    public readonly short[] SourceTemplateId = new short[Capacity];
    public readonly ushort[] Level = new ushort[Capacity];
    public readonly byte[] IsBoss = new byte[Capacity];
    public readonly CarcassStage[] Stage = new CarcassStage[Capacity];

    public readonly float[] PosX = new float[Capacity];
    public readonly float[] PosY = new float[Capacity];
    public readonly float[] MeatRemaining = new float[Capacity];
    public readonly float[] MeatMax = new float[Capacity];
    public readonly float[] BoneRemaining = new float[Capacity];
    public readonly float[] BoneMax = new float[Capacity];
    public readonly float[] DecayTimerSec = new float[Capacity];
    public readonly float[] DrawScale = new float[Capacity];

    public readonly int[] ActiveSlots = new int[Capacity];
    private readonly int[] _activePos = new int[Capacity];
    private readonly int[] _freeSlots = new int[Capacity];
    private int _freeTop;

    public int ActiveCount { get; private set; }

    public WorldCarcassStore()
    {
        Clear();
    }

    public void Clear()
    {
        Array.Clear(Active);
        Array.Clear(Stage);
        Array.Fill(_activePos, -1);

        _freeTop = Capacity;
        for (int i = 0; i < Capacity; i++)
        {
            _freeSlots[i] = Capacity - 1 - i;
            if (Gen[i] == 0) Gen[i] = 1;
        }
        ActiveCount = 0;
    }

    public int SpawnFromMonster(int templateId, ushort level, bool isBoss, float x, float y, short frameWidth)
    {
        if (_freeTop <= 0)
        {
            // Evict oldest active carcass deterministically to keep capacity bounded at 0-alloc
            if (ActiveCount > 0)
                Remove(ActiveSlots[0]);
            if (_freeTop <= 0)
                return -1;
        }

        int s = _freeSlots[--_freeTop];
        uint g = Gen[s] + 1;
        if (g == 0) g = 1;
        Gen[s] = g;

        Active[s] = 1;
        SourceTemplateId[s] = (short)templateId;
        Level[s] = Math.Max((ushort)1, level);
        IsBoss[s] = isBoss ? (byte)1 : (byte)0;
        Stage[s] = CarcassStage.Meat;

        PosX[s] = x;
        PosY[s] = y;

        float meatMax = isBoss
            ? 140f + level * 2.0f
            : Math.Clamp(18f + level * 0.65f, 18f, 95f);
        float boneMax = isBoss
            ? 110f + level * 1.6f
            : Math.Clamp(14f + level * 0.50f, 14f, 75f);

        MeatMax[s] = meatMax;
        MeatRemaining[s] = meatMax;
        BoneMax[s] = boneMax;
        BoneRemaining[s] = boneMax;
        DecayTimerSec[s] = isBoss ? 300f : 180f;
        DrawScale[s] = isBoss
            ? Math.Clamp(frameWidth / 34f, 1.35f, 1.85f)
            : Math.Clamp(frameWidth / 28f, 0.88f, 1.30f);

        _activePos[s] = ActiveCount;
        ActiveSlots[ActiveCount++] = s;
        return s;
    }

    internal int AllocateSlotDirect()
    {
        if (_freeTop <= 0) return -1;
        int s = _freeSlots[--_freeTop];
        Active[s] = 1;
        _activePos[s] = ActiveCount;
        ActiveSlots[ActiveCount++] = s;
        return s;
    }

    public bool Remove(int slot)
    {
        if ((uint)slot >= Capacity || Active[slot] == 0) return false;
        Active[slot] = 0;
        Stage[slot] = CarcassStage.Empty;
        Gen[slot]++;
        int pos = _activePos[slot];
        int last = ActiveSlots[--ActiveCount];
        if (pos >= 0 && pos < ActiveCount)
        {
            ActiveSlots[pos] = last;
            _activePos[last] = pos;
        }
        _activePos[slot] = -1;
        _freeSlots[_freeTop++] = slot;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsActiveSlot(int slot, uint expectedGen = 0)
    {
        if ((uint)slot >= Capacity || Active[slot] == 0 || Stage[slot] == CarcassStage.Empty)
            return false;
        return expectedGen == 0 || Gen[slot] == expectedGen;
    }

    public bool TryHarvest(
        int slot,
        uint expectedGen,
        float drainAmount,
        out CarcassStage harvestedStage,
        out float drained,
        out bool transitionedToBones,
        out bool depleted)
    {
        harvestedStage = CarcassStage.Empty;
        drained = 0f;
        transitionedToBones = false;
        depleted = false;

        if (!IsActiveSlot(slot, expectedGen) || drainAmount <= 0f)
            return false;

        CarcassStage st = Stage[slot];
        harvestedStage = st;

        if (st == CarcassStage.Meat)
        {
            float avail = MeatRemaining[slot];
            float take = MathF.Min(drainAmount, avail);
            MeatRemaining[slot] = MathF.Max(0f, avail - take);
            drained = take;
            DecayTimerSec[slot] = MathF.Max(DecayTimerSec[slot], 90f);

            if (MeatRemaining[slot] <= 0.01f)
            {
                MeatRemaining[slot] = 0f;
                Stage[slot] = CarcassStage.Bones;
                DecayTimerSec[slot] = MathF.Max(DecayTimerSec[slot], 120f);
                transitionedToBones = true;
            }
            return take > 0f || transitionedToBones;
        }

        if (st == CarcassStage.Bones)
        {
            float avail = BoneRemaining[slot];
            float take = MathF.Min(drainAmount, avail);
            BoneRemaining[slot] = MathF.Max(0f, avail - take);
            drained = take;
            DecayTimerSec[slot] = MathF.Max(DecayTimerSec[slot], 60f);

            if (BoneRemaining[slot] <= 0.01f)
            {
                Remove(slot);
                depleted = true;
            }
            return take > 0f || depleted;
        }

        return false;
    }

    public void StepDecay(float dt)
    {
        for (int i = ActiveCount - 1; i >= 0; i--)
        {
            int s = ActiveSlots[i];
            if (Active[s] == 0) continue;
            DecayTimerSec[s] -= dt;
            if (DecayTimerSec[s] <= 0f)
                Remove(s);
        }
    }

    /// <summary>
    /// 0-alloc nearest carcass query within <paramref name="maxHomeRadiusPx"/> of village center,
    /// slightly prioritizing <see cref="CarcassStage.Meat"/> over <see cref="CarcassStage.Bones"/>.
    /// </summary>
    public int FindNearestForVillager(
        float homeX,
        float homeY,
        float villagerX,
        float villagerY,
        float maxHomeRadiusPx)
    {
        int n = ActiveCount;
        if (n <= 0) return -1;

        float maxHomeSq = maxHomeRadiusPx * maxHomeRadiusPx;
        int bestSlot = -1;
        float bestScore = float.MaxValue;

        for (int i = 0; i < n; i++)
        {
            int s = ActiveSlots[i];
            if (Active[s] == 0 || Stage[s] == CarcassStage.Empty) continue;

            float cx = PosX[s];
            float cy = PosY[s];
            float hdx = cx - homeX;
            float hdy = cy - homeY;
            if (hdx * hdx + hdy * hdy > maxHomeSq) continue;

            float vdx = cx - villagerX;
            float vdy = cy - villagerY;
            float d2 = vdx * vdx + vdy * vdy;
            // Mild preference for fresh Meat carcasses over remaining Bones
            float score = Stage[s] == CarcassStage.Meat ? d2 * 0.65f : d2;
            if (score < bestScore)
            {
                bestScore = score;
                bestSlot = s;
            }
        }
        return bestSlot;
    }
}
