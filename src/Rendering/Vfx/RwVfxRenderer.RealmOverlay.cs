using System;
using System.Runtime.CompilerServices;
using Godot;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.Rendering;

public partial class RwVfxRenderer
{
    private void DrawRealmBeamsAndPopups(float vxMin, float vxMax, float vyMin, float vyMax)
    {
        if (_world == null) return;
        RealmProjectilePool projPool = _world.SkillCombat.Projectiles;

        // 1. Batched jagged lightning beams (2-pass outer color + white core)
        int beamCount = projPool.ActiveBeamCount;
        for (int b = 0; b < beamCount; b++)
        {
            ref readonly RealmBeamRaySlot beam = ref projPool.Beams[b];
            float alpha = Math.Clamp(beam.RemainingSec / MathF.Max(0.01f, beam.TotalSec), 0f, 1f);
            Color outer = UnpackRgba(beam.ColorRgba, alpha);
            Color core = new Color(1f, 1f, 1f, alpha);
            int segBase = b * RealmProjectilePool.MaxSegmentsPerBeam;
            for (int s = 0; s < beam.SegmentCount; s++)
            {
                ref readonly RealmBeamSegment seg = ref projPool.BeamSegments[segBase + s];
                if ((seg.X1 < vxMin && seg.X2 < vxMin) || (seg.X1 > vxMax && seg.X2 > vxMax) ||
                    (seg.Y1 < vyMin && seg.Y2 < vyMin) || (seg.Y1 > vyMax && seg.Y2 > vyMax))
                    continue;
                var p1 = new Vector2(seg.X1, seg.Y1);
                var p2 = new Vector2(seg.X2, seg.Y2);
                DrawLine(p1, p2, outer, 4.0f);
                DrawLine(p1, p2, core, 1.25f);
            }
        }

        // 2. Floating damage, status, and "LEN CAP!" popups (shadowed world-space text)
        if (_popupFont == null) return;
        RealmVfxAndPopupStore vfxStore = _world.SkillCombat.Vfx;
        int popCount = vfxStore.PopupCount;
        const float boxWidth = 140f;
        for (int i = 0; i < popCount; i++)
        {
            ref readonly RealmFloatingPopup ft = ref vfxStore.Popups[i];
            if (ft.X < vxMin || ft.X > vxMax || ft.Y < vyMin || ft.Y > vyMax) continue;

            string text = ResolvePopupText(in ft);
            if (string.IsNullOrEmpty(text)) continue;

            float alpha = Math.Clamp(ft.RemainingSec / MathF.Max(0.01f, ft.TotalSec * 0.4f), 0f, 1f);
            var kind = (DamagePopupKind)ft.PopupKind;
            var label = (RealmPopupLabelKind)ft.LabelKind;
            int fontSize = (kind is DamagePopupKind.Crit or DamagePopupKind.Execute || label == RealmPopupLabelKind.LevelUp) ? 14 : 11;

            Color c = UnpackRgba(ft.ColorRgba, alpha);
            var shadow = new Color(0f, 0f, 0f, alpha * 0.85f);
            var pos = new Vector2(ft.X - boxWidth * 0.5f, ft.Y);
            DrawString(_popupFont, pos + new Vector2(1f, 1f), text, HorizontalAlignment.Center, boxWidth, fontSize, shadow);
            DrawString(_popupFont, pos, text, HorizontalAlignment.Center, boxWidth, fontSize, c);
        }
    }

