shader_type canvas_item;

// Unified GPU MultiMesh instanced shader for Realm 2D pixel art (Phase 03, 06, 07, 08).
// Reads RealmSpriteAtlas Texture2DArray (or fallback single Texture2D), with Nearest sampling,
// half-texel UV clamping against bleed, FlipX, HitFlash, Alpha, and gentle Day/Night tint.
//
// MultiMesh instance contract (Transform2D, UseColors=true, UseCustomData=true, Stride=16):
//   COLOR           = vec4(tintR, tintG, tintB, alpha)
//   use_atlas_array=true : INSTANCE_CUSTOM = vec4(u0, v0, sgn_flip*(q2*0.25 + du), sgn_flash*(q3*0.25 + dv))
//     all values stay strictly within (-1, 1) to avoid OpenGL 3.3 fp16 mantissa quantization.
//     page = q2 + q3 * 4 (0..15), du/dv < 0.25 (<= 511px on 2048 atlas).
//   use_atlas_array=false: INSTANCE_CUSTOM = vec4(u0, v0, flipX ? -du : du, hitFlash ? -dv : dv)
//   When abs(INSTANCE_CUSTOM.z) < 0.00001 (du == 0): untextured solid quad (rain/storm streaks).

uniform sampler2DArray realm_atlas_array : filter_nearest;
uniform bool use_atlas_array = true;
uniform float atlas_page_size = 2048.0;
uniform vec3 day_night_tint = vec3(1.0, 1.0, 1.0);
uniform float night_factor = 0.0;
uniform float blood_eclipse = 0.0;

varying vec4 v_color;
varying vec2 v_uv_min;
varying vec2 v_uv_size;
varying float v_page;
varying float v_flip_x;
varying float v_hit_flash;
varying float v_untextured;

void vertex() {
    v_color = COLOR;

    float raw_u0 = INSTANCE_CUSTOM.x;
    float raw_v0 = INSTANCE_CUSTOM.y;
    float raw_du = INSTANCE_CUSTOM.z;
    float raw_dv = INSTANCE_CUSTOM.w;

    v_flip_x = raw_du < 0.0 ? 1.0 : 0.0;
    float abs_du = abs(raw_du);
    v_hit_flash = raw_dv < 0.0 ? 1.0 : 0.0;
    float abs_dv = abs(raw_dv);

    if (use_atlas_array && (abs_du > 0.00001 || abs_dv > 0.00001)) {
        float q2 = floor(abs_du * 4.0);
        float q3 = floor(abs_dv * 4.0);
        v_page = q2 + q3 * 4.0;
        v_uv_size = vec2(abs_du - q2 * 0.25, abs_dv - q3 * 0.25);
    } else {
        v_page = 0.0;
        v_uv_size = vec2(abs_du, abs_dv);
    }

    v_uv_min = vec2(raw_u0, raw_v0);
    v_untextured = (v_uv_size.x < 0.00001 || v_uv_size.y < 0.00001) ? 1.0 : 0.0;
}

void fragment() {
    // Godot QuadMesh in 2D CanvasItem places UV.y=0 at bottom (+Y); flip V so PNG top faces -Y.
    vec2 fixed_uv = vec2(v_flip_x > 0.5 ? (1.0 - UV.x) : UV.x, 1.0 - UV.y);

    vec4 col;
    if (v_untextured > 0.5) {
        // Soft vertical taper for procedural rain / storm streaks
        float taper = smoothstep(0.0, 0.18, fixed_uv.y) * smoothstep(1.0, 0.72, fixed_uv.y);
        col = vec4(v_color.rgb, v_color.a * max(0.35, taper));
    } else {
        float half_texel = 0.5 / max(64.0, atlas_page_size);
        vec2 uv_lo = v_uv_min + vec2(half_texel);
        vec2 uv_hi = max(uv_lo, v_uv_min + v_uv_size - vec2(half_texel));
        vec2 sample_uv = clamp(v_uv_min + fixed_uv * v_uv_size, uv_lo, uv_hi);

        if (use_atlas_array) {
            col = texture(realm_atlas_array, vec3(sample_uv, v_page));
        } else {
            col = texture(TEXTURE, sample_uv);
        }

        if (col.a <= 0.01) {
            discard;
        }

        // Preserve pixel art clarity: gently floor day/night tint so details never crush to mud at night
        vec3 eff_tint = max(day_night_tint, vec3(0.60, 0.63, 0.76));
        if (blood_eclipse > 0.01) {
            eff_tint = mix(eff_tint, vec3(0.98, 0.54, 0.58), blood_eclipse * 0.42);
        }
        col.rgb *= v_color.rgb * eff_tint;
        col.a *= v_color.a;
    }

    if (v_hit_flash > 0.001) {
        col.rgb = mix(col.rgb, vec3(1.0), v_hit_flash);
    }

    if (col.a <= 0.01) {
        discard;
    }
    COLOR = vec4(clamp(col.rgb, 0.0, 1.35), col.a);
}
