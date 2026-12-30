shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, depth_test_disabled, shadows_disabled, cull_disabled, fog_disabled;
// Laid over the whole picture while the camera is under water: the further away, the more the water hides, and light from the waves plays over the bottom.
// Where the camera is only half in it, only that part of the picture changes.
#include "common.gdshaderinc"
uniform sampler2D depths : hint_depth_texture, filter_nearest, repeat_disable;
// What to add up for a point of the screen: below 0 it is under water
uniform vec3 line = vec3(0.0, 0.0, 1.0);
// How high the water is there
uniform float surface = 0.0;
uniform vec3 tint = vec3(0.04, 0.17, 0.23);
uniform float thick = 0.09;
// How much light comes from the sky
uniform float light = 1.0;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

// Bright lines that wander over each other, as below real waves
float dances(vec2 p) {
	p += vec2(vnoise(p * 0.7 + TIME * 0.35), vnoise(p * 0.7 + 9.0 - TIME * 0.3)) * 1.3;
	float a = 1.0 - abs(vnoise(p + TIME * 0.25) * 2.0 - 1.0), b = 1.0 - abs(vnoise(p * 1.7 - TIME * 0.3 + 5.0) * 2.0 - 1.0);
	return pow(a * b, 5.0);
}

void fragment() {
	float side = dot(vec3(SCREEN_UV, 1.0), line);
	float wet = 1.0 - smoothstep(-0.5, 0.5, side / max(fwidth(side), 1e-6));
	if (wet <= 0.0) discard;
	float raw = texture(depths, SCREEN_UV).r;
	vec4 seen = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, max(raw, 1e-6), 1.0);
	vec3 at = (INV_VIEW_MATRIX * vec4(seen.xyz / seen.w, 1.0)).xyz, way = at - CAMERA_POSITION_WORLD;
	float far = length(way);
	way /= far;
	// Above the surface there is no water any more.
	if (way.y > 0.001) far = min(far, (surface - CAMERA_POSITION_WORLD.y) / way.y);
	far = max(far, 0.0);
	float hides = 1.0 - exp(-far * thick);
	// Light comes from above, and less of it further down.
	float deep = max(surface - CAMERA_POSITION_WORLD.y, 0.0);
	vec3 water = tint * (0.75 + 0.7 * smoothstep(-0.5, 1.0, way.y)) * exp(-deep * 0.07);
	float below = surface - at.y;
	float plays = below > 0.05 && raw > 0.0 ? dances(at.xz * 0.9 + at.y * 0.4) * smoothstep(0.05, 0.5, below) * exp(-below * 0.16) : 0.0;
	ALBEDO = (water * hides + vec3(0.55, 0.85, 0.80) * plays * 0.5 * light * (1.0 - hides)) * wet;
	ALPHA = hides * wet;
}
