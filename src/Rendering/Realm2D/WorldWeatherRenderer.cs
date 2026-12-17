using System;
using Godot;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// Screen-space 0-alloc GPU <see cref="MultiMeshInstance2D"/> weather renderer for 5 presets
/// (<c>leaf</c>, <c>snow</c>, <c>flower</c>, <c>rain</c>, <c>storm</c>) using <see cref="WorldWeatherSimulator"/>
/// and <see cref="RealmSpriteAtlas"/> (<c>efleaf.png</c>, <c>efsnow.png</c>, <c>efhoa.png</c>).
/// Automatically adapts to the zone under the camera + <see cref="SimCore.Ecology.SeasonDirectorState"/>,
/// while supporting manual overrides.
/// </summary>
public sealed partial class WorldWeatherRenderer : CanvasLayer
{
    private const int Stride = 16;

    private readonly WorldWeatherSimulator _sim = new();
    private readonly int[] _spriteHandles = new int[8];
    private readonly float[] _spriteFrameHeights = new float[8];
    private readonly int[] _spriteFrameCounts = new int[8];

    private RealmSpriteAtlas? _atlas;
    private MultiMesh _mesh = null!;
    private MultiMeshInstance2D _meshNode = null!;
    private ShaderMaterial? _mat;
    private ColorRect _stormOverlay = null!;
    private readonly float[] _buf = new float[WorldWeatherSimulator.MaxParticles * Stride];

    public WorldWeatherSimulator Simulator => _sim;
    public int ActiveWeatherTypeId => _sim.ActiveWeatherTypeId;
    public int ManualOverrideTypeId
    {
        get => _sim.ManualOverrideTypeId;
        set => _sim.ManualOverrideTypeId = value;
    }

    public override void _Ready()
    {
        Layer = 12;
        FollowViewportEnabled = false;

        _stormOverlay = new ColorRect
        {
            Name = "StormAtmosphereOverlay",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Color = new Color(0f, 0f, 0f, 0f)
        };
        _stormOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_stormOverlay);

