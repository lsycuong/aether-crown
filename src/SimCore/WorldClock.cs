using System;

namespace AetherCrown.SimCore;

public enum DayPhase : byte
{
    Day = 0,
    Dusk = 1,
    Night = 2,
    Dawn = 3
}

/// <summary>
/// Deterministic 30Hz Day/Night cycle (default 720s = 12 min/day per PHASE_01 §3.1).
/// Computes smooth ambient lighting tint, night emissive boost, and optical sight penalty.
/// </summary>
public sealed class WorldClock
{
    public const float DefaultDayDurationSec = 720f;

    public float DayDurationSec { get; set; } = DefaultDayDurationSec;
    public float TimeScale { get; set; } = 1.0f;
    public float ElapsedDaySec { get; private set; }
    public int DayNumber { get; private set; } = 1;

    /// <summary>0.0..1.0: 0.00..0.125 Dawn, 0.125..0.583 Day, 0.583..0.708 Dusk, 0.708..1.00 Night.</summary>
    public float NormalizedTime { get; private set; } = 0.25f;
    public DayPhase CurrentPhase { get; private set; } = DayPhase.Day;
    public float SightRangeMultiplier { get; private set; } = 1.0f;
    public float NightFactor { get; private set; }
    public float TintR { get; private set; } = 1.0f;
    public float TintG { get; private set; } = 1.0f;
    public float TintB { get; private set; } = 1.0f;
    public float BloodEclipseIntensity { get; private set; }
    public float WinterTintIntensity { get; private set; }

    public WorldClock()
    {
        Reset();
    }

    public void Reset(float startNormalizedTime = 0.25f)
    {
        DayNumber = 1;
        BloodEclipseIntensity = 0f;
        WinterTintIntensity = 0f;
        SetTimeOfDay(startNormalizedTime);
    }

    public void SyncAtmosphere(float bloodEclipseIntensity, float winterTintIntensity)
    {
        float be = Math.Clamp(bloodEclipseIntensity, 0f, 1f);
        float wt = Math.Clamp(winterTintIntensity, 0f, 1f);
        if (MathF.Abs(be - BloodEclipseIntensity) > 0.002f || MathF.Abs(wt - WinterTintIntensity) > 0.002f)
        {
            BloodEclipseIntensity = be;
            WinterTintIntensity = wt;
            RecomputeLighting();
        }
    }

    public void SetTimeOfDay(float normalized01)
    {
        NormalizedTime = normalized01 - MathF.Floor(normalized01);
        ElapsedDaySec = NormalizedTime * MathF.Max(10f, DayDurationSec);
        RecomputeLighting();
    }

    public void Step(float dt)
    {
        if (dt <= 0f || DayDurationSec <= 1f || TimeScale <= 0f) return;
        ElapsedDaySec += dt * TimeScale;
        while (ElapsedDaySec >= DayDurationSec)
        {
            ElapsedDaySec -= DayDurationSec;
            DayNumber++;
        }
        NormalizedTime = ElapsedDaySec / DayDurationSec;
        RecomputeLighting();
    }

    private void RecomputeLighting()
    {
        float t = NormalizedTime;
        if (t < 0.125f)
        {
            // Dawn: transition from Night -> Warm Orange Dawn -> Day
            float u = t / 0.125f;
            CurrentPhase = DayPhase.Dawn;
            if (u < 0.5f)
            {
                float k = u * 2f;
                TintR = Lerp(0.46f, 1.04f, k);
                TintG = Lerp(0.50f, 0.84f, k);
                TintB = Lerp(0.76f, 0.74f, k);
                NightFactor = Lerp(1.0f, 0.35f, k);
                SightRangeMultiplier = Lerp(0.70f, 0.90f, k);
            }
            else
            {
                float k = (u - 0.5f) * 2f;
                TintR = Lerp(1.04f, 1.00f, k);
                TintG = Lerp(0.84f, 1.00f, k);
                TintB = Lerp(0.74f, 1.00f, k);
                NightFactor = Lerp(0.35f, 0.0f, k);
                SightRangeMultiplier = Lerp(0.90f, 1.00f, k);
            }
        }
        else if (t < 0.583f)
        {
            CurrentPhase = DayPhase.Day;
            TintR = 1.00f;
            TintG = 1.00f;
            TintB = 1.00f;
            NightFactor = 0.0f;
            SightRangeMultiplier = 1.00f;
        }
        else if (t < 0.708f)
        {
            // Dusk: Day -> Crimson/Violet Dusk -> Night
            float u = (t - 0.583f) / 0.125f;
            CurrentPhase = DayPhase.Dusk;
            if (u < 0.5f)
            {
                float k = u * 2f;
                TintR = Lerp(1.00f, 0.98f, k);
                TintG = Lerp(1.00f, 0.70f, k);
                TintB = Lerp(1.00f, 0.66f, k);
                NightFactor = Lerp(0.0f, 0.45f, k);
                SightRangeMultiplier = Lerp(1.00f, 0.85f, k);
            }
            else
            {
                float k = (u - 0.5f) * 2f;
                TintR = Lerp(0.98f, 0.46f, k);
                TintG = Lerp(0.70f, 0.50f, k);
                TintB = Lerp(0.66f, 0.76f, k);
                NightFactor = Lerp(0.45f, 1.0f, k);
                SightRangeMultiplier = Lerp(0.85f, 0.70f, k);
            }
        }
        else
        {
            CurrentPhase = DayPhase.Night;
            TintR = 0.46f;
            TintG = 0.50f;
            TintB = 0.76f;
            NightFactor = 1.0f;
            SightRangeMultiplier = 0.70f;
        }

        if (WinterTintIntensity > 0.001f)
        {
            float w = WinterTintIntensity * 0.35f;
            TintR = Lerp(TintR, TintR * 0.90f, w);
            TintG = Lerp(TintG, TintG * 0.96f, w);
            TintB = Lerp(TintB, MathF.Min(1.12f, TintB * 1.08f), w);
        }

        if (BloodEclipseIntensity > 0.001f)
        {
            float e = BloodEclipseIntensity;
            TintR = Lerp(TintR, 0.94f, e * 0.85f);
            TintG = Lerp(TintG, 0.34f, e * 0.82f);
            TintB = Lerp(TintB, 0.42f, e * 0.78f);
            NightFactor = MathF.Max(NightFactor, e * 0.85f);
            SightRangeMultiplier = MathF.Min(SightRangeMultiplier, Lerp(1.0f, 0.72f, e));
        }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);

    public void ExportState(System.IO.BinaryWriter bw)
    {
        bw.Write(DayNumber);
        bw.Write(NormalizedTime);
        bw.Write(BloodEclipseIntensity);
        bw.Write(WinterTintIntensity);
    }

    public void ImportState(System.IO.BinaryReader br)
    {
        DayNumber = br.ReadInt32();
        float nt = br.ReadSingle();
        BloodEclipseIntensity = br.ReadSingle();
        WinterTintIntensity = br.ReadSingle();
        SetTimeOfDay(nt);
    }
}
