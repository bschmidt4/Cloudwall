shader_type spatial;
render_mode cull_disabled;
// Foliage cards shaded as one round mass.
#include "land.gdshaderinc"
uniform vec3 dark : source_color = vec3(0.16, 0.36, 0.14);
uniform vec3 bright : source_color = vec3(0.50, 0.66, 0.22);
varying vec3 round_normal;
varying float height;
varying flat vec3 region;
varying flat float sunlit;

void vertex() {
	vec3 root = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	float sway = sin(TIME * 1.3 + root.x) * 0.03 * max(VERTEX.y - 1.5, 0.0);
	VERTEX.x += sway + sin(TIME * 4.0 + VERTEX.z * 3.0 + VERTEX.y * 2.0) * 0.02;
	round_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	height = COLOR.r;
	// Beyond the land, on islands, everything is as in the meadow.
	vec2 uv = land_uv(root.xz);
	bool ashore = land_span > 0.0 && all(greaterThan(uv, vec2(0.0))) && all(lessThan(uv, vec2(1.0)));
	region = ashore ? mix(vec3(1.0), land_at(uv, GRASS).rgb / vec3(0.085, 0.165, 0.029), 0.55) : vec3(1.0);
	sunlit = under_clouds(root.xz, TIME);
}

void fragment() {
	// A cluster of leaf shapes cut from each card
	vec2 p = UV * 3.0;
	vec2 cell = floor(p), f = fract(p) - 0.5;
	float a = hash21(cell + 3.0) * 6.28;
	f = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * f;
	float leaf = length(vec2(f.x * 2.1, f.y * 1.05));
	if (leaf > 0.48 || length(UV - 0.5) > 0.52) discard;
	ALBEDO = mix(dark, bright, clamp(height + (hash21(cell) - 0.5) * 0.25, 0.0, 1.0)) * region;
	NORMAL = normalize((VIEW_MATRIX * vec4(round_normal, 0.0)).xyz);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float through = pow(clamp(dot(-LIGHT, VIEW), 0.0, 1.0), 3.0) * 0.35;
	DIFFUSE_LIGHT += (cel(dot(NORMAL, LIGHT)) + through) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit : 1.0) * LIGHT_COLOR / PI;
}