    private string ResolvePopupText(in RealmFloatingPopup ft)
    {
        return (RealmPopupLabelKind)ft.LabelKind switch
        {
            RealmPopupLabelKind.Damage => (uint)ft.NumericValue < (uint)s_negIntLabels.Length
                ? s_negIntLabels[ft.NumericValue]
                : $"-{ft.NumericValue}",
            RealmPopupLabelKind.Heal => (uint)ft.NumericValue < (uint)s_posIntLabels.Length
                ? s_posIntLabels[ft.NumericValue]
                : $"+{ft.NumericValue}",
            RealmPopupLabelKind.Miss => "MISS",
            RealmPopupLabelKind.Execute => "DIET",
            RealmPopupLabelKind.PoisonDetonate => $"-{ft.NumericValue} ĐỘC NỔ",
            RealmPopupLabelKind.BuffLabel => _realmCatalog?.GetBuff(ft.BuffId)?.FloatingLabel ?? string.Empty,
            RealmPopupLabelKind.LevelUp => "LÊN CẤP!",
            RealmPopupLabelKind.Immune => "Miễn ST",
            _ => string.Empty
        };
    }

    private bool TryPushRealmQuad(
        MultiMesh mesh, ref float[] buf, ref int count, int maxCap,
        int texHandle, int srcX, int srcY, int srcW, int srcH,
        float destX, float destY, SpriteTransform transform, SpriteAnchorKind anchor, float alpha)
    {
        if (count >= maxCap || _realmAtlas == null || texHandle < 0 || srcW <= 0 || srcH <= 0)
            return false;
        if (!_realmAtlas.ResolveSubRegion(texHandle, srcX, srcY, srcW, srcH,
                out float page, out float u0, out float v0, out float du, out float dv))
            return false;

        if (count >= mesh.InstanceCount)
        {
            int nextCap = Math.Min(maxCap, Math.Max(InitialRealmVfxCap, mesh.InstanceCount * 2));
            if (buf.Length < nextCap * RealmStride)
                Array.Resize(ref buf, nextCap * RealmStride);
            mesh.InstanceCount = nextCap;
        }

        (float rotDeg, float sx, float sy) = SpriteTransformHelper.ToTransform2D(transform);
        float rad = rotDeg * (MathF.PI / 180f);
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);
        float m00 = cos * (srcW * sx);
        float m01 = -sin * (srcH * sy);
        float m10 = sin * (srcW * sx);
        float m11 = cos * (srcH * sy);

        float tx = destX;
        float ty = destY;
        if (anchor == SpriteAnchorKind.BottomCenter)
        {
            tx -= m01 * 0.5f;
            ty -= m11 * 0.5f;
        }
        else if (anchor == SpriteAnchorKind.TopLeft)
        {
            tx += m00 * 0.5f + m01 * 0.5f;
            ty += m10 * 0.5f + m11 * 0.5f;
        }

        RealmSpriteAtlas.PackCustomUv(page, u0, v0, du, dv, false, false,
            out float c0, out float c1, out float c2, out float c3);
        int off = count * RealmStride;
        buf[off + 0] = m00; buf[off + 1] = m01; buf[off + 2] = 0f; buf[off + 3] = tx;
        buf[off + 4] = m10; buf[off + 5] = m11; buf[off + 6] = 0f; buf[off + 7] = ty;
        buf[off + 8] = 1f;  buf[off + 9] = 1f;  buf[off + 10] = 1f; buf[off + 11] = Math.Clamp(alpha, 0f, 1f);
        buf[off + 12] = c0; buf[off + 13] = c1; buf[off + 14] = c2; buf[off + 15] = c3;
        count++;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SyncRealmMatClock(ShaderMaterial? mat, Vector3 tintVec, WorldClock clock)
    {
        if (mat == null) return;
        mat.SetShaderParameter("day_night_tint", tintVec);
        mat.SetShaderParameter("night_factor", clock.NightFactor);
        mat.SetShaderParameter("blood_eclipse", clock.BloodEclipseIntensity);
    }

    private static void FlushRealmMesh(MultiMesh mesh, float[] buf, int visibleCount)
    {
        mesh.VisibleInstanceCount = visibleCount;
        if (visibleCount > 0)
            RenderingServer.MultimeshSetBuffer(mesh.GetRid(), buf);
    }
}
