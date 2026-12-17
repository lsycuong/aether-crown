using System;
using System.Runtime.CompilerServices;

namespace AetherCrown.Rendering.Rig;

/// <summary>
/// Pure-C# 0-alloc 2D Skeletal Rig Evaluator interpolating Keyframe Curves + Easing + Cross-Fade + Secondary Motion
/// at 60-144+ FPS across Characters (Citizens/Commanders/Soldiers), Vehicles/Siege, and Buildings.
/// </summary>
public static partial class ProceduralBoneRigEvaluator
{
    public const int MaxPartsPerEntity = 24;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ApplyEase(float t, EaseKind ease)
    {
        t = Math.Clamp(t, 0f, 1f);
        return ease switch
        {
            EaseKind.SmoothStep => t * t * (3f - 2f * t),
            EaseKind.EaseInQuad => t * t,
            EaseKind.EaseOutCubic => 1f - (1f - t) * (1f - t) * (1f - t),
            EaseKind.EaseOutBack => EaseOutBack(t),
            EaseKind.SinWave => 0.5f - 0.5f * MathF.Cos(t * MathF.PI),
            _ => t
        };
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    public static float EvaluateCurve(ReadOnlySpan<KeyframePoint> keys, float time01)
    {
        if (keys.Length == 0) return 0f;
        if (keys.Length == 1 || time01 <= keys[0].Time01) return keys[0].Value;
        int last = keys.Length - 1;
        if (time01 >= keys[last].Time01) return keys[last].Value;

        for (int i = 0; i < last; i++)
        {
            KeyframePoint a = keys[i];
            KeyframePoint b = keys[i + 1];
            if (time01 <= b.Time01)
            {
                float span = MathF.Max(1e-5f, b.Time01 - a.Time01);
                float local = (time01 - a.Time01) / span;
                float eased = ApplyEase(local, b.Ease);
                return a.Value + (b.Value - a.Value) * eased;
            }
        }
        return keys[last].Value;
    }

    public static RigGroupKind GetGroup(RigArchetypeKind arch)
    {
        if ((int)arch <= (int)RigArchetypeKind.SoldierPaladinMech ||
            (arch >= RigArchetypeKind.SoldierElfLongbow && arch <= RigArchetypeKind.SoldierOrcWarshaman))
            return RigGroupKind.Character;
        if ((int)arch <= (int)RigArchetypeKind.VehicleRaft) return RigGroupKind.Vehicle;
        if ((int)arch <= (int)RigArchetypeKind.BuildingAetherSanctum) return RigGroupKind.Building;
        if ((int)arch <= (int)RigArchetypeKind.BossSolAurex) return RigGroupKind.MonsterBoss;
        if ((int)arch <= (int)RigArchetypeKind.ArenaObjectivePillar) return RigGroupKind.MonsterHive;
        if ((int)arch <= (int)RigArchetypeKind.HatcheryEggNest) return RigGroupKind.BeastDragon;
        if ((int)arch <= (int)RigArchetypeKind.TitanSky) return RigGroupKind.TitanCitadel;
        if (arch == RigArchetypeKind.WarForgeCustom) return RigGroupKind.Vehicle;
        return RigGroupKind.NavalSkyVessel;
    }

    public static int Evaluate(
        in RigEvalInput input,
        float baseTintR,
        float baseTintG,
        float baseTintB,
        float baseAlpha,
        Span<RigPartDrawCmd> outParts)
    {
        if (input.Archetype == RigArchetypeKind.WarForgeCustom)
            return EvaluateWarForge(in input, baseTintR, baseTintG, baseTintB, baseAlpha, outParts);
        return GetGroup(input.Archetype) switch
        {
            RigGroupKind.Character => 0,
            RigGroupKind.Vehicle => EvaluateVehicle(in input, baseTintR, baseTintG, baseTintB, baseAlpha, outParts),
            RigGroupKind.MonsterBoss => EvaluateMonsterOrBoss(in input, baseTintR, baseTintG, baseTintB, baseAlpha, outParts),
            RigGroupKind.MonsterHive => EvaluateMonsterHive(in input, baseTintR, baseTintG, baseTintB, baseAlpha, outParts),
            RigGroupKind.BeastDragon => EvaluateBeastDragonOrEgg(in input, baseTintR, baseTintG, baseTintB, baseAlpha, outParts),
            RigGroupKind.TitanCitadel => EvaluateTitanCitadel(in input, baseTintR, baseTintG, baseTintB, baseAlpha, outParts),
            RigGroupKind.NavalSkyVessel => EvaluateNavalSkyVessel(in input, baseTintR, baseTintG, baseTintB, baseAlpha, outParts),
            _ => EvaluateBuilding(in input, baseTintR, baseTintG, baseTintB, baseAlpha, outParts)
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EmitPart(
        Span<RigPartDrawCmd> outParts,
        ref int n,
        RigPartRole role,
        PartAtlasSheet sheet,
        byte cellCol,
        byte cellRow,
        byte sheetCols,
        byte sheetRows,
        float offsetX,
        float offsetY,
        float width,
        float height,
        float rotRad,
        float tintR,
        float tintG,
        float tintB,
        float alpha,
        float flash,
        float zBias,
        byte flipX = 0,
        byte isShadow = 0)
    {
        if (n >= outParts.Length) return;
        outParts[n++] = new RigPartDrawCmd
        {
            Role = role,
            Sheet = sheet,
            CellCol = cellCol,
            CellRow = cellRow,
            SheetCols = sheetCols,
            SheetRows = sheetRows,
            OffsetX = offsetX,
            OffsetY = offsetY,
            Width = width,
            Height = height,
            RotRad = rotRad,
            TintR = tintR,
            TintG = tintG,
            TintB = tintB,
            Alpha = alpha,
            Flash = flash,
            ZBias = zBias,
            FlipX = flipX,
            IsShadow = isShadow
        };
    }
}
