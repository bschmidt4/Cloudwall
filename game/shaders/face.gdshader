shader_type spatial;
render_mode cull_disabled;
// A head. Eyes, brows, lips and everything else on it is painted here, in the space of the plain head, so that it goes along with every shape.
#include "skin.gdshaderinc"
// Red: how light the skin is, as a share of 0.5. Green: where the eyes are. Blue: the same, but going over their edge.
uniform sampler2D picture : filter_linear_mipmap, repeat_disable;
uniform vec3 hair_color : source_color;
uniform vec3 beard_color : source_color;
uniform vec3 eye_color : source_color;
uniform vec3 right_eye_color : source_color;
uniform vec3 lip_color : source_color;
// How large the iris is across and up
uniform vec2 iris = vec2(0.021);
uniform float lids = 0.0;
// How far apart, how tilted, how thick, and how bent
uniform vec4 brow = vec4(0.0, 0.0, 1.0, 0.0);
uniform float scalp = 0.0;
uniform float stubble = 0.0;
uniform float freckles = 0.0;
uniform float age = 0.0;
uniform float lips = 0.0;
uniform float shadow = 0.0;
uniform float blush = 0.0;
uniform int scar = 0;
// Where the mouse is, in the space of the plain head, and how large the part is that it would move. Only while someone chooses their looks.
uniform vec4 touched = vec4(0.0);
// 1 while the eyes are closed
instance uniform float shut : instance_index(3) = 0.0;

varying vec3 plain;

void vertex() {
	plain = CUSTOM0.xyz;
}

float line(vec2 p, vec2 a, vec2 b, float wide) {
	vec2 along = b - a;
	float t = clamp(dot(p - a, along) / dot(along, along), 0.0, 1.0);
	return smoothstep(wide, wide * 0.35, length(p - a - along * t));
}

