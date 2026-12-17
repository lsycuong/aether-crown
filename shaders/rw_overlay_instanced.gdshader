shader_type canvas_item;

// GPU-instanced HUD/Overlay batch for HP/Shield/Build bars & selection rings.
// COLOR           = primary RGBA color (HP fill, shield, build fill, ring color, or solid fill)
// INSTANCE_CUSTOM = vec4(mode, ratio_or_radius, param_a, param_b)
//   mode 0 = flat filled quad
//   mode 1 = full framed bar: x=1, y=fill_ratio (0..1), z=trail_end_ratio (0..1), w=packed border (bx + by*256)
//   mode 2 = crisp anti-aliased circle ring: x=2, y=ring_norm_thickness (e.g. 0.08)

varying vec4 v_color;
varying float v_mode;
varying float v_ratio;
varying float v_trail;
varying float v_param;

void vertex() {
    v_color = COLOR;
    v_mode = INSTANCE_CUSTOM.x;
    v_ratio = INSTANCE_CUSTOM.y;
    v_trail = INSTANCE_CUSTOM.z;
    v_param = INSTANCE_CUSTOM.w;
}

void fragment() {
    int mode = int(v_mode + 0.5);
    if (mode == 0) {
        COLOR = v_color;
    } else if (mode == 1) {
        float bx = mod(v_param, 256.0) * 0.00390625;
        float by = floor(v_param * 0.00390625) * 0.00390625;
        if (UV.x < bx || UV.x > 1.0 - bx || UV.y < by || UV.y > 1.0 - by) {
            COLOR = vec4(0.0, 0.0, 0.0, 0.85 * v_color.a);
        } else {
            float u_in = (UV.x - bx) / max(0.001, 1.0 - 2.0 * bx);
            if (u_in <= v_ratio) {
                COLOR = v_color;
            } else if (v_trail > v_ratio && u_in <= v_trail) {
                COLOR = vec4(0.9098, 0.8157, 0.1020, 0.85 * v_color.a);
            } else {
                COLOR = vec4(0.0, 0.0, 0.0, 0.85 * v_color.a);
            }
        }
    } else {
        vec2 p = (UV - vec2(0.5)) * 2.0;
        float d = length(p);
        float half_w = max(0.02, v_ratio * 0.5);
        float target_r = 1.0 - half_w - 0.04;
        float dist_edge = abs(d - target_r);
        float edge_aa = fwidth(d) + 0.015;
        float alpha = 1.0 - smoothstep(half_w - edge_aa, half_w + edge_aa, dist_edge);
        if (alpha <= 0.01) {
            discard;
        }
        COLOR = vec4(v_color.rgb, v_color.a * alpha);
    }
}
