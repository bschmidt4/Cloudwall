shader_type spatial;
// For whole buildings in one mesh. UV says how many meters along and down each side something is, and COLOR tints it, half as bright as it looks.
#include "common.gdshaderinc"
#include "finish.gdshaderinc"
// How much whatever is gray in the picture shines like metal, for things that have some
uniform float metal = 0.0;
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
// How often the picture repeats within a meter
uniform float often = 0.67;
// How deep the dark parts of the picture lie, in meters
uniform float deep = 0.0;
#define RELIEF_PICTURE(uv, layer, dx, dy) textureGrad(picture, uv, dx, dy)
#include "relief.gdshaderinc"
// How strongly it shines by itself.
uniform float glow = 0.0;
// Small things that rays needn't know about
uniform bool fine = false;

// How much of the sun rays reach from here
varying float seen;
varying vec3 flares;

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec2 uv = UV * often;
	vec2 dx = dFdx(uv), dy = dFdy(uv);
	vec3 normal = NORMAL;
	vec3 there = relief(uv, 0.0, dx, dy, VERTEX, dFdx(VERTEX), dFdy(VERTEX), deep, 14.0, 1.7, normal);
	NORMAL = normal;
	vec3 c = textureGrad(picture, there.xy, dx, dy).rgb * COLOR.rgb * 2.0 * mix(1.0, 0.7, there.z);
	ALBEDO = c;
	EMISSION = c * glow;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	flares = vec3(0.0);
	if (metal > 0.0) {
		float most = max(ALBEDO.r, max(ALBEDO.g, ALBEDO.b)), least = min(ALBEDO.r, min(ALBEDO.g, ALBEDO.b));
		float is = metal * (1.0 - smoothstep(0.28, 0.55, (most - least) / max(most, 0.004)));
		vec3 off = mat3(INV_VIEW_MATRIX) * reflect(-VIEW, NORMAL), own = ALBEDO * 1.2 + 0.12;
		flares = own * is * 0.8;
		EMISSION += mirrored(off, 0.55) * own * is * 0.6 * open_to(rays);
		ALBEDO *= 1.0 - 0.45 * is;
	}
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	float reaches = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0);
	if (reaches > 0.0) {
		vec3 falls = reaches * LIGHT_COLOR / PI;
		DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * falls;
		SPECULAR_LIGHT += pow(max(dot(NORMAL, normalize(LIGHT + VIEW)), 0.0), 26.0) * step(0.0, dot(NORMAL, LIGHT)) * falls * flares;
	}
}
