using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>Blittable weather particle state for 0-alloc MultiMesh rendering.</summary>
public struct WorldWeatherParticle
{
    public float X;
    public float Y;
    public float Vx;
    public float Vy;
    public float SizeW;
    public float SizeH;
    public float Phase;
    public byte Frame;
}

/// <summary>
/// Pure-C# simulation + preset resolver across all 5
/// <c>weather_presets.json</c> types (<c>leaf</c>, <c>snow</c>, <c>flower</c>, <c>rain</c>, <c>storm</c>),
/// supporting automatic Zone + <see cref="SeasonDirectorState"/> selection and manual override with 0 heap allocation.
/// </summary>
public sealed class WorldWeatherSimulator
{
    public const int WeatherClear = 0;
    public const int WeatherLeaf = 1;
    public const int WeatherSnow = 2;
    public const int WeatherFlower = 3;
    public const int WeatherRain = 4;
    public const int WeatherStorm = 5;
    public const int MaxParticles = 240;

    private readonly WeatherEffect?[] _presetsByTypeId = new WeatherEffect?[8];
    private readonly WorldWeatherParticle[] _particles = new WorldWeatherParticle[MaxParticles];
    private ulong _rngState = 0x517CC1B727220A95UL;

    public int ActiveWeatherTypeId { get; private set; }
    public int TargetWeatherTypeId { get; private set; }
    /// <summary>-1 = Auto (Zone + Season), 0 = Clear, 1..5 = Forced weather preset.</summary>
    public int ManualOverrideTypeId { get; set; } = -1;
    public int ActiveParticleCount { get; private set; }
    public float BlendAlpha { get; private set; }
    public float LightningFlash { get; private set; }
    public float ViewportWidth { get; private set; } = 1280f;
    public float ViewportHeight { get; private set; } = 720f;
    public int PresetCount { get; private set; }

    public ReadOnlySpan<WorldWeatherParticle> ActiveParticles => _particles.AsSpan(0, ActiveParticleCount);

    public WeatherEffect? GetPreset(int typeId)
        => (uint)typeId < (uint)_presetsByTypeId.Length ? _presetsByTypeId[typeId] : null;

    public void LoadPresets(RealmMasterCatalog catalog)
    {
        Array.Clear(_presetsByTypeId);
        int count = 0;
        WeatherEffect[] all = catalog.AllWeatherPresets;
        for (int i = 0; i < all.Length; i++)
        {
            WeatherEffect p = all[i];
            if ((uint)p.TypeId < (uint)_presetsByTypeId.Length)
            {
                _presetsByTypeId[p.TypeId] = p;
                count++;
            }
        }
        PresetCount = count;
    }

    public void SetSeed(int seed)
    {
        _rngState = ((ulong)(uint)seed << 32) ^ 0x9E3779B97F4A7C15UL;
        if (_rngState == 0) _rngState = 1UL;
    }

