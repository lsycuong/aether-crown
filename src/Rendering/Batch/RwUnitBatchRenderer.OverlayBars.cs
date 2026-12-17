using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.SimCore;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private const int OverlayBarCapacity = 32768;

    private MultiMeshInstance2D _overlayBarMeshNode = null!;
    private MultiMesh _overlayBarMesh = null!;
    private float[] _overlayBarBuffer = Array.Empty<float>();

    // Sparse slot lists gathered in SyncFromSimCore so SelectionOverlayNode._Draw never scans 50K units
    private readonly List<int> _selectedDrawSlots = new(128);
    private readonly List<int> _cargoDrawSlots = new(32);

    private void InitializeOverlayBarsLayer(QuadMesh quad)
    {
        Shader ovlShader = ResourceLoader.Load<Shader>("res://shaders/rw_overlay_instanced.gdshader");
        _overlayBarBuffer = AcquireBucketBuffer(InitialAuxCapacity);
        _overlayBarMesh = CreateMultiMesh(quad, InitialAuxCapacity);
        _overlayBarMeshNode = new MultiMeshInstance2D
        {
            Name = "OverlayBarsMultiMesh",
            Multimesh = _overlayBarMesh,
            Material = new ShaderMaterial { Shader = ovlShader },
            ZIndex = 11
        };
        AddChild(_overlayBarMeshNode);
    }

    private static float PackBarBorder(float widthPx, float heightPx)
    {
        float bx = Math.Clamp(MathF.Round(256f / MathF.Max(4f, widthPx)), 1f, 64f);
        float by = Math.Clamp(MathF.Round(256f / MathF.Max(4f, heightPx)), 1f, 64f);
        return bx + by * 256f;
    }

    private static bool TryComputeBarFill(
        UnitStore store, SimWorld world, int s, float ringR,
        bool selected, bool underConst, bool showHpSetting, bool showBarForSpec, bool farBarLod, bool showHpChanges, float camZoom,
        out float barW, out float barH, out float ratio, out float cr, out float cg, out float cb, out float trailEnd, out float barAlpha, out float hp, out float shield, out float maxShield)
    {
        hp = store.Hp[s];
        float maxHp = store.MaxHp[s];
        shield = store.Shield[s];
        maxShield = store.MaxShield[s];
        bool isImportant = selected || (store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0 ||
                           (store.Flags[s] & UnitFlags.Building) != 0 || maxHp >= 5000f;
        float dmgRatioThresh = (!isImportant && camZoom < 0.72f) ? 0.85f : 0.985f;
        float shRatioThresh = (!isImportant && camZoom < 0.72f) ? 0.80f : 0.96f;
        bool damaged = hp < maxHp * dmgRatioThresh || (maxShield > 0f && shield < maxShield * shRatioThresh) || underConst;

        if (!(selected || (!farBarLod && damaged && showHpSetting && showBarForSpec)))
        {
            barW = barH = ratio = cr = cg = cb = trailEnd = barAlpha = 0f;
            return false;
        }

        // Smart compact bars: full crisp bars for selected/bosses/buildings, slim uncluttered bars for hurt crowd units
        barW = isImportant ? Math.Clamp(ringR * 1.55f, 18f, 46f) : Math.Clamp(ringR * 1.25f, 14f, 32f);
        barH = isImportant ? 3.6f : 2.4f;
        barAlpha = isImportant ? 0.95f : 0.80f;
        ratio = Math.Clamp(hp / MathF.Max(1f, maxHp), 0f, 1f);
        if (ratio > 0.55f) { cr = 0.18f; cg = 0.92f; cb = 0.28f; }
        else if (ratio > 0.25f) { cr = 0.95f; cg = 0.78f; cb = 0.12f; }
        else { cr = 0.95f; cg = 0.20f; cb = 0.16f; }

        trailEnd = 0f;
        if (showHpChanges && store.HpDelta[s] > 0.5f)
        {
            long ageTicks = world.TickNumber - store.HpDeltaTick[s];
            if (ageTicks >= 0 && ageTicks <= 75)
            {
                float fade = 1f - ageTicks / 75f;
                float dRatio = Math.Clamp((store.HpDelta[s] * fade) / MathF.Max(1f, maxHp), 0f, 1f - ratio);
                if (dRatio > 0.005f) trailEnd = ratio + dRatio;
            }
        }
        return true;
    }

    private void EmitUnitOverlayBarInstances(
        UnitStore store,
        SimWorld world,
        int s,
        float ux,
        float uy,
        float ringR,
        bool selected,
        bool underConst,
        bool showHpSetting,
        bool showBarForSpec,
        bool farBarLod,
        float camZoom,
        ref int barCount)
    {
        int stride = _strideFloats;
        if (selected && !(SkipRealmActors && world.Actors.UnitProfiles[s].Enabled != 0) && barCount < OverlayBarCapacity)
        {
            float size = (ringR + 2.5f) * 2f;
            float zoomComp = Math.Clamp(1.0f / MathF.Sqrt(MathF.Max(0.25f, camZoom)), 1.0f, 1.85f);
            float normThick = Math.Clamp((3.6f * zoomComp) / MathF.Max(8f, size), 0.038f, 0.24f);
            EnsureMeshCapacity(_overlayBarMesh, ref _overlayBarBuffer, barCount, OverlayBarCapacity);
            WriteRawOverlayInstance(_overlayBarBuffer, barCount++, stride, size, size, ux, uy,
                0.28f, 1.0f, 0.38f, 0.92f, 2f, normThick, 0f, 0f);
        }

        if (!TryComputeBarFill(store, world, s, ringR, selected, underConst, showHpSetting, showBarForSpec, farBarLod, _settings?.ShowHpChanges ?? false, camZoom,
            out float barW, out float barH, out float ratio, out float cr, out float cg, out float cb, out float trailEnd, out float barAlpha, out _, out float shield, out float maxShield))
            return;

        float fullW = barW + 2f, fullH = barH + 2f;
        float centerY = uy - ringR - 6f + barH * 0.5f;

        if (barCount < OverlayBarCapacity)
        {
            EnsureMeshCapacity(_overlayBarMesh, ref _overlayBarBuffer, barCount, OverlayBarCapacity);
            WriteRawOverlayInstance(_overlayBarBuffer, barCount++, stride, fullW, fullH, ux, centerY, cr, cg, cb, barAlpha, 1f, ratio, trailEnd, PackBarBorder(fullW, fullH));
        }

        if (maxShield > 0f && shield > 0f && barCount < OverlayBarCapacity)
        {
            float sw = barW * Math.Clamp(shield / maxShield, 0f, 1f);
            if (sw >= 0.5f)
            {
                EnsureMeshCapacity(_overlayBarMesh, ref _overlayBarBuffer, barCount, OverlayBarCapacity);
                WriteRawOverlayInstance(_overlayBarBuffer, barCount++, stride, sw, 2.2f, ux - barW * 0.5f + sw * 0.5f, centerY - barH * 0.5f - 2.0f, 0.28f, 0.78f, 1.0f, barAlpha, 0f, 0f, 0f, 0f);
            }
        }

        if (underConst && barCount < OverlayBarCapacity)
        {
            float bRatio = Math.Clamp(store.BuildProgress[s], 0f, 1f);
            float bw = barW + 2f;
            EnsureMeshCapacity(_overlayBarMesh, ref _overlayBarBuffer, barCount, OverlayBarCapacity);
            WriteRawOverlayInstance(_overlayBarBuffer, barCount++, stride, bw, 5f, ux, uy + ringR + 3.5f, 0.25f, 0.96f, 0.58f, 0.95f, 1f, bRatio, 0f, PackBarBorder(bw, 5f));
        }
    }

    private static void EmitWorkerOverlayBar(
        SyncWorkerState w, UnitStore store, SimWorld world, int s,
        float ux, float uy, float ringR,
        bool selected, bool drawSelectionRing, bool underConst, bool showHpSetting, bool showBarForSpec, bool farBarLod, bool showHpChanges, float camZoom, int stride)
    {
        if (drawSelectionRing)
        {
            float size = (ringR + 2.5f) * 2f;
            float zoomComp = Math.Clamp(1.0f / MathF.Sqrt(MathF.Max(0.25f, camZoom)), 1.0f, 1.85f);
            float normThick = Math.Clamp((3.6f * zoomComp) / MathF.Max(8f, size), 0.038f, 0.24f);
            SyncWorkerState.EnsureCap(ref w.Bar, w.BarN, stride);
            WriteRawOverlayInstance(w.Bar, w.BarN++, stride, size, size, ux, uy,
                0.28f, 1.0f, 0.38f, 0.92f, 2f, normThick, 0f, 0f);
        }

        if (!TryComputeBarFill(store, world, s, ringR, selected, underConst, showHpSetting, showBarForSpec, farBarLod, showHpChanges, camZoom,
            out float barW, out float barH, out float ratio, out float cr, out float cg, out float cb, out float trailEnd, out float barAlpha, out _, out float shield, out float maxShield))
            return;

        float fullW = barW + 2f, fullH = barH + 2f;
        float centerY = uy - ringR - 6f + barH * 0.5f;

        SyncWorkerState.EnsureCap(ref w.Bar, w.BarN, stride);
        WriteRawOverlayInstance(w.Bar, w.BarN++, stride, fullW, fullH, ux, centerY, cr, cg, cb, barAlpha, 1f, ratio, trailEnd, PackBarBorder(fullW, fullH));

        if (maxShield > 0f && shield > 0f)
        {
            float sw = barW * Math.Clamp(shield / maxShield, 0f, 1f);
            if (sw >= 0.5f)
            {
                SyncWorkerState.EnsureCap(ref w.Bar, w.BarN, stride);
                WriteRawOverlayInstance(w.Bar, w.BarN++, stride, sw, 2.2f, ux - barW * 0.5f + sw * 0.5f, centerY - barH * 0.5f - 2.0f, 0.28f, 0.78f, 1.0f, barAlpha, 0f, 0f, 0f, 0f);
            }
        }

        if (underConst)
        {
            float bRatio = Math.Clamp(store.BuildProgress[s], 0f, 1f);
            float bw = barW + 2f;
            SyncWorkerState.EnsureCap(ref w.Bar, w.BarN, stride);
            WriteRawOverlayInstance(w.Bar, w.BarN++, stride, bw, 5f, ux, uy + ringR + 3.5f, 0.25f, 0.96f, 0.58f, 0.95f, 1f, bRatio, 0f, PackBarBorder(bw, 5f));
        }
    }

    private static void WriteRawOverlayInstance(
        float[] buf, int idx, int stride, float sx, float sy, float x, float y,
        float r, float g, float b, float a, float mode, float ratio, float trail, float packedBorder)
    {
        int off = idx * stride;
        buf[off + 0] = sx; buf[off + 1] = 0f; buf[off + 2] = 0f; buf[off + 3] = x;
        buf[off + 4] = 0f; buf[off + 5] = sy; buf[off + 6] = 0f; buf[off + 7] = y;
        if (stride >= 12) { buf[off + 8] = r; buf[off + 9] = g; buf[off + 10] = b; buf[off + 11] = a; }
        if (stride >= 16) { buf[off + 12] = mode; buf[off + 13] = ratio; buf[off + 14] = trail; buf[off + 15] = packedBorder; }
    }
}
