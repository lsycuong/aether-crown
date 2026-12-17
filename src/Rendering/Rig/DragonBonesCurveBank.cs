using System;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AetherCrown.IO;

namespace AetherCrown.Rendering.Rig;

/// <summary>
/// Standard DragonBones 5.5 JSON Keyframe Curve Evaluator (0-alloc hot-path):
/// Evaluates Cubic Bezier curves ([cx1, cy1, cx2, cy2]) and tweenEasing from rig_animations_db.json
/// across all RigGroupKind armatures and RigAnimState tracks at 120+ FPS.
/// </summary>
public static class DragonBonesCurveBank
{
    public const string DbJsonVfsPath = "assets/rig_parts/rig_animations_db.json";
    private const float DegToRad = MathF.PI / 180f;

    public enum DbTrackProp : byte
    {
        OffsetX = 0,
        OffsetY = 1,
        RotRad = 2,
        ScaleX = 3,
        ScaleY = 4
    }

    public readonly struct DbKeyframe
    {
        public readonly float Time01;
        public readonly float Value;
        public readonly float Cx1;
        public readonly float Cy1;
        public readonly float Cx2;
        public readonly float Cy2;
        public readonly bool HasBezier;

        public DbKeyframe(float time01, float value, float cx1 = 0.42f, float cy1 = 0f, float cx2 = 0.58f, float cy2 = 1f, bool hasBezier = true)
        {
            Time01 = time01;
            Value = value;
            Cx1 = cx1;
            Cy1 = cy1;
            Cx2 = cx2;
            Cy2 = cy2;
            HasBezier = hasBezier;
        }
    }

    private struct DbTrackSlice
    {
        public int Start;
        public int Count;
    }

    private const int ArmCount = 8;
    private const int StateCount = 13;
    private const int RoleCount = 36;
    private const int PropCount = 5;
    private const int MaxKeyframes = 4096;

    private static readonly DbKeyframe[] _keys = new DbKeyframe[MaxKeyframes];
    private static readonly DbTrackSlice[] _slices = new DbTrackSlice[ArmCount * StateCount * RoleCount * PropCount];
    private static readonly float[] _durationsSec = new float[ArmCount * StateCount];
    private static int _keyCount;
    private static bool _initialized;

    public static bool IsJsonLoaded { get; private set; }
    public static int LoadedTrackCount { get; private set; }
    public static int LoadedKeyframeCount => _keyCount;

    static DragonBonesCurveBank()
    {
        ResetDefaults();
    }

    public static void EnsureInitialized()
    {
        if (!_initialized)
            ResetDefaults();
    }

    public static bool LoadFromVfs(RwAssetVfs? vfs)
    {
        if (vfs == null || !vfs.Exists(DbJsonVfsPath))
            return false;
        string json = System.Text.Encoding.UTF8.GetString(vfs.ReadAllBytes(DbJsonVfsPath));
        return LoadFromJson(json);
    }

