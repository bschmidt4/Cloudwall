shader_type spatial;
render_mode cull_disabled;
// Anything with a painted picture: small textures, soft light, and nothing shiny except what is painted on.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
instance uniform float flash : instance_index(1) = 0.0;
// How strongly the bright parts of the picture glow by themselves.
instance uniform float glow : instance_index(2) = 0.0;

// How much of the sun rays reach from here
varying float seen;

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 c = texture(picture, UV).rgb;
	ALBEDO = mix(c * tint, vec3(0.9, 0.1, 0.05), flash);
	EMISSION = c * c * glow;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
