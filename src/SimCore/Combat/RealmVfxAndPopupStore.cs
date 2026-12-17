using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Combat;

public enum RealmVfxVisualKind : byte
{
    ClassicEffect = 0,
    Explosion = 1,
    Arrow7Linger = 2,
    NovaSkillSprite = 3
}

public enum RealmPopupLabelKind : byte
{
    Damage = 0,
    Heal = 1,
    Miss = 2,
    Execute = 3,
    PoisonDetonate = 4,
    BuffLabel = 5,
    LevelUp = 6,
    Immune = 7
}

/// <summary>Zero-alloc layered VFX instance (low under actors, high over actors).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RealmVfxInstance
{
    public float X;
    public float Y;
    public float Alpha;
    public float DurationOverrideSec;
    public float ElapsedSec;
    public double StepAccumSec;
    public short EffectId;       // ClassicEffect id, or SkillId when NovaSkillSprite
    public short ClassId;        // ClassId when NovaSkillSprite
    public short SrcX;
    public short SrcY;
    public short FrameWidth;
    public short FrameHeight;
    public short FrameCount;
    public short SeqIndex;
    public short RemainingLoops;
    public byte VisualKind;      // RealmVfxVisualKind
    public byte Layer;           // CombatEffectLayer
    public byte Transform;       // SpriteTransform (0..7)
    public byte Anchor;          // SpriteAnchorKind
}

