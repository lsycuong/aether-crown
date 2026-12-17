shader_type canvas_item;

// Zero-CPU-upload animated terrain tile shader for RwMapRenderer MultiMeshInstance2D.
// COLOR           = vec4(flipH, flipV, flipD, opacity)
// INSTANCE_CUSTOM = vec4(u0, v0, du, dv)

varying vec4 v_flip;
varying vec4 v_uv_rect;

void vertex() {
    v_flip = COLOR;
    v_uv_rect = INSTANCE_CUSTOM;
}

void fragment() {
    vec2 uv = vec2(UV.x, 1.0 - UV.y);
    if (v_flip.x > 0.5) uv.x = 1.0 - uv.x;
    if (v_flip.y > 0.5) uv.y = 1.0 - uv.y;
    if (v_flip.z > 0.5) uv = vec2(uv.y, uv.x);
    vec2 inner_uv = clamp(uv, vec2(0.004), vec2(0.996));
    vec4 tex = texture(TEXTURE, v_uv_rect.xy + inner_uv * v_uv_rect.zw);
    if (tex.a <= 0.01) {
        discard;
    }
    tex.a *= v_flip.w;
    COLOR = tex;
}
