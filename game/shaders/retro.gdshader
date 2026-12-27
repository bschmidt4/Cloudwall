shader_type canvas_item;
render_mode unshaded;
// Shows the world as old consoles did: few steps of each color, with the ones in between made by a pattern of dots.
uniform sampler2D screen : hint_screen_texture, filter_nearest;
// How many screen pixels one dot of the pattern is wide
uniform float dot_size = 1.0;
uniform float steps = 40.0;

const float PATTERN[16] = { 0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0 };

void fragment() {
	ivec2 at = ivec2(floor(FRAGCOORD.xy / dot_size)) & ivec2(3);
	vec3 c = texture(screen, SCREEN_UV).rgb;
	COLOR = vec4(floor(c * steps + (PATTERN[at.y * 4 + at.x] + 0.5) / 16.0) / steps, 1.0);
}
