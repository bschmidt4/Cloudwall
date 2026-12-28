shader_type spatial;
// For whole buildings in one mesh. UV says how many meters along and down each side something is, and COLOR tints it, half as bright as it looks.
#include "common.gdshaderinc"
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
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