    /// <summary>
    /// Resolves effective weather type from camera world center + <see cref="RwTmxMap.WorldZones"/>
    /// combined with <see cref="SeasonDirectorState"/> (or <see cref="ManualOverrideTypeId"/> if set).
    /// </summary>
    public int ResolveWeatherForCamera(
        RwTmxMap? map,
        float camCenterWorldX,
        float camCenterWorldY,
        SeasonKind currentSeason)
    {
        if (ManualOverrideTypeId >= 0)
            return Math.Clamp(ManualOverrideTypeId, WeatherClear, WeatherStorm);

        if (map == null || map.WorldZones.Count == 0)
        {
            return currentSeason switch
            {
                SeasonKind.Winter => WeatherSnow,
                SeasonKind.Autumn => WeatherLeaf,
                SeasonKind.Spring => WeatherFlower,
                _ => WeatherClear
            };
        }

        int tw = map.TileWidth > 0 ? map.TileWidth : WorldWaterAnimation.DefaultTileSize;
        int th = map.TileHeight > 0 ? map.TileHeight : WorldWaterAnimation.DefaultTileSize;
        float camTx = camCenterWorldX / tw;
        float camTy = camCenterWorldY / th;

        // O(24) nearest zone lookup — 0-alloc
        List<WorldZoneMetadata> zones = map.WorldZones;
        int bestIdx = 0;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            WorldZoneMetadata z = zones[i];
            float dx = camTx - z.CenterTileX;
            float dy = camTy - z.CenterTileY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                bestIdx = i;
            }
        }

        WorldZoneMetadata zone = zones[bestIdx];

        // Combine SeasonDirectorState with zone biome/character
        if (currentSeason == SeasonKind.Winter)
        {
            // Volcanic/Desert zones stay clear/stormy; all temperate/forest/village/tundra zones get Snow
            if (zone.CompatBiome != BiomeId.CinderforgeWastes)
                return WeatherSnow;
        }
        else if (currentSeason == SeasonKind.Spring)
        {
            if (zone.IsVillageSafeZone || zone.CompatBiome == BiomeId.WindmillHeartlands)
                return WeatherFlower;
        }
        else if (currentSeason == SeasonKind.Autumn)
        {
            if (zone.CompatBiome is BiomeId.WindmillHeartlands or BiomeId.MycelialCanopy)
                return WeatherLeaf;
        }
        else if (currentSeason == SeasonKind.Summer)
        {
            if (zone.CompatBiome is BiomeId.BrimstoneMarshes or BiomeId.TempestArchipelago)
                return zone.WeatherTypeId == WeatherStorm ? WeatherStorm : WeatherRain;
        }

        return Math.Clamp(zone.WeatherTypeId, WeatherClear, WeatherStorm);
    }

    public void SetTargetWeather(int typeId, float viewportW, float viewportH, bool immediate = false)
    {
        ViewportWidth = MathF.Max(320f, viewportW);
        ViewportHeight = MathF.Max(200f, viewportH);
        TargetWeatherTypeId = Math.Clamp(typeId, WeatherClear, WeatherStorm);

        if (immediate)
        {
            SwitchActiveWeatherImmediate(TargetWeatherTypeId);
            BlendAlpha = ActiveWeatherTypeId > WeatherClear ? 1f : 0f;
        }
        else if (ActiveWeatherTypeId == WeatherClear && TargetWeatherTypeId > WeatherClear)
        {
            SwitchActiveWeatherImmediate(TargetWeatherTypeId);
            BlendAlpha = 0.05f;
        }
    }

    public void Step(float dt, float viewportW, float viewportH)
    {
        if (dt <= 0f) return;
        dt = MathF.Min(dt, 0.1f);
        ViewportWidth = MathF.Max(320f, viewportW);
        ViewportHeight = MathF.Max(200f, viewportH);

        // Smooth crossfade between weather regimes
        if (ActiveWeatherTypeId != TargetWeatherTypeId)
        {
            BlendAlpha = MathF.Max(0f, BlendAlpha - dt * 1.15f);
            if (BlendAlpha <= 0.01f)
            {
                SwitchActiveWeatherImmediate(TargetWeatherTypeId);
                BlendAlpha = ActiveWeatherTypeId > WeatherClear ? 0.02f : 0f;
            }
        }
        else if (ActiveWeatherTypeId > WeatherClear && BlendAlpha < 1f)
        {
            BlendAlpha = MathF.Min(1f, BlendAlpha + dt * 0.90f);
        }

        if (ActiveWeatherTypeId == WeatherClear || ActiveParticleCount == 0)
        {
            LightningFlash = MathF.Max(0f, LightningFlash - dt * 3.5f);
            return;
        }

        // Subtle periodic lightning flash during Storm preset
        if (ActiveWeatherTypeId == WeatherStorm)
        {
            LightningFlash = MathF.Max(0f, LightningFlash - dt * 4.2f);
            if (LightningFlash <= 0.001f && NextFloat01() < dt * 0.16f)
                LightningFlash = 0.45f + NextFloat01() * 0.35f;
        }
        else
        {
            LightningFlash = 0f;
        }

        float w = ViewportWidth;
        float h = ViewportHeight;
        bool swayEnabled = ActiveWeatherTypeId is WeatherLeaf or WeatherSnow or WeatherFlower;
        int n = ActiveParticleCount;

        for (int i = 0; i < n; i++)
        {
            ref WorldWeatherParticle p = ref _particles[i];
            p.Phase += dt * 2.4f;
            float sway = swayEnabled ? MathF.Sin(p.Phase) * 14f : 0f;
            p.X += (p.Vx + sway) * dt;
            p.Y += p.Vy * dt;

            if (p.Y > h + 16f)
            {
                p.Y = -12f - NextFloat01() * 24f;
                p.X = NextFloat01() * w;
            }
            if (p.X < -24f) p.X += w + 48f;
            else if (p.X > w + 24f) p.X -= w + 48f;
        }
    }

    private void SwitchActiveWeatherImmediate(int typeId)
    {
        ActiveWeatherTypeId = typeId;
        if (typeId <= WeatherClear)
        {
            ActiveParticleCount = 0;
            LightningFlash = 0f;
            return;
        }

        WeatherEffect? preset = GetPreset(typeId);
        int divisor = Math.Max(1, preset?.DensityDivisor ?? 2);

        // Scaled smoothly for desktop RTS viewport
        int count = Math.Clamp((int)(ViewportWidth * ViewportHeight / (divisor * 3200f)), 18, MaxParticles);
        if (typeId == WeatherRain)
            count = Math.Clamp((int)(ViewportWidth * ViewportHeight / 9500f), 48, 160);
        else if (typeId == WeatherStorm)
            count = Math.Clamp((int)(ViewportWidth * ViewportHeight / 5500f), 96, MaxParticles);

        ActiveParticleCount = count;
        SpawnParticles(typeId, count);
    }

    private void SpawnParticles(int typeId, int count)
    {
        float w = ViewportWidth;
        float h = ViewportHeight;
        for (int i = 0; i < count; i++)
        {
            float vx, vy, sw, sh;
            switch (typeId)
            {
                case WeatherRain:
                    vx = -35f;
                    vy = 240f + NextFloat01() * 55f;
                    sw = 1.6f;
                    sh = 11f;
                    break;
                case WeatherStorm:
                    vx = -92f;
                    vy = 320f + NextFloat01() * 85f;
                    sw = 2.0f;
                    sh = 15f;
                    break;
                case WeatherLeaf:
                    vx = (NextFloat01() * 28f) - 14f;
                    vy = 35f + NextFloat01() * 35f;
                    sw = 16f;
                    sh = 10f;
                    break;
                case WeatherSnow:
                    vx = (NextFloat01() * 22f) - 11f;
                    vy = 32f + NextFloat01() * 28f;
                    sw = 7f;
                    sh = 7f;
                    break;
                case WeatherFlower:
                    vx = (NextFloat01() * 26f) - 13f;
                    vy = 34f + NextFloat01() * 32f;
                    sw = 10f;
                    sh = 10f;
                    break;
                default:
                    vx = 0f;
                    vy = 45f;
                    sw = 8f;
                    sh = 8f;
                    break;
            }

            _particles[i] = new WorldWeatherParticle
            {
                X = NextFloat01() * w,
                Y = NextFloat01() * h,
                Vx = vx,
                Vy = vy,
                SizeW = sw,
                SizeH = sh,
                Phase = NextFloat01() * MathF.Tau,
                Frame = (byte)(NextUInt() & 3u)
            };
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint NextUInt()
    {
        ulong x = _rngState;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        _rngState = x;
        return (uint)((x * 2685821657736338717UL) >> 32);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private float NextFloat01() => (NextUInt() & 0x00FFFFFFu) / 16777216f;
}