/// <summary>Zero-alloc multi-part d_effect / hieuung animation instance.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RealmDEffectInstance
{
    public float X;
    public float Y;
    public float Alpha;
    public double StepAccumSec;
    public short DescriptorIndex; // Index into AllDEffects or AllHieuungs
    public short SeqIndex;
    public short RemainingLoops;
    public byte IsHieuung;
    public byte Layer;            // CombatEffectLayer
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ScheduledExpandingRingSlot
{
    public float X;
    public float Y;
    public float RadiusStep;
    public double IntervalSec;
    public double AccumSec;
    public short EffectId;
    public byte RaysPerRing;
    public byte CurrentRingIndex;
    public byte TotalRings;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ScheduledStalagmiteWaveSlot
{
    public float X;
    public float Y;
    public double IntervalSec;
    public double AccumSec;
    public short EffectId;
    public byte PerWave;
    public byte RemainingWaves;
}

/// <summary>Zero-alloc floating damage / status / level-up popup (no string heap allocations).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RealmFloatingPopup
{
    public float X;
    public float Y;
    public float Vx;
    public float Vy;
    public float RemainingSec;
    public float TotalSec;
    public int NumericValue;
    public uint ColorRgba;
    public short BuffId;
    public byte PopupKind;       // DamagePopupKind
    public byte LabelKind;       // RealmPopupLabelKind
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RealmCameraShakeEvent
{
    public float WorldX;
    public float WorldY;
    public float DurationSec;
    public float IntensityPx;
}

/// <summary>
/// Deterministic, zero-allocation SoA store for Low/High combat VFX, <c>d_effect</c>/<c>hieuung</c>
/// multi-part animations, expanding flame rings, stalagmite waves, floating combat popups, and camera shakes.
/// 1:1 parity with source <c>VfxSystem</c>.
/// </summary>
public sealed partial class RealmVfxAndPopupStore
{
    public const double DefaultEffectFps = 20.0;
    public const double EffectStepSec = 1.0 / DefaultEffectFps;

    public const int MaxLowEffects = 4096;
    public const int MaxHighEffects = 4096;
    public const int MaxDEffects = 512;
    public const int MaxExpandingRings = 512;
    public const int MaxStalagmiteWaves = 512;
    public const int MaxPopups = 256;
    public const int MaxShakeEvents = 32;

    public static readonly int[] ExplosionFrameSequence = { 0, 0, 1, 1, 2, 2, 3, 3, 4 };

    public readonly RealmVfxInstance[] LowEffects = new RealmVfxInstance[MaxLowEffects];
    public readonly RealmVfxInstance[] HighEffects = new RealmVfxInstance[MaxHighEffects];
    public readonly RealmDEffectInstance[] DEffects = new RealmDEffectInstance[MaxDEffects];
    public readonly ScheduledExpandingRingSlot[] ExpandingRings = new ScheduledExpandingRingSlot[MaxExpandingRings];
    public readonly ScheduledStalagmiteWaveSlot[] StalagmiteWaves = new ScheduledStalagmiteWaveSlot[MaxStalagmiteWaves];
    public readonly RealmFloatingPopup[] Popups = new RealmFloatingPopup[MaxPopups];
    public readonly RealmCameraShakeEvent[] ShakeEvents = new RealmCameraShakeEvent[MaxShakeEvents];

    public int LowEffectCount { get; private set; }
    public int HighEffectCount { get; private set; }
    public int DEffectCount { get; private set; }
    public int ExpandingRingCount { get; private set; }
    public int StalagmiteWaveCount { get; private set; }
    public int PopupCount { get; private set; }
    public int ShakeEventCount { get; private set; }

    public int TotalExpandingRingWavesEmitted { get; private set; }
    public int TotalStalagmiteWavesEmitted { get; private set; }
    public int TotalPopupsSpawned { get; private set; }

    private uint _rngState = 4242u;
    private int _popupWriteCursor;

    public void Reset(int seed)
    {
        LowEffectCount = 0;
        HighEffectCount = 0;
        DEffectCount = 0;
        ExpandingRingCount = 0;
        StalagmiteWaveCount = 0;
        PopupCount = 0;
        ShakeEventCount = 0;
        TotalExpandingRingWavesEmitted = 0;
        TotalStalagmiteWavesEmitted = 0;
        TotalPopupsSpawned = 0;
        _popupWriteCursor = 0;
        _rngState = seed != 0 ? (uint)seed ^ 0x517CC1B7u : 4242u;
        if (_rngState == 0u) _rngState = 4242u;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int NextRange(int minInclusive, int maxExclusive)
    {
        uint x = _rngState;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _rngState = x;
        int span = maxExclusive - minInclusive;
        return span <= 1 ? minInclusive : minInclusive + (int)(x % (uint)span);
    }

    public void PushCameraShake(float worldX, float worldY, float durationSec = 0.40f, float intensityPx = 2.0f)
    {
        if (durationSec <= 0f || intensityPx <= 0f) return;
        if (ShakeEventCount >= MaxShakeEvents)
        {
            // Keep strongest shake in last slot
            ref RealmCameraShakeEvent last = ref ShakeEvents[MaxShakeEvents - 1];
            if (intensityPx > last.IntensityPx)
                last = new RealmCameraShakeEvent { WorldX = worldX, WorldY = worldY, DurationSec = durationSec, IntensityPx = intensityPx };
            return;
        }
        ShakeEvents[ShakeEventCount++] = new RealmCameraShakeEvent
        {
            WorldX = worldX,
            WorldY = worldY,
            DurationSec = durationSec,
            IntensityPx = intensityPx
        };
    }

    public int DrainCameraShakes(Span<RealmCameraShakeEvent> dest)
    {
        int n = Math.Min(ShakeEventCount, dest.Length);
        for (int i = 0; i < n; i++)
            dest[i] = ShakeEvents[i];
        ShakeEventCount = 0;
        return n;
    }

    public void SpawnClassicEffect(
        RealmMasterCatalog? catalog,
        int effectId,
        float x,
        float y,
        CombatEffectLayer layer,
        int loops = 1,
        SpriteTransform transform = SpriteTransform.None,
        SpriteAnchorKind anchor = SpriteAnchorKind.Center,
        float alpha = 1f)
    {
        if (catalog == null || effectId < 0) return;
        VfxSpriteData? sprite = catalog.GetClassicEffect(effectId);
        if (sprite == null || sprite.FrameWidth <= 0 || sprite.FrameHeight <= 0 || sprite.FrameSequence.Length == 0)
            return;

        var inst = new RealmVfxInstance
        {
            X = x,
            Y = y,
            Alpha = alpha,
            DurationOverrideSec = 0f,
            ElapsedSec = 0f,
            StepAccumSec = 0.0,
            EffectId = (short)effectId,
            ClassId = -1,
            SrcX = 0,
            SrcY = 0,
            FrameWidth = (short)sprite.FrameWidth,
            FrameHeight = (short)sprite.FrameHeight,
            FrameCount = (short)Math.Max(1, sprite.FrameCount),
            SeqIndex = 0,
            RemainingLoops = (short)Math.Max(1, loops),
            VisualKind = (byte)RealmVfxVisualKind.ClassicEffect,
            Layer = (byte)layer,
            Transform = (byte)transform,
            Anchor = (byte)anchor
        };
        AddVfxInstance(in inst, layer);
    }

    /// <summary>Exact 1:1 port of EffBack: 6 randomized lingering ground sprites + optional eff_13 ring.</summary>
    public void SpawnEffBack(
        RealmMasterCatalog? catalog,
        float x,
        float y,
        int effectId,
        bool withRingEff13 = false,
        CombatEffectLayer layer = CombatEffectLayer.Low)
    {
        for (int i = 0; i < 6; i++)
        {
            float ox = NextRange(-15, 16);
            float oy = NextRange(3, 18);
            SpawnClassicEffect(catalog, effectId, x + ox, y + oy, layer, loops: 3, anchor: SpriteAnchorKind.BottomCenter);
        }
        if (withRingEff13)
        {
            SpawnClassicEffect(catalog, 13, x, y - 3f, CombatEffectLayer.Low, loops: 4, anchor: SpriteAnchorKind.Center);
        }
    }

    /// <summary>Exact 1:1 port of Skill_Kiem_Down expanding flame rings with 1/3 vertical isometric compression.</summary>
    public void SpawnExpandingRingVfx(
        RealmMasterCatalog? catalog,
        float x,
        float y,
        int effectId = 15,
        int rings = 3,
        int raysPerRing = 10,
        float radiusStep = 10f,
        double ringIntervalSec = 0.10)
    {
        var sched = new ScheduledExpandingRingSlot
        {
            X = x,
            Y = y,
            EffectId = (short)effectId,
            RaysPerRing = (byte)Math.Clamp(raysPerRing, 1, 32),
            RadiusStep = radiusStep,
            CurrentRingIndex = 0,
            TotalRings = (byte)Math.Clamp(rings, 1, 12),
            IntervalSec = Math.Max(0.05, ringIntervalSec),
            AccumSec = 0.0
        };
        EmitSingleExpandingRing(catalog, in sched);
        sched.CurrentRingIndex++;
        if (sched.CurrentRingIndex < sched.TotalRings && ExpandingRingCount < MaxExpandingRings)
            ExpandingRings[ExpandingRingCount++] = sched;
    }

    /// <summary>Exact 1:1 port of Skill_Bua_4 stalagmite waves (4 waves x 5 eff_35 at 0.10s cadence).</summary>
    public void SpawnStalagmiteWaves(
        RealmMasterCatalog? catalog,
        float x,
        float y,
        int effectId = 35,
        int waves = 4,
        int perWave = 5,
        double waveIntervalSec = 0.10)
    {
        var sched = new ScheduledStalagmiteWaveSlot
        {
            X = x,
            Y = y,
            EffectId = (short)effectId,
            PerWave = (byte)Math.Clamp(perWave, 1, 20),
            RemainingWaves = (byte)Math.Clamp(waves, 1, 16),
            IntervalSec = Math.Max(0.05, waveIntervalSec),
            AccumSec = 0.0
        };
        EmitSingleStalagmiteWave(catalog, in sched);
        sched.RemainingWaves--;
        if (sched.RemainingWaves > 0 && StalagmiteWaveCount < MaxStalagmiteWaves)
            StalagmiteWaves[StalagmiteWaveCount++] = sched;
    }

    public void SpawnExplosion(float x, float y, CombatEffectLayer layer = CombatEffectLayer.High)
    {
        var inst = new RealmVfxInstance
        {
            X = x,
            Y = y,
            Alpha = 1f,
            DurationOverrideSec = 0f,
            ElapsedSec = 0f,
            StepAccumSec = 0.0,
            EffectId = -1,
            ClassId = -1,
            SrcX = 0,
            SrcY = 0,
            FrameWidth = 24,
            FrameHeight = 24,
            FrameCount = 5,
            SeqIndex = 0,
            RemainingLoops = 1,
            VisualKind = (byte)RealmVfxVisualKind.Explosion,
            Layer = (byte)layer,
            Transform = (byte)SpriteTransform.None,
            Anchor = (byte)SpriteAnchorKind.BottomCenter
        };
        AddVfxInstance(in inst, layer);
    }

    public void SpawnArrow7Linger(float x, float y, CombatEffectLayer layer, SpriteTransform transform, float durationSec = 2.5f)
    {
        var inst = new RealmVfxInstance
        {
            X = x,
            Y = y,
            Alpha = 1f,
            DurationOverrideSec = MathF.Max(0.05f, durationSec),
            ElapsedSec = 0f,
            StepAccumSec = 0.0,
            EffectId = 7,
            ClassId = -1,
            SrcX = 0,
            SrcY = 38,
            FrameWidth = 20,
            FrameHeight = 18,
            FrameCount = 1,
            SeqIndex = 0,
            RemainingLoops = 1,
            VisualKind = (byte)RealmVfxVisualKind.Arrow7Linger,
            Layer = (byte)layer,
            Transform = (byte)transform,
            Anchor = (byte)SpriteAnchorKind.Center
        };
        AddVfxInstance(in inst, layer);
    }

    public void SpawnNovaSkillSprite(
        int classId,
        int skillId,
        int srcW,
        int srcH,
        float x,
        float y,
        CombatEffectLayer layer,
        float durationSec,
        SpriteAnchorKind anchor = SpriteAnchorKind.BottomCenter)
    {
        var inst = new RealmVfxInstance
        {
            X = x,
            Y = y,
            Alpha = 1f,
            DurationOverrideSec = MathF.Max(0.05f, durationSec),
            ElapsedSec = 0f,
            StepAccumSec = 0.0,
            EffectId = (short)skillId,
            ClassId = (short)classId,
            SrcX = 0,
            SrcY = 0,
            FrameWidth = (short)srcW,
            FrameHeight = (short)srcH,
            FrameCount = 1,
            SeqIndex = 0,
            RemainingLoops = 1,
            VisualKind = (byte)RealmVfxVisualKind.NovaSkillSprite,
            Layer = (byte)layer,
            Transform = (byte)SpriteTransform.None,
            Anchor = (byte)anchor
        };
        AddVfxInstance(in inst, layer);
    }

    public void SpawnDEffect(RealmMasterCatalog? catalog, int descriptorIndex, bool isHieuung, float x, float y, CombatEffectLayer layer = CombatEffectLayer.High, int loops = 1)
    {
        if (catalog == null || DEffectCount >= MaxDEffects) return;
        DEffectDescriptor[] arr = isHieuung ? catalog.AllHieuungs : catalog.AllDEffects;
        if ((uint)descriptorIndex >= (uint)arr.Length) return;
        DEffectDescriptor desc = arr[descriptorIndex];
        if (desc.Sequence == null || desc.Sequence.Length == 0) return;

        DEffects[DEffectCount++] = new RealmDEffectInstance
        {
            X = x,
            Y = y,
            Alpha = 1f,
            StepAccumSec = 0.0,
            DescriptorIndex = (short)descriptorIndex,
            SeqIndex = 0,
            RemainingLoops = (short)Math.Max(1, loops),
            IsHieuung = isHieuung ? (byte)1 : (byte)0,
            Layer = (byte)layer
        };
    }
}
