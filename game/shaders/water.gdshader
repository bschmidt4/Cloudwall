shader_type spatial;
render_mode cull_disabled, shadows_disabled;
// Placeholder water: flat color with streaks that follow the current.
#include "common.gdshaderinc"
uniform float falling = 0.0;
varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec2 flow = (COLOR.rg - 0.5) * 8.0;
	float depth = COLOR.b;
	float streaks = vnoise((world.xz - flow * TIME) * 0.9) * 0.6 + vnoise((world.xz - flow * TIME) * 2.3) * 0.4;
	vec3 c = mix(vec3(0.10, 0.36, 0.42), vec3(0.03, 0.16, 0.27), depth);
	c = mix(c, vec3(0.75, 0.88, 0.92), smoothstep(0.72, 0.80, streaks) * 0.5);
	if (falling > 0.5) {
		float s = vnoise(vec2((world.x + world.z) * 1.4, world.y * 0.10 + TIME * 2.2));
		c = mix(vec3(0.32, 0.58, 0.68), vec3(0.92, 0.97, 1.0), smoothstep(0.3, 0.7, s));
		depth = 0.5;
	}
	ALBEDO = c;
	ALPHA = mix(0.55, 0.93, clamp(depth * 2.0, 0.0, 1.0));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += cel(abs(dot(NORMAL, LIGHT))) * ATTENUATION * LIGHT_COLOR / PI;
}
