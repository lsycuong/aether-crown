using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.Rendering;

public partial class RwVfxRenderer
{
    private const int MaxDisplacementWaves = 12;

    private sealed class DisplacementWave
    {
        public Sprite2D Sprite = null!;
        public ShaderMaterial Material = null!;
        public float Elapsed;
        public float Duration;
        public float BaseWorldSize;
        public float OffsetStrength;
        public bool Active;
    }

    private BackBufferCopy? _displacementBackCopy;
    private Node2D? _displacementRoot;
    private Shader? _displacementShader;
    private readonly DisplacementWave[] _displacementPool = new DisplacementWave[MaxDisplacementWaves];

    public int ActiveDisplacementCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _displacementPool.Length; i++)
                if (_displacementPool[i]?.Active == true) n++;
            return n;
        }
    }

    private void InitDisplacementPass()
    {
        _displacementShader = ResourceLoader.Load<Shader>("res://shaders/rw_post_displacement.gdshader");
        _displacementBackCopy = new BackBufferCopy
        {
            Name = "DisplacementBackCopy",
            CopyMode = BackBufferCopy.CopyModeEnum.Rect,
            Visible = false,
            ZIndex = 8
        };
        AddChild(_displacementBackCopy);

        _displacementRoot = new Node2D
        {
            Name = "DisplacementWaves",
            Visible = false,
            ZIndex = 9
        };
        AddChild(_displacementRoot);

        for (int i = 0; i < MaxDisplacementWaves; i++)
        {
            var mat = new ShaderMaterial { Shader = _displacementShader };
            mat.SetShaderParameter("u_offset_by", 0.08f);
            var spr = new Sprite2D
            {
                Name = $"ShockwaveDisp{i}",
                Material = mat,
                Visible = false
            };
            _displacementRoot.AddChild(spr);
            _displacementPool[i] = new DisplacementWave { Sprite = spr, Material = mat };
        }
    }

    private void SpawnDisplacementWave(VfxEvent ev)
    {
        if (_displacementShader == null) return;
        if (_settings is { ShockwaveDisplacement: false }) return;
        bool isNukeScale = ev.Radius >= 150f;
        Texture2D? tex = isNukeScale
            ? (_shockwaveNormal256 ?? _shockwaveNormal128)
            : (ev.Radius >= 90f ? (_shockwaveNormal128 ?? _shockwaveNormal256) : (_shockwaveNormal64 ?? _shockwaveNormal128));
        if (tex == null) return;

        int slot = -1;
        float bestProgress = -1f;
        for (int i = 0; i < MaxDisplacementWaves; i++)
        {
            if (!_displacementPool[i].Active) { slot = i; break; }
            float prog = _displacementPool[i].Elapsed / MathF.Max(0.01f, _displacementPool[i].Duration);
            if (prog > bestProgress) { bestProgress = prog; slot = i; }
        }
        if (slot < 0) return;

        DisplacementWave w = _displacementPool[slot];
        w.Active = true;
        w.Elapsed = 0f;
        w.Duration = MathF.Max(0.25f, ev.DurationSec);
        w.OffsetStrength = isNukeScale ? 0.12f : 0.06f; // gameFramework.d.e 0.12f * cameraZoom
        w.BaseWorldSize = MathF.Max(96f, ev.Radius * (isNukeScale ? 2.4f : 1.9f));
        w.Sprite.Texture = tex;
        w.Sprite.Position = new Vector2(ev.X1, ev.Y1);
        w.Sprite.Visible = true;
        UpdateDisplacementWaveVisual(w);
        SyncDisplacementBackCopyState();
    }

    private void StepDisplacementWaves(float dt)
    {
        bool anyActive = false;
        for (int i = 0; i < MaxDisplacementWaves; i++)
        {
            DisplacementWave w = _displacementPool[i];
            if (w == null || !w.Active) continue;
            w.Elapsed += dt;
            if (w.Elapsed >= w.Duration)
            {
                w.Active = false;
                w.Sprite.Visible = false;
                continue;
            }
            anyActive = true;
            UpdateDisplacementWaveVisual(w);
        }
        if (anyActive || (_displacementBackCopy != null && _displacementBackCopy.Visible))
            SyncDisplacementBackCopyState();
    }

    private void ClearDisplacementWaves()
    {
        for (int i = 0; i < MaxDisplacementWaves; i++)
        {
            DisplacementWave w = _displacementPool[i];
            if (w == null) continue;
            w.Active = false;
            w.Sprite.Visible = false;
        }
        if (_displacementBackCopy != null) _displacementBackCopy.Visible = false;
        if (_displacementRoot != null) _displacementRoot.Visible = false;
    }

    private void SyncDisplacementBackCopyState()
    {
        if (_displacementBackCopy == null || _displacementRoot == null) return;
        if (_settings is { ShockwaveDisplacement: false })
        {
            _displacementBackCopy.Visible = false;
            _displacementRoot.Visible = false;
            return;
        }

        int activeCount = 0;
        float minX = float.MaxValue, minY = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < MaxDisplacementWaves; i++)
        {
            DisplacementWave w = _displacementPool[i];
            if (w == null || !w.Active) continue;
            activeCount++;
            float half = w.BaseWorldSize * 0.72f + 24f;
            Vector2 pos = w.Sprite.Position;
            if (pos.X - half < minX) minX = pos.X - half;
            if (pos.Y - half < minY) minY = pos.Y - half;
            if (pos.X + half > maxX) maxX = pos.X + half;
            if (pos.Y + half > maxY) maxY = pos.Y + half;
        }

        if (activeCount == 0)
        {
            _displacementBackCopy.Visible = false;
            _displacementRoot.Visible = false;
            return;
        }

        _displacementBackCopy.Visible = true;
        _displacementRoot.Visible = true;
        if (activeCount <= 3)
        {
            Rect2 bounds = new(minX, minY, MathF.Max(16f, maxX - minX), MathF.Max(16f, maxY - minY));
            if (_camera != null)
            {
                Rect2 vis = _camera.GetVisibleWorldRect();
                bounds = bounds.Intersection(vis);
                if (bounds.Size.X <= 1f || bounds.Size.Y <= 1f)
                {
                    _displacementBackCopy.Visible = false;
                    return;
                }
            }
            _displacementBackCopy.CopyMode = BackBufferCopy.CopyModeEnum.Rect;
            _displacementBackCopy.Rect = bounds;
        }
        else
        {
            _displacementBackCopy.CopyMode = BackBufferCopy.CopyModeEnum.Viewport;
        }
    }

    private void UpdateDisplacementWaveVisual(DisplacementWave w)
    {
        Texture2D? tex = w.Sprite.Texture;
        if (tex == null) return;

        float t = Math.Clamp(w.Elapsed / MathF.Max(0.01f, w.Duration), 0f, 1f);
        // Matches game_f_dump G=0.5f -> F=3.5f expansion relative to base radius
        float scaleMul = Mathf.Lerp(0.22f, 1.35f, t);
        float targetDiameter = w.BaseWorldSize * scaleMul;
        float texDim = MathF.Max(16f, tex.GetWidth());
        float s = targetDiameter / texDim;
        w.Sprite.Scale = new Vector2(s, s);

        float alpha = Math.Clamp((1f - t) * (t < 0.12f ? (t / 0.12f) : 1f), 0f, 1f);
        w.Sprite.Modulate = new Color(1f, 1f, 1f, alpha * 0.85f);

        float camZoom = _camera != null ? Math.Clamp(_camera.Zoom.X, 0.35f, 1.6f) : 1.0f;
        w.Material.SetShaderParameter("u_offset_by", w.OffsetStrength * camZoom);
    }

    private void EmitWaterWakes()
    {
        if (_world == null || _activeFx.Count >= 700) return;
        UnitStore store = _world.Store;
        RwTmxMap? map = _world.CurrentMap;
        int emitted = 0;
        int count = store.ActiveCount;
        for (int i = 0; i < count && emitted < 48; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & (UnitFlags.CarriedInTransport | UnitFlags.Submerged)) != 0 || store.Height[s] <= -1.0f)
                continue;

            bool isWater = store.MoveType[s] == MovementType.Water;
            bool hasSplast = isWater || (_atlas != null && _atlas.GetVisualSpec(store.TypeId[s]).HasSplastEffect);
            if (!hasSplast) continue;

            float spdSq = store.VelX[s] * store.VelX[s] + store.VelY[s] * store.VelY[s];
            if (spdSq < 64f) continue;

            if (!isWater && map != null)
            {
                int tx = _world.Pathing.WorldToTileX(store.PosX[s]);
                int ty = _world.Pathing.WorldToTileY(store.PosY[s]);
                TileTerrainFlags tf = map.GetTerrainFlags(tx, ty);
                if ((tf & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.ShallowWater)) == 0)
                    continue;
            }

            var wakeEv = new VfxEvent(VfxKind.WaterWake, store.PosX[s], store.PosY[s], store.PosX[s], store.PosY[s], MathF.Max(10f, store.Radius[s] * 1.25f), store.TeamId[s], 0.5f);
            _activeFx.Add(AcquireVisualFx(in wakeEv, 0.5f));
            emitted++;
        }
    }
}
