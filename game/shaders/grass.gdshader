shader_type spatial;
render_mode cull_disabled, shadows_disabled;
// Tufts of grass and small plants: two crossed cards each. They take the shading of the ground below them.
#include "land.gdshaderinc"
#include "burnt.gdshaderinc"
uniform sampler2DArray pictures : source_color, filter_linear_mipmap, repeat_disable;
// On an island, which knows nothing of fires on the land below
uniform bool rides = false;
uniform float near_fade = 0.0;
uniform float far_fade = 60.0;
// Tufts say how the ground lies below them in x and y, which picture they have in z, and how bright they are in w.
varying flat vec2 looks;
varying float tip;
varying flat float sunlit;
varying flat float black;

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	vec3 root = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	float away = distance(root, CAMERA_POSITION_WORLD);
	float size = 1.0 - smoothstep(far_fade * 0.8, far_fade, away);
	size *= smoothstep(near_fade * 0.85, near_fade + 0.001, away);
	black = rides ? 0.0 : burnt_at(root.xz).x;
	size *= 1.0 - black * 0.8;
	tip = 1.0 - UV.y;
	vec3 p = (MODEL_MATRIX * vec4(VERTEX.x, VERTEX.y * size, VERTEX.z, 1.0)).xyz;
	// Broad gusts roll across the field, with a small flutter on each tuft.
	float gust = vnoise(root.xz * 0.045 - vec2(TIME * 0.85, TIME * 0.4));
	float bend = (gust * gust * 0.4 + sin(TIME * 3.1 + root.x * 1.7 + root.z * 2.3) * 0.04) * tip * size;
	p.xz += normalize(vec2(1.0, 0.45)) * bend * 0.6;
	VERTEX = (inverse(MODEL_MATRIX) * vec4(p, 1.0)).xyz;
	vec3 lies = vec3(INSTANCE_CUSTOM.x, 0.0, INSTANCE_CUSTOM.y);
	lies.y = sqrt(max(0.1, 1.0 - dot(lies, lies)));
	NORMAL = normalize(transpose(mat3(MODEL_MATRIX)) * lies);
	looks = vec2(INSTANCE_CUSTOM.z, INSTANCE_CUSTOM.w * mix(0.8, 1.2, smoothstep(0.2, 0.8, vnoise(root.xz * 0.018))));
	sunlit = under_clouds(root.xz, TIME);
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	// Light gets through and between plants, so they never go as dark as a wall would.
	seen = mix(0.3, 1.0, rays.x);
	vec4 c = texture(pictures, vec3(UV, looks.x));
	if (c.a < 0.5) discard;
	ALBEDO = c.rgb * looks.y * mix(0.7, 1.12, tip) * (1.0 - black * 0.95);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += max(dot(NORMAL, LIGHT), 0.0) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit * seen : 1.0) * LIGHT_COLOR / PI;
}
