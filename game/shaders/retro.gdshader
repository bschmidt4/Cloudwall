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
// Below 0 where the picture is under water: what to add up for a point of the screen. See underwater.gdshader.
uniform vec3 wet = vec3(0.0, 0.0, 1.0);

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
	vec2 seen = SCREEN_UV;
	float under = dot(vec3(seen, 1.0), wet) < 0.0 ? 1.0 : 0.0;
	if (under > 0.5) {
		// Water bends what is seen through it, but never pulls in what is above its edge.
		vec2 bent = seen + vec2(sin(seen.y * 19.0 + TIME * 1.6) + 0.5 * sin(seen.y * 43.0 - TIME * 2.3), cos(seen.x * 17.0 + TIME * 1.3)) * 0.0024;
		if (dot(vec3(bent, 1.0), wet) < 0.0) seen = clamp(bent, vec2(0.001), vec2(0.999));
	}
	vec3 c = grade(texture(screen, seen).rgb);
	// Red goes first, and it is darker towards the edges.
	c *= mix(vec3(1.0), vec3(0.80, 0.97, 1.0) * (1.0 - 0.45 * smoothstep(0.35, 1.0, length((SCREEN_UV - 0.5) * vec2(1.5, 1.3)))), under);
	float n = steps / max(filter_share, 0.01);
	COLOR = vec4(filter_share < 0.01 ? c : floor(c * n + (PATTERN[at.y * 4 + at.x] + 0.5) / 16.0) / n, 1.0);
}
