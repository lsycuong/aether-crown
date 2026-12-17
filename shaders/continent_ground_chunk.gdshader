shader_type canvas_item;

// Gentle Day/Night + moonlight + subtle seasonal tint for Continent World static 64x64 tile chunks.
// Preserves crisp 1:1 pixel art without procedural water-ripple distortion or crushed shadows.

uniform vec3 day_night_tint = vec3(1.0, 1.0, 1.0);
uniform float night_factor = 0.0;
uniform float season_snow = 0.0;
uniform float blood_eclipse = 0.0;

void fragment() {
    vec4 base = texture(TEXTURE, UV);
    if (base.a <= 0.01) {
        discard;
    }

    // Keep pixel art vibrant: clamp minimum moonlight brightness so dark cliffs/forests remain readable
    vec3 night_floor = vec3(0.60, 0.64, 0.80);
    vec3 eff_tint = mix(day_night_tint, max(day_night_tint, night_floor), 0.85);

    // Subtle cool moonlight rim tint at night without muddying hue
    if (night_factor > 0.01) {
        vec3 moon_bias = vec3(0.94, 0.97, 1.06);
        eff_tint = mix(eff_tint, eff_tint * moon_bias, night_factor * 0.45);
    }

    // Light winter frost tint (does not smear opaque white over tiles)
    if (season_snow > 0.01) {
        float lum = dot(base.rgb, vec3(0.299, 0.587, 0.114));
        vec3 cool_frost = mix(base.rgb, vec3(0.84, 0.90, 0.98), smoothstep(0.32, 0.85, lum) * 0.22 * season_snow);
        base.rgb = cool_frost;
    }

    if (blood_eclipse > 0.01) {
        eff_tint = mix(eff_tint, vec3(0.98, 0.52, 0.56), blood_eclipse * 0.45);
    }

    COLOR = vec4(clamp(base.rgb * eff_tint, 0.0, 1.0), base.a);
}
