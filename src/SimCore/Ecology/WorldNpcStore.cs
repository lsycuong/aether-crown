using System;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Ecology;

/// <summary>
/// Data-Oriented SoA store for up to <see cref="Capacity"/> world NPCs (villages, merchants, masters,
/// zone changers) built 1:1 from <see cref="NpcTemplate"/>.
/// </summary>
public sealed class WorldNpcStore
{
    public const int Capacity = 512;
    public const float DefaultInteractRadius = 64f;
    public const float BaseTickFps = 20f;

    public readonly byte[] Active = new byte[Capacity];
    public readonly uint[] Gen = new uint[Capacity];
    public readonly short[] TemplateId = new short[Capacity];
    public readonly short[] SettlementId = new short[Capacity];
    public readonly byte[] ZoneId = new byte[Capacity];
    public readonly byte[] IsZoneChanger = new byte[Capacity];
    public readonly NpcQuestStatus[] QuestBadge = new NpcQuestStatus[Capacity];

    public readonly float[] PosX = new float[Capacity];
    public readonly float[] PosY = new float[Capacity];
    public readonly float[] AnimTimeSec = new float[Capacity];
    public readonly float[] InteractRadius = new float[Capacity];

    public readonly byte[] BlockWidthTiles = new byte[Capacity];
    public readonly byte[] BlockHeightTiles = new byte[Capacity];
    public readonly byte[] TickDivisor = new byte[Capacity];
    public readonly short[] FrameWidth = new short[Capacity];
    public readonly short[] FrameHeight = new short[Capacity];

    public readonly int[] ActiveSlots = new int[Capacity];
    private readonly int[] _freeSlots = new int[Capacity];
    private int _freeTop;

    public int ActiveCount { get; private set; }

    public WorldNpcStore()
    {
        Clear();
    }

    public void Clear()
    {
        Array.Clear(Active);
        Array.Fill(SettlementId, (short)-1);
        _freeTop = Capacity;
        for (int i = 0; i < Capacity; i++)
        {
            _freeSlots[i] = Capacity - 1 - i;
            if (Gen[i] == 0) Gen[i] = 1;
        }
        ActiveCount = 0;
    }

    /// <summary>
    /// Spawns one NPC instance using raw tile-origin coordinates, applying the 1:1 +12 px horizontal center offset
    /// observed in the reference desktop controller.
    /// </summary>
    public int Spawn(
        NpcTemplate tpl,
        float rawX,
        float rawY,
        byte zoneId,
        short settlementId = -1,
        NpcQuestStatus initialBadge = NpcQuestStatus.None,
        bool applyCenterOffset = true)
    {
        if (_freeTop <= 0) return -1;
        int s = _freeSlots[--_freeTop];

        uint g = Gen[s] + 1;
        if (g == 0) g = 1;
        Gen[s] = g;

        Active[s] = 1;
        TemplateId[s] = (short)tpl.Id;
        SettlementId[s] = settlementId;
        ZoneId[s] = zoneId;
        IsZoneChanger[s] = tpl.IsZoneChanger ? (byte)1 : (byte)0;
        QuestBadge[s] = initialBadge;

        PosX[s] = applyCenterOffset ? rawX + 12f : rawX;
        PosY[s] = rawY;
        AnimTimeSec[s] = ((s * 7) % 15) * 0.05f;
        InteractRadius[s] = DefaultInteractRadius;

        BlockWidthTiles[s] = (byte)Math.Clamp(tpl.BlockWidthTiles, 0, 8);
        BlockHeightTiles[s] = (byte)Math.Clamp(tpl.BlockHeightTiles, 0, 8);
        TickDivisor[s] = (byte)Math.Clamp(tpl.TickDivisor, 1, 16);
        FrameWidth[s] = (short)Math.Clamp(tpl.SpriteLayout.FrameWidth, 16, 512);
        FrameHeight[s] = (short)Math.Clamp(tpl.SpriteLayout.FrameHeight, 16, 512);

        ActiveSlots[ActiveCount++] = s;
        return s;
    }

    public int FindNearestNpc(float x, float y, float maxRadiusOverride, out float distSq)
    {
        int best = -1;
        float bestDistSq = float.MaxValue;
        int n = ActiveCount;
        for (int i = 0; i < n; i++)
        {
            int s = ActiveSlots[i];
            if (Active[s] == 0) continue;
            float r = maxRadiusOverride > 0f ? maxRadiusOverride : InteractRadius[s];
            float dx = PosX[s] - x;
            float dy = PosY[s] - y;
            float d2 = dx * dx + dy * dy;
            if (d2 <= r * r && d2 < bestDistSq)
            {
                bestDistSq = d2;
                best = s;
            }
        }
        distSq = bestDistSq;
        return best;
    }
}
