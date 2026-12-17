shader_type canvas_item;

// AETHER CROWN Unified Y-Sorted Instanced MultiMesh shader for:
//   atlas_id 0 = Settlement & Civic Buildings + Convoys (TEXTURE)
//   atlas_id 2 = Living Resource Props: Trees/Mushrooms/Rocks/Aether (u_prop_tex)
//   atlas_id 6 = Modular Rig Vehicle Parts (u_vehicle_parts_tex)
//   atlas_id 7 = Modular Rig Dynamic FX / Building Overlays (u_dynamic_fx_tex)
//   atlas_id 9 = Tamed Beasts, Dragons & Eggs Parts (u_beast_dragon_tex)
//   atlas_id 10 = Hatchery, Sanctum & Racial Enclaves (u_empire_buildings_tex)
//   atlas_id 11 = 10-Level Main Halls & 3-Tier Ward Banners (u_main_halls_tex)
// INSTANCE_CUSTOM = vec4(u0 + flashBucket * 2.0, float(atlas_id) * 2.0 + v0, du, dv). Negative du triggers FlipX.

uniform sampler2D u_prop_tex : filter_nearest;
uniform sampler2D u_vehicle_parts_tex : filter_nearest;
uniform sampler2D u_dynamic_fx_tex : filter_nearest;
uniform sampler2D u_beast_dragon_tex : filter_nearest;
uniform sampler2D u_empire_buildings_tex : filter_nearest;
uniform sampler2D u_main_halls_tex : filter_nearest;

varying vec4 v_tint;
varying vec4 v_uv_rect;
varying float v_atlas_id;
varying float v_flash;

void vertex() {
    v_tint = COLOR;
    v_uv_rect = INSTANCE_CUSTOM;
    float aid = floor(INSTANCE_CUSTOM.y * 0.5 + 0.001);
    v_atlas_id = aid;
    v_flash = floor(INSTANCE_CUSTOM.x * 0.5 + 0.001) * 0.1;

    // Subtle pixel-stepped wind sway on top vertices for Living Resource trees (atlas_id == 2, COLOR.a = sway)
    if (aid > 1.5 && aid < 2.5 && COLOR.a > 0.5) {
        float phase = INSTANCE_CUSTOM.x * 23.0 + VERTEX.x * 0.02 + TIME * 2.1;
        VERTEX.x += sin(phase) * COLOR.a * 0.045 * step(0.0, UV.y - 0.5);
    }
}

void fragment() {
    vec2 fixed_uv = vec2(UV.x, 1.0 - UV.y);
    vec2 inner_uv = clamp(fixed_uv, vec2(0.004), vec2(0.996));
    float aid = floor(v_atlas_id + 0.5);
    float real_u0 = mod(v_uv_rect.x, 2.0);
    float real_v0 = v_uv_rect.y - aid * 2.0;

    float u = v_uv_rect.z < 0.0
        ? (real_u0 + (1.0 - inner_uv.x) * (-v_uv_rect.z))
        : (real_u0 + inner_uv.x * v_uv_rect.z);
    float v = real_v0 + inner_uv.y * v_uv_rect.w;
    vec2 sample_uv = vec2(u, v);

    vec4 tex;
    if (aid < 0.5) {
        tex = texture(TEXTURE, sample_uv);
    } else if (aid > 1.5 && aid < 2.5) {
        tex = texture(u_prop_tex, sample_uv);
    } else if (aid > 5.5 && aid < 6.5) {
        tex = texture(u_vehicle_parts_tex, sample_uv);
    } else if (aid > 6.5 && aid < 7.5) {
        tex = texture(u_dynamic_fx_tex, sample_uv);
    } else if (aid > 8.5 && aid < 9.5) {
        tex = texture(u_beast_dragon_tex, sample_uv);
    } else if (aid > 9.5 && aid < 10.5) {
        tex = texture(u_empire_buildings_tex, sample_uv);
    } else if (aid > 10.5) {
        tex = texture(u_main_halls_tex, sample_uv);
    } else {
        discard;
    }

    if (tex.a < 0.05) {
        discard;
    }

    float out_a = (aid > 1.5 && aid < 2.5) ? tex.a : (tex.a * v_tint.a);
    vec3 lit = tex.rgb * v_tint.rgb;
    if (v_flash > 0.01) {
        lit = mix(lit, vec3(1.0, 0.92, 0.92), clamp(v_flash, 0.0, 0.9));
    }
    COLOR = vec4(lit, out_a);
}
