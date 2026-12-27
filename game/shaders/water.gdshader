shader_type spatial;
render_mode cull_disabled, shadows_disabled;
// Painted water: streaks that follow the current, foam along the shore, and the sky on it from a low angle.
#include "land.gdshaderinc"
global uniform vec3 sky_shine;
uniform float falling = 0.0;
varying vec3 world;
varying float mud;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	mud = land_at(land_uv(world.xz), MARKS).b;
}

void fragment() {
	vec2 flow = (COLOR.rg - 0.5) * 8.0;
	float depth = COLOR.b;
	float streaks = vnoise((world.xz - flow * TIME) * 0.9) * 0.6 + vnoise((world.xz - flow * TIME) * 2.3) * 0.4;
	vec3 c = mix(mix(vec3(0.10, 0.36, 0.42), vec3(0.03, 0.16, 0.27), depth), mix(vec3(0.085, 0.10, 0.045), vec3(0.03, 0.045, 0.03), depth), mud);
	float low = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0);
	c = mix(c, sky_shine * 0.62, low * 0.75);
	c = mix(c, vec3(0.75, 0.88, 0.92), smoothstep(0.72, 0.80, streaks) * 0.5 * (1.0 - mud * 0.8));
	// Foam comes and goes along the shore.
	float shore = smoothstep(0.055, 0.0, depth - 0.028 * sin(TIME * 0.9 + vnoise(world.xz * 0.3) * 9.0)) * smoothstep(0.25, 0.6, vnoise(world.xz * 1.7 + TIME * 0.12) + 0.2);
	c = mix(c, vec3(0.82, 0.92, 0.94), shore * 0.7 * (1.0 - mud * 0.85));
	if (falling > 0.5) {
		float s = vnoise(vec2((world.x + world.z) * 1.4, world.y * 0.10 + TIME * 2.2));
		c = mix(vec3(0.32, 0.58, 0.68), vec3(0.92, 0.97, 1.0), smoothstep(0.3, 0.7, s));
		depth = 0.5;
	}
	ALBEDO = c;
	ALPHA = falling > 0.5 ? 0.93 : max(mix(mix(0.55, 0.8, mud), 0.93, clamp(depth * 2.0, 0.0, 1.0)), max(shore * 0.8, low * 0.9));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += cel(abs(dot(NORMAL, LIGHT))) * ATTENUATION * LIGHT_COLOR / PI;
}
