shader_type spatial;
render_mode cull_disabled;
// An animal without bones. Its head turns, its legs swing and its tail sways because its corners are moved here.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
// Where its neck begins: how high, how far along (ahead is negative), and over what length it bends.
uniform vec3 neck = vec3(0.5, -0.4, 0.2);
// Below this its legs swing.
uniform float hip = 0.4;
// How far from the middle its legs begin, so that a belly close to the ground stays where it is.
uniform float apart = 0.0;
// How far one pair of legs is behind the next. Those of each pair swing in turn.
uniform float pairs = 0.8;
// From here on its tail sways.
uniform float tail = 100.0;
// Whatever is wider than this above its legs is pressed against it, such as wings that are drawn apart from it
uniform float slim = 100.0;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
instance uniform float flash : instance_index(1) = 0.0;
// How far its head is up, and to the left
instance uniform vec2 nod : instance_index(2) = vec2(0.0);
// How far it has walked, how far its legs swing, and how far they are drawn up behind it
instance uniform vec3 gait : instance_index(3) = vec3(0.0);
// How far its head leans to one side
instance uniform float tilt : instance_index(4) = 0.0;

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	vec3 v = VERTEX;
	v.x = sign(v.x) * mix(abs(v.x), min(abs(v.x), slim + 0.2 * max(abs(v.x) - slim, 0.0)), smoothstep(hip - 0.1, hip + 0.1, v.y));
	float leg = clamp((hip - v.y) / hip, 0.0, 1.0) * smoothstep(apart, apart + 0.08, abs(v.x) + 0.0001);
	float turn = gait.x + PI * (step(0.0, v.x) + floor((v.z + 20.0) / pairs));
	float swing = sin(turn) * gait.y * leg + gait.z * leg;
	v.z += sin(swing) * hip * leg;
	v.y += (max(cos(turn), 0.0) * gait.y * 0.35 + (1.0 - cos(gait.z))) * hip * leg;
	float ahead = smoothstep(0.0, 1.0, (neck.y + neck.z * 0.5 - v.z) / neck.z) * (1.0 - leg);
	float up = nod.x * ahead, side = nod.y * ahead, lean = tilt * ahead;
	vec3 from = vec3(0.0, neck.x, neck.y), d = v - from, n = NORMAL;
	mat3 pitch = mat3(vec3(1.0, 0.0, 0.0), vec3(0.0, cos(up), sin(up)), vec3(0.0, -sin(up), cos(up)));
	mat3 yaw = mat3(vec3(cos(side), 0.0, -sin(side)), vec3(0.0, 1.0, 0.0), vec3(sin(side), 0.0, cos(side)));
	mat3 roll = mat3(vec3(cos(lean), sin(lean), 0.0), vec3(-sin(lean), cos(lean), 0.0), vec3(0.0, 0.0, 1.0));
	v = from + yaw * (pitch * (roll * d));
	NORMAL = yaw * (pitch * (roll * n));
	float behind = max(v.z - tail, 0.0);
	v.x += sin(TIME * 2.2 - behind * 2.0 + MODEL_MATRIX[3].x) * behind * 0.18;
	VERTEX = v;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	ALBEDO = mix(texture(picture, UV).rgb * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
