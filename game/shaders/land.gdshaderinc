// The colors of the regions. LandColors paints them into one picture of the whole land.
#include "common.gdshaderinc"

global uniform sampler2DArray land_look;
global uniform float land_span;
// How clearly the shadows of clouds show on the ground.
global uniform float cloud_shade;

const float GRASS = 0.0, PATCH = 1.0, FLOOR = 2.0, ROCK = 3.0, MARKS = 4.0;

// Where in the picture a place is. Shifted a little here and there, so that borders wander.
vec2 land_uv(vec2 xz) {
	vec2 wander = vec2(vnoise(xz * 0.021), vnoise(xz * 0.021 + 31.7)) - 0.5;
	return (xz + wander * 34.0) / max(land_span, 1.0) + 0.5;
}

vec4 land_at(vec2 uv, float what) {
	return textureLod(land_look, vec3(clamp(uv, 0.001, 0.999), what), 0.0);
}

vec3 grass_at(vec2 xz, vec2 uv) {
	float broad = vnoise(xz * 0.018), fine = vnoise(xz * 0.11 + 40.0);
	vec4 patches = land_at(uv, PATCH);
	vec3 c = land_at(uv, GRASS).rgb * mix(0.62, 1.38, smoothstep(0.25, 0.8, broad));
	return mix(c, patches.rgb, smoothstep(0.52, 0.92, fine) * patches.a);
}

float snow_at(float height, float n, float snowy) {
	return smoothstep(66.0, 84.0, height + (n - 0.5) * 22.0) * snowy;
}

// Shadows of clouds that drift across the land
float under_clouds(vec2 xz, float time) {
	vec2 p = xz * 0.0032 + vec2(time * 0.011, time * 0.005);
	float d = vnoise(p) * 0.62 + vnoise(p * 2.7 + 5.3) * 0.38;
	return 1.0 - smoothstep(0.50, 0.66, d) * 0.55 * cloud_shade;
}