// The same, bent evenly through a point beside its middle, and thin at both ends
float bent(vec2 p, vec2 a, vec2 m, vec2 b, float wide) {
	vec2 pull = 2.0 * m - (a + b) * 0.5, from = a;
	float most = 0.0;
	for (int i = 1; i <= 7; i++) {
		float t = float(i) / 7.0, thin = 1.0 - pow(abs(t * 2.0 - 1.14), 2.0) * 0.6;
		vec2 to = mix(mix(a, pull, t), mix(pull, b, t), t);
		most = max(most, line(p, from, to, wide * thin));
		from = to;
	}
	return most;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 look = texture(picture, UV).rgb;
	vec3 p = plain;
	float x = abs(p.x), front = smoothstep(0.02, 0.10, p.z);
	// Hollows are darker and ridges lighter.
	float hollow = COLOR.b * 2.0 - 1.0;
	float light = mix(look.r * 2.0, 1.0, 0.4) * (1.0 + 0.55 * min(hollow, 0.0) + 0.20 * max(hollow, 0.0));
	light *= usual;
	light = mix(light, usual, COLOR.a);
	vec3 c = shaded(skin, light);
	vec3 rosy = mix(skin * vec3(1.02, 0.66, 0.62), vec3(0.75, 0.25, 0.22), 0.16);

	// Red where blood is near: nose, cheeks and ears
	float red = exp(-dot((p.xy - vec2(0.0, -0.03)) / vec2(0.05, 0.04), (p.xy - vec2(0.0, -0.03)) / vec2(0.05, 0.04))) * 0.35;
	vec2 cheek = (vec2(x, p.y) - vec2(0.15, -0.02)) / vec2(0.065, 0.05);
	red += exp(-dot(cheek, cheek)) * (0.16 + 0.75 * blush);
	red += smoothstep(0.24, 0.27, x) * 0.35;
	c = mix(c, rosy * light, clamp(red * front + smoothstep(0.24, 0.27, x) * 0.3, 0.0, 0.85));

	// Freckles
	vec2 cell = p.xy * 88.0 + vec2(p.z * 60.0, 0.0);
	vec2 spot = floor(cell);
	vec2 off = fract(cell) - 0.5 - (vec2(hash21(spot), hash21(spot + 17.0)) - 0.5) * 0.6;
	float where = exp(-pow((p.y - 0.01) / 0.075, 2.0)) * smoothstep(0.24, 0.12, x) * front;
	c = mix(c, c * vec3(0.66, 0.50, 0.40), smoothstep(0.30, 0.16, length(off)) * step(1.0 - 0.75 * freckles * where, hash21(spot + 5.0)) * 0.8 * step(0.001, freckles));

	// Lines that come with the years
	if (age > 0.0) {
		float wave = sin(x * 34.0) * 0.004;
		float old = 0.0;
		for (int i = 0; i < 3; i++)
			old = max(old, smoothstep(0.0055, 0.001, abs(p.y - 0.225 - float(i) * 0.033 - wave)) * smoothstep(0.17, 0.09, x) * 0.7);
		old = max(old, bent(vec2(x, p.y), vec2(0.056, -0.045), vec2(0.088, -0.085), vec2(0.105, -0.135), 0.009));
		old = max(old, bent(vec2(x, p.y), vec2(0.07, 0.055), vec2(0.105, 0.045), vec2(0.145, 0.058), 0.007) * 0.8);
		for (int i = -1; i <= 1; i++)
			old = max(old, line(vec2(x, p.y), vec2(0.158, 0.085 + float(i) * 0.007), vec2(0.188, 0.087 + float(i) * 0.020), 0.0045) * 0.8);
		old = max(old, line(vec2(x, p.y), vec2(0.018, 0.125), vec2(0.015, 0.165), 0.006) * 0.8);
		c *= 1.0 - old * age * 0.42 * front;
	}

	// Lips, from the line between them to their edges
	float across = clamp(x / 0.088, 0.0, 1.0);
	float middle = -0.1385 + 0.004 * across * across;
	float above = mix(-0.109, middle, pow(across, 1.7)) - 0.0045 * exp(-pow(x / 0.012, 2.0));
	float below = mix(-0.1725, middle, pow(across, 2.6));
	float on_lips = smoothstep(above + 0.003, above - 0.003, p.y) * smoothstep(below - 0.003, below + 0.003, p.y) * step(x, 0.088) * front;
	vec3 lip = mix(mix(c, rosy * light, 0.62), lip_color * mix(0.8, 1.0, light), lips * 0.9);
	c = mix(c, lip * (p.y > middle ? 0.90 : 1.04), on_lips);
	c *= 1.0 - 0.5 * smoothstep(0.0042, 0.0010, abs(p.y - middle)) * smoothstep(0.094, 0.082, x) * front;

	// Scalp and stubble, dotted like short hair is
	float dots = vnoise(vec2(p.x + p.z * 0.6, p.y) * 330.0), rough = (fbm(p.xy * 26.0 + p.z * 21.0) - 0.5) * 0.18;
	float on_scalp = smoothstep(0.46, 0.60, COLOR.r + rough) * (1.0 - smoothstep(0.250, 0.258, x) * smoothstep(0.14, 0.12, p.y) * step(-0.17, p.z));
	c = mix(c, mix(hair_color * 0.75, c * 0.5, 0.15), on_scalp * scalp * mix(0.75, 1.0, dots));
	float on_jaw = smoothstep(0.40, 0.95, COLOR.g + rough * 1.6) * (1.0 - on_lips);
	c = mix(c, mix(beard_color * 0.65, c * 0.45, 0.25), on_jaw * stubble * mix(0.40, 0.92, dots) * 0.78);

	// Scars, lighter than the skin and dark along one side
	float cut = 0.0, cut_side = 0.0;
	if (scar > 0) {
		vec2 q = p.xy;
		vec2 s = q + vec2(0.0035, -0.002);
		if (scar == 1) { cut = bent(q, vec2(0.128, 0.205), vec2(0.112, 0.14), vec2(0.118, 0.035), 0.0075); cut_side = bent(s, vec2(0.128, 0.205), vec2(0.112, 0.14), vec2(0.118, 0.035), 0.0075); }
		if (scar == 2) { cut = bent(q, vec2(0.075, 0.02), vec2(0.125, -0.03), vec2(0.165, -0.10), 0.0075); cut_side = bent(s, vec2(0.075, 0.02), vec2(0.125, -0.03), vec2(0.165, -0.10), 0.0075); }
		if (scar == 3) { cut = bent(q, vec2(-0.105, 0.03), vec2(0.0, 0.045), vec2(0.10, 0.018), 0.0065); cut_side = bent(s, vec2(-0.105, 0.03), vec2(0.0, 0.045), vec2(0.10, 0.018), 0.0065); }
		if (scar == 4) { cut = bent(q, vec2(-0.028, -0.075), vec2(-0.036, -0.12), vec2(-0.028, -0.195), 0.0065); cut_side = bent(s, vec2(-0.028, -0.075), vec2(-0.036, -0.12), vec2(-0.028, -0.195), 0.0065); }
		if (scar == 5) { cut = max(line(q, vec2(-0.165, 0.02), vec2(-0.10, -0.085), 0.007), line(q, vec2(-0.105, 0.0), vec2(-0.165, -0.07), 0.007)); cut_side = max(line(s, vec2(-0.165, 0.02), vec2(-0.10, -0.085), 0.007), line(s, vec2(-0.105, 0.0), vec2(-0.165, -0.07), 0.007)); }
		if (scar == 6)
			for (int i = 0; i < 3; i++) {
				vec2 o = vec2(float(i) * 0.032, float(i) * -0.004);
				cut = max(cut, bent(q, vec2(-0.175, 0.19) + o, vec2(-0.155, 0.05) + o, vec2(-0.115, -0.10) + o, 0.0048));
				cut_side = max(cut_side, bent(s, vec2(-0.175, 0.19) + o, vec2(-0.155, 0.05) + o, vec2(-0.115, -0.10) + o, 0.0048));
			}
		cut *= front;
		cut_side *= front;
		c = mix(c, c * vec3(0.62, 0.45, 0.42), cut_side * 0.75);
		c = mix(c, mix(skin * 1.12, vec3(0.80, 0.52, 0.46), 0.28), cut * 0.8);
	}

	// Shadow around the eyes
	vec2 eye = vec2(x, p.y) - vec2(0.104, 0.085);
	float lid = smoothstep(0.066, 0.040, length(eye * vec2(1.0, 1.75) - vec2(0.004, 0.022))) * step(-0.012, eye.y);
	c = mix(c, c * mix(vec3(0.36, 0.30, 0.42), vec3(1.0), 0.12), lid * shadow * front);

	// Brows: thick at the inner end, and thin where they bend down again
	vec2 b = vec2(x - 0.036 - brow.x, p.y - 0.128);
	float t = b.x / 0.125;
	float rise = 0.026 * sin(clamp(t, 0.0, 1.0) * 2.35) + brow.y * (b.x - 0.055) + brow.w * 0.017 * (exp(-pow((t - 0.60) / 0.26, 2.0)) - 0.35);
	float half_wide = brow.z * 0.0115 * smoothstep(-0.03, 0.16, t) * mix(1.0, 0.32, smoothstep(0.35, 1.0, t));
	float hairs = vnoise(vec2(b.x * 210.0 - (b.y - rise) * 170.0, (b.y - rise) * 95.0));
	float on_brow = smoothstep(half_wide, half_wide * 0.45, abs(b.y - rise) + (hairs - 0.5) * min(0.006, half_wide * 0.8)) * step(0.0, t) * step(t, 1.02) * front * (1.0 - cut);
	c = mix(c, hair_color * mix(0.42, 0.75, hairs), on_brow * 0.92);

	c = soiled(c, p * 3.0);

	// The eyes
	float inside = smoothstep(0.42, 0.58, look.g), edge = smoothstep(0.10, 0.55, look.b);
	// How far the upper lid is down, over an opening of about 0.034
	float cover = 0.1045 - 0.0355 * max(max(lids, 0.0), shut * 1.1);
	float shown = inside * smoothstep(cover + 0.0010, cover - 0.0010, p.y + eye.x * eye.x * 6.0 * step(0.02, lids + shut));
	// Lashes along the edge, darker above
	c = mix(c, vec3(0.055, 0.035, 0.03), edge * (1.0 - inside) * (p.y > 0.081 ? 0.88 : 0.30) * (1.0 - 0.5 * shut));
	c = mix(c, shaded(skin, 0.80), inside * (1.0 - shown));
	c = mix(c, vec3(0.055, 0.035, 0.03), inside * smoothstep(0.0042, 0.0016, abs(p.y + eye.x * eye.x * 6.0 - cover)) * step(0.02, lids + shut));
	vec2 ball = vec2(eye.x + 0.002, eye.y - 0.001) / iris;
	float far = length(ball);
	vec3 white = mix(vec3(0.90, 0.89, 0.87), vec3(0.72, 0.52, 0.48), smoothstep(0.022, 0.046, abs(eye.x)) * 0.55);
	// Under the upper lid it is darker.
	white *= mix(1.0, 0.62, smoothstep(0.084, 0.100, p.y));
	float ring = smoothstep(0.72, 1.0, far), streaks = vnoise(vec2(atan(ball.y, ball.x) * 6.0, far * 2.0));
	vec3 its = p.x < 0.0 ? right_eye_color : eye_color;
	vec3 color = its * mix(1.35, 0.72, streaks) * mix(1.25, 0.65, smoothstep(-0.6, 0.8, ball.y));
	color = mix(color, its * 0.22, ring);
	color = mix(color, vec3(0.015), smoothstep(0.46, 0.38, far));
	vec3 eyes = mix(white, color, smoothstep(1.06, 0.94, far));
	// A spot of light, on the same side in both eyes
	vec2 glint = (vec2(p.x, p.y) - vec2(sign(p.x) * 0.104 + 0.0065, 0.0935)) / iris;
	eyes = mix(eyes, vec3(1.0), smoothstep(0.30, 0.18, length(glint)));
	c = mix(c, eyes, shown);

	if (touched.w > 0.0) {
		vec3 way = (vec3(x, p.yz) - vec3(abs(touched.x), touched.yz)) / touched.w;
		c = mix(c, vec3(0.45, 0.80, 1.0), exp(-dot(way, way) * 1.6) * 0.38);
	}
	ALBEDO = mix(c * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = open_to(rays);
	EMISSION = ALBEDO * back_from(SCREEN_UV) + eyes * shown * 0.06;
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
