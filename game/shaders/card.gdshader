shader_type spatial;
render_mode cull_disabled;
// Flat pictures with holes in them, such as wings and flags.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_disable;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
instance uniform float flash : instance_index(1) = 0.0;

// How much of the sun rays reach from here
varying float seen;

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec4 c = texture(picture, UV);
	if (c.a < 0.5) discard;
	ALBEDO = mix(c.rgb * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += max(soft(dot(NORMAL, LIGHT)), soft(-dot(NORMAL, LIGHT)) * 0.6) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
