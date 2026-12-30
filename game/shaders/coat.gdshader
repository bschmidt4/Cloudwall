shader_type spatial;
render_mode cull_disabled;
// The coat of a horse. Two pictures say what is the same on all of them, and the rest goes by where on its body something is, and by what this one is like.
#include "common.gdshaderinc"
// What no coat hides, such as eyes and hooves, and how much of the coat it covers
uniform sampler2D paint : source_color, filter_linear_mipmap;
// How light it is, how much of it is mane or tail, and strokes that make edges ragged
uniform sampler2D parts : filter_linear_mipmap;
instance uniform float flash : instance_index(0) = 0.0;
instance uniform vec3 body : source_color, instance_index(1) = vec3(0.5, 0.3, 0.2);
// Of its legs and its nose
instance uniform vec3 points : source_color, instance_index(2) = vec3(0.1);
instance uniform vec3 mane : source_color, instance_index(3) = vec3(0.1);
instance uniform vec3 tail : source_color, instance_index(4) = vec3(0.1);
// How dark its back is, how pale its belly, how clear the stripe along its back, and how many white hairs are among the others
instance uniform vec4 shades : instance_index(5) = vec4(0.0);
// How clear its dapples are, how much of it is white in patches, how much in a spotted blanket, and a number that makes it differ from others
instance uniform vec4 marks : instance_index(6) = vec4(0.0);
// How high each foot is white: front left and right, then behind
instance uniform vec4 socks : instance_index(7) = vec4(0.0);
// On its face: how large a star, how wide a blaze, how much white on its nose, and how far all that is to one side
instance uniform vec4 face : instance_index(8) = vec4(0.0);
// How high its dark legs reach, how dark they and its nose are, and how many small specks it has
instance uniform vec3 reach : instance_index(9) = vec3(1.6, 1.0, 0.0);

varying vec3 plain;
varying float seen;

void vertex() {
	// Ahead is -Y, and up is Z.
	plain = vec3(CUSTOM0.x, -CUSTOM0.z, CUSTOM0.y);
}

float chance(vec3 p) {
	p = fract(p * 0.1031);
	p += dot(p, p.zyx + 31.32);
	return fract((p.x + p.y) * p.z);
}

