using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// GPU <see cref="MultiMeshInstance2D"/> batch renderer for world <c>table_item.json</c> props (363 templates,
/// Y-Sorted by <c>BottomY</c>) and World Map Ambient Effects (<c>eff_inmap0.png</c>, <c>eff_50..58.json</c>,
/// <c>msg_eff_*.json</c> split by <c>layer 0</c> below units / <c>layer &gt;= 1</c> above units).
/// Zero heap allocations in per-frame rendering hot paths.
/// </summary>
public sealed partial class WorldPropBatchRenderer : Node2D
{
    private const int InitialPropCapacity = 4096;
    private const int MaxPropCapacity = 16384;
    private const int InitialEffectCapacity = 512;
    private const int MaxEffectCapacity = 4096;
    private const int Stride = 16;

    private readonly WorldPropAndEffectBatcher _batcher = new(MaxPropCapacity);
    private readonly WorldAmbientEffectSectorIndex _effectIndex = new();
    private readonly Dictionary<int, (int TexHandle, PartSpriteFrameData Parts)> _ambientEffects = new();
    private int _inmapHandle = -1;

    private RealmSpriteAtlas? _atlas;
    private RwTmxMap? _map;
    private Shader? _realmShader;

    private MultiMesh _propMesh = null!;
    private MultiMeshInstance2D _propNode = null!;
    private ShaderMaterial? _propMat;
    private float[] _propBuf = new float[InitialPropCapacity * Stride];

    private MultiMesh _effBelowMesh = null!;
    private MultiMeshInstance2D _effBelowNode = null!;
    private ShaderMaterial? _effBelowMat;
    private float[] _effBelowBuf = new float[InitialEffectCapacity * Stride];

    private MultiMesh _effAboveMesh = null!;
    private MultiMeshInstance2D _effAboveNode = null!;
    private ShaderMaterial? _effAboveMat;
    private float[] _effAboveBuf = new float[InitialEffectCapacity * Stride];

    private int _lastPropVer = -1;
    private int _lastPropFogVer = -1;
    private long _lastPropClockStep = -1;
    private Vector2 _lastPropCamPos = new(float.NaN, float.NaN);
    private float _lastPropCamZoom = -1f;

    private double _effAnimAccum;
    private int _effTick;

    /// <summary>
    /// Set true in Phase 06 when the Unified Character/Mount/Pet/Monster/NPC/Prop Y-Sort renderer
    /// consumes <see cref="CollectVisiblePropsForYSort"/> directly to avoid double-drawing props.
    /// </summary>
    public bool UnifiedCharacterPropYSortActive { get; set; }

    public int VisiblePropCount => _propMesh?.VisibleInstanceCount ?? 0;
    public int VisibleEffectBelowCount => _effBelowMesh?.VisibleInstanceCount ?? 0;
    public int VisibleEffectAboveCount => _effAboveMesh?.VisibleInstanceCount ?? 0;
    public WorldPropAndEffectBatcher Batcher => _batcher;

    public override void _Ready()
    {
        _realmShader = ResourceLoader.Load<Shader>("res://shaders/realm_sprite_instanced.gdshader");
        var quad = new QuadMesh { Size = new Vector2(1f, 1f) };

        (_propMesh, _propNode, _propMat) = CreateBatch("WorldPropsYSortMultiMesh", quad, _realmShader, InitialPropCapacity, zIndex: 0);
        (_effBelowMesh, _effBelowNode, _effBelowMat) = CreateBatch("WorldEffectsBelowMultiMesh", quad, _realmShader, InitialEffectCapacity, zIndex: -1);
        (_effAboveMesh, _effAboveNode, _effAboveMat) = CreateBatch("WorldEffectsAboveMultiMesh", quad, _realmShader, InitialEffectCapacity, zIndex: 4);

        AddChild(_effBelowNode);
        AddChild(_propNode);
        AddChild(_effAboveNode);
    }

