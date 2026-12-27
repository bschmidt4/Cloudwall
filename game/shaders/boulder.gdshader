shader_type spatial;
// Loose rocks, in the color of the cliffs around them, with snow on top high up.
#include "land.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
uniform float open = 1.0;
// Rock that was broken open just now is paler.
uniform float pale = 1.0;
// On islands everything has a color of its own, whatever land they drift past.
instance uniform bool rides : instance_index(4) = false;
instance uniform vec3 tint : instance_index(0) = vec3(1.0);
varying flat vec3 stone;
varying flat float snowy;
varying vec3 up;
varying float sunlit;

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	vec3 root = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	stone = tint;
	snowy = 0.0;
	if (!rides) {
		vec2 uv = land_uv(root.xz);
		stone *= clamp(land_at(uv, ROCK).rgb / vec3(0.215, 0.190, 0.165), 0.25, 2.2);
		snowy = snow_at(root.y, 0.5, land_at(uv, MARKS).a) * open;
	}
	up = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	sunlit = rides ? 1.0 : under_clouds(root.xz, TIME);
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 c = texture(picture, UV).rgb * pale;
	ALBEDO = mix(c * stone, vec3(0.74, 0.80, 0.88) * (0.8 + c * 0.6), smoothstep(0.35, 0.7, up.y) * snowy);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit * seen : 1.0) * LIGHT_COLOR / PI;
}