float soft_noise(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(chance(i), chance(i + vec3(1, 0, 0)), f.x), mix(chance(i + vec3(0, 1, 0)), chance(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(chance(i + vec3(0, 0, 1)), chance(i + vec3(1, 0, 1)), f.x), mix(chance(i + vec3(0, 1, 1)), chance(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

// How far it is to the closest of some points strewn about, each with a size of its own
float strewn(vec3 p, float seed) {
	vec3 i = floor(p);
	float best = 9.0;
	for (int k = 0; k < 27; k++) {
		vec3 c = i + vec3(float(k % 3) - 1.0, float(k / 3 % 3) - 1.0, float(k / 9) - 1.0);
		vec3 at = c + 0.15 + 0.7 * vec3(chance(c + seed), chance(c + seed + 7.7), chance(c + seed + 15.1));
		best = min(best, length(p - at) / (0.6 + 0.8 * chance(c + seed + 3.3)));
	}
	return best;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec4 own = texture(paint, UV);
	vec3 part = texture(parts, UV).rgb;
	vec3 p = plain;
	float light = part.r, hair = part.g, rag = part.b - 0.5, seed = marks.w;
	float trunk = smoothstep(1.7, 2.3, p.z), head = smoothstep(-2.2, -2.55, p.y) * smoothstep(3.2, 3.45, p.z);
	vec3 c = body;
	// Dark along its back, or pale below
	c *= 1.0 - shades.x * 0.6 * smoothstep(2.55, 3.6, p.z + rag * 0.5) * (1.0 - 0.5 * head);
	float below = (1.0 - smoothstep(2.0, 2.65, p.z + rag * 0.3)) * smoothstep(1.3, 1.9, p.z) + smoothstep(-3.0, -3.3, p.y) * 0.8;
	c = mix(c, mix(c, vec3(0.80, 0.68, 0.50), 0.6), shades.y * clamp(below, 0.0, 1.0));
	// Dapples: pale spots in a darker net, best where it is roundest
	if (marks.x > 0.0) {
		float d = strewn(p * vec3(4.2, 4.6, 4.6) + rag * 0.25, seed), where = trunk * (1.0 - 0.75 * head) * (0.55 + 0.45 * soft_noise(p * 1.3 + seed));
		c = mix(c, mix(c * 1.45 + 0.05, c * 0.66, smoothstep(0.32, 0.62, d)), marks.x * where);
		c = mix(c, c * 0.45, marks.x * (1.0 - trunk) * 0.8);
	}
	// White hairs among the others, but not on its head and its legs
	c = mix(c, vec3(0.62, 0.61, 0.60), shades.w * trunk * (1.0 - head) * (0.62 + 0.5 * rag + 0.35 * (soft_noise(p * vec3(26.0, 9.0, 26.0)) - 0.5)));
	// Dark legs and a dark nose
	float dark = max(1.0 - smoothstep(reach.x - 0.62, reach.x, p.z + rag * 0.5), 0.9 * smoothstep(-2.98, -3.36, p.y + rag * 0.12)) * reach.y;
	dark = max(dark, reach.y * 0.7 * head * smoothstep(4.5, 4.75, p.z));
	c = mix(c, points, dark);
	// A stripe along its back, and bars across its legs
	float line = (1.0 - smoothstep(0.045, 0.085, abs(p.x) + rag * 0.03)) * smoothstep(3.0, 3.2, p.z) * smoothstep(-1.4, -1.1, p.y);
	float bars = smoothstep(0.35, 0.8, sin(p.z * 26.0 + rag * 3.0)) * smoothstep(1.25, 1.45, p.z) * (1.0 - smoothstep(1.7, 2.0, p.z)) * 0.6;
	c = mix(c, points, shades.z * max(line, bars));
	if (reach.z > 0.0)
		c = mix(c, vec3(0.30, 0.16, 0.10), (1.0 - smoothstep(0.2, 0.32, strewn(p * 11.0, seed))) * step(chance(floor(p * 11.0)), reach.z) * 0.8);

	// Everything that is white
	float white = 0.0;
	if (marks.y > 0.0) {
		float n = soft_noise(p * vec3(0.55, 0.95, 0.75) + seed) * 0.7 + soft_noise(p * vec3(1.3, 2.1, 1.7) + seed * 1.7) * 0.3;
		// Its legs are white, and its head and flanks are not.
		n += 0.28 * (1.0 - smoothstep(1.2, 1.9, p.z)) - 0.42 * smoothstep(-1.75, -2.7, p.y + (soft_noise(p * 3.1 + seed) - 0.5) * 0.9) * smoothstep(2.9, 3.5, p.z) + 0.10 * smoothstep(2.9, 3.6, p.z);
		white = smoothstep(0.0, 0.025, n - (1.0 - marks.y) + rag * 0.035);
	}
	if (marks.z > 0.0) {
		float from = mix(1.3, -3.6, marks.z), blanket = smoothstep(0.0, 0.3, p.y - from + (soft_noise(p * 2.2 + seed) - 0.5) * 1.1 + rag * 0.3) * smoothstep(1.5, 2.3, p.z + 0.8 * step(0.8, marks.z));
		float spots = 1.0 - smoothstep(0.30, 0.36, strewn(p * vec3(3.6, 3.9, 4.6), seed) + rag * 0.05);
		white = max(white, blanket * (1.0 - spots * (1.0 - hair)));
	}
	float high = p.y < 0.0 ? (p.x > 0.0 ? socks.x : socks.y) : (p.x > 0.0 ? socks.z : socks.w);
	float sock = high > 0.0 ? smoothstep(0.05, -0.02, p.z + rag * 0.16 - high) : 0.0;
	white = max(white, sock);
	// Along the front of its face, from its forehead to its nose
	vec2 along = vec2(-0.52, -0.75), at = p.yz - vec2(-2.9, 4.4);
	float down = dot(at, along) / dot(along, along), front = smoothstep(-0.17, -0.11, dot(at, vec2(-0.82, 0.57)));
	float across = p.x - face.w * (0.05 + 0.1 * down) + rag * 0.05 + 0.03 * (soft_noise(p * 11.0 + seed) - 0.5);
	float star = face.x > 0.0 ? 1.0 - smoothstep(0.85, 1.05, length(vec2(across / (0.13 * face.x), (down - 0.22) / (0.14 * face.x)))) : 0.0;
	float blaze = face.y > 0.0 ? (1.0 - smoothstep(0.85, 1.05, abs(across) / (face.y * (0.75 + 0.5 * smoothstep(0.5, 0.0, down) + 0.35 * smoothstep(0.75, 1.0, down))))) * smoothstep(0.02, 0.1, down) : 0.0;
	float snip = face.z > 0.0 ? 1.0 - smoothstep(0.8, 1.05, length(vec2(across / (0.09 * face.z), (down - 1.0) / 0.16))) : 0.0;
	white = max(white, max(star, max(blaze, snip)) * front * step(3.2, p.z) * step(p.y, -2.6));
	// Below white hair its skin is pink.
	vec3 pale = mix(vec3(0.86, 0.83, 0.78), vec3(0.74, 0.50, 0.44), 0.75 * smoothstep(-3.26, -3.42, p.y));
	c = mix(c, pale, white * (1.0 - hair));

	vec3 hue = mix(c, pale, white * hair);
	c = mix(vec3(dot(c, vec3(0.3, 0.59, 0.11))), c, 0.86) * vec3(light, pow(light, 1.05), pow(light, 1.1)) * 1.12;
	// Hair: one color for the mane, one for the tail, and white where the skin below it is
	vec3 strands = mix(p.y < 0.4 ? mane : tail, vec3(0.80, 0.77, 0.70), marks.y > 0.0 ? white * 0.9 : 0.0);
	// Long hair above its hooves is like the leg it grows on.
	strands = p.z < 0.95 ? hue * 0.8 : strands;
	c = mix(c, strands * (0.28 + 1.55 * light), hair);
	// A white foot has a pale hoof.
	float hoof = own.a * (1.0 - smoothstep(0.2, 0.24, p.z));
	own.rgb = mix(own.rgb, own.rgb * vec3(2.6, 2.5, 2.4), hoof * max(sock, marks.y > 0.0 ? white : 0.0));
	c = mix(c, own.rgb, own.a);
	ALBEDO = mix(c, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
