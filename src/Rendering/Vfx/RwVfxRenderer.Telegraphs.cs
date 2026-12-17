using System;
using Godot;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.Rendering;

public partial class RwVfxRenderer
{
    private const int MaxTelegraphDecals = 48;

    private MultiMeshInstance2D? _telegraphMeshNode;
    private MultiMesh? _telegraphMesh;
    private float[] _telegraphBuf = Array.Empty<float>();
    private int _telegraphStride = 16;

    private void InitTelegraphPass()
    {
        Shader? shader = ResourceLoader.Load<Shader>("res://shaders/rw_telegraph_decal.gdshader");
        if (shader == null) return;

        _telegraphMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = new QuadMesh { Size = new Vector2(1f, 1f) },
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = MaxTelegraphDecals,
            VisibleInstanceCount = 0
        };
        int len = _telegraphMesh.Buffer.Length;
        if (len > 0 && len % MaxTelegraphDecals == 0)
            _telegraphStride = len / MaxTelegraphDecals;
        _telegraphBuf = new float[MaxTelegraphDecals * _telegraphStride];

        _telegraphMeshNode = new MultiMeshInstance2D
        {
            Name = "TelegraphDecalsMultiMesh",
            Multimesh = _telegraphMesh,
            Material = new ShaderMaterial { Shader = shader },
            ZAsRelative = false,
            ZIndex = 2 // Drawn cleanly above terrain/snow (Z=0..1) and beneath units/buildings (Z=3..4)
        };
        AddChild(_telegraphMeshNode);
    }

    private void UpdateTelegraphDecals()
    {
        if (_world == null || _telegraphMesh == null || _telegraphMeshNode == null) return;

        EcologySystem eco = _world.Ecology;
        int count = 0;
        int stride = _telegraphStride;

        for (int i = 0; i < EcologySystem.MaxTelegraphs && count < MaxTelegraphDecals; i++)
        {
            ref readonly var tz = ref eco.Telegraphs[i];
            if (tz.Active == 0) continue;

            float prog = Math.Clamp(tz.ElapsedSec / MathF.Max(0.05f, tz.DurationSec), 0f, 1f);
            float r = ((tz.ColorPacked >> 24) & 0xFF) / 255f;
            float g = ((tz.ColorPacked >> 16) & 0xFF) / 255f;
            float b = ((tz.ColorPacked >> 8) & 0xFF) / 255f;

            float cx = tz.CenterX;
            float cy = tz.CenterY;
            float sx, sy;
            if (tz.Shape == TelegraphShape.Circle)
            {
                sx = tz.RadiusPx * 2f;
                sy = tz.RadiusPx * 2f;
            }
            else if (tz.Shape == TelegraphShape.Line)
            {
                sx = tz.LengthPx;
                sy = tz.RadiusPx * 2f;
                cx += MathF.Cos(tz.AngleRad) * (tz.LengthPx * 0.5f);
                cy += MathF.Sin(tz.AngleRad) * (tz.LengthPx * 0.5f);
            }
            else
            {
                // Cone centered along forward vector
                sx = tz.LengthPx;
                sy = tz.LengthPx * 2f;
                cx += MathF.Cos(tz.AngleRad) * (tz.LengthPx * 0.5f);
                cy += MathF.Sin(tz.AngleRad) * (tz.LengthPx * 0.5f);
            }

            WriteTelegraphInstance(count++, stride, tz.AngleRad, sx, sy, cx, cy,
                r, g, b, 0.88f, (float)tz.Shape, prog, tz.HalfAngleRad, i * 0.37f);
        }

        // Also draw golden Interrupt Ring around bosses in 3.0s Interrupt window!
        for (int b = 0; b < EcologySystem.MaxBossEncounters && count < MaxTelegraphDecals; b++)
        {
            ref readonly var boss = ref eco.Bosses[b];
            if (boss.Active == 0 || boss.InterruptRemainingTicks == 0) continue;
            if (!_world.Store.IsAlive(new SimCore.UnitHandle(boss.BossSlot, boss.BossGen))) continue;

            float bx = _world.Store.PosX[boss.BossSlot];
            float by = _world.Store.PosY[boss.BossSlot];
            float prog = 1f - Math.Clamp(boss.InterruptRemainingTicks / 90f, 0f, 1f);
            WriteTelegraphInstance(count++, stride, 0f, 165f, 165f, bx, by,
                1.0f, 0.84f, 0.12f, 0.95f, 0f, prog, 0f, b * 0.7f);
        }

        _telegraphMesh.VisibleInstanceCount = count;
        if (count > 0)
            _telegraphMesh.Buffer = _telegraphBuf;
    }

    private void WriteTelegraphInstance(
        int idx, int stride, float rotRad, float sx, float sy, float x, float y,
        float r, float g, float b, float a, float shape, float prog, float halfAng, float seed)
    {
        float cos = MathF.Cos(rotRad);
        float sin = MathF.Sin(rotRad);
        int off = idx * stride;
        _telegraphBuf[off + 0] = cos * sx; _telegraphBuf[off + 1] = -sin * sy; _telegraphBuf[off + 2] = 0f; _telegraphBuf[off + 3] = x;
        _telegraphBuf[off + 4] = sin * sx; _telegraphBuf[off + 5] = cos * sy;  _telegraphBuf[off + 6] = 0f; _telegraphBuf[off + 7] = y;
        if (stride >= 12) { _telegraphBuf[off + 8] = r; _telegraphBuf[off + 9] = g; _telegraphBuf[off + 10] = b; _telegraphBuf[off + 11] = a; }
        if (stride >= 16) { _telegraphBuf[off + 12] = shape; _telegraphBuf[off + 13] = prog; _telegraphBuf[off + 14] = halfAng; _telegraphBuf[off + 15] = seed; }
    }
}