    private static (MultiMesh Mesh, MultiMeshInstance2D Node, ShaderMaterial? Mat) CreateBatch(
        string name, QuadMesh quad, Shader? shader, int capacity, int zIndex)
    {
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = quad,
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = capacity,
            VisibleInstanceCount = 0
        };
        ShaderMaterial? mat = shader != null ? new ShaderMaterial { Shader = shader } : null;
        var node = new MultiMeshInstance2D
        {
            Name = name,
            Multimesh = mesh,
            ZIndex = zIndex,
            TextureFilter = TextureFilterEnum.Nearest,
            Material = mat
        };
        return (mesh, node, mat);
    }

    public void BindAssets(RwAssetVfs vfs, RealmMasterCatalog catalog, RealmSpriteAtlas atlas)
    {
        _atlas = atlas;
        _batcher.BindTemplates(catalog, path => atlas.ResolveHandle(path, isWorldDomain: true), atlas.Packer);
        _inmapHandle = atlas.ResolveHandle("ambient/eff_inmap0.png", isWorldDomain: true);
        LoadAmbientEffectCatalog(vfs, catalog, atlas);

        ApplyAtlasToMaterial(_propMat, _propNode, atlas);
        ApplyAtlasToMaterial(_effBelowMat, _effBelowNode, atlas);
        ApplyAtlasToMaterial(_effAboveMat, _effAboveNode, atlas);
    }

    public void BindMap(RwTmxMap? map)
    {
        _map = map;
        _lastPropVer = -1;
        _lastPropCamZoom = -1f;
        _effTick = 0;
        _effAnimAccum = 0.0;

        if (map == null || !map.IsContinentWorld)
        {
            ClearMap();
            return;
        }
        _effectIndex.Build(map.WorldEffects, map.Width, map.Height);
    }

    public void ClearMap()
    {
        _map = null;
        if (_propMesh != null) _propMesh.VisibleInstanceCount = 0;
        if (_effBelowMesh != null) _effBelowMesh.VisibleInstanceCount = 0;
        if (_effAboveMesh != null) _effAboveMesh.VisibleInstanceCount = 0;
    }

    /// <summary>
    /// 0-alloc entry point for Phase 03 <see cref="WorldPropBatchRenderer"/> and Phase 06 Unified Y-Sort Pipeline.
    /// </summary>
    public int CollectVisiblePropsForYSort(
        Rect2 viewRect,
        BuildingAndPropStore? liveProps,
        Span<WorldYSortSpriteItem> outputBuffer,
        FogOfWarSystem? fog = null,
        int viewerAlliance = -1,
        bool filterByFog = false,
        float nightFactor = 0f,
        bool sortOutput = true)
    {
        if (_map == null || !_map.IsContinentWorld) return 0;
        return _batcher.CollectVisiblePropsForYSort(
            _map,
            liveProps,
            viewRect.Position.X,
            viewRect.Position.Y,
            viewRect.End.X,
            viewRect.End.Y,
            outputBuffer,
            fog,
            viewerAlliance,
            filterByFog,
            nightFactor,
            sortOutput);
    }

    public void SyncProps(
        RwTmxMap map,
        BuildingAndPropStore props,
        WorldClock clock,
        FogOfWarSystem? fog,
        int viewerAlliance,
        bool filterByFog,
        RwCamera? camera)
    {
        if (_propMesh == null) return;
        if (UnifiedCharacterPropYSortActive || !map.IsContinentWorld)
        {
            _propMesh.VisibleInstanceCount = 0;
            return;
        }

        float zoom = camera?.Zoom.X ?? 1f;
        if (zoom < 0.24f)
        {
            _propMesh.VisibleInstanceCount = 0;
            return;
        }

        var tintVec = new Vector3(clock.TintR, clock.TintG, clock.TintB);
        if (_propMat != null)
        {
            _propMat.SetShaderParameter("day_night_tint", tintVec);
            _propMat.SetShaderParameter("night_factor", clock.NightFactor);
            _propMat.SetShaderParameter("blood_eclipse", clock.BloodEclipseIntensity);
        }

        Vector2 camPos = camera?.Position ?? Vector2.Zero;
        long clockStep = (long)(clock.NormalizedTime * 200f);
        int fogVer = fog?.Version ?? 0;

        if (_lastPropVer == props.Version &&
            _lastPropFogVer == fogVer &&
            _lastPropClockStep == clockStep &&
            _lastPropCamPos == camPos &&
            MathF.Abs(_lastPropCamZoom - zoom) < 0.001f)
        {
            return;
        }

        _lastPropVer = props.Version;
        _lastPropFogVer = fogVer;
        _lastPropClockStep = clockStep;
        _lastPropCamPos = camPos;
        _lastPropCamZoom = zoom;

        Rect2 view = camera != null
            ? camera.GetVisibleWorldRect().Grow(160f)
            : new Rect2(0f, 0f, 4096f, 4096f);

        int count = _batcher.CollectVisiblePropsIntoScratch(
            map,
            props,
            view.Position.X,
            view.Position.Y,
            view.End.X,
            view.End.Y,
            fog,
            viewerAlliance,
            filterByFog,
            clock.NightFactor,
            sortOutput: true);

        if (count > MaxPropCapacity) count = MaxPropCapacity;
        GrowBufferIfNeeded(_propMesh, ref _propBuf, count, MaxPropCapacity);

        ReadOnlySpan<WorldYSortSpriteItem> items = _batcher.ScratchItems;
        for (int i = 0; i < count; i++)
        {
            ref readonly WorldYSortSpriteItem it = ref items[i];
            float cx = it.DrawX + it.Width * 0.5f;
            float cy = it.DrawY + it.Height * 0.5f;
            RealmSpriteAtlas.PackCustomUv(it.AtlasPage, it.U0, it.V0, it.Du, it.Dv,
                it.FlipX != 0, it.HitFlash > 0,
                out float c0, out float c1, out float c2, out float c3);

            WriteQuad(_propBuf, i, cx, cy, it.Width, it.Height,
                it.TintR, it.TintG, it.TintB, it.Alpha, c0, c1, c2, c3);
        }

        _propMesh.VisibleInstanceCount = count;
        if (count > 0)
            RenderingServer.MultimeshSetBuffer(_propMesh.GetRid(), _propBuf);
    }

    public void StepEffectsAnimation(
        double delta,
        RwCamera? camera,
        float tintR,
        float tintG,
        float tintB,
        float nightFactor,
        float eclipseFactor)
    {
        if (_map == null || !_map.IsContinentWorld || _atlas == null || _effBelowMesh == null || _effAboveMesh == null)
            return;

        float zoom = camera?.Zoom.X ?? 1f;
        if (zoom < 0.28f || _effectIndex.TotalCount == 0)
        {
            _effBelowMesh.VisibleInstanceCount = 0;
            _effAboveMesh.VisibleInstanceCount = 0;
            return;
        }

        const double step = 1.0 / 12.0; // 12 FPS ambient particle cadence
        _effAnimAccum += delta;
        if (_effAnimAccum >= step)
        {
            int adv = (int)(_effAnimAccum / step);
            _effAnimAccum -= adv * step;
            _effTick += adv;
        }

        var tintVec = new Vector3(tintR, tintG, tintB);
        _effBelowMat?.SetShaderParameter("day_night_tint", tintVec);
        _effBelowMat?.SetShaderParameter("night_factor", nightFactor);
        _effBelowMat?.SetShaderParameter("blood_eclipse", eclipseFactor);
        _effAboveMat?.SetShaderParameter("day_night_tint", tintVec);
        _effAboveMat?.SetShaderParameter("night_factor", nightFactor);
        _effAboveMat?.SetShaderParameter("blood_eclipse", eclipseFactor);

        Rect2 view = camera != null
            ? camera.GetVisibleWorldRect().Grow(192f)
            : new Rect2(0f, 0f, _map.WorldWidth, _map.WorldHeight);

        int tw = _map.TileWidth > 0 ? _map.TileWidth : WorldWaterAnimation.DefaultTileSize;
        int th = _map.TileHeight > 0 ? _map.TileHeight : WorldWaterAnimation.DefaultTileSize;
        int secPxW = _effectIndex.SectorSize * tw;
        int secPxH = _effectIndex.SectorSize * th;

        int minSx = Math.Clamp((int)MathF.Floor(view.Position.X / secPxW), 0, _effectIndex.SectorsX - 1);
        int maxSx = Math.Clamp((int)MathF.Floor(view.End.X / secPxW), 0, _effectIndex.SectorsX - 1);
        int minSy = Math.Clamp((int)MathF.Floor(view.Position.Y / secPxH), 0, _effectIndex.SectorsY - 1);
        int maxSy = Math.Clamp((int)MathF.Floor(view.End.Y / secPxH), 0, _effectIndex.SectorsY - 1);

        float minX = view.Position.X, maxX = view.End.X;
        float minY = view.Position.Y, maxY = view.End.Y;

        List<WorldAmbientEffect> effects = _map.WorldEffects;
        int belowCount = 0;
        int aboveCount = 0;

        for (int sy = minSy; sy <= maxSy; sy++)
        {
            for (int sx = minSx; sx <= maxSx; sx++)
            {
                ReadOnlySpan<int> indices = _effectIndex.GetSectorIndices(sx, sy);
                for (int i = 0; i < indices.Length; i++)
                {
                    WorldAmbientEffect e = effects[indices[i]];
                    if (e.WorldX < minX || e.WorldX > maxX || e.WorldY < minY || e.WorldY > maxY)
                        continue;

                    bool isAbove = e.Layer >= 1;
                    if (isAbove && aboveCount >= MaxEffectCapacity) continue;
                    if (!isAbove && belowCount >= MaxEffectCapacity) continue;

                    if (_ambientEffects.TryGetValue(e.EffectId, out var effData) &&
                        effData.Parts.Sequence.Count > 0 && effData.Parts.Frames.Count > 0)
                    {
                        int seqIdx = (_effTick + e.TileX + e.TileY) % effData.Parts.Sequence.Count;
                        int frameIdx = effData.Parts.Sequence[seqIdx];
                        if ((uint)frameIdx >= (uint)effData.Parts.Frames.Count) frameIdx = 0;
                        IReadOnlyList<PartFrameElement> parts = effData.Parts.Frames[frameIdx];

                        for (int p = 0; p < parts.Count; p++)
                        {
                            PartFrameElement pe = parts[p];
                            if ((uint)pe.RegionIndex >= (uint)effData.Parts.SpriteRegions.Count) continue;
                            PartSpriteRegion reg = effData.Parts.SpriteRegions[pe.RegionIndex];
                            if (!_atlas.ResolveSubRegion(effData.TexHandle, reg.X, reg.Y, reg.W, reg.H,
                                out float page, out float u0, out float v0, out float du, out float dv))
                                continue;

                            float cx = e.WorldX + pe.Dx + reg.W * 0.5f;
                            float cy = e.WorldY + pe.Dy + reg.H * 0.5f;
                            RealmSpriteAtlas.PackCustomUv(page, u0, v0, du, dv,
                                false, false, out float c0, out float c1, out float c2, out float c3);
                            PushEffectQuad(isAbove, cx, cy, reg.W, reg.H, 1.05f, 1.05f, 1.05f, 0.95f,
                                c0, c1, c2, c3, ref belowCount, ref aboveCount);
                        }
                    }
                    else if (_inmapHandle >= 0)
                    {
                        // Small ambient map point (eff_inmap0.png: 16x32 -> 2 frames of 16x16)
                        int frame = ((_effTick >> 1) + e.TileX + e.TileY) & 1;
                        if (_atlas.ResolveSubRegion(_inmapHandle, 0, frame * 16, 16, 16,
                            out float page, out float u0, out float v0, out float du, out float dv))
                        {
                            (float er, float eg, float eb) = ResolveInMapEffectTint(e.EffectId);
                            float pulse = 0.85f + 0.15f * MathF.Sin((_effTick * 0.35f) + e.TileX);
                            RealmSpriteAtlas.PackCustomUv(page, u0, v0, du, dv,
                                false, false, out float c0, out float c1, out float c2, out float c3);
                            PushEffectQuad(isAbove, e.WorldX, e.WorldY, 16f, 16f, er, eg, eb, pulse,
                                c0, c1, c2, c3, ref belowCount, ref aboveCount);
                        }
                    }
                }
            }
        }

        _effBelowMesh.VisibleInstanceCount = belowCount;
        if (belowCount > 0)
            RenderingServer.MultimeshSetBuffer(_effBelowMesh.GetRid(), _effBelowBuf);

        _effAboveMesh.VisibleInstanceCount = aboveCount;
        if (aboveCount > 0)
            RenderingServer.MultimeshSetBuffer(_effAboveMesh.GetRid(), _effAboveBuf);
    }

    private void PushEffectQuad(
        bool isAbove, float cx, float cy, float w, float h,
        float r, float g, float b, float a,
        float u0, float v0Packed, float du, float dv,
        ref int belowCount, ref int aboveCount)
    {
        if (isAbove)
        {
            if (aboveCount >= MaxEffectCapacity) return;
            GrowBufferIfNeeded(_effAboveMesh, ref _effAboveBuf, aboveCount + 1, MaxEffectCapacity);
            WriteQuad(_effAboveBuf, aboveCount++, cx, cy, w, h, r, g, b, a, u0, v0Packed, du, dv);
        }
        else
        {
            if (belowCount >= MaxEffectCapacity) return;
            GrowBufferIfNeeded(_effBelowMesh, ref _effBelowBuf, belowCount + 1, MaxEffectCapacity);
            WriteQuad(_effBelowBuf, belowCount++, cx, cy, w, h, r, g, b, a, u0, v0Packed, du, dv);
        }
    }

    private static (float R, float G, float B) ResolveInMapEffectTint(int effectId) => effectId switch
    {
        4 or 17 or 18 => (1.35f, 0.88f, 0.42f), // Campfire / torch glow
        6 or 34 => (0.68f, 1.15f, 1.40f),       // Portal / shrine aura
        _ => (1.05f, 1.18f, 0.85f)              // Fireflies / forest motes
    };

    private void LoadAmbientEffectCatalog(RwAssetVfs vfs, RealmMasterCatalog catalog, RealmSpriteAtlas atlas)
    {
        _ambientEffects.Clear();
        AmbientConfig? cfg = catalog.AmbientConfig;
        if (cfg == null) return;

        for (int i = 0; i < cfg.JarEffects.Length; i++)
            TryRegisterPartEffect(vfs, atlas, cfg.JarEffects[i], $"ambient/eff_{cfg.JarEffects[i]}.json");

        for (int i = 0; i < cfg.ServerMapEffects.Length; i++)
            TryRegisterPartEffect(vfs, atlas, cfg.ServerMapEffects[i], $"ambient/msg_eff_{cfg.ServerMapEffects[i]}.json");
    }

    private void TryRegisterPartEffect(RwAssetVfs vfs, RealmSpriteAtlas atlas, int effId, string jsonRelPath)
    {
        if (_ambientEffects.ContainsKey(effId)) return;
        string fullJson = RealmVfsBridge.ResolveWorldPath(jsonRelPath);
        if (!vfs.Exists(fullJson)) return;

        int texHandle = atlas.ResolveHandle($"monsters/effects/113_{effId}.png", isWorldDomain: true);
        if (texHandle < 0) return;

        PartSpriteFrameData? parts = JsonSerializer.Deserialize<PartSpriteFrameData>(
            vfs.ReadAllText(fullJson), RealmVfsBridge.JsonOptions);
        if (parts == null || parts.Frames.Count == 0 || parts.SpriteRegions.Count == 0) return;

        _ambientEffects[effId] = (texHandle, parts);
    }

    private static void ApplyAtlasToMaterial(ShaderMaterial? mat, MultiMeshInstance2D node, RealmSpriteAtlas atlas)
    {
        if (mat == null) return;
        mat.SetShaderParameter("atlas_page_size", (float)RealmSpriteAtlas.PageSize);
        if (atlas.AtlasTextureArray != null)
        {
            mat.SetShaderParameter("use_atlas_array", true);
            mat.SetShaderParameter("realm_atlas_array", atlas.AtlasTextureArray);
        }
        else if (atlas.FallbackPage0Texture != null)
        {
            mat.SetShaderParameter("use_atlas_array", false);
            node.Texture = atlas.FallbackPage0Texture;
        }
    }

    private static void GrowBufferIfNeeded(MultiMesh mesh, ref float[] buf, int needed, int maxCap)
    {
        if (needed <= mesh.InstanceCount && buf.Length >= needed * Stride) return;
        int nextCap = Math.Max(1, mesh.InstanceCount);
        while (nextCap < needed && nextCap < maxCap) nextCap = Math.Min(maxCap, nextCap * 2);
        if (buf.Length < nextCap * Stride) Array.Resize(ref buf, nextCap * Stride);
        if (mesh.InstanceCount < nextCap) mesh.InstanceCount = nextCap;
    }

    private static void WriteQuad(
        float[] buf, int index,
        float cx, float cy, float w, float h,
        float r, float g, float b, float a,
        float u0, float v0Packed, float du, float dv)
    {
        int off = index * Stride;
        buf[off + 0] = w;  buf[off + 1] = 0f; buf[off + 2] = 0f; buf[off + 3] = cx;
        buf[off + 4] = 0f; buf[off + 5] = h;  buf[off + 6] = 0f; buf[off + 7] = cy;
        buf[off + 8] = r;  buf[off + 9] = g;  buf[off + 10] = b; buf[off + 11] = a;
        buf[off + 12] = u0; buf[off + 13] = v0Packed; buf[off + 14] = du; buf[off + 15] = dv;
    }
}
