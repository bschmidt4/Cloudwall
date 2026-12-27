shader_type spatial;
render_mode cull_disabled, shadows_disabled;
// Blades take the ground's color and shading, so a field reads as brush strokes instead of noise.
#include "land.gdshaderinc"
uniform float near_fade = 0.0;
uniform float far_fade = 60.0;
varying vec3 tint;
varying float tip;
varying flat float sunlit;

void vertex() {
	vec3 root = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	float away = distance(root, CAMERA_POSITION_WORLD);
	float size = 1.0 - smoothstep(far_fade * 0.75, far_fade, away);
	size *= smoothstep(near_fade * 0.8, near_fade + 0.001, away);
	tip = UV.y;
	vec3 p = (MODEL_MATRIX * vec4(VERTEX.x, VERTEX.y * size, VERTEX.z, 1.0)).xyz;
	// Broad gusts roll across the field, with a small flutter on each blade.
	float gust = vnoise(root.xz * 0.045 - vec2(TIME * 0.85, TIME * 0.4));
	float flutter = sin(TIME * 3.1 + root.x * 1.7 + root.z * 2.3) * 0.05;
	float bend = (gust * gust * 0.75 + flutter + 0.08) * tip * tip * size;
	p.xz += normalize(vec2(1.0, 0.45)) * bend * 0.6;
	p.y -= bend * 0.2;
	VERTEX = (inverse(MODEL_MATRIX) * vec4(p, 1.0)).xyz;
	NORMAL = normalize(transpose(mat3(MODEL_MATRIX)) * INSTANCE_CUSTOM.xyz);
	tint = grass_at(root.xz, land_uv(root.xz)) * (0.92 + INSTANCE_CUSTOM.w * 0.16);
	sunlit = under_clouds(root.xz, TIME);
	tint = mix(tint, tint * 1.7 + vec3(0.022, 0.030, 0.0), tip * (0.55 + gust * 0.6));
}

void fragment() {
	ALBEDO = tint * mix(0.62, 1.0, tip);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
}

void light() {
	float through = pow(clamp(dot(-LIGHT, VIEW), 0.0, 1.0), 3.0) * tip * 0.5;
	DIFFUSE_LIGHT += (cel(dot(NORMAL, LIGHT)) + through) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit : 1.0) * LIGHT_COLOR / PI;
}