    public static bool LoadFromJson(string json)
    {
        ResetDefaults();
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            float globalFps = root.TryGetProperty("frameRate", out var fpsEl) && fpsEl.TryGetSingle(out float gf) && gf > 1f ? gf : 60f;
            if (!root.TryGetProperty("armature", out var armsEl) || armsEl.ValueKind != JsonValueKind.Array)
                return false;

            foreach (JsonElement armEl in armsEl.EnumerateArray())
            {
                string armName = armEl.TryGetProperty("name", out var an) ? (an.GetString() ?? "") : "";
                if (!TryParseGroup(armName, out RigGroupKind group))
                    continue;

                float armFps = armEl.TryGetProperty("frameRate", out var afEl) && afEl.TryGetSingle(out float af) && af > 1f ? af : globalFps;
                if (!armEl.TryGetProperty("animation", out var animsEl) || animsEl.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (JsonElement animEl in animsEl.EnumerateArray())
                {
                    string animName = animEl.TryGetProperty("name", out var nm) ? (nm.GetString() ?? "") : "";
                    if (!TryParseAnimState(animName, out RigAnimState state))
                        continue;

                    int totalFrames = animEl.TryGetProperty("duration", out var durEl) && durEl.TryGetInt32(out int d) && d > 0 ? d : 60;
                    _durationsSec[(int)group * StateCount + (int)state] = totalFrames / armFps;

                    if (!animEl.TryGetProperty("bone", out var bonesEl) || bonesEl.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (JsonElement boneEl in bonesEl.EnumerateArray())
                    {
                        string boneName = boneEl.TryGetProperty("name", out var bn) ? (bn.GetString() ?? "") : "";
                        if (!TryParseRole(boneName, out RigPartRole role))
                            continue;

                        if (boneEl.TryGetProperty("translateFrame", out var tfEl) && tfEl.ValueKind == JsonValueKind.Array)
                        {
                            ParseFrameList(tfEl, totalFrames, group, state, role, DbTrackProp.OffsetX, "x", 1f, 0f);
                            ParseFrameList(tfEl, totalFrames, group, state, role, DbTrackProp.OffsetY, "y", 1f, 0f);
                        }
                        if (boneEl.TryGetProperty("rotateFrame", out var rfEl) && rfEl.ValueKind == JsonValueKind.Array)
                        {
                            ParseFrameList(rfEl, totalFrames, group, state, role, DbTrackProp.RotRad, "rotate", DegToRad, 0f);
                        }
                        if (boneEl.TryGetProperty("scaleFrame", out var sfEl) && sfEl.ValueKind == JsonValueKind.Array)
                        {
                            ParseFrameList(sfEl, totalFrames, group, state, role, DbTrackProp.ScaleX, "x", 1f, 1f);
                            ParseFrameList(sfEl, totalFrames, group, state, role, DbTrackProp.ScaleY, "y", 1f, 1f);
                        }
                    }
                }
            }

            IsJsonLoaded = LoadedTrackCount > 0;
            return IsJsonLoaded;
        }
        catch
        {
            ResetDefaults();
            return false;
        }
    }

    private static void ParseFrameList(
        JsonElement framesArr,
        int totalFrames,
        RigGroupKind group,
        RigAnimState state,
        RigPartRole role,
        DbTrackProp prop,
        string valueField,
        float scaleFactor,
        float defaultValue)
    {
        int start = _keyCount;
        int curFrame = 0;
        bool sawProp = false;

        foreach (JsonElement fr in framesArr.EnumerateArray())
        {
            if (_keyCount >= MaxKeyframes) break;

            if (fr.TryGetProperty(valueField, out _)) sawProp = true;
            float val = fr.TryGetProperty(valueField, out var vEl) && vEl.TryGetSingle(out float fv)
                ? fv * scaleFactor
                : defaultValue;

            float t01 = totalFrames > 0 ? Math.Clamp((float)curFrame / totalFrames, 0f, 1f) : 0f;
            float cx1 = 0.42f, cy1 = 0f, cx2 = 0.58f, cy2 = 1f;
            bool hasBezier = true;

            if (fr.TryGetProperty("curve", out var cEl) && cEl.ValueKind == JsonValueKind.Array && cEl.GetArrayLength() >= 4)
            {
                cx1 = cEl[0].GetSingle();
                cy1 = cEl[1].GetSingle();
                cx2 = cEl[2].GetSingle();
                cy2 = cEl[3].GetSingle();
            }
            else if (fr.TryGetProperty("tweenEasing", out var teEl))
            {
                if (teEl.ValueKind == JsonValueKind.Null)
                {
                    hasBezier = false;
                }
                else if (teEl.TryGetSingle(out float te))
                {
                    // DragonBones tweenEasing mapping to cubic bezier handles
                    if (MathF.Abs(te) < 0.01f) { cx1 = 0f; cy1 = 0f; cx2 = 1f; cy2 = 1f; }
                    else if (te > 1f) { cx1 = 0.42f; cy1 = 0f; cx2 = 0.58f; cy2 = 1f; }
                    else if (te > 0f) { cx1 = 0f; cy1 = 0f; cx2 = 1f - 0.42f * te; cy2 = 1f; }
                    else { cx1 = 0.42f * (-te); cy1 = 0f; cx2 = 1f; cy2 = 1f; }
                }
            }

            _keys[_keyCount++] = new DbKeyframe(t01, val, cx1, cy1, cx2, cy2, hasBezier);
            int dur = fr.TryGetProperty("duration", out var dEl) && dEl.TryGetInt32(out int dv) ? Math.Max(0, dv) : 0;
            curFrame += dur;
        }

        int count = _keyCount - start;
        if (!sawProp || count <= 0)
        {
            _keyCount = start;
            return;
        }

        int sliceIdx = SliceIndex(group, state, role, prop);
        _slices[sliceIdx] = new DbTrackSlice { Start = start, Count = count };
        LoadedTrackCount++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int SliceIndex(RigGroupKind g, RigAnimState s, RigPartRole r, DbTrackProp p)
        => ((((int)g * StateCount + (int)s) * RoleCount + (int)r) * PropCount) + (int)p;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float GetAnimationDurationSec(RigGroupKind group, RigAnimState state, float fallbackSec = 1.0f)
    {
        float d = _durationsSec[(int)group * StateCount + (int)state];
        return d > 0.01f ? d : fallbackSec;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool HasTrack(RigGroupKind group, RigAnimState state, RigPartRole role, DbTrackProp prop)
        => _slices[SliceIndex(group, state, role, prop)].Count > 0;

    /// <summary>
    /// Evaluates a DragonBones Cubic Bezier track with 0 heap allocations.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SampleTrack(
        RigGroupKind group,
        RigAnimState state,
        RigPartRole role,
        DbTrackProp prop,
        float time01,
        float fallbackValue = 0f)
    {
        ref readonly DbTrackSlice slice = ref _slices[SliceIndex(group, state, role, prop)];
        if (slice.Count == 0) return fallbackValue;
        return EvaluateSlice(slice.Start, slice.Count, time01);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BonePose2D SampleBonePose(RigGroupKind group, RigAnimState state, RigPartRole role, float time01)
    {
        return new BonePose2D
        {
            OffsetX = SampleTrack(group, state, role, DbTrackProp.OffsetX, time01, 0f),
            OffsetY = SampleTrack(group, state, role, DbTrackProp.OffsetY, time01, 0f),
            RotRad = SampleTrack(group, state, role, DbTrackProp.RotRad, time01, 0f),
            ScaleX = SampleTrack(group, state, role, DbTrackProp.ScaleX, time01, 1f),
            ScaleY = SampleTrack(group, state, role, DbTrackProp.ScaleY, time01, 1f)
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SampleCycle(RigGroupKind group, RigAnimState state, RigPartRole role, DbTrackProp prop, float timeSec, float phaseOffset01 = 0f, float speedMult = 1f, float fallbackValue = 0f)
    {
        float dur = GetAnimationDurationSec(group, state, 1f) / MathF.Max(0.1f, speedMult);
        float t01 = ((timeSec / dur) + phaseOffset01) % 1f;
        if (t01 < 0f) t01 += 1f;
        return SampleTrack(group, state, role, prop, t01, fallbackValue);
    }

    public static float EvaluateSlice(int start, int count, float time01)
    {
        if (count <= 0) return 0f;
        if (count == 1 || time01 <= _keys[start].Time01) return _keys[start].Value;
        int last = start + count - 1;
        if (time01 >= _keys[last].Time01) return _keys[last].Value;

        for (int i = start; i < last; i++)
        {
            ref readonly DbKeyframe a = ref _keys[i];
            ref readonly DbKeyframe b = ref _keys[i + 1];
            if (time01 <= b.Time01)
            {
                float span = MathF.Max(1e-5f, b.Time01 - a.Time01);
                float localT = Math.Clamp((time01 - a.Time01) / span, 0f, 1f);
                if (!a.HasBezier) return a.Value;
                float eased = EvaluateCubicBezier(localT, a.Cx1, a.Cy1, a.Cx2, a.Cy2);
                return a.Value + (b.Value - a.Value) * eased;
            }
        }
        return _keys[last].Value;
    }

    /// <summary>
    /// Solves x(u) = t on unit cubic Bezier (0,0)-(cx1,cy1)-(cx2,cy2)-(1,1) and returns y(u).
    /// Supports overshoot curves (cy1 or cy2 outside [0,1]) for EaseOutBack / Follow-Through!
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EvaluateCubicBezier(float t, float cx1, float cy1, float cx2, float cy2)
    {
        if (t <= 0f) return 0f;
        if (t >= 1f) return 1f;
        if (MathF.Abs(cx1 - cy1) < 1e-4f && MathF.Abs(cx2 - cy2) < 1e-4f) return t;

        float u = t;
        // 4 Newton-Raphson iterations clamped to [0, 1]
        for (int iter = 0; iter < 4; iter++)
        {
            float inv = 1f - u;
            float x = 3f * inv * inv * u * cx1 + 3f * inv * u * u * cx2 + u * u * u - t;
            float dx = 3f * inv * inv * cx1 + 6f * inv * u * (cx2 - cx1) + 3f * u * u * (1f - cx2);
            if (MathF.Abs(dx) < 1e-5f) break;
            u = Math.Clamp(u - x / dx, 0f, 1f);
        }

        float invU = 1f - u;
        return 3f * invU * invU * u * cy1 + 3f * invU * u * u * cy2 + u * u * u;
    }

    public static void ResetDefaults()
    {
        Array.Clear(_slices);
        _keyCount = 0;
        LoadedTrackCount = 0;
        IsJsonLoaded = false;

        // Baked fallback durations matching rig_animations_db.json
        _durationsSec[(int)RigGroupKind.Character * StateCount + (int)RigAnimState.IdleBreathe] = 2.00f;
        _durationsSec[(int)RigGroupKind.Character * StateCount + (int)RigAnimState.Walk] = 0.667f;
        _durationsSec[(int)RigGroupKind.Character * StateCount + (int)RigAnimState.Run] = 0.433f;
        _durationsSec[(int)RigGroupKind.Character * StateCount + (int)RigAnimState.AttackWorkFire] = 0.500f;
        _durationsSec[(int)RigGroupKind.Character * StateCount + (int)RigAnimState.Wounded] = 1.200f;
        _durationsSec[(int)RigGroupKind.Character * StateCount + (int)RigAnimState.DeathCollapse] = 0.800f;

        _durationsSec[(int)RigGroupKind.MonsterBoss * StateCount + (int)RigAnimState.IdleBreathe] = 1.60f;
        _durationsSec[(int)RigGroupKind.MonsterBoss * StateCount + (int)RigAnimState.AttackWorkFire] = 0.60f;

        _durationsSec[(int)RigGroupKind.Vehicle * StateCount + (int)RigAnimState.IdleBreathe] = 1.00f;
        _durationsSec[(int)RigGroupKind.Vehicle * StateCount + (int)RigAnimState.Walk] = 0.40f;
        _durationsSec[(int)RigGroupKind.Vehicle * StateCount + (int)RigAnimState.AttackWorkFire] = 0.533f;

        _durationsSec[(int)RigGroupKind.Building * StateCount + (int)RigAnimState.IdleBreathe] = 1.50f;

        // Register essential default DragonBones tracks (used if JSON hasn't been loaded in unit test)
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.IdleBreathe, RigPartRole.Torso, DbTrackProp.OffsetY,
            new DbKeyframe(0.0f, -0.85f), new DbKeyframe(0.5f, 0.85f), new DbKeyframe(1.0f, -0.85f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.IdleBreathe, RigPartRole.Torso, DbTrackProp.ScaleY,
            new DbKeyframe(0.0f, 0.965f), new DbKeyframe(0.5f, 1.035f), new DbKeyframe(1.0f, 0.965f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.IdleBreathe, RigPartRole.Head, DbTrackProp.OffsetY,
            new DbKeyframe(0.0f, -1.15f), new DbKeyframe(0.5f, 1.15f), new DbKeyframe(1.0f, -1.15f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.IdleBreathe, RigPartRole.CloakHair, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, -0.08f), new DbKeyframe(0.5f, 0.08f), new DbKeyframe(1.0f, -0.08f));

        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.Torso, DbTrackProp.OffsetY,
            new DbKeyframe(0.0f, 0f, 0.22f, 0.61f, 0.36f, 1f), new DbKeyframe(0.25f, -2.2f, 0.55f, 0.06f, 0.68f, 0.19f),
            new DbKeyframe(0.5f, 0f, 0.22f, 0.61f, 0.36f, 1f), new DbKeyframe(0.75f, -2.2f, 0.55f, 0.06f, 0.68f, 0.19f), new DbKeyframe(1.0f, 0f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.LegFront, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, 0.436f), new DbKeyframe(0.5f, -0.436f), new DbKeyframe(1.0f, 0.436f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.LegBack, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, -0.436f), new DbKeyframe(0.5f, 0.436f), new DbKeyframe(1.0f, -0.436f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.ArmFront, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, -0.488f), new DbKeyframe(0.5f, 0.488f), new DbKeyframe(1.0f, -0.488f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.ArmBack, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, 0.436f), new DbKeyframe(0.5f, -0.436f), new DbKeyframe(1.0f, 0.436f));

        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Run, RigPartRole.Torso, DbTrackProp.OffsetY,
            new DbKeyframe(0.0f, 0.2f, 0.18f, 0.72f, 0.35f, 1f), new DbKeyframe(0.25f, -3.1f, 0.65f, 0f, 0.75f, 0.25f),
            new DbKeyframe(0.5f, 0.2f, 0.18f, 0.72f, 0.35f, 1f), new DbKeyframe(0.75f, -3.1f, 0.65f, 0f, 0.75f, 0.25f), new DbKeyframe(1.0f, 0.2f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Run, RigPartRole.Torso, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, 0.20f), new DbKeyframe(0.5f, 0.26f), new DbKeyframe(1.0f, 0.20f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Run, RigPartRole.LegFront, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, 0.698f), new DbKeyframe(0.5f, -0.698f), new DbKeyframe(1.0f, 0.698f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.Run, RigPartRole.LegBack, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, -0.698f), new DbKeyframe(0.5f, 0.698f), new DbKeyframe(1.0f, -0.698f));

        AddDefaultTrack(RigGroupKind.Character, RigAnimState.AttackWorkFire, RigPartRole.ArmFront, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, 0f, 0.45f, 0f, 0.55f, 1f),
            new DbKeyframe(0.30f, -1.117f, 0.16f, 0.92f, 0.28f, 1f),
            new DbKeyframe(0.533f, 1.466f, 0.34f, 1.56f, 0.64f, 1f),
            new DbKeyframe(1.0f, 0f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.AttackWorkFire, RigPartRole.Torso, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, 0f, 0.45f, 0f, 0.55f, 1f),
            new DbKeyframe(0.267f, -0.192f, 0.16f, 0.92f, 0.28f, 1f),
            new DbKeyframe(0.533f, 0.270f, 0.34f, 1.56f, 0.64f, 1f),
            new DbKeyframe(1.0f, 0f));
        AddDefaultTrack(RigGroupKind.Character, RigAnimState.AttackWorkFire, RigPartRole.Torso, DbTrackProp.ScaleY,
            new DbKeyframe(0.0f, 1.0f, 0.45f, 0f, 0.55f, 1f),
            new DbKeyframe(0.267f, 0.91f, 0.16f, 0.92f, 0.28f, 1f),
            new DbKeyframe(0.533f, 1.13f, 0.34f, 1.56f, 0.64f, 1f),
            new DbKeyframe(1.0f, 1.0f));

        AddDefaultTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.NeckHead, DbTrackProp.OffsetX,
            new DbKeyframe(0.0f, 0f), new DbKeyframe(0.278f, -5.8f, 0.16f, 0.92f, 0.28f, 1f),
            new DbKeyframe(0.556f, 8.2f, 0.34f, 1.56f, 0.64f, 1f), new DbKeyframe(1.0f, 0f));
        AddDefaultTrack(RigGroupKind.MonsterBoss, RigAnimState.AttackWorkFire, RigPartRole.LowerJaw, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, 0.07f), new DbKeyframe(0.278f, 0.175f, 0.16f, 0.92f, 0.28f, 1f),
            new DbKeyframe(0.556f, 0.733f, 0.34f, 1.56f, 0.64f, 1f), new DbKeyframe(1.0f, 0.07f));

        AddDefaultTrack(RigGroupKind.Vehicle, RigAnimState.AttackWorkFire, RigPartRole.TurretOrArm, DbTrackProp.RotRad,
            new DbKeyframe(0.0f, -0.35f), new DbKeyframe(0.281f, -1.36f, 0.16f, 0.92f, 0.28f, 1f),
            new DbKeyframe(0.500f, 0.56f, 0.34f, 1.56f, 0.64f, 1f), new DbKeyframe(1.0f, -0.35f));
        AddDefaultTrack(RigGroupKind.Vehicle, RigAnimState.AttackWorkFire, RigPartRole.Chassis, DbTrackProp.OffsetX,
            new DbKeyframe(0.0f, 0f), new DbKeyframe(0.281f, 0.7f, 0.16f, 0.92f, 0.28f, 1f),
            new DbKeyframe(0.500f, -4.2f, 0.34f, 1.56f, 0.64f, 1f), new DbKeyframe(1.0f, 0f));

        _initialized = true;
    }

    private static void AddDefaultTrack(RigGroupKind g, RigAnimState s, RigPartRole r, DbTrackProp p, params DbKeyframe[] frames)
    {
        int start = _keyCount;
        for (int i = 0; i < frames.Length && _keyCount < MaxKeyframes; i++)
            _keys[_keyCount++] = frames[i];
        _slices[SliceIndex(g, s, r, p)] = new DbTrackSlice { Start = start, Count = _keyCount - start };
    }

    private static bool TryParseGroup(string name, out RigGroupKind g)
    {
        switch (name)
        {
            case "Character": g = RigGroupKind.Character; return true;
            case "Vehicle": g = RigGroupKind.Vehicle; return true;
            case "Building": g = RigGroupKind.Building; return true;
            case "MonsterBoss": g = RigGroupKind.MonsterBoss; return true;
            case "MonsterHive": g = RigGroupKind.MonsterHive; return true;
            case "BeastDragon": g = RigGroupKind.BeastDragon; return true;
            case "TitanCitadel": g = RigGroupKind.TitanCitadel; return true;
            case "NavalSkyVessel": g = RigGroupKind.NavalSkyVessel; return true;
            default: g = default; return false;
        }
    }

    private static bool TryParseAnimState(string name, out RigAnimState s) => Enum.TryParse(name, ignoreCase: true, out s);

    private static bool TryParseRole(string name, out RigPartRole r)
    {
        if (name == "Cloak") { r = RigPartRole.CloakHair; return true; }
        return Enum.TryParse(name, ignoreCase: true, out r);
    }
}
