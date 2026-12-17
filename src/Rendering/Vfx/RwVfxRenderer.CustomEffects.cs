using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

/// <summary>
/// Runtime particle simulator and renderer for custom INI [effect_*] definitions
/// (life, scaleFrom/scaleTo, alpha, fadeIn/fadeOut, attachedToUnit, drawUnderUnits,
/// relative/absolute speed, physics gravity, createWhenZoomedOut).
/// </summary>
public partial class RwVfxRenderer
{
    private sealed class ActiveCustomParticle
    {
        public CustomEffectEvent Ev;
        public float X;
        public float Y;
        public float H;
        public float Vx;
        public float Vy;
        public float Vh;
        public float Elapsed;
        public float DelayRemaining;
        public float OffsetX;
        public float OffsetY;
    }

    private readonly List<ActiveCustomParticle> _customParticles = new(256);
    private readonly Stack<ActiveCustomParticle> _customParticlePool = new(256);
    private readonly Dictionary<string, Texture2D?> _customEffectTexCache = new(StringComparer.OrdinalIgnoreCase);
    private int _consumedCustomFxCount;

    private ActiveCustomParticle AcquireCustomParticle()
        => _customParticlePool.Count > 0 ? _customParticlePool.Pop() : new ActiveCustomParticle();

    private void ClearCustomParticles()
    {
        for (int i = 0; i < _customParticles.Count; i++)
            _customParticlePool.Push(_customParticles[i]);
        _customParticles.Clear();
    }

    private void StepCustomParticles(float fdt)
    {
        if (_world == null) return;

        var src = _world.Combat.RecentCustomEffects;
        if (src.Count < _consumedCustomFxCount) _consumedCustomFxCount = 0;

        float zoomScale = _camera?.Zoom.X ?? 1f;
        bool zoomedOut = zoomScale < 0.45f;

        while (_consumedCustomFxCount < src.Count)
        {
            CustomEffectEvent ev = src[_consumedCustomFxCount++];
            if (zoomedOut && !ev.CreateWhenZoomedOut) continue;

            ActiveCustomParticle p;
            if (_customParticles.Count >= 512)
            {
                p = _customParticles[0];
                _customParticles[0] = _customParticles[_customParticles.Count - 1];
                _customParticles.RemoveAt(_customParticles.Count - 1);
            }
            else
            {
                p = AcquireCustomParticle();
            }

            float offX = 0f, offY = 0f;
            if (ev.AttachedToUnit && ev.AttachedSlot >= 0 &&
                _world.Store.IsAlive(new UnitHandle(ev.AttachedSlot, ev.AttachedGen)))
            {
                offX = ev.X - _world.Store.PosX[ev.AttachedSlot];
                offY = ev.Y - _world.Store.PosY[ev.AttachedSlot];
            }

            p.Ev = ev;
            p.X = ev.X;
            p.Y = ev.Y;
            p.H = ev.H;
            p.Vx = ev.Vx;
            p.Vy = ev.Vy;
            p.Vh = ev.Vh;
            p.Elapsed = 0f;
            p.DelayRemaining = ev.DelayedStartTimerSeconds;
            p.OffsetX = offX;
            p.OffsetY = offY;
            _customParticles.Add(p);
        }

        UnitStore store = _world.Store;
        for (int i = _customParticles.Count - 1; i >= 0; i--)
        {
            ActiveCustomParticle p = _customParticles[i];
            if (p.DelayRemaining > 0f)
            {
                p.DelayRemaining -= fdt;
                continue;
            }

            p.Elapsed += fdt;
            if (p.Elapsed >= p.Ev.LifeSeconds)
            {
                _customParticlePool.Push(p);
                int last = _customParticles.Count - 1;
                if (i != last) _customParticles[i] = _customParticles[last];
                _customParticles.RemoveAt(last);
                continue;
            }

            if (p.Ev.AttachedToUnit && p.Ev.AttachedSlot >= 0)
            {
                if (store.IsAlive(new UnitHandle(p.Ev.AttachedSlot, p.Ev.AttachedGen)))
                {
                    p.X = store.PosX[p.Ev.AttachedSlot] + p.OffsetX;
                    p.Y = store.PosY[p.Ev.AttachedSlot] + p.OffsetY;
                }
                else if (!p.Ev.LiveAfterAttachedDies)
                {
                    _customParticlePool.Push(p);
                    int last = _customParticles.Count - 1;
                    if (i != last) _customParticles[i] = _customParticles[last];
                    _customParticles.RemoveAt(last);
                    continue;
                }
            }
            else
            {
                p.X += p.Vx * fdt;
                p.Y += p.Vy * fdt;
                if (p.Ev.Physics)
                {
                    p.Vh -= 180f * p.Ev.PhysicsGravity * fdt;
                    p.H += p.Vh * fdt;
                    if (p.H < 0f)
                    {
                        p.H = 0f;
                        p.Vh = -p.Vh * 0.35f;
                        p.Vx *= 0.7f;
                        p.Vy *= 0.7f;
                    }
                }
                else
                {
                    p.H += p.Vh * fdt;
                }
            }
        }
    }

