shader_type canvas_item;

// Ground Skill Telegraph & Boss Interrupt Ring Decal Shader (0-alloc GPU MultiMesh).
// INSTANCE_CUSTOM = vec4(shape (0=Circle, 1=Cone, 2=Line), progress01, halfAngleRad, pulseSeed)
// COLOR = vec4(r, g, b, alpha)

varying vec4 v_col;
varying float v_shape;
varying float v_prog;
varying float v_half_ang;

void vertex() {
    v_col = COLOR;
    v_shape = floor(INSTANCE_CUSTOM.x + 0.5);
    v_prog = clamp(INSTANCE_CUSTOM.y, 0.0, 1.0);
    v_half_ang = INSTANCE_CUSTOM.z;
}

void fragment() {
    vec2 p = UV * 2.0 - vec2(1.0);
    p.y = -p.y;
    float alpha = 0.0;
    float edge_glow = 0.0;
    float dark_rim = 0.0;

    if (v_shape < 0.5) {
        // Circle: crisp dark contrast rim + glowing dashed outer ring + growing inner wave
        float r = length(p);
        if (r > 1.0) discard;
        dark_rim = smoothstep(0.87, 0.90, r) * (1.0 - smoothstep(0.97, 1.0, r)) * 0.70;
        float outer_ring = smoothstep(0.90, 0.945, r) * (1.0 - smoothstep(0.975, 0.995, r));
        float inner_wave = step(r, max(0.05, v_prog)) * 0.36;
        float sweep_ring = smoothstep(v_prog - 0.045, v_prog, r) * (1.0 - smoothstep(v_prog, v_prog + 0.03, r)) * 0.85;
        float dash = step(0.28, fract(atan(p.y, p.x) * 3.18 + TIME * 1.5));
        alpha = max(dark_rim, max(outer_ring * (0.72 + 0.28 * dash), max(inner_wave, sweep_ring)));
        edge_glow = max(outer_ring, sweep_ring);
    } else if (v_shape < 1.5) {
        // Cone: vertex at p.x = -1..+1 mapped along forward (+X) from (-0.95, 0)
        vec2 q = vec2(p.x * 0.5 + 0.5, p.y);
        float dist = length(q);
        if (dist > 1.0 || dist < 0.02) discard;
        float ang = abs(atan(q.y, max(0.001, q.x)));
        if (ang > v_half_ang) discard;
        float edge_ang = smoothstep(v_half_ang - 0.07, v_half_ang - 0.01, ang);
        float edge_rad = smoothstep(0.91, 0.975, dist);
        dark_rim = max(smoothstep(v_half_ang - 0.10, v_half_ang - 0.05, ang), smoothstep(0.88, 0.92, dist)) * 0.55;
        float fill = step(dist, max(0.05, v_prog)) * 0.42;
        float sweep = smoothstep(v_prog - 0.04, v_prog, dist) * (1.0 - smoothstep(v_prog, v_prog + 0.03, dist)) * 0.85;
        alpha = max(dark_rim, max(max(edge_ang, edge_rad) * 0.95, max(fill, sweep)));
        edge_glow = max(max(edge_ang, edge_rad), sweep);
    } else {
        // Line rectangle: forward along X (UV.x 0..1), width along Y (p.y -1..1)
        float border_y = smoothstep(0.83, 0.94, abs(p.y));
        float border_x = smoothstep(0.95, 0.99, abs(p.x));
        dark_rim = max(smoothstep(0.76, 0.83, abs(p.y)), smoothstep(0.92, 0.955, abs(p.x))) * 0.55;
        float fill_x = step(UV.x, max(0.05, v_prog)) * 0.40;
        float sweep_x = smoothstep(v_prog - 0.04, v_prog, UV.x) * (1.0 - smoothstep(v_prog, v_prog + 0.03, UV.x)) * 0.85;
        alpha = max(dark_rim, max(max(border_y, border_x) * 0.95, max(fill_x, sweep_x)));
        edge_glow = max(max(border_y, border_x), sweep_x);
    }

    if (alpha <= 0.02) discard;
    float pulse = 0.86 + 0.14 * sin(TIME * 10.5);
    vec3 rim_col = mix(vec3(0.06, 0.04, 0.08), v_col.rgb, clamp(edge_glow * 1.4, 0.0, 1.0));
    vec3 col = mix(rim_col, vec3(1.0, 0.97, 0.90), edge_glow * 0.55) * pulse;
    COLOR = vec4(col, alpha * v_col.a);
}
