using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Combat;

public sealed partial class RealmVfxAndPopupStore
{
    public void SpawnPopup(
        RealmPopupLabelKind labelKind,
        DamagePopupKind popupKind,
        float x,
        float y,
        int numericValue = 0,
        short buffId = -1,
        uint colorRgbaOverride = 0u,
        float jitterX = 0f)
    {
        uint color = colorRgbaOverride != 0u ? colorRgbaOverride : ResolveDefaultPopupColor(popupKind, labelKind);
        float speedY = (popupKind is DamagePopupKind.Crit or DamagePopupKind.Execute || labelKind == RealmPopupLabelKind.LevelUp) ? -38f : -28f;
        float duration = (popupKind == DamagePopupKind.Execute || labelKind == RealmPopupLabelKind.LevelUp) ? 1.1f : 0.85f;

        var p = new RealmFloatingPopup
        {
            X = x + jitterX,
            Y = y,
            Vx = 0f,
            Vy = speedY,
            RemainingSec = duration,
            TotalSec = duration,
            NumericValue = numericValue,
            ColorRgba = color,
            BuffId = buffId,
            PopupKind = (byte)popupKind,
            LabelKind = (byte)labelKind
        };

        TotalPopupsSpawned++;
        if (PopupCount < MaxPopups)
        {
            Popups[PopupCount++] = p;
        }
        else
        {
            // Throttle cleanly in ring order without allocation
            Popups[_popupWriteCursor % MaxPopups] = p;
            _popupWriteCursor = (_popupWriteCursor + 1) % MaxPopups;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ResolveDefaultPopupColor(DamagePopupKind kind, RealmPopupLabelKind labelKind = RealmPopupLabelKind.Damage)
    {
        if (labelKind == RealmPopupLabelKind.LevelUp) return 0xFFD700FFu;
        return kind switch
        {
            DamagePopupKind.Crit => 0xFF5252FFu,
            DamagePopupKind.Miss => 0xCFD8DCFFu,
            DamagePopupKind.Heal => 0x69F0AEFFu,
            DamagePopupKind.TrueDamage => 0xFFFFFFFFu,
            DamagePopupKind.Reflect => 0xFFEE58FFu,
            DamagePopupKind.Execute => 0xFF1744FFu,
            DamagePopupKind.Status => 0x80DEEAFFu,
            _ => 0xFF8A65FFu
        };
    }

    public void Update(RealmMasterCatalog? catalog, double dtSeconds)
    {
        if (dtSeconds <= 0.0) return;

        UpdateExpandingRings(catalog, dtSeconds);
        UpdateStalagmiteWaves(catalog, dtSeconds);

        int lowCount = LowEffectCount;
        UpdateVfxArray(catalog, LowEffects, ref lowCount, dtSeconds);
        LowEffectCount = lowCount;

        int highCount = HighEffectCount;
        UpdateVfxArray(catalog, HighEffects, ref highCount, dtSeconds);
        HighEffectCount = highCount;

        UpdateDEffects(catalog, dtSeconds);

        float fdt = (float)dtSeconds;
        for (int i = PopupCount - 1; i >= 0; i--)
        {
            ref RealmFloatingPopup ft = ref Popups[i];
            ft.RemainingSec -= fdt;
            if (ft.RemainingSec <= 0f)
            {
                PopupCount--;
                if (i < PopupCount)
                    Popups[i] = Popups[PopupCount];
                continue;
            }
            ft.X += ft.Vx * fdt;
            ft.Y += ft.Vy * fdt;
            ft.Vy *= 0.94f;
        }
    }

    private void AddVfxInstance(in RealmVfxInstance inst, CombatEffectLayer layer)
    {
        if (layer == CombatEffectLayer.Low)
        {
            if (LowEffectCount < MaxLowEffects)
                LowEffects[LowEffectCount++] = inst;
        }
        else
        {
            if (HighEffectCount < MaxHighEffects)
                HighEffects[HighEffectCount++] = inst;
        }
    }

    private void UpdateExpandingRings(RealmMasterCatalog? catalog, double dtSeconds)
    {
        for (int i = ExpandingRingCount - 1; i >= 0; i--)
        {
            ref ScheduledExpandingRingSlot r = ref ExpandingRings[i];
            r.AccumSec += dtSeconds;
            while (r.AccumSec >= r.IntervalSec && r.CurrentRingIndex < r.TotalRings)
            {
                r.AccumSec -= r.IntervalSec;
                EmitSingleExpandingRing(catalog, in r);
                r.CurrentRingIndex++;
            }
            if (r.CurrentRingIndex >= r.TotalRings)
            {
                ExpandingRingCount--;
                if (i < ExpandingRingCount)
                    ExpandingRings[i] = ExpandingRings[ExpandingRingCount];
            }
        }
    }

    private void EmitSingleExpandingRing(RealmMasterCatalog? catalog, in ScheduledExpandingRingSlot r)
    {
        float radius = (r.CurrentRingIndex + 1) * r.RadiusStep; // 10 -> 20 -> 30 px
        for (int k = 0; k < r.RaysPerRing; k++)
        {
            double ang = (k * (360.0 / r.RaysPerRing)) * (Math.PI / 180.0);
            float ox = (float)(radius * Math.Cos(ang));
            float rawOy = -(float)(radius * Math.Sin(ang));
            float oy = rawOy / 3f; // Exact 1/3 vertical isometric compression
            SpawnClassicEffect(catalog, r.EffectId, r.X + ox, r.Y + oy - 10f, CombatEffectLayer.Low);
        }
        TotalExpandingRingWavesEmitted++;
    }

    private void UpdateStalagmiteWaves(RealmMasterCatalog? catalog, double dtSeconds)
    {
        for (int i = StalagmiteWaveCount - 1; i >= 0; i--)
        {
            ref ScheduledStalagmiteWaveSlot w = ref StalagmiteWaves[i];
            w.AccumSec += dtSeconds;
            while (w.AccumSec >= w.IntervalSec && w.RemainingWaves > 0)
            {
                w.AccumSec -= w.IntervalSec;
                EmitSingleStalagmiteWave(catalog, in w);
                w.RemainingWaves--;
            }
            if (w.RemainingWaves <= 0)
            {
                StalagmiteWaveCount--;
                if (i < StalagmiteWaveCount)
                    StalagmiteWaves[i] = StalagmiteWaves[StalagmiteWaveCount];
            }
        }
    }

    private void EmitSingleStalagmiteWave(RealmMasterCatalog? catalog, in ScheduledStalagmiteWaveSlot w)
    {
        for (int k = 0; k < w.PerWave; k++)
        {
            float ox = NextRange(-20, 21);
            float oy = NextRange(-10, 11);
            SpawnClassicEffect(catalog, w.EffectId, w.X + ox, w.Y + oy, CombatEffectLayer.Low);
        }
        TotalStalagmiteWavesEmitted++;
    }

    private static void UpdateVfxArray(RealmMasterCatalog? catalog, RealmVfxInstance[] arr, ref int count, double dtSeconds)
    {
        float fdt = (float)dtSeconds;
        for (int i = count - 1; i >= 0; i--)
        {
            ref RealmVfxInstance inst = ref arr[i];
            if (inst.DurationOverrideSec > 0f)
            {
                inst.ElapsedSec += fdt;
                if (inst.ElapsedSec >= inst.DurationOverrideSec)
                {
                    count--;
                    if (i < count) arr[i] = arr[count];
                }
                continue;
            }

            int seqLen = ResolveSequenceLength(catalog, in inst);
            if (seqLen <= 0)
            {
                count--;
                if (i < count) arr[i] = arr[count];
                continue;
            }

            inst.StepAccumSec += dtSeconds;
            bool removed = false;
            while (inst.StepAccumSec >= EffectStepSec)
            {
                inst.StepAccumSec -= EffectStepSec;
                inst.SeqIndex++;
                if (inst.SeqIndex >= seqLen)
                {
                    inst.RemainingLoops--;
                    if (inst.RemainingLoops <= 0)
                    {
                        count--;
                        if (i < count) arr[i] = arr[count];
                        removed = true;
                        break;
                    }
                    inst.SeqIndex = 0;
                }
            }
            if (removed) continue;
        }
    }

    private void UpdateDEffects(RealmMasterCatalog? catalog, double dtSeconds)
    {
        if (catalog == null || DEffectCount == 0) return;
        for (int i = DEffectCount - 1; i >= 0; i--)
        {
            ref RealmDEffectInstance d = ref DEffects[i];
            DEffectDescriptor[] list = d.IsHieuung != 0 ? catalog.AllHieuungs : catalog.AllDEffects;
            if ((uint)d.DescriptorIndex >= (uint)list.Length)
            {
                DEffectCount--;
                if (i < DEffectCount) DEffects[i] = DEffects[DEffectCount];
                continue;
            }
            int seqLen = list[d.DescriptorIndex].Sequence.Length;
            if (seqLen <= 0)
            {
                DEffectCount--;
                if (i < DEffectCount) DEffects[i] = DEffects[DEffectCount];
                continue;
            }

            d.StepAccumSec += dtSeconds;
            while (d.StepAccumSec >= EffectStepSec)
            {
                d.StepAccumSec -= EffectStepSec;
                d.SeqIndex++;
                if (d.SeqIndex >= seqLen)
                {
                    d.RemainingLoops--;
                    if (d.RemainingLoops <= 0)
                    {
                        DEffectCount--;
                        if (i < DEffectCount) DEffects[i] = DEffects[DEffectCount];
                        break;
                    }
                    d.SeqIndex = 0;
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ResolveSequenceLength(RealmMasterCatalog? catalog, in RealmVfxInstance inst)
    {
        if (inst.VisualKind == (byte)RealmVfxVisualKind.Explosion)
            return ExplosionFrameSequence.Length;
        if (inst.VisualKind == (byte)RealmVfxVisualKind.ClassicEffect && catalog != null)
        {
            VfxSpriteData? sp = catalog.GetClassicEffect(inst.EffectId);
            return sp?.FrameSequence.Length ?? 0;
        }
        return 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ResolveFrameIndex(RealmMasterCatalog? catalog, in RealmVfxInstance inst)
    {
        if (inst.VisualKind == (byte)RealmVfxVisualKind.Explosion)
        {
            int idx = Math.Clamp((int)inst.SeqIndex, 0, ExplosionFrameSequence.Length - 1);
            return ExplosionFrameSequence[idx];
        }
        if (inst.VisualKind == (byte)RealmVfxVisualKind.ClassicEffect && catalog != null)
        {
            VfxSpriteData? sp = catalog.GetClassicEffect(inst.EffectId);
            if (sp != null && sp.FrameSequence.Length > 0)
            {
                int idx = Math.Clamp((int)inst.SeqIndex, 0, sp.FrameSequence.Length - 1);
                return Math.Clamp(sp.FrameSequence[idx], 0, Math.Max(0, sp.FrameCount - 1));
            }
        }
        return 0;
    }
}
