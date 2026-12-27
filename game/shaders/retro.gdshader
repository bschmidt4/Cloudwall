shader_type canvas_item;
render_mode unshaded;
// Shows the world as old consoles did: few steps of each color, with the ones in between made by a pattern of dots.
uniform sampler2D screen : hint_screen_texture, filter_nearest;
// How many screen pixels one dot of the pattern is wide
uniform float dot_size = 1.0;
uniform float steps = 40.0;
// How strong the player wants that: 0 for a clean picture, and twice as much means half as many steps.
uniform float filter_share = 1.0;
// How light, colorful and rich in contrast everything is. 1, 0 and 0 change nothing.
// What the player set
uniform float brightness = 1.0;
uniform float light = 1.32;
uniform float vibrance = 0.42;
uniform float contrast = 0.30;

// Lifts what is dark while black stays black, and gives dull colors more than strong ones, so that nothing glares.
vec3 grade(vec3 c) {
	c = pow(clamp(c, 0.0, 1.0), vec3(1.0 / (light * brightness)));
	c = mix(c, c * c * (3.0 - 2.0 * c), contrast);
	float most = max(c.r, max(c.g, c.b)), least = min(c.r, min(c.g, c.b));
	float dull = 1.0 - (most - least) / max(most, 0.001);
	return clamp(mix(vec3(dot(c, vec3(0.2126, 0.7152, 0.0722))), c, 1.0 + vibrance * (0.35 + dull)), 0.0, 1.0);
}

const float PATTERN[16] = { 0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0 };

void fragment() {
	ivec2 at = ivec2(floor(FRAGCOORD.xy / dot_size)) & ivec2(3);
	vec3 c = grade(texture(screen, SCREEN_UV).rgb);
	float n = steps / max(filter_share, 0.01);
	COLOR = vec4(filter_share < 0.01 ? c : floor(c * n + (PATTERN[at.y * 4 + at.x] + 0.5) / 16.0) / n, 1.0);
}
