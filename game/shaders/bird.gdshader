shader_type spatial;
render_mode cull_disabled;
// Little birds, many at once. Each one tells how its wings are in INSTANCE_CUSTOM: how far up they are at the shoulder, how much further the outer
// half is, how far they are folded, and how far its head is down. UV2.x is the side that a wing is on, or 0 for all else. On wings, UV says how far
// out and how far behind the front edge a corner is. Elsewhere UV2.y is how much a corner goes with the head, or 2 for legs.
#include "common.gdshaderinc"
uniform float span = 0.8;
uniform float broad = 0.36;
// How far the tips are swept back, and how pointed they are
uniform float sweep = 0.15;
uniform float pointed = 2.0;

// How much of the sun rays reach from here
varying float seen;

vec3 place(float u, float v, vec4 pose) {
	const float wrist = 0.45;
	float inner = min(u, wrist), outer = max(u - wrist, 0.0), chord = broad * (1.0 - 0.85 * pow(u, pointed));
	vec2 at = vec2(0.07, 0.05) + (inner * vec2(cos(pose.x), sin(pose.x)) + outer * vec2(cos(pose.x + pose.y), sin(pose.x + pose.y))) * span;
	vec3 spread = vec3(at, -0.2 + v * chord + sweep * u * u);
	// Along its side, with the tips crossed over the tail
	vec3 folded = vec3(mix(0.135, 0.035, u * u) + 0.035 * sin(v * 3.0) * (1.0 - u), mix(0.09, 0.045, u) - v * mix(0.17, 0.05, u), mix(-0.2, 0.4, u) + v * 0.08);
	return mix(spread, folded, smoothstep(0.0, 1.0, pose.z));
}

void vertex() {
	vec4 pose = INSTANCE_CUSTOM;
	if (UV2.x != 0.0) {
		vec3 v = place(UV.x, UV.y, pose), n = cross(place(UV.x, UV.y + 0.05, pose) - v, place(UV.x + 0.05, UV.y, pose) - v);
		VERTEX = v * vec3(UV2.x, 1.0, 1.0);
		NORMAL = normalize(n + vec3(0.0, 1e-5, 0.0)) * vec3(UV2.x, 1.0, 1.0);
	} else if (UV2.y > 1.5) {
		// Legs are drawn in while it flies.
		VERTEX.y = mix(-0.04, VERTEX.y, pose.z);
	} else if (UV2.y > 0.0) {
		float turn = -pose.w * UV2.y;
		vec2 neck = vec2(0.02, -0.2), off = VERTEX.yz - neck;
		VERTEX.yz = neck + vec2(off.x * cos(turn) - off.y * sin(turn), off.x * sin(turn) + off.y * cos(turn));
	}
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	ALBEDO = COLOR.rgb;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (dot(NORMAL, VIEW) < 0.0) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += max(soft(dot(NORMAL, LIGHT)), soft(-dot(NORMAL, LIGHT)) * 0.5) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
