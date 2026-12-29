shader_type spatial;
render_mode cull_disabled;
// Anything with a painted picture: small textures, soft light, and nothing shiny except what is painted on.
#include "common.gdshaderinc"
#include "finish.gdshaderinc"
// How much whatever is gray in the picture shines like metal, for things that have some
uniform float metal = 0.0;
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
instance uniform float flash : instance_index(1) = 0.0;
// How strongly the bright parts of the picture glow by themselves.
instance uniform float glow : instance_index(2) = 0.0;

// How much of the sun rays reach from here
varying float seen;
varying vec3 flares;

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 c = texture(picture, UV).rgb;
	ALBEDO = mix(c * tint, vec3(0.9, 0.1, 0.05), flash);
	EMISSION = c * c * glow;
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
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	vec3 falls = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * falls;
	SPECULAR_LIGHT += pow(max(dot(NORMAL, normalize(LIGHT + VIEW)), 0.0), 26.0) * step(0.0, dot(NORMAL, LIGHT)) * falls * flares;
}
