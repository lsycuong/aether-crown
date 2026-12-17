using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private const int KinematicsCapacity = 16384;
    private const int StrategicIconCapacity = UnitStore.Capacity;

    private MultiMeshInstance2D _underMeshNode = null!;
    private MultiMesh _underMesh = null!;
    private float[] _underBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _limbUnderMeshNode = null!;
    private MultiMesh _limbUnderMesh = null!;
    private float[] _limbUnderBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _overMeshNode = null!;
    private MultiMesh _overMesh = null!;
    private float[] _overBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _topDecalMeshNode = null!;
    private MultiMesh _topDecalMesh = null!;
    private float[] _topDecalBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _iconMeshNode = null!;
    private MultiMesh _iconMesh = null!;
    private float[] _iconBuffer = Array.Empty<float>();

    private CloudShadowNode? _cloudOverlay;
    private RwUnitDef? _lastLookupDef;
    private ushort _lastLookupTypeId = ushort.MaxValue;

    private void InitializeKinematicsLayers(QuadMesh quad, Shader shader, Texture2D fallbackTex)
    {
        _underBuffer = new float[InitialAuxCapacity * _strideFloats];
        _limbUnderBuffer = new float[InitialAuxCapacity * _strideFloats];
        _overBuffer = new float[InitialAuxCapacity * _strideFloats];
        _topDecalBuffer = new float[InitialAuxCapacity * _strideFloats];
        _iconBuffer = new float[InitialBodyCapacity * _strideFloats];

        _underMesh = CreateMultiMesh(quad, InitialAuxCapacity);
        _limbUnderMesh = CreateMultiMesh(quad, InitialAuxCapacity);
        _overMesh = CreateMultiMesh(quad, InitialAuxCapacity);
        _topDecalMesh = CreateMultiMesh(quad, InitialAuxCapacity);
        _iconMesh = CreateMultiMesh(quad, InitialBodyCapacity);

        _underMeshNode = CreateMeshNode("UnderKinematicsMultiMesh", _underMesh, shader, fallbackTex, zIndex: -3);
        _limbUnderMeshNode = CreateMeshNode("LimbUnderMultiMesh", _limbUnderMesh, shader, fallbackTex, zIndex: 2);
        _overMeshNode = CreateMeshNode("OverKinematicsMultiMesh", _overMesh, shader, fallbackTex, zIndex: 5);
        _topDecalMeshNode = CreateMeshNode("TopDecalsMultiMesh", _topDecalMesh, shader, fallbackTex, zIndex: 7);
        _iconMeshNode = CreateMeshNode("StrategicIconsMultiMesh", _iconMesh, shader, fallbackTex, zIndex: 9);

        AddChild(_underMeshNode);
        AddChild(_limbUnderMeshNode);
        AddChild(_overMeshNode);
        AddChild(_topDecalMeshNode);
        AddChild(_iconMeshNode);

        if (_shieldMeshNode != null) _shieldMeshNode.ZIndex = 6;

        _cloudOverlay = new CloudShadowNode(this) { Name = "CloudShadowOverlay", ZIndex = 11 };
        AddChild(_cloudOverlay);
    }

    private void BindKinematicsAtlas(RwMegaAtlas atlas, bool useArray)
    {
        foreach (MultiMeshInstance2D? node in new[] { _underMeshNode, _limbUnderMeshNode, _overMeshNode, _topDecalMeshNode, _iconMeshNode })
        {
            if (node == null) continue;
            if (atlas.AtlasTexture != null) node.Texture = atlas.AtlasTexture;
            if (node.Material is ShaderMaterial sm)
            {
                sm.SetShaderParameter("use_mega_atlas", true);
                sm.SetShaderParameter("use_mega_atlas_array", useArray);
                if (useArray) sm.SetShaderParameter("mega_atlas_array", atlas.AtlasTextureArray!);
                sm.SetShaderParameter("atlas_grid_cols", (float)RwMegaAtlas.GridCols);
            }
        }
        _cloudOverlay?.SetCloudTexture(atlas.CloudNoiseTexture);
    }

    private void ClearKinematicsMeshes()
    {
        _underMesh.VisibleInstanceCount = 0;
        _limbUnderMesh.VisibleInstanceCount = 0;
        _overMesh.VisibleInstanceCount = 0;
        _topDecalMesh.VisibleInstanceCount = 0;
        _iconMesh.VisibleInstanceCount = 0;
        _overlayBarMesh.VisibleInstanceCount = 0;
        _cloudOverlay?.QueueRedraw();
    }

    private void FlushKinematicsMeshes(int underCount, int limbUnderCount, int overCount, int topDecalCount, int iconCount)
    {
        FlushMeshBuffer(_underMesh, ref _underBuffer, underCount, InitialAuxCapacity);
        FlushMeshBuffer(_limbUnderMesh, ref _limbUnderBuffer, limbUnderCount, InitialAuxCapacity);
        FlushMeshBuffer(_overMesh, ref _overBuffer, overCount, InitialAuxCapacity);
        FlushMeshBuffer(_topDecalMesh, ref _topDecalBuffer, topDecalCount, InitialAuxCapacity);
        FlushMeshBuffer(_iconMesh, ref _iconBuffer, iconCount, InitialBodyCapacity);
        if (_cloudOverlay != null)
            _cloudOverlay.Visible = _settings?.RenderClouds == true;
    }

    private static void WriteScaledInstance(
        float[] buf, int idx, int stride, float rotRad, float sx, float sy,
        float x, float y, float r, float g, float b, float a, float mode, int encodedSlot, float flash)
    {
        float cos = MathF.Cos(rotRad);
        float sin = MathF.Sin(rotRad);
        int off = idx * stride;
        buf[off + 0] = cos * sx; buf[off + 1] = -sin * sy; buf[off + 2] = 0f; buf[off + 3] = x;
        buf[off + 4] = sin * sx; buf[off + 5] = cos * sy;  buf[off + 6] = 0f; buf[off + 7] = y;
        if (stride >= 12) { buf[off + 8] = r; buf[off + 9] = g; buf[off + 10] = b; buf[off + 11] = a; }
        if (stride >= 16)
        {
            buf[off + 12] = mode;
            buf[off + 13] = RwMegaAtlasPacker.DecodeLocalCell(encodedSlot);
            buf[off + 14] = RwMegaAtlasPacker.EncodeShaderPageParam(encodedSlot);
            buf[off + 15] = flash;
        }
    }

    private RwUnitDef? GetDefFast(ushort typeId)
    {
        if (typeId == _lastLookupTypeId) return _lastLookupDef;
        _lastLookupTypeId = typeId;
        _lastLookupDef = _world?.Registry?.GetUnitById(typeId);
        return _lastLookupDef;
    }

    private void WriteUnitKinematicsInstances(
        UnitStore store,
        int s,
        UnitVisualSpec spec,
        UnitKinematicsSpec kin,
        UnitKinematicsRuntime? rt,
        float ux, float uy,
        float rawAng,
        float bodyRot,
        float r, float g, float b,
        float alpha, float fogAlpha,
        bool underConst, bool hideShadowAndTurret, bool selected, bool isEnemy,
        float zoomScale,
        float shOffX, float shOffY,
        int stride,
        ref int shadowCount,
        ref int underCount,
        ref int limbUnderCount,
        ref int overCount,
        ref int topDecalCount)
    {
        float timeAlive = store.TimeAlive[s];
        bool isBuilding = spec.IsBuilding;
        float legAng = kin.LockLegRotationWithMainTurret ? store.TurretHeading[s] : store.Heading[s];
        float legCos = MathF.Cos(legAng), legSin = MathF.Sin(legAng);
        float bodyCos = MathF.Cos(rawAng), bodySin = MathF.Sin(rawAng);

        if (!underConst && !hideShadowAndTurret && kin.ShadowDecals != null)
            WriteDecals(kin.ShadowDecals, DecalLayer.Shadow, store, s, rt, ux, uy, rawAng, bodyCos, bodySin, r, g, b, alpha, selected, isEnemy, zoomScale, timeAlive, false, ref underCount, stride, _underMesh, ref _underBuffer, KinematicsCapacity);

        if (kin.BeforeBodyDecals != null && !hideShadowAndTurret)
            WriteDecals(kin.BeforeBodyDecals, DecalLayer.BeforeBody, store, s, rt, ux, uy, rawAng, bodyCos, bodySin, r, g, b, alpha, selected, isEnemy, zoomScale, timeAlive, false, ref underCount, stride, _underMesh, ref _underBuffer, KinematicsCapacity);

        if (kin.Legs != null && !hideShadowAndTurret)
        {
            RwUnitDef? uDef = GetDefFast(store.TypeId[s]);
            float uScale = uDef?.Graphics.ImageScale ?? 1f;
            for (int i = 0; i < kin.Legs.Length; i++)
            {
                ref readonly LegVisualSpec lv = ref kin.Legs[i];
                if (lv.Def.Hidden) continue;

                LimbRuntimeState ls = rt != null && i < rt.Legs.Length ? rt.Legs[i] : default;
                float footRelX = rt != null ? ls.RelX : (legCos * lv.Def.Y - legSin * lv.Def.X) * uScale;
                float footRelY = rt != null ? ls.RelY : (legSin * lv.Def.Y + legCos * lv.Def.X) * uScale;
                float footH = rt != null ? ls.Height : lv.Def.TargetHeight;
                float footDirDeg = rt != null ? ls.DirDeg : (legAng * 180f / MathF.PI + lv.Def.EndDirOffset);
                float animAlpha = rt != null ? ls.AnimAlpha : 1f;
                float limbAlpha = alpha * lv.Def.Alpha * animAlpha;
                if (limbAlpha <= 0.01f) continue;

                float fx = ux + footRelX;
                float fy = uy + footRelY - footH;

                float attOffX = lv.Def.AttachX * uScale;
                float attOffY = lv.Def.AttachY * uScale;
                float ax = ux + legCos * attOffY - legSin * attOffX;
                float ay = uy + legSin * attOffY + legCos * attOffX;

                bool toUnder = lv.Def.DrawUnderAllUnits;
                bool toOver = !toUnder && lv.Def.DrawOverBody;

                if (lv.LegCell > 0 && lv.LegQuadSize > 0f && (!zoomScale.Equals(0f) && (zoomScale >= 0.55f || lv.Def.DrawLegWhenZoomedOut != false)))
                {
                    float dx = fx - ax, dy = fy - ay;
                    float dist = MathF.Sqrt(dx * dx + dy * dy);
                    float segRot = dist > 0.5f ? MathF.Atan2(dy, dx) + MathF.PI * 0.5f : (footDirDeg * MathF.PI / 180f + MathF.PI * 0.5f);
                    float syScale = lv.LegImageHeight > 4f ? lv.LegQuadSize * Math.Clamp(dist / lv.LegImageHeight, 0.25f, 2.2f) : lv.LegQuadSize;
                    float mx = (ax + fx) * 0.5f;
                    float my = (ay + fy) * 0.5f;

                    if (toUnder && underCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_underMesh, ref _underBuffer, underCount, KinematicsCapacity);
                        WriteScaledInstance(_underBuffer, underCount++, stride, segRot, lv.LegQuadSize, syScale, mx, my, r, g, b, limbAlpha, kin.TeamColoringMode, lv.LegCell, 0f);
                    }
                    else if (toOver && overCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_overMesh, ref _overBuffer, overCount, KinematicsCapacity);
                        WriteScaledInstance(_overBuffer, overCount++, stride, segRot, lv.LegQuadSize, syScale, mx, my, r, g, b, limbAlpha, kin.TeamColoringMode, lv.LegCell, 0f);
                    }
                    else if (!toUnder && !toOver && limbUnderCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_limbUnderMesh, ref _limbUnderBuffer, limbUnderCount, KinematicsCapacity);
                        WriteScaledInstance(_limbUnderBuffer, limbUnderCount++, stride, segRot, lv.LegQuadSize, syScale, mx, my, r, g, b, limbAlpha, kin.TeamColoringMode, lv.LegCell, 0f);
                    }
                }

                float footRot = (footDirDeg + (rt != null ? ls.SpinDeg : 0f) + lv.Def.DrawDirOffset) * MathF.PI / 180f + MathF.PI * 0.5f;
                if (lv.FootShadowCell > 0 && !underConst && shadowCount < UnitStore.Capacity)
                {
                    EnsureMeshCapacity(_shadowMesh, ref _shadowBuffer, shadowCount, UnitStore.Capacity);
                    WriteScaledInstance(_shadowBuffer, shadowCount++, stride, footRot, lv.FootShadowQuadSize, lv.FootShadowQuadSize, fx + shOffX, fy + shOffY, 0f, 0f, 0f, 0.34f * fogAlpha, 3f, lv.FootShadowCell, 0f);
                }

                if (lv.FootCell > 0 && lv.FootQuadSize > 0f && (zoomScale >= 0.55f || lv.Def.DrawFootWhenZoomedOut != false))
                {
                    if (toUnder && underCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_underMesh, ref _underBuffer, underCount, KinematicsCapacity);
                        WriteScaledInstance(_underBuffer, underCount++, stride, footRot, lv.FootQuadSize, lv.FootQuadSize, fx, fy, r, g, b, limbAlpha, kin.TeamColoringMode, lv.FootCell, 0f);
                    }
                    else if ((toOver || lv.Def.DrawFootOnTop) && overCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_overMesh, ref _overBuffer, overCount, KinematicsCapacity);
                        WriteScaledInstance(_overBuffer, overCount++, stride, footRot, lv.FootQuadSize, lv.FootQuadSize, fx, fy, r, g, b, limbAlpha, kin.TeamColoringMode, lv.FootCell, 0f);
                    }
                    else if (limbUnderCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_limbUnderMesh, ref _limbUnderBuffer, limbUnderCount, KinematicsCapacity);
                        WriteScaledInstance(_limbUnderBuffer, limbUnderCount++, stride, footRot, lv.FootQuadSize, lv.FootQuadSize, fx, fy, r, g, b, limbAlpha, kin.TeamColoringMode, lv.FootCell, 0f);
                    }
                }
            }
        }

        if (kin.Arms != null && !hideShadowAndTurret)
        {
            RwUnitDef? uDef = GetDefFast(store.TypeId[s]);
            float uScale = uDef?.Graphics.ImageScale ?? 1f;
            for (int i = 0; i < kin.Arms.Length; i++)
            {
                ref readonly ArmVisualSpec av = ref kin.Arms[i];
                if (av.Def.Hidden) continue;
                if (spec.HasDoor && i == 0) continue; // already rendered via _doorMesh

                LimbRuntimeState ar = rt != null && i < rt.Arms.Length ? rt.Arms[i] : default;
                float armRotBase = isBuilding ? 0f : rawAng;
                float aCos = MathF.Cos(armRotBase), aSin = MathF.Sin(armRotBase);
                float endRelX = rt != null ? ar.RelX : (aCos * av.Def.Y - aSin * av.Def.X) * uScale;
                float endRelY = rt != null ? ar.RelY : (aSin * av.Def.Y + aCos * av.Def.X) * uScale;
                float armH = rt != null ? ar.Height : av.Def.TargetHeight;
                float armDir = (rt != null ? ar.DirDeg + ar.SpinDeg : (armRotBase * 180f / MathF.PI + av.Def.EndDirOffset + timeAlive * av.Def.SpinRate * 60f)) + av.Def.DrawDirOffset;
                float armAlpha = alpha * av.Def.Alpha * (rt != null ? ar.AnimAlpha : 1f);
                if (armAlpha <= 0.01f) continue;

                float ax = ux + endRelX;
                float ay = uy + endRelY - armH;
                float rot = armDir * MathF.PI / 180f + (isBuilding ? 0f : MathF.PI * 0.5f);

                if (av.EndShadowCell > 0 && !underConst && shadowCount < UnitStore.Capacity)
                {
                    EnsureMeshCapacity(_shadowMesh, ref _shadowBuffer, shadowCount, UnitStore.Capacity);
                    WriteScaledInstance(_shadowBuffer, shadowCount++, stride, rot, av.EndShadowQuadSize, av.EndShadowQuadSize, ax + shOffX, ay + shOffY, 0f, 0f, 0f, 0.34f * fogAlpha, 3f, av.EndShadowCell, 0f);
                }

                if (av.EndCell > 0 && av.EndQuadSize > 0f)
                {
                    float mode = av.Def.ImageEndTeamColors ? kin.TeamColoringMode : 0f;
                    if (av.Def.DrawUnderAllUnits && underCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_underMesh, ref _underBuffer, underCount, KinematicsCapacity);
                        WriteScaledInstance(_underBuffer, underCount++, stride, rot, av.EndQuadSize, av.EndQuadSize, ax, ay, r, g, b, armAlpha, mode, av.EndCell, 0f);
                    }
                    else if (av.Def.DrawOverBody && overCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_overMesh, ref _overBuffer, overCount, KinematicsCapacity);
                        WriteScaledInstance(_overBuffer, overCount++, stride, rot, av.EndQuadSize, av.EndQuadSize, ax, ay, r, g, b, armAlpha, mode, av.EndCell, 0f);
                    }
                    else if (!av.Def.DrawOverBody && !av.Def.DrawUnderAllUnits && limbUnderCount < KinematicsCapacity)
                    {
                        EnsureMeshCapacity(_limbUnderMesh, ref _limbUnderBuffer, limbUnderCount, KinematicsCapacity);
                        WriteScaledInstance(_limbUnderBuffer, limbUnderCount++, stride, rot, av.EndQuadSize, av.EndQuadSize, ax, ay, r, g, b, armAlpha, mode, av.EndCell, 0f);
                    }
                }
            }
        }

        if (kin.AfterBodyDecals != null && !hideShadowAndTurret)
            WriteDecals(kin.AfterBodyDecals, DecalLayer.AfterBody, store, s, rt, ux, uy, rawAng, bodyCos, bodySin, r, g, b, alpha, selected, isEnemy, zoomScale, timeAlive, underConst, ref overCount, stride, _overMesh, ref _overBuffer, KinematicsCapacity);

        if (kin.OnTopDecals != null && !hideShadowAndTurret)
            WriteDecals(kin.OnTopDecals, DecalLayer.OnTop, store, s, rt, ux, uy, rawAng, bodyCos, bodySin, r, g, b, alpha, selected, isEnemy, zoomScale, timeAlive, underConst, ref topDecalCount, stride, _topDecalMesh, ref _topDecalBuffer, KinematicsCapacity);

        if (kin.BeforeUiDecals != null && !hideShadowAndTurret)
            WriteDecals(kin.BeforeUiDecals, DecalLayer.BeforeUI, store, s, rt, ux, uy, rawAng, bodyCos, bodySin, r, g, b, alpha, selected, isEnemy, zoomScale, timeAlive, underConst, ref topDecalCount, stride, _topDecalMesh, ref _topDecalBuffer, KinematicsCapacity);
    }

    private void WriteDecals(
        DecalVisualSpec[] decals,
        DecalLayer layer,
        UnitStore store,
        int s,
        UnitKinematicsRuntime? rt,
        float ux, float uy,
        float rawAng, float bodyCos, float bodySin,
        float r, float g, float b, float unitAlpha,
        bool selected, bool isEnemy,
        float zoomScale, float timeAlive, bool underConst,
        ref int destCount,
        int stride,
        MultiMesh destMesh,
        ref float[] destBuf,
        int destCap)
    {
        bool alive = store.Hp[s] > 0f;
        int cap = KinematicsCapacity;
        for (int i = 0; i < decals.Length && destCount < cap; i++)
        {
            ref readonly DecalVisualSpec ds = ref decals[i];
            DecalDef d = ds.Def;
            if (d.OnlyInPreview) continue;
            if (d.OnlyWhileAlive && !alive) continue;
            if (d.OnlyWhileActive && underConst) continue;
            if (d.OnlyWithZoomLevelOrMore > 0f && zoomScale < d.OnlyWithZoomLevelOrMore) continue;
            if (d.OnlyWhenSelectedByOwnPlayer && (!selected || isEnemy)) continue;
            if (d.OnlyWhenSelectedByEnemyPlayer && (!selected || !isEnemy)) continue;
            if (d.OnlyWhenSelectedByAnyPlayer && !selected) continue;

            float decAlpha = unitAlpha * EvaluateDecalAlpha(d, store, s, timeAlive);
            if (decAlpha <= 0.01f) continue;

            float bx = ux, by = uy, bAng = rawAng;
            if (d.BasePositionFromTurret >= 0 && _world != null && GetDefFast(store.TypeId[s]) is { } uDef && d.BasePositionFromTurret < uDef.Turrets.Count)
                bAng = _world.Combat.ComputeTurretWorldMount(store, uDef, s, d.BasePositionFromTurret, out bx, out by);
            else if (d.BasePositionFromLegEnd >= 0 && rt != null && d.BasePositionFromLegEnd < rt.Legs.Length)
            {
                bx = ux + rt.Legs[d.BasePositionFromLegEnd].RelX;
                by = uy + rt.Legs[d.BasePositionFromLegEnd].RelY - rt.Legs[d.BasePositionFromLegEnd].Height;
            }

            if (d.AlwaysStartDirAtZero) bAng = 0f;
            float baseCos = MathF.Cos(bAng), baseSin = MathF.Sin(bAng);
            float dx = bx + (baseCos * d.YOffsetRelative - baseSin * d.XOffsetRelative) + d.XOffsetAbsolute;
            float dy = by + (baseSin * d.YOffsetRelative + baseCos * d.XOffsetRelative) + d.YOffsetAbsolute - (d.AlwaysStartHeightAtZero ? 0f : d.HOffset);
            float rot = bAng + (d.DirOffset * MathF.PI / 180f) + (d.AlwaysStartDirAtZero ? 0f : MathF.PI * 0.5f);

            int cell = ds.Cell;
            if (ds.FrameCount > 1)
                cell += d.Frame > 0 ? Math.Clamp(d.Frame, 0, ds.FrameCount - 1) : ((int)(timeAlive * 8f)) % ds.FrameCount;

            if (layer == DecalLayer.Shadow && ds.ShadowCell > 0)
            {
                EnsureMeshCapacity(destMesh, ref destBuf, destCount, destCap);
                WriteScaledInstance(destBuf, destCount++, stride, rot, ds.ShadowQuadSize * d.ImageScaleX, ds.ShadowQuadSize * d.ImageScaleY, dx + 2f, dy + 2f, 0f, 0f, 0f, decAlpha * 0.36f, 3f, ds.ShadowCell, 0f);
                continue;
            }

            if (cell <= 0) continue;
            float cr = d.TeamColors ? r : ((d.ColorArgb >> 16) & 0xFF) / 255f;
            float cg = d.TeamColors ? g : ((d.ColorArgb >> 8) & 0xFF) / 255f;
            float cb = d.TeamColors ? b : (d.ColorArgb & 0xFF) / 255f;
            float ca = decAlpha * (((d.ColorArgb >> 24) & 0xFF) / 255f);
            float mode = d.TeamColors ? (GetDefFast(store.TypeId[s])?.Graphics.TeamColoringMode ?? 0) : 0f;
            EnsureMeshCapacity(destMesh, ref destBuf, destCount, destCap);
            WriteScaledInstance(destBuf, destCount++, stride, rot, ds.QuadSize * d.ImageScaleX, ds.QuadSize * d.ImageScaleY, dx, dy, cr, cg, cb, ca, mode, cell, 0f);
        }
    }

    private static float EvaluateDecalAlpha(DecalDef d, UnitStore store, int s, float timeAlive)
    {
        if (!string.IsNullOrEmpty(d.IsVisibleRaw) &&
            d.IsVisibleRaw.Contains("ammo", StringComparison.OrdinalIgnoreCase) &&
            d.IsVisibleRaw.Contains("<=0", StringComparison.OrdinalIgnoreCase) &&
            store.Ammo[s] > 0)
            return 0f;

        if (!string.IsNullOrEmpty(d.AlphaRaw) && d.AlphaRaw.Contains("cos(", StringComparison.OrdinalIgnoreCase))
            return Math.Clamp(0.45f + 0.35f * MathF.Cos(timeAlive * MathF.PI), 0f, 1f);

        return Math.Clamp(d.Alpha, 0f, 1f);
    }

    private sealed partial class CloudShadowNode : Node2D
    {
        private readonly RwUnitBatchRenderer _owner;
        private Texture2D? _tex;
        private float _offsetX;
        private float _offsetY;

        public CloudShadowNode(RwUnitBatchRenderer owner) => _owner = owner;

        public void SetCloudTexture(Texture2D? tex)
        {
            _tex = tex;
            QueueRedraw();
        }

        public override void _Process(double delta)
        {
            if (_owner._settings?.RenderClouds != true || _tex == null) return;
            float d60 = (float)delta * 60f;
            int w = Math.Max(1, _tex.GetWidth());
            int h = Math.Max(1, _tex.GetHeight());
            _offsetX = (_offsetX + 0.2f * d60) % w;
            _offsetY = (_offsetY + 0.07f * d60) % h;
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_owner._settings?.RenderClouds != true || _tex == null || _owner._camera == null) return;
            const float scale = 3.0f;
            Rect2 view = _owner._camera.GetVisibleWorldRect().Grow(256f);
            float tileW = MathF.Max(64f, _tex.GetWidth() * scale);
            float tileH = MathF.Max(64f, _tex.GetHeight() * scale);
            float startX = MathF.Floor((view.Position.X - _offsetX * scale) / tileW) * tileW + _offsetX * scale;
            float startY = MathF.Floor((view.Position.Y - _offsetY * scale) / tileH) * tileH + _offsetY * scale;
            Color tint = new(0f, 0f, 0f, 40f / 255f); // 1:1 gameFramework.d.b ARGB(-16777216, alpha=40)

            for (float y = startY; y < view.End.Y; y += tileH)
                for (float x = startX; x < view.End.X; x += tileW)
                    DrawTextureRect(_tex, new Rect2(x, y, tileW, tileH), false, tint);
        }
    }
}
