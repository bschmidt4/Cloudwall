shader_type spatial;
// A mushroom as high as a house: a pale stem, gills that shine through, and a cap with spots.
#include "land.gdshaderinc"
uniform vec3 cap : source_color = vec3(0.6, 0.2, 0.5);
uniform vec3 gleam = vec3(0.2, 0.8, 1.0);
// Where its stem stands, on the island
uniform vec2 stands = vec2(0.0);
varying vec3 on;
varying float part;
// How much of the sun rays reach from here
varying float seen;

void vertex() {
	on = VERTEX - vec3(stands.x, 0.0, stands.y);
	part = COLOR.r;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	float turn = atan(on.z, on.x), out1 = length(on.xz), dark = 1.0 - smoothstep(0.5, 0.95, cloud_shade);
	float fibers = vnoise(vec2(turn * 14.0, on.y * 0.7)) * 0.6 + vnoise(vec2(turn * 40.0, on.y * 1.6)) * 0.4;
	vec3 c = vec3(0.62, 0.56, 0.46) * (0.6 + 0.6 * fibers);
	EMISSION = gleam * dark * smoothstep(0.62, 0.8, fibers) * 0.16;
	if (part > 0.75) {
		float broad = vnoise(on.xz * 0.35), fine = vnoise(on.xz * 3.0);
		c = cap * (0.55 + 0.5 * broad + 0.3 * fine);
		vec2 cell = floor(on.xz * 0.55 + 0.5), off = fract(on.xz * 0.55 + 0.5) - 0.32 - 0.36 * vec2(hash21(cell), hash21(cell + 5.0));
		float spot = step(0.35, hash21(cell + 2.0)) * (1.0 - smoothstep(0.2, 0.26, length(off) + 0.05 * fine));
		c = mix(c, vec3(0.85, 0.82, 0.72) * (0.8 + 0.3 * fine), spot);
		EMISSION = gleam * dark * spot * 0.4;
	} else if (part > 0.25) {
		float gill = abs(fract(turn * 22.0 / 3.14159) - 0.5) * 2.0;
		c = mix(cap, vec3(0.8, 0.7, 0.6), 0.6) * mix(0.35, 1.0, gill);
		EMISSION = gleam * gill * (0.12 + 0.75 * dark) * (0.8 + 0.2 * sin(TIME * 0.6 + out1));
	}
	ALBEDO = c;
	ROUGHNESS = 0.9;
	SPECULAR = 0.1;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
