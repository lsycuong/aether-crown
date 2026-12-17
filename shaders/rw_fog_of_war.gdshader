shader_type canvas_item;

// Smooth anti-aliased 3-state Fog of War shader matching Aether Crown edge blending:
// `fog_tex` R channel holds raw FogOfWarSystem tile state byte (0=Unexplored, 1=Explored, 2=Visible)
// so CPU uploads raw byte grid directly with zero per-tile byte conversion loop.

uniform sampler2D fog_tex : filter_nearest;
uniform vec2 map_tiles = vec2(100.0, 100.0);

float sample_fog(ivec2 tc, ivec2 max_tc) {
    ivec2 c = clamp(tc, ivec2(0), max_tc);
    float raw = texelFetch(fog_tex, c, 0).r * 255.0;
    return raw > 1.5 ? 0.0 : (raw > 0.5 ? 0.36 : 0.72);
}

void fragment() {
    ivec2 max_tc = max(ivec2(0), ivec2(map_tiles) - ivec2(1));
    vec2 pos = UV * map_tiles - vec2(0.5);
    ivec2 base = ivec2(floor(pos));
    vec2 f = pos - vec2(base);

    // Smooth Hermite + rounded corner curve eliminates diamond/staircase artifacts
    vec2 w = f * f * (3.0 - 2.0 * f);
    w = smoothstep(0.06, 0.94, w);

    float a00 = sample_fog(base, max_tc);
    float a10 = sample_fog(base + ivec2(1, 0), max_tc);
    float a01 = sample_fog(base + ivec2(0, 1), max_tc);
    float a11 = sample_fog(base + ivec2(1, 1), max_tc);

    float row0 = mix(a00, a10, w.x);
    float row1 = mix(a01, a11, w.x);
    float alpha = mix(row0, row1, w.y);

    // Keep unexplored terrain silhouettes faintly readable rather than pitch black
    alpha = clamp(alpha, 0.0, 0.74);
    COLOR = vec4(0.0, 0.0, 0.0, alpha);
}
