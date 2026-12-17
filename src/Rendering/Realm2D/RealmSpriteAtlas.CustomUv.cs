using System;
using System.Runtime.CompilerServices;

namespace AetherCrown.Rendering.Realm2D;

public sealed partial class RealmSpriteAtlas
{
    public const float MaxPackedDelta = 511f / PageSize;
    public const float MinPackedDelta = 1f / PageSize;

    /// <summary>
    /// Packs normalized atlas UVs, page index (0..15), horizontal flip, and hit-flash into [-1, 1]
    /// INSTANCE_CUSTOM components so GLSL OpenGL 3.3 fp16 storage preserves exact 2048-texel coordinates.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void PackCustomUv(
        float atlasPage,
        float u0,
        float v0,
        float du,
        float dv,
        bool flipX,
        bool hitFlash,
        out float c0,
        out float c1,
        out float c2,
        out float c3)
    {
        int page = Math.Clamp((int)MathF.Round(atlasPage), 0, 15);
        float q2 = (page & 3) * 0.25f;
        float q3 = ((page >> 2) & 3) * 0.25f;
        float clampedDu = Math.Clamp(MathF.Abs(du), MinPackedDelta, MaxPackedDelta);
        float clampedDv = Math.Clamp(MathF.Abs(dv), MinPackedDelta, MaxPackedDelta);

        c0 = u0;
        c1 = v0;
        c2 = flipX ? -(q2 + clampedDu) : (q2 + clampedDu);
        c3 = hitFlash ? -(q3 + clampedDv) : (q3 + clampedDv);
    }
}