    private void DrawCustomParticles(bool drawUnderUnitsPass)
    {
        if (_customParticles.Count == 0) return;

        for (int i = 0; i < _customParticles.Count; i++)
        {
            ActiveCustomParticle p = _customParticles[i];
            if (p.DelayRemaining > 0f) continue;
            if (p.Ev.DrawUnderUnits != drawUnderUnitsPass) continue;

            float life = MathF.Max(0.01f, p.Ev.LifeSeconds);
            float tNorm = Math.Clamp(p.Elapsed / life, 0f, 1f);

            float alpha = p.Ev.Alpha;
            if (p.Ev.FadeInTimeSeconds > 0f && p.Elapsed < p.Ev.FadeInTimeSeconds)
                alpha *= Math.Clamp(p.Elapsed / p.Ev.FadeInTimeSeconds, 0f, 1f);
            if (p.Ev.FadeOut)
                alpha *= Math.Clamp(1f - tNorm, 0f, 1f);
            if (alpha <= 0.01f) continue;

            float scale = p.Ev.ScaleFrom + (p.Ev.ScaleTo - p.Ev.ScaleFrom) * tNorm;
            Vector2 pos = new(p.X, p.Y - MathF.Max(0f, p.H));
            Color tint = UnpackRgba(p.Ev.ColorRgba, alpha);

            Texture2D? tex = ResolveCustomEffectTexture(p.Ev.ResolvedImagePath);
            if (tex != null)
            {
                float w = MathF.Max(8f, (tex.GetWidth() / MathF.Max(1, p.Ev.TotalFrames)) * scale);
                float h = MathF.Max(8f, tex.GetHeight() * scale);
                DrawSetTransform(pos, p.Ev.HeadingRad, Vector2.One);
                DrawTextureRect(tex, new Rect2(-w * 0.5f, -h * 0.5f, w, h), false, tint);
                DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
            }
            else
            {
                DrawCircle(pos, MathF.Max(3f, 10f * scale), tint);
            }
        }
    }

    private Texture2D? ResolveCustomEffectTexture(string? resolvedPath)
    {
        if (string.IsNullOrEmpty(resolvedPath) || _vfs == null) return null;
        if (_customEffectTexCache.TryGetValue(resolvedPath, out Texture2D? cached))
            return cached;
        Texture2D? loaded = LoadSingleTexture(_vfs, resolvedPath);
        _customEffectTexCache[resolvedPath] = loaded;
        return loaded;
    }

    private void DrawTexturedBeam(VfxEvent e, Vector2 p1, Vector2 p2, Color tint, float alpha)
    {
        Texture2D? beamTex = _beam2Tex ?? _beam1Tex;
        if (e.UnitTypeId > 0 && _registry?.GetUnitById(e.UnitTypeId) is { } def && e.TurretIndex < def.Turrets.Count)
        {
            string pName = def.Turrets[e.TurretIndex].ProjectileName;
            ProjectileDef? pd = !string.IsNullOrEmpty(pName) && def.ProjectilesByName.TryGetValue(pName, out var found) ? found : (def.Projectiles.Count > 0 ? def.Projectiles[0] : null);
            if (pd != null && !string.IsNullOrEmpty(pd.ResolvedBeamImagePath) && _beamTextures.TryGetValue(pd.ResolvedBeamImagePath, out var bt))
                beamTex = bt;
        }
        Vector2 d = p2 - p1;
        float len = d.Length();
        if (beamTex != null && len > 2f)
        {
            float ang = d.Angle();
            DrawSetTransform(p1, ang - MathF.PI * 0.5f, Vector2.One);
            float w = MathF.Max(14f, e.Radius * 4f);
            DrawTextureRect(beamTex, new Rect2(-w * 0.5f, 0f, w, len), false, new Color(tint.R, tint.G, tint.B, alpha));
            DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
            if (_beamStartTex != null) DrawCenteredTex(_beamStartTex, p1, w * 1.4f, tint);
            if (_beamEndTex != null) DrawCenteredTex(_beamEndTex, p2, w * 1.6f, tint);
        }
        else
        {
            DrawLine(p1, p2, new Color(tint.R, tint.G, tint.B, alpha * 0.45f), 6f);
            DrawLine(p1, p2, new Color(1f, 0.9f, 0.95f, alpha), 2.5f);
            DrawCircle(p2, 6f, tint);
        }
    }

    private void DrawAnimatedLightning(ActiveVisualFx fx, Vector2 p1, Vector2 p2, Color tint, float alpha, float tNorm)
    {
        Vector2 delta = p2 - p1;
        float dist = delta.Length();
        int segs = dist < 100f ? 10 : (dist < 200f ? 15 : 20);
        Vector2 perp = dist > 0.01f ? new(-delta.Y / dist, delta.X / dist) : Vector2.Right;
        Vector2 prev = p1;
        Color outerCol = new(tint.R, tint.G, tint.B, alpha * 0.5f);
        Color coreCol = new(0.92f, 0.97f, 1f, alpha);
        for (int s = 1; s <= segs; s++)
        {
            float frac = (float)s / segs;
            float env = s == segs ? 0f : 1f;
            Vector2 next = p1 + delta * frac + perp * (fx.LightningJitter[s - 1] * env);
            DrawLine(prev, next, outerCol, 4.2f);
            DrawLine(prev, next, coreCol, 1.8f);
            prev = next;
        }
        if (_lightningShockFrames.Count > 0)
            DrawCenteredTex(_lightningShockFrames[Math.Clamp((int)(tNorm * _lightningShockFrames.Count), 0, _lightningShockFrames.Count - 1)], p2, 34f, tint);
    }

    private void DrawCenteredTex(Texture2D tex, Vector2 center, float size, Color tint)
        => DrawTextureRect(tex, new Rect2(center.X - size * 0.5f, center.Y - size * 0.5f, size, size), false, tint);

    private static Color UnpackRgba(uint rgba, float alphaMul)
        => new(((rgba >> 24) & 0xFF) / 255f, ((rgba >> 16) & 0xFF) / 255f, ((rgba >> 8) & 0xFF) / 255f, Math.Clamp(((rgba & 0xFF) / 255f) * alphaMul, 0f, 1f));
}
