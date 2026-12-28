shader_type spatial;
render_mode cull_disabled;
// A wing in one piece: spread out it bends softly from the shoulder to its tip, and folded it lies against the body. Its corners only hold how
// far along the wing they are (UV.x) and how far behind its front edge (UV.y), and are put in place here.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_disable;
uniform float span = 3.1;
uniform float broad = 1.57;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
// The color of its outer half
instance uniform vec3 tip : source_color, instance_index(1) = vec3(1.0);
// How far it is up at the shoulder, how far it bends up from there to its tip, how far it is folded, and which side it is on: 1 is right
instance uniform vec4 pose : instance_index(2) = vec4(0.0, 0.0, 0.0, 1.0);

// How much of the sun rays reach from here
varying float seen;

vec3 place(float u, float v) {
	vec2 at = vec2(0.14, 1.02), up = vec2(0.0, 1.0);
	const int steps = 8;
	for (int i = 0; i < steps; i++) {
		float turn = pose.x + pose.y * smoothstep(0.2, 0.8, u * (float(i) + 0.5) / float(steps));
		at += vec2(cos(turn), sin(turn)) * u * span / float(steps);
		up = vec2(-sin(turn), cos(turn));
	}
	vec3 spread = vec3(at - up * 0.12 * v * v, (v - 0.3) * broad);
	// Along its side, the feathers one over the other, and crossing over the tail
	vec3 folded = vec3(mix(0.27, 0.07, u * u) + 0.1 * sin(v * 2.6) * (1.0 - 0.5 * u), mix(1.14, 0.84, u) - v * mix(0.56, 0.2, u), mix(-0.3, 1.12, u) + v * 0.16);
	return mix(spread, folded, smoothstep(0.0, 1.0, pose.z));
}

void vertex() {
	vec3 v = place(UV.x, UV.y), n = normalize(cross(place(UV.x, UV.y + 0.02) - v, place(UV.x + 0.02, UV.y) - v));
	VERTEX = v * vec3(pose.w, 1.0, 1.0);
	NORMAL = n * vec3(pose.w, 1.0, 1.0);
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec4 c = texture(picture, UV);
	if (c.a < 0.5) discard;
	ALBEDO = c.rgb * mix(tint, tip, smoothstep(0.35, 0.65, UV.x));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	// Which side of it is seen doesn't go by the order of its corners, as the left one is a mirror image.
	if (dot(NORMAL, VIEW) < 0.0) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += max(soft(dot(NORMAL, LIGHT)), soft(-dot(NORMAL, LIGHT)) * 0.6) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