        Shader? shader = ResourceLoader.Load<Shader>("res://shaders/realm_sprite_instanced.gdshader");
        var quad = new QuadMesh { Size = new Vector2(1f, 1f) };
        _mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = quad,
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = WorldWeatherSimulator.MaxParticles,
            VisibleInstanceCount = 0
        };

        if (shader != null)
            _mat = new ShaderMaterial { Shader = shader };

        _meshNode = new MultiMeshInstance2D
        {
            Name = "WorldWeatherParticlesMultiMesh",
            Multimesh = _mesh,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            Material = _mat
        };
        AddChild(_meshNode);
    }

    public void BindCatalogAndAtlas(RealmMasterCatalog catalog, RealmSpriteAtlas atlas)
    {
        _atlas = atlas;
        _sim.LoadPresets(catalog);
        Array.Fill(_spriteHandles, -1);

        for (int typeId = 1; typeId <= 5; typeId++)
        {
            WeatherEffect? preset = _sim.GetPreset(typeId);
            if (preset == null || string.IsNullOrEmpty(preset.SpriteFile)) continue;

            int handle = atlas.ResolveHandle($"ambient/{preset.SpriteFile}", isWorldDomain: true);
            _spriteHandles[typeId] = handle;
            if (handle >= 0)
            {
                ref readonly RealmAtlasRect r = ref atlas.GetRectRef(handle);
                int fw = Math.Max(1, (int)r.W);
                int fh = Math.Min(fw, Math.Max(1, (int)r.H));
                int frames = Math.Max(1, r.H / fh);
                _spriteFrameHeights[typeId] = fh;
                _spriteFrameCounts[typeId] = frames;
            }
        }

        if (_mat != null)
        {
            _mat.SetShaderParameter("atlas_page_size", (float)RealmSpriteAtlas.PageSize);
            if (atlas.AtlasTextureArray != null)
            {
                _mat.SetShaderParameter("use_atlas_array", true);
                _mat.SetShaderParameter("realm_atlas_array", atlas.AtlasTextureArray);
            }
            else if (atlas.FallbackPage0Texture != null)
            {
                _mat.SetShaderParameter("use_atlas_array", false);
                _meshNode.Texture = atlas.FallbackPage0Texture;
            }
        }
    }

    public void UpdateWeather(
        double delta,
        RwTmxMap? map,
        RwCamera? camera,
        SeasonKind currentSeason,
        bool visibleInWorld)
    {
        if (_mesh == null || _stormOverlay == null) return;

        if (!visibleInWorld || map == null || !map.IsContinentWorld || (camera != null && camera.Zoom.X < 0.25f))
        {
            _mesh.VisibleInstanceCount = 0;
            _stormOverlay.Color = new Color(0f, 0f, 0f, 0f);
            return;
        }

        Vector2 vp = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1280f, 720f);
        float camX = camera?.Position.X ?? map.WorldWidth * 0.5f;
        float camY = camera?.Position.Y ?? map.WorldHeight * 0.5f;

        int targetWeather = _sim.ResolveWeatherForCamera(map, camX, camY, currentSeason);
        _sim.SetTargetWeather(targetWeather, vp.X, vp.Y);
        _sim.Step((float)delta, vp.X, vp.Y);

        int activeType = _sim.ActiveWeatherTypeId;
        float blend = _sim.BlendAlpha;
        if (activeType <= WorldWeatherSimulator.WeatherClear || blend <= 0.01f)
        {
            _mesh.VisibleInstanceCount = 0;
            _stormOverlay.Color = new Color(0f, 0f, 0f, 0f);
            return;
        }

        // Subtle storm darkening + occasional flash
        if (activeType == WorldWeatherSimulator.WeatherStorm)
        {
            float flash = _sim.LightningFlash;
            _stormOverlay.Color = flash > 0.01f
                ? new Color(0.86f, 0.92f, 1.0f, flash * 0.28f)
                : new Color(0.05f, 0.08f, 0.14f, 0.14f * blend);
        }
        else if (activeType == WorldWeatherSimulator.WeatherRain)
        {
            _stormOverlay.Color = new Color(0.06f, 0.09f, 0.16f, 0.07f * blend);
        }
        else
        {
            _stormOverlay.Color = new Color(0f, 0f, 0f, 0f);
        }

        ReadOnlySpan<WorldWeatherParticle> particles = _sim.ActiveParticles;
        int n = particles.Length;
        if (n == 0)
        {
            _mesh.VisibleInstanceCount = 0;
            return;
        }

        int handle = activeType < _spriteHandles.Length ? _spriteHandles[activeType] : -1;
        bool hasSprite = handle >= 0 && _atlas != null;
        int written = 0;

        if (hasSprite)
        {
            ref readonly RealmAtlasRect rect = ref _atlas!.GetRectRef(handle);
            int frameCount = Math.Max(1, _spriteFrameCounts[activeType]);
            int frameH = Math.Max(1, (int)_spriteFrameHeights[activeType]);

            for (int i = 0; i < n; i++)
            {
                ref readonly WorldWeatherParticle p = ref particles[i];
                int f = p.Frame % frameCount;
                if (!_atlas.ResolveSubRegion(handle, 0, f * frameH, rect.W, frameH,
                    out float page, out float u0, out float v0, out float du, out float dv))
                    continue;

                RealmSpriteAtlas.PackCustomUv(page, u0, v0, du, dv, false, false,
                    out float c0, out float c1, out float c2, out float c3);
                WriteQuad(written++, p.X, p.Y, rect.W, frameH, 1f, 1f, 1f, 0.88f * blend,
                    c0, c1, c2, c3, rotRad: 0f);
            }
        }
        else
        {
            float rot = activeType == WorldWeatherSimulator.WeatherStorm ? 0.27f : 0.14f;
            float r = 0.78f, g = 0.87f, b = 1.0f;
            float a = (activeType == WorldWeatherSimulator.WeatherStorm ? 0.62f : 0.48f) * blend;
            for (int i = 0; i < n; i++)
            {
                ref readonly WorldWeatherParticle p = ref particles[i];
                WriteQuad(written++, p.X, p.Y, p.SizeW, p.SizeH, r, g, b, a,
                    0f, 0f, 0f, 0f, rotRad: rot);
            }
        }

        _mesh.VisibleInstanceCount = written;
        if (written > 0)
            RenderingServer.MultimeshSetBuffer(_mesh.GetRid(), _buf);
    }

    private void WriteQuad(
        int index,
        float cx, float cy, float w, float h,
        float r, float g, float b, float a,
        float u0, float v0Packed, float du, float dv,
        float rotRad)
    {
        int off = index * Stride;
        if (rotRad == 0f)
        {
            _buf[off + 0] = w;  _buf[off + 1] = 0f; _buf[off + 2] = 0f; _buf[off + 3] = cx;
            _buf[off + 4] = 0f; _buf[off + 5] = h;  _buf[off + 6] = 0f; _buf[off + 7] = cy;
        }
        else
        {
            float c = MathF.Cos(rotRad), s = MathF.Sin(rotRad);
            _buf[off + 0] = c * w; _buf[off + 1] = -s * h; _buf[off + 2] = 0f; _buf[off + 3] = cx;
            _buf[off + 4] = s * w; _buf[off + 5] =  c * h; _buf[off + 6] = 0f; _buf[off + 7] = cy;
        }
        _buf[off + 8] = r;  _buf[off + 9] = g;  _buf[off + 10] = b; _buf[off + 11] = a;
        _buf[off + 12] = u0; _buf[off + 13] = v0Packed; _buf[off + 14] = du; _buf[off + 15] = dv;
    }
}
