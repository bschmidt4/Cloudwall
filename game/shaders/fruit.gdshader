shader_type spatial;
render_mode cull_disabled, unshaded;
// Strange fruits: their skin is made of letters and signs. Those stand still on the screen while the fruit turns behind them, and never quite rest.
// It asks nothing about the world around, so that the small pictures in the pack can be taken with it as well.
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
// All signs in a row, from the emptiest to the fullest
uniform sampler2D signs : filter_nearest, repeat_disable;
uniform float many = 16.0;
// How wide the fruit is in meters, and how many signs fit across it
uniform float wide = 0.15;
uniform float across = 13.0;
// From where to where it goes, up and down
uniform float low = -0.1;
uniform float high = 0.1;
// Makes no two change alike.
uniform float seed = 0.0;

varying flat float cell;
varying vec3 place;

float chance(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

void vertex() {
	place = VERTEX;
	vec4 middle = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0);
	float grown = length(MODEL_MATRIX[1].xyz);
	// Always about as many of them, from however far away one looks, until they would be too small to tell apart.
	cell = clamp(abs(PROJECTION_MATRIX[1][1]) * wide * grown / max(abs(middle.w), 0.05) * VIEWPORT_SIZE.y * 0.5 / across, 5.0, 64.0);
}

void fragment() {
	// They stream over it in columns, each at its own speed, and some of them the other way.
	vec2 at = FRAGCOORD.xy / cell;
	float column = chance(vec3(floor(at.x), seed, 5.0));
	at.y += TIME * (1.0 + 3.5 * column) * (fract(column * 13.0) > 0.7 ? -1.0 : 1.0);
	vec2 box = floor(at), inside = at - box;
	// What is behind the middle of each sign decides which one it is.
	vec2 off = (0.5 - inside) * cell;
	// Not more than a little way, or it would be looked up beside the fruit at its rims.
	vec3 point = place + clamp(dFdx(place) * off.x + dFdy(place) * off.y, -0.15 * wide, 0.15 * wide);
	vec2 there = vec2(atan(point.z, point.x) / 6.28318530718 + 0.5, clamp((high - point.y) / max(high - low, 0.001), 0.0, 1.0));
	vec3 color = textureLod(picture, there, 1.0).rgb;
	vec3 normal = normalize(NORMAL + dFdx(NORMAL) * off.x + dFdy(NORMAL) * off.y);
	float light = clamp(0.45 + 0.55 * dot(normal, normalize(vec3(-0.45, 0.7, 0.6))), 0.0, 1.0);

	// Slow waves run over it, and now and then one sign jumps to another.
	float own = chance(vec3(box, seed));
	float beat = floor(TIME * (1.5 + 5.0 * own) + own * 7.0);
	float jump = chance(vec3(box + 17.0, beat + seed));
	float wave = 0.16 * sin(there.y * 14.0 + TIME * 1.7 + seed) * sin(there.x * 18.85 - TIME * 1.1);
	float full = clamp(light * (0.35 + 0.75 * dot(color, vec3(0.3, 0.5, 0.2))) + wave, 0.0, 1.0);
	float which = floor(clamp(1.0 + full * (many - 1.0), 1.0, many - 1.0));
	if (jump > 0.86) which = floor(1.0 + jump * 7919.0 - (many - 1.0) * floor(jump * 7919.0 / (many - 1.0)));
	// Some of them stand on their head.
	vec2 face = vec2(inside.x, jump > 0.95 ? 1.0 - inside.y : inside.y);
	float ink = textureLod(signs, vec2((which + clamp(face.x, 0.01, 0.99)) / many, face.y), 0.0).r;

	vec3 bright = mix(color, vec3(1.0), 0.18) * (0.75 + 0.55 * light);
	vec3 dark = color * color * (0.3 + 0.35 * light);
	ALBEDO = mix(dark, bright, ink);
}
