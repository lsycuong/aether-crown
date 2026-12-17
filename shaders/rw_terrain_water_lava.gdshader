shader_type canvas_item;

// Animated water caustic + shoreline wave shimmer, lava magma glow,
// bioluminescent/ice shimmer, and global Day/Night ambient lighting.
// Mask channels: R = water, G = lava, B = ice/bioluminescent spore glow.

uniform sampler2D mask_tex : filter_nearest;
uniform vec2 chunk_tile_origin = vec2(0.0, 0.0);
uniform vec2 chunk_tiles = vec2(64.0, 64.0);
uniform sampler2D water_layer1_tex : repeat_enable, filter_linear;
uniform sampler2D water_layer2_tex : repeat_enable, filter_linear;
uniform bool has_fancy_water_textures = false;
uniform vec3 day_night_tint = vec3(1.0, 1.0, 1.0);
uniform float night_factor = 0.0;
uniform float season_snow = 0.0;
uniform float blood_eclipse = 0.0;

void fragment() {
    vec4 mask = texture(mask_tex, UV);
    vec4 base = texture(TEXTURE, UV);
    vec2 world_tile = chunk_tile_origin + UV * chunk_tiles;

    // Gate on water mask AND blue-dominant water color so grass/shore cliffs never ripple
    float water_hue = smoothstep(0.03, 0.14, base.b - max(base.r, base.g) * 0.85);
    float water_weight = mask.r * water_hue;

    if (water_weight > 0.001) {
        float s1 = sin(world_tile.y * 1.40 + TIME * 1.30);
        float c1 = cos(world_tile.x * 1.30 + TIME * 1.10);
        vec2 wave_uv = vec2(s1 * 0.0018, c1 * 0.0018) * water_weight;

        vec4 rip = texture(TEXTURE, clamp(UV + wave_uv, vec2(0.001), vec2(0.999)));
        float rip_hue = smoothstep(0.03, 0.14, rip.b - max(rip.r, rip.g) * 0.85);
        base.rgb = mix(base.rgb, rip.rgb, rip_hue * water_weight * 0.72);

        float caustic = sin((world_tile.x * 0.95 + world_tile.y * 0.75) + TIME * 1.15)
                      * cos((world_tile.x * 0.70 - world_tile.y * 0.90) - TIME * 0.85);

        vec3 water_col = base.rgb * (1.0 + caustic * 0.075)
                       + max(0.0, caustic - 0.35) * vec3(0.04, 0.08, 0.13);

        if (has_fancy_water_textures) {
            vec3 t1 = texture(water_layer1_tex, world_tile * 0.12 + vec2(TIME * 0.025, TIME * 0.025)).rgb;
            vec3 t2 = texture(water_layer2_tex, world_tile * 0.10 - vec2(TIME * 0.018, 0.0)).rgb;
            water_col = mix(water_col, water_col * 0.68 + (t1 + t2) * 0.32, 0.35);
        }

        base.rgb = mix(base.rgb, clamp(water_col, 0.0, 1.0), water_weight);
    }

    // Gate on lava mask AND hot orange/red lava pixel tone
    float lava_hue = smoothstep(0.05, 0.20, base.r - base.b - 0.08);
    float lava_weight = mask.g * lava_hue;

    if (lava_weight > 0.001) {
        float magma1 = sin(world_tile.x * 1.30 + TIME * 0.90) * cos(world_tile.y * 1.30 - TIME * 0.75);
        float magma2 = sin((world_tile.x - world_tile.y) * 1.80 + TIME * 1.25);
        float glow = magma1 * 0.60 + magma2 * 0.40;
        vec3 lava_col = base.rgb * (1.0 + glow * 0.12) + max(0.0, glow) * vec3(0.14, 0.055, 0.0);
        base.rgb = mix(base.rgb, clamp(lava_col, 0.0, 1.0), lava_weight);
    }

    // Winter 4-Season snow cover & frozen shallow water (keeps lava & cliffs readable)
    if (season_snow > 0.01) {
        vec2 snow_cell = floor(world_tile * 4.0);
        float snow_hash = fract(sin(dot(snow_cell, vec2(12.9898, 78.233))) * 43758.5453);
        if (water_weight > 0.15) {
            vec3 ice_col = mix(base.rgb, vec3(0.68, 0.86, 0.96), 0.72 * season_snow);
            float crack = step(0.92, fract((world_tile.x * 0.45 + world_tile.y * 0.35) + snow_hash * 0.15));
            ice_col = mix(ice_col, vec3(0.88, 0.96, 1.0), crack * 0.35 * season_snow);
            base.rgb = ice_col;
        } else if (lava_weight < 0.05) {
            float lum = dot(base.rgb, vec3(0.299, 0.587, 0.114));
            float frost_mask = smoothstep(0.24, 0.78, lum + snow_hash * 0.14);
            vec3 snow_col = mix(vec3(0.76, 0.84, 0.92), vec3(0.92, 0.95, 0.99), snow_hash);
            base.rgb = mix(base.rgb, snow_col, frost_mask * 0.74 * season_snow);
        }
    }

    // Nighttime emissive response: lava & bioluminescent spore pools stay luminous at night
    float spore_glow = mask.b * smoothstep(0.25, 0.75, base.b + base.g * 0.5) * night_factor;
    vec3 eff_tint = mix(day_night_tint, vec3(1.16, 0.94, 0.82), clamp(lava_weight * night_factor * 0.85, 0.0, 1.0));
    eff_tint = mix(eff_tint, vec3(0.75, 0.92, 1.08), clamp(spore_glow * 0.65, 0.0, 1.0));
    if (blood_eclipse > 0.01) {
        eff_tint = mix(eff_tint, vec3(0.96, 0.36, 0.44), blood_eclipse * 0.58);
    }

    COLOR = vec4(clamp(base.rgb * eff_tint, 0.0, 1.0), base.a);
}
