shader_type spatial;
render_mode cull_disabled;
// An animal of which each has a color of its own, such as there are in nature. See BeastCoat.cs. What its picture is made of comes from art/moves/hides.py.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap;
// How light its hide is there, how much of it has the second color, and how much stays as it was painted
uniform sampler2D parts : filter_linear_mipmap;
instance uniform float flash : instance_index(0) = 0.0;
instance uniform vec3 dark : source_color, instance_index(1) = vec3(0.1);
instance uniform vec3 mid : source_color, instance_index(2) = vec3(0.4);
instance uniform vec3 pale : source_color, instance_index(3) = vec3(0.8);
// The color of its spots, its mane, or its tail feathers, and how clear that is
instance uniform vec4 second : source_color, instance_index(4) = vec4(0.0);
instance uniform vec3 patch : source_color, instance_index(5) = vec3(0.8);
// Which pattern it has in the color of its patches, how much of that, how often it comes back, and a number that makes it differ from others
instance uniform vec4 marks : instance_index(6) = vec4(0.0);
// How much of its first look is left
instance uniform float own : instance_index(7) = 1.0;
// How much of its color there is. Fur is never as bright as paint, but the skin of some frogs is.
instance uniform float vivid : instance_index(8) = 0.8;
const int PATCHES = 1, SPOTS = 2, STRIPES = 3, GRIZZLED = 4, BELT = 5, TIPPED = 6, BARRED = 7, CROSS = 8, LINES = 9;

varying vec3 plain;
varying float seen;

void vertex() {
	// Across, up from 0 to 1, and ahead from 0 at the end of its tail to 1 at its nose
	plain = CUSTOM0.xyz;
}

float chance(vec3 p) {
	p = fract(p * 0.1031);
	p += dot(p, p.zyx + 31.32);
	return fract((p.x + p.y) * p.z);
}

float soft_noise(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(chance(i), chance(i + vec3(1, 0, 0)), f.x), mix(chance(i + vec3(0, 1, 0)), chance(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(chance(i + vec3(0, 0, 1)), chance(i + vec3(1, 0, 1)), f.x), mix(chance(i + vec3(0, 1, 1)), chance(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

// How far it is to the closest of some points strewn about, each with a size of its own
float strewn(vec3 p, float seed) {
	vec3 i = floor(p);
	float best = 9.0;
	for (int k = 0; k < 27; k++) {
		vec3 c = i + vec3(float(k % 3) - 1.0, float(k / 3 % 3) - 1.0, float(k / 9) - 1.0);
		vec3 at = c + 0.15 + 0.7 * vec3(chance(c + seed), chance(c + seed + 7.7), chance(c + seed + 15.1));
		best = min(best, length(p - at) / (0.6 + 0.8 * chance(c + seed + 3.3)));
	}
	return best;
}

// How much of its pattern is here
float pattern(vec3 p, float rag) {
	float much = marks.y, often = marks.z, seed = marks.w;
	int kind = int(marks.x + 0.5);
	if (kind == PATCHES) {
		float n = soft_noise(p * often * vec3(1.6, 0.5, 1.0) + seed) * 0.72 + soft_noise(p * often * vec3(3.6, 1.2, 2.3) + seed * 1.7) * 0.28;
		return smoothstep(0.0, 0.035, n - (1.0 - much) + rag * 0.05);
	}
	if (kind == SPOTS)
		return (1.0 - smoothstep(0.30, 0.40, strewn(p * often * vec3(1.0, 0.55, 1.0), seed) + rag * 0.08)) * much;
	if (kind == STRIPES) {
		// Around its body, closer together on its legs, and none are quite alike.
		float bend = (soft_noise(p * vec3(3.0, 2.2, 6.0) + seed) - 0.5) * 3.4, wave = sin(p.z * often + bend + abs(p.x) * 5.0);
		float broken = soft_noise(p * vec3(7.0, 3.6, 13.0) + seed + 4.0);
		return smoothstep(0.62, 0.74, wave * 0.62 + broken * 0.62 + rag * 0.12 - 0.22 * smoothstep(0.86, 0.94, p.z)) * much;
	}
	if (kind == GRIZZLED)
		return much * clamp(0.45 + rag * 1.3 + 1.1 * (soft_noise(p * often * vec3(1.0, 0.5, 0.4) + seed) - 0.5), 0.0, 1.0) * smoothstep(0.25, 0.6, p.y);
	if (kind == BELT) {
		float at = p.z + (soft_noise(p * 7.0 + seed) - 0.5) * 0.06 + rag * 0.015;
		return smoothstep(often - much, often - much + 0.012, at) * smoothstep(often + much, often + much - 0.012, at);
	}
	if (kind == TIPPED)
		return much * smoothstep(0.52, 0.95, p.y + rag * 0.35 + (soft_noise(p * often + seed) - 0.5) * 0.3) * smoothstep(0.98, 0.86, p.z);
	if (kind == BARRED)
		return much * smoothstep(-0.15, 0.25, sin((p.y * 0.8 - p.z * 0.9 + rag * 0.03) * often + (soft_noise(p * 5.0 + seed) - 0.5) * 2.0));
	if (kind == CROSS) {
		float line = (1.0 - smoothstep(0.010, 0.020, abs(p.x) + rag * 0.01)) * smoothstep(0.45, 0.55, p.y);
		float across = (1.0 - smoothstep(0.010, 0.020, abs(p.z - often) + rag * 0.01)) * smoothstep(0.40, 0.50, p.y);
		return much * max(line, across);
	}
	if (kind == LINES) {
		float side = abs(p.x) + (soft_noise(vec3(p.z * 9.0, seed, 0.0)) - 0.5) * 0.02;
		return much * (1.0 - smoothstep(0.012, 0.024, abs(side - often) + rag * 0.01)) * smoothstep(0.3, 0.45, p.y);
	}
	return 0.0;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 was = texture(picture, UV).rgb, part = texture(parts, UV).rgb;
	vec3 c = part.r < 0.5 ? mix(dark, mid, part.r * 2.0) : mix(mid, pale, part.r * 2.0 - 1.0);
	float rag = soft_noise(plain * vec3(90.0, 45.0, 26.0)) - 0.5;
	c *= 1.0 + 0.16 * rag;
	c = mix(c, second.rgb * (0.7 + 0.6 * part.r), part.g * second.a);
	if (marks.x > 0.5)
		c = mix(c, patch * (0.82 + 0.3 * part.r), pattern(plain, rag));
	c = mix(vec3(dot(c, vec3(0.3, 0.59, 0.11))), c, vivid);
	c = mix(c, was, max(own, part.b));
	ALBEDO = mix(c, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
