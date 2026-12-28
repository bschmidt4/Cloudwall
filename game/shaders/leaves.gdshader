shader_type spatial;
render_mode cull_disabled;
// Pictures of leaves, twigs and whole plants on flat cards, shaded as one round mass.
#include "land.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_disable;
uniform vec3 color : source_color = vec3(1.0);
// How much they take on the color of the region.
uniform float region = 0.4;
// Any other color, as light, and how much of the picture's own is lost to it. Some leaves shine a little.
uniform vec3 dye = vec3(1.0);
uniform float dyed = 0.0;
uniform float glow = 0.0;
// On islands everything is as in the meadow, whatever land they drift past.
instance uniform bool rides : instance_index(4) = false;
// Corners say how bright they are in red, how far the wind moves them in green, and how much snow lies there in blue.
varying vec3 round_normal;
varying flat vec3 tint;
varying float bright;
varying float snow;
varying flat float sunlit;

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	vec3 root = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	float gust = sin(TIME * 1.3 + root.x + root.z * 0.7) + 0.4 * sin(TIME * 3.7 + VERTEX.x * 1.5 + VERTEX.y + root.z);
	VERTEX.xz += vec2(1.0, 0.4) * gust * 0.07 * COLOR.g;
	round_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	bright = COLOR.r;
	vec2 uv = land_uv(root.xz);
	tint = rides ? color : color * region_tint(uv, region);
	snow = rides ? 0.0 : COLOR.b * snow_at(root.y, 0.5, land_at(uv, MARKS).a);
	sunlit = rides ? 1.0 : under_clouds(root.xz, TIME);
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	// Light gets through and between plants, so they never go as dark as a wall would.
	seen = mix(0.3, 1.0, rays.x);
	vec4 c = texture(picture, UV);
	if (c.a < 0.5) discard;
	c.rgb = mix(c.rgb, min(dot(c.rgb, vec3(0.3, 0.6, 0.1)) * 4.0, 1.3) * dye, dyed);
	ALBEDO = mix(c.rgb * tint, vec3(0.74, 0.80, 0.88), snow) * bright;
	NORMAL = normalize((VIEW_MATRIX * vec4(round_normal, 0.0)).xyz);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
	EMISSION += ALBEDO * glow;
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit * seen : 1.0) * LIGHT_COLOR / PI;
}
