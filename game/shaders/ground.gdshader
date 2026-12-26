shader_type spatial;
#include "common.gdshaderinc"
// For islands, so that the pattern moves along with them.
uniform bool rides = false;
varying vec3 world;
varying vec3 up;

void vertex() {
	world = rides ? VERTEX : (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	up = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	float n = fbm(world.xz * 0.35);
	vec3 rock = mix(vec3(0.115, 0.095, 0.085), vec3(0.24, 0.20, 0.165), fbm(vec2(world.x + world.z, world.y * 2.5) * 0.4));
	vec3 soil = mix(vec3(0.105, 0.062, 0.032), vec3(0.18, 0.115, 0.062), n);
	float steep = 1.0 - up.y + (n - 0.5) * 0.12;
	vec3 base = mix(COLOR.rgb * (0.85 + n * 0.3), meadow(world.xz), COLOR.a);
	// Red ground, as in the canyon, has rock to match.
	rock = mix(rock, COLOR.rgb * (0.55 + n * 0.5), smoothstep(1.4, 1.9, COLOR.r / max(COLOR.g, 0.01)));
	soil = mix(base * 0.8, soil, COLOR.a);
	vec3 c = mix(base, soil, smoothstep(0.16, 0.24, steep));
	c *= 0.9;
	ALBEDO = mix(c, rock, smoothstep(0.34, 0.46, steep));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += cel(dot(NORMAL, LIGHT)) * ATTENUATION * LIGHT_COLOR / PI;
}
