shader_type spatial;
// Bark, in the shadows of clouds like everything else that stands on the land.
#include "land.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
uniform vec3 color : source_color = vec3(1.0);
instance uniform bool rides = false;
varying float sunlit;
varying float low;

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	sunlit = rides ? 1.0 : under_clouds((MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xz, TIME);
	low = smoothstep(-0.4, 1.4, VERTEX.y);
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	ALBEDO = texture(picture, UV).rgb * color * mix(0.6, 1.0, low);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit * seen : 1.0) * LIGHT_COLOR / PI;
}
