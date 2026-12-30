shader_type spatial;
render_mode cull_disabled;
// Vines that hang from rocks: a stem with leaves on both sides, and here and there a bud that shines.
#include "land.gdshaderinc"
uniform vec3 leaf = vec3(0.08, 0.17, 0.03);
uniform vec3 bud = vec3(0.3, 0.9, 1.0);
// Meters from the stem, and down along the vine
varying vec2 on;
// How bright it is there in red, how freely it swings in green, and which vine it is in blue
varying vec3 its;
// How much of the sun rays reach from here
varying float seen;

float leaf_at(vec2 p, float each, float shift, float size) {
	float row = floor(p.y / each + shift);
	float side = p.x < 0.0 ? 0.0 : 1.0, odd = hash21(vec2(row + side * 31.0, its.b * 97.0));
	vec2 q = vec2(abs(p.x), (fract(p.y / each + shift) - 0.35 - odd * 0.3) * each);
	// It grows outward and hangs down a little.
	q.y -= q.x * 0.55;
	float along = clamp(q.x / (size * (0.6 + 0.4 * odd)), 0.0, 1.0);
	return (sin(along * 3.14159) * 0.2 + 0.01) * size - abs(q.y);
}

void vertex() {
	on = UV;
	its = COLOR.rgb;
	float gust = sin(TIME * 0.9 + its.b * 40.0 + UV.y * 0.35) + 0.4 * sin(TIME * 2.3 + its.b * 90.0 + UV.y);
	VERTEX.xz += vec2(1.0, 0.5) * gust * 0.16 * its.g;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = mix(0.3, 1.0, rays.x);
	float wide = abs(UV2.x), off = length(VERTEX), shape = max(leaf_at(on, 0.26, 0.0, wide), leaf_at(on, 0.31, 0.5, wide * 0.8));
	shape = max(shape, 0.025 - abs(on.x));
	// Too far away for single leaves they become a band that is as wide.
	float far = smoothstep(70.0, 190.0, off);
	shape = max(shape, (wide * 0.3 * far - abs(on.x)) * step(0.01, far));
	float row = floor(on.y / 0.9), odd = hash21(vec2(row, its.b * 53.0));
	vec2 there = vec2((odd - 0.5) * wide * 0.8, (row + 0.3 + 0.4 * fract(odd * 7.0)) * 0.9);
	float round = length(on - there), lit = odd > 0.45 ? 1.0 - smoothstep(0.045, 0.08, round) : 0.0;
	if (shape < 0.0 && lit < 0.5) discard;
	float shade = 0.55 + 0.65 * hash21(vec2(floor(on.y / 0.26) + (on.x < 0.0 ? 0.0 : 9.0), its.b * 17.0)) - 0.25 * smoothstep(0.03, 0.0, shape);
	ALBEDO = mix(leaf * shade * its.r * 1.6, bud, lit);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV) + bud * lit * mix(0.5, 3.0, 1.0 - smoothstep(0.5, 0.95, cloud_shade));
}

void light() {
	DIFFUSE_LIGHT += max(soft(dot(NORMAL, LIGHT)), soft(-dot(NORMAL, LIGHT)) * 0.7) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
