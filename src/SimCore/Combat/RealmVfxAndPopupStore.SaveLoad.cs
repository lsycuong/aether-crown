using System;
using System.IO;

namespace AetherCrown.SimCore.Combat;

public sealed partial class RealmVfxAndPopupStore
{
    public void ExportV15(BinaryWriter bw)
    {
        bw.Write(_rngState);
        bw.Write(_popupWriteCursor);
        bw.Write(TotalExpandingRingWavesEmitted);
        bw.Write(TotalStalagmiteWavesEmitted);
        bw.Write(TotalPopupsSpawned);

        WriteVfxArray(bw, LowEffects, LowEffectCount);
        WriteVfxArray(bw, HighEffects, HighEffectCount);

        bw.Write(DEffectCount);
        for (int i = 0; i < DEffectCount; i++)
        {
            ref readonly RealmDEffectInstance d = ref DEffects[i];
            bw.Write(d.X); bw.Write(d.Y); bw.Write(d.Alpha);
            bw.Write(d.StepAccumSec); bw.Write(d.DescriptorIndex);
            bw.Write(d.SeqIndex); bw.Write(d.RemainingLoops);
            bw.Write(d.IsHieuung); bw.Write(d.Layer);
        }

        bw.Write(ExpandingRingCount);
        for (int i = 0; i < ExpandingRingCount; i++)
        {
            ref readonly ScheduledExpandingRingSlot r = ref ExpandingRings[i];
            bw.Write(r.X); bw.Write(r.Y); bw.Write(r.RadiusStep);
            bw.Write(r.IntervalSec); bw.Write(r.AccumSec);
            bw.Write(r.EffectId); bw.Write(r.RaysPerRing);
            bw.Write(r.CurrentRingIndex); bw.Write(r.TotalRings);
        }

        bw.Write(StalagmiteWaveCount);
        for (int i = 0; i < StalagmiteWaveCount; i++)
        {
            ref readonly ScheduledStalagmiteWaveSlot w = ref StalagmiteWaves[i];
            bw.Write(w.X); bw.Write(w.Y);
            bw.Write(w.IntervalSec); bw.Write(w.AccumSec);
            bw.Write(w.EffectId); bw.Write(w.PerWave); bw.Write(w.RemainingWaves);
        }

        bw.Write(PopupCount);
        for (int i = 0; i < PopupCount; i++)
        {
            ref readonly RealmFloatingPopup p = ref Popups[i];
            bw.Write(p.X); bw.Write(p.Y); bw.Write(p.Vx); bw.Write(p.Vy);
            bw.Write(p.RemainingSec); bw.Write(p.TotalSec);
            bw.Write(p.NumericValue); bw.Write(p.ColorRgba);
            bw.Write(p.BuffId); bw.Write(p.PopupKind); bw.Write(p.LabelKind);
        }

        bw.Write(ShakeEventCount);
        for (int i = 0; i < ShakeEventCount; i++)
        {
            ref readonly RealmCameraShakeEvent s = ref ShakeEvents[i];
            bw.Write(s.WorldX); bw.Write(s.WorldY);
            bw.Write(s.DurationSec); bw.Write(s.IntensityPx);
        }
    }

