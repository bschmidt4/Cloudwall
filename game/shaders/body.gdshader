shader_type spatial;
render_mode cull_disabled;
// A body in plain clothes. The picture holds what makes skin lighter or darker, as a share of 0.5, or the color of cloth where its alpha is 0.
#include "skin.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
// How high the neck is where the head begins
uniform float seam = 1.5;
// See the same in face.gdshader. Here it is where that is on the body at rest.
uniform vec4 touched = vec4(0.0);
varying vec3 plain;

void vertex() {
	plain = CUSTOM0.xyz;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec4 c = texture(picture, UV);
	// Nothing painted there may show where the head begins.
	float neck = smoothstep(seam - 0.07, seam - 0.02, plain.y);
	float light = mix(dot(c.rgb, vec3(0.3, 0.59, 0.11)) * 2.0, usual, neck);
	vec3 own = mix(c.rgb * 2.0, vec3(usual), neck);
	vec3 colored = mix(shaded(skin, light), skin * own, 0.35);
	ALBEDO = mix(c.rgb, soiled(colored, plain), max(c.a, neck));
	if (touched.w > 0.0) {
		vec3 way = (vec3(abs(plain.x), plain.yz) - vec3(abs(touched.x), touched.yz)) / touched.w;
		ALBEDO = mix(ALBEDO, vec3(0.45, 0.80, 1.0), exp(-dot(way, way) * 1.6) * 0.38);
	}
	ALBEDO = mix(ALBEDO * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION = ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
