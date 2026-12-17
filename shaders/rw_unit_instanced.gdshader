shader_type canvas_item;

// Port 1:1 from original Aether Crown shaders:
//   - mode 0: pureGreenTeamColor.frag
//   - mode 1: hueShiftTeamColor.frag
//   - mode 2: hueAddTeamColor.frag
//   - mode 3: shadow silhouette pass (black tinted by texture alpha * instance alpha)
//   - mode 4: multiplicative tint (shield bubbles)
//
// For MultiMeshInstance2D GPU batching:
//   COLOR           = teamColor (rgba)
//   INSTANCE_CUSTOM = vec4(mode + teamIdx * 16.0, local_cell_index, page_index + (is_hires ? 1024.0 : 0.0) + (flip_x ? 2048.0 : 0.0), flash_or_highlight)

uniform int team_color_mode : hint_range(0, 5) = 0;
uniform float team_color_amount : hint_range(0.0, 2.0) = 1.0;
uniform vec4 fallback_team_color : source_color = vec4(0.2, 0.7, 1.0, 1.0);
uniform bool use_instance_color = true;
uniform bool use_mega_atlas = false;
uniform bool use_mega_atlas_array = false;
uniform sampler2DArray mega_atlas_array : filter_nearest;
uniform sampler2D faction_palette_lut : filter_nearest;
uniform bool use_faction_lut = false;
uniform float u_night_factor = 0.0;
uniform float atlas_grid_cols = 32.0;

varying vec4 v_team_color;
varying float v_mode;
varying float v_cell;
varying float v_page_flags;
varying float v_flip_x;
varying float v_flash;

void vertex() {
    if (use_instance_color) {
        v_team_color = COLOR;
        v_mode = floor(INSTANCE_CUSTOM.x + 0.001);
        v_cell = floor(INSTANCE_CUSTOM.y + 0.001);
        float z_raw = floor(INSTANCE_CUSTOM.z + 0.001);
        v_flip_x = step(2047.5, z_raw);
        v_page_flags = mod(z_raw, 2048.0);
        v_flash = INSTANCE_CUSTOM.w;
    } else {
        v_team_color = fallback_team_color;
        v_mode = float(team_color_mode);
        v_cell = 0.0;
        v_flip_x = 0.0;
        v_page_flags = 0.0;
        v_flash = 0.0;
    }
}

void fragment() {
    // Godot QuadMesh vertices place UV.y=0 at +0.5 (bottom in 2D CanvasItem); flip V so PNG top faces -Y.
    vec2 fixed_uv = vec2(v_flip_x > 0.5 ? (1.0 - UV.x) : UV.x, 1.0 - UV.y);
    vec4 color;

    if (use_mega_atlas_array) {
        float page = mod(v_page_flags, 1024.0);
        float grid = v_page_flags >= 1023.5 ? 16.0 : atlas_grid_cols;
        float col = mod(v_cell, grid);
        float row = floor(v_cell / grid);
        vec2 inner_uv = clamp(fixed_uv, vec2(0.004), vec2(0.996));
        vec2 sample_uv = vec2((col + inner_uv.x) / grid, (row + inner_uv.y) / grid);
        color = texture(mega_atlas_array, vec3(sample_uv, page));
    } else {
        vec2 sample_uv = fixed_uv;
        if (use_mega_atlas) {
            float col = mod(v_cell, atlas_grid_cols);
            float row = floor(v_cell / atlas_grid_cols);
            vec2 inner_uv = clamp(fixed_uv, vec2(0.004), vec2(0.996));
            sample_uv = vec2((col + inner_uv.x) / atlas_grid_cols, (row + inner_uv.y) / atlas_grid_cols);
        }
        color = texture(TEXTURE, sample_uv);
    }

    if (color.a <= 0.01) {
        discard;
    }

    int mode = int(mod(v_mode, 16.0) + 0.5);
    int team_idx = int(floor(v_mode / 16.0) + 0.001);

    if (mode == 3) {
        COLOR = vec4(0.0, 0.0, 0.0, color.a * v_team_color.a);
    } else {
        if (mode == 5) {
            // FactionPaletteLUT (CATALOG_FACTIONS §5): green-mask cloak/trim -> LUT Primary/Trim + Night Emissive
            vec3 lut_primary = v_team_color.rgb;
            vec3 lut_trim = mix(v_team_color.rgb, vec3(0.95, 0.80, 0.35), 0.35);
            vec3 lut_emissive = vec3(0.25, 0.85, 1.0);
            if (use_faction_lut) {
                float lut_v = (float(clamp(team_idx, 0, 19)) + 0.5) / 20.0;
                lut_primary = texture(faction_palette_lut, vec2(0.125, lut_v)).rgb;
                lut_trim = texture(faction_palette_lut, vec2(0.375, lut_v)).rgb;
                lut_emissive = texture(faction_palette_lut, vec2(0.875, lut_v)).rgb;
            }
            float max_rb = max(color.r, color.b);
            if (color.g > max_rb + 0.05) {
                float lum = clamp(color.r * 0.25 + color.g * 0.65 + color.b * 0.10, 0.18, 1.35);
                float mask_w = clamp((color.g - max_rb) * 3.5, 0.0, 1.0);
                vec3 mapped = mix(lut_primary, lut_trim, smoothstep(0.65, 0.95, lum)) * lum;
                color.rgb = mix(color.rgb, mapped, mask_w);
            } else if (u_night_factor > 0.05 && color.b > 0.72 && color.r < 0.45) {
                color.rgb += lut_emissive * (u_night_factor * 0.32);
            }
        } else if (mode == 0) {
            // pureGreenTeamColor.frag
            float threshold = 0.04;
            if (color.g > 0.0 && abs(color.r - color.b) <= threshold) {
                float lightness = color.r;
                float greenness = color.g - lightness;
                color.rgb = vec3(lightness) + v_team_color.rgb * greenness;
            }
        } else if (mode == 1) {
            // hueShiftTeamColor.frag
            float hueness = max(abs(color.r - color.g), max(abs(color.g - color.b), abs(color.b - color.r)));
            if (hueness > (15.0 / 256.0)) {
                float lightness = min(color.r, min(color.g, color.b));
                color.rgb = vec3(lightness) + v_team_color.rgb * hueness;
            }
        } else if (mode == 4) {
            color.rgb *= v_team_color.rgb;
        } else {
            // hueAddTeamColor.frag
            color.rgb += v_team_color.rgb * team_color_amount;
        }

        if (v_flash > 0.001) {
            color.rgb = mix(color.rgb, vec3(1.0), clamp(v_flash, 0.0, 1.0));
        }

        color.a *= v_team_color.a;
        COLOR = color;
    }
}