    public void ImportV15(BinaryReader br, int matchSeed)
    {
        Reset(matchSeed);
        _rngState = br.ReadUInt32();
        if (_rngState == 0u) _rngState = 4242u;
        _popupWriteCursor = br.ReadInt32();
        TotalExpandingRingWavesEmitted = br.ReadInt32();
        TotalStalagmiteWavesEmitted = br.ReadInt32();
        TotalPopupsSpawned = br.ReadInt32();

        LowEffectCount = ReadVfxArray(br, LowEffects, MaxLowEffects);
        HighEffectCount = ReadVfxArray(br, HighEffects, MaxHighEffects);

        int dCount = br.ReadInt32();
        int dKeep = 0;
        for (int i = 0; i < dCount; i++)
        {
            var d = new RealmDEffectInstance
            {
                X = br.ReadSingle(), Y = br.ReadSingle(), Alpha = br.ReadSingle(),
                StepAccumSec = br.ReadDouble(), DescriptorIndex = br.ReadInt16(),
                SeqIndex = br.ReadInt16(), RemainingLoops = br.ReadInt16(),
                IsHieuung = br.ReadByte(), Layer = br.ReadByte()
            };
            if (dKeep < MaxDEffects) DEffects[dKeep++] = d;
        }
        DEffectCount = dKeep;

        int rCount = br.ReadInt32();
        int rKeep = 0;
        for (int i = 0; i < rCount; i++)
        {
            var r = new ScheduledExpandingRingSlot
            {
                X = br.ReadSingle(), Y = br.ReadSingle(), RadiusStep = br.ReadSingle(),
                IntervalSec = br.ReadDouble(), AccumSec = br.ReadDouble(),
                EffectId = br.ReadInt16(), RaysPerRing = br.ReadByte(),
                CurrentRingIndex = br.ReadByte(), TotalRings = br.ReadByte()
            };
            if (rKeep < MaxExpandingRings) ExpandingRings[rKeep++] = r;
        }
        ExpandingRingCount = rKeep;

        int wCount = br.ReadInt32();
        int wKeep = 0;
        for (int i = 0; i < wCount; i++)
        {
            var w = new ScheduledStalagmiteWaveSlot
            {
                X = br.ReadSingle(), Y = br.ReadSingle(),
                IntervalSec = br.ReadDouble(), AccumSec = br.ReadDouble(),
                EffectId = br.ReadInt16(), PerWave = br.ReadByte(), RemainingWaves = br.ReadByte()
            };
            if (wKeep < MaxStalagmiteWaves) StalagmiteWaves[wKeep++] = w;
        }
        StalagmiteWaveCount = wKeep;

        int pCount = br.ReadInt32();
        int pKeep = 0;
        for (int i = 0; i < pCount; i++)
        {
            var p = new RealmFloatingPopup
            {
                X = br.ReadSingle(), Y = br.ReadSingle(), Vx = br.ReadSingle(), Vy = br.ReadSingle(),
                RemainingSec = br.ReadSingle(), TotalSec = br.ReadSingle(),
                NumericValue = br.ReadInt32(), ColorRgba = br.ReadUInt32(),
                BuffId = br.ReadInt16(), PopupKind = br.ReadByte(), LabelKind = br.ReadByte()
            };
            if (pKeep < MaxPopups) Popups[pKeep++] = p;
        }
        PopupCount = pKeep;
        if (MaxPopups > 0) _popupWriteCursor = Math.Clamp(_popupWriteCursor, 0, MaxPopups - 1);

        int sCount = br.ReadInt32();
        int sKeep = 0;
        for (int i = 0; i < sCount; i++)
        {
            var s = new RealmCameraShakeEvent
            {
                WorldX = br.ReadSingle(), WorldY = br.ReadSingle(),
                DurationSec = br.ReadSingle(), IntensityPx = br.ReadSingle()
            };
            if (sKeep < MaxShakeEvents) ShakeEvents[sKeep++] = s;
        }
        ShakeEventCount = sKeep;
    }

    private static void WriteVfxArray(BinaryWriter bw, RealmVfxInstance[] arr, int count)
    {
        bw.Write(count);
        for (int i = 0; i < count; i++)
        {
            ref readonly RealmVfxInstance v = ref arr[i];
            bw.Write(v.X); bw.Write(v.Y); bw.Write(v.Alpha);
            bw.Write(v.DurationOverrideSec); bw.Write(v.ElapsedSec); bw.Write(v.StepAccumSec);
            bw.Write(v.EffectId); bw.Write(v.ClassId);
            bw.Write(v.SrcX); bw.Write(v.SrcY);
            bw.Write(v.FrameWidth); bw.Write(v.FrameHeight); bw.Write(v.FrameCount);
            bw.Write(v.SeqIndex); bw.Write(v.RemainingLoops);
            bw.Write(v.VisualKind); bw.Write(v.Layer); bw.Write(v.Transform); bw.Write(v.Anchor);
        }
    }

    private static int ReadVfxArray(BinaryReader br, RealmVfxInstance[] arr, int maxCap)
    {
        int count = br.ReadInt32();
        int keep = 0;
        for (int i = 0; i < count; i++)
        {
            var v = new RealmVfxInstance
            {
                X = br.ReadSingle(), Y = br.ReadSingle(), Alpha = br.ReadSingle(),
                DurationOverrideSec = br.ReadSingle(), ElapsedSec = br.ReadSingle(), StepAccumSec = br.ReadDouble(),
                EffectId = br.ReadInt16(), ClassId = br.ReadInt16(),
                SrcX = br.ReadInt16(), SrcY = br.ReadInt16(),
                FrameWidth = br.ReadInt16(), FrameHeight = br.ReadInt16(), FrameCount = br.ReadInt16(),
                SeqIndex = br.ReadInt16(), RemainingLoops = br.ReadInt16(),
                VisualKind = br.ReadByte(), Layer = br.ReadByte(), Transform = br.ReadByte(), Anchor = br.ReadByte()
            };
            if (keep < maxCap) arr[keep++] = v;
        }
        return keep;
    }
}
