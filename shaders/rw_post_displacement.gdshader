shader_type canvas_item;

// Port 1:1 from Aether Crown `assets/shaders/post_displacement.frag`:
// Screen shockwave UV displacement encoded in R/G around 128/255, weighted by alpha.

uniform sampler2D screen_texture : hint_screen_texture, filter_linear_mipmap;
uniform float u_offset_by = 0.06;

void fragment() {
    vec4 sprite_color = texture(TEXTURE, UV);
    vec2 screen_offset = u_offset_by * (sprite_color.xy - vec2(128.0 / 255.0)) * sprite_color.a * COLOR.a;
    vec2 displaced_uv = clamp(SCREEN_UV + screen_offset, vec2(0.0), vec2(1.0));
    COLOR = texture(screen_texture, displaced_uv);
}
