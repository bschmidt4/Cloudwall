shader_type spatial;
render_mode cull_disabled, shadows_disabled;
// Two layers of painted ripples that follow the current, foam along the shore, and the sky on it from a low angle.
#include "land.gdshaderinc"
global uniform vec3 sky_shine;
uniform sampler2D picture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float falling = 0.0;
varying vec3 world;
varying float mud;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	mud = land_at(land_uv(world.xz), MARKS).b;
}

// The picture carried along for a while, and then again from the start, twice at different times so that nobody sees it.
vec3 carried(vec2 p, vec2 flow, float size) {
	float a = fract(TIME * 0.25), b = fract(TIME * 0.25 + 0.5);
	return mix(texture(picture, (p - flow * a * 4.0) / size).rgb, texture(picture, (p - flow * b * 4.0) / size + 0.37).rgb, abs(a * 2.0 - 1.0));
}

void fragment() {
	vec2 flow = (COLOR.rg - 0.5) * 8.0;
	float depth = COLOR.b, far = smoothstep(20.0, 220.0, length(VERTEX));
	vec2 waves = vec2(TIME * 0.18, TIME * 0.11);
	vec3 near = carried(world.xz + waves, flow, 5.0), wide = carried(world.zx - waves * 1.7, flow.yx, 17.0);
	vec3 ripples = mix(near * 0.6 + wide * 0.4, wide, far);
	vec3 c = ripples * mix(vec3(1.0, 1.05, 1.0), vec3(0.42, 0.52, 0.72), depth);
	c = mix(c, vec3(ripples.g) * mix(vec3(0.42, 0.44, 0.20), vec3(0.17, 0.20, 0.11), depth), mud);
	float low = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	c = mix(c, sky_shine * (0.55 + ripples.g * 0.35), low * 0.65);
	// Foam comes and goes along the shore.
	float shore = smoothstep(0.075, 0.02, depth - 0.03 * sin(TIME * 0.9 + vnoise(world.xz * 0.3) * 9.0)) * smoothstep(0.3, 0.55, near.r + near.g * 0.6);
	c = mix(c, vec3(0.88, 0.96, 0.98), shore * 0.85 * (1.0 - mud * 0.85));
	if (falling > 0.5) {
		float s = texture(picture, vec2((world.x + world.z) * 0.07, -world.y * 0.02 - TIME * 0.45)).g * 0.6 + texture(picture, vec2((world.x - world.z) * 0.16, -world.y * 0.035 - TIME * 0.7)).g * 0.4;
		c = mix(vec3(0.20, 0.50, 0.66), vec3(0.95, 0.99, 1.0), smoothstep(0.28, 0.62, s));
		depth = 0.5;
	}
	// What stands around it is mirrored, broken up by the ripples.
	if (rays_on > 0.5 && falling < 0.5) {
		vec4 shows = textureLod(ray_mirror, SCREEN_UV + (ripples.rg - 0.45) * vec2(0.03, 0.06) / (1.0 + length(VERTEX) * 0.03), 0.0);
		float much = clamp(shows.a, 0.0, 1.0) * mix(0.22, 0.75, low) * (1.0 - shore) * (1.0 - mud * 0.5);
		c *= 1.0 - much;
		EMISSION = shows.rgb * much;
	}
	ALBEDO = c;
	ALPHA = falling > 0.5 ? 0.95 : max(mix(mix(0.6, 0.8, mud), 0.94, clamp(depth * 2.0, 0.0, 1.0)), max(shore * 0.9, low * 0.9));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float d = dot(NORMAL, LIGHT);
	DIFFUSE_LIGHT += soft(abs(d)) * ATTENUATION * LIGHT_COLOR / PI;
}
