shader_type canvas_item;

// Instanced MultiMesh shader for Living Resources (Trees, MushroomTrees, Rocks, AetherDeposits)
// Supports 4x4 spritesheet UVs via INSTANCE_CUSTOM (u0, v0, du, dv), subtle top-canopy wind sway,
// and Day/Night ambient + emissive tinting via COLOR.

varying vec4 v_tint;
varying vec4 v_uv_rect;

void vertex() {
    v_tint = COLOR;
    v_uv_rect = INSTANCE_CUSTOM;

    // Subtle pixel-stepped wind sway on top vertices (COLOR.a carries sway factor 0..1)
    float sway_amp = COLOR.a;
    if (sway_amp > 0.01) {
        float phase = INSTANCE_CUSTOM.x * 23.0 + VERTEX.x * 0.02 + TIME * 2.1;
        VERTEX.x += sin(phase) * sway_amp * 0.045 * step(0.0, UV.y - 0.5);
    }
}

void fragment() {
    vec2 fixed_uv = vec2(UV.x, 1.0 - UV.y);
    vec2 inner_uv = clamp(fixed_uv, vec2(0.004), vec2(0.996));
    vec2 sample_uv = v_uv_rect.xy + inner_uv * v_uv_rect.zw;
    vec4 tex = texture(TEXTURE, sample_uv);
    if (tex.a < 0.05) {
        discard;
    }
    COLOR = vec4(tex.rgb * v_tint.rgb, tex.a);
}
