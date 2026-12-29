shader_type spatial;
render_mode cull_disabled;
// Everything someone wears, in one mesh. Each corner knows what it is made of: COLOR and CUSTOM0 are its two colors, the last part of COLOR is how little it can be blown about, CUSTOM1 is which cloth, which pattern, how much it shines like metal and how much it glows.
#include "common.gdshaderinc"
#include "painted.gdshaderinc"
uniform sampler2DArray cloths : source_color, filter_linear_mipmap, repeat_enable;
// For a picture of it alone, where no rays go
uniform bool studio = false;
// In broad strokes and without patterns. See painted.gdshaderinc.
uniform bool painted = false;
instance uniform float flash : instance_index(1) = 0.0;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
// How far capes are blown, in the world
instance uniform vec3 blown : instance_index(2) = vec3(0.0);
varying vec3 other;
varying float loose;
varying flat vec4 made;
varying float seen;
varying float tone;

void vertex() {
	other = CUSTOM0.xyz;
	made = CUSTOM1;
	loose = 1.0 - COLOR.a;
	if (loose > 0.001) {
		float wild = length(blown), wave = sin(TIME * (2.0 + 9.0 * min(wild, 0.6)) - UV.y * 0.7 + UV.x * 1.3);
		vec3 push = blown * (1.0 + 0.12 * wave) + normalize(blown + vec3(0.0, 1e-4, 0.0)) * wave * 0.012;
		VERTEX += inverse(mat3(MODEL_MATRIX)) * push * loose;
	}
}

// How much of the second color is at a place, which is given in steps of 10 cm
float pattern(vec2 p, float which, float blur) {
	float s = blur + 0.02;
	if (which < 0.5)
		return 0.0;
	if (which < 1.5) // Stripes
		return smoothstep(0.17 + s, 0.17 - s, abs(fract(p.x * 2.0) - 0.5));
	if (which < 2.5) { // Checks
		vec2 c = smoothstep(0.25 + s, 0.25 - s, abs(fract(p) - 0.5));
		return (c.x + c.y) * 0.5;
	}
	if (which < 3.5) { // Dots, each row between those of the last
		vec2 q = p * 2.0;
		q.x += 0.5 * mod(floor(q.y), 2.0);
		return smoothstep(0.24 + s, 0.24 - s, length(fract(q) - 0.5));
	}
	if (which < 4.5) // Rings
		return smoothstep(0.14 + s, 0.14 - s, abs(fract(p.y) - 0.5));
	if (which < 5.5) { // Diamonds
		vec2 q = abs(fract(p) - 0.5);
		return smoothstep(0.33 + s, 0.33 - s, q.x + q.y);
	}
	// Wound around: only the shadow below each turn
	return smoothstep(0.0, 0.3, fract(p.y * 2.4 + p.x * 0.4)) * 0.0 + smoothstep(0.75, 1.0, fract(p.y * 2.4 + p.x * 0.4));
}

void fragment() {
	vec2 rays = studio ? vec2(1.0) : rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 grain = texture(cloths, vec3(UV * 0.8, made.x)).rgb;
	float blur = clamp(length(fwidth(UV)) * 1.5, 0.0, 0.5);
	vec3 c = mix(COLOR.rgb, other, pattern(UV, made.y, blur)) * grain;
	tone = 0.5;
	if (painted) {
		tone = dab(UV * vec2(2.4, 2.0));
		float high = clamp((mat3(INV_VIEW_MATRIX) * NORMAL).y * 0.5 + 0.5, 0.0, 1.0);
		// Mail and scales are still told apart, and all other cloth hardly.
		c = COLOR.rgb * mix(vec3(1.0), grain * 1.1, made.x > 9.5 ? 0.7 : 0.25);
		// Folds that hang down
		float fold = vnoise(vec2(UV.x * 1.5 + 0.12 * UV.y, UV.y * 0.16)) + (tone - 0.5) * 0.2;
		c = pigment(c, tone, high) * mix(0.74, 1.05, smoothstep(0.24, 0.5, fold));
		// What is wound around someone keeps the shadow below each turn.
		if (made.y > 5.5)
			c *= 1.0 - 0.45 * pattern(UV, made.y, blur);
	}
	if (!FRONT_FACING) {
		NORMAL = -NORMAL;
		// Its inside. That of a cape has the other color.
		c = painted ? mix(COLOR.rgb, other, loose > 0.001 ? 0.8 : 0.0) * mix(0.55, 0.85, tone) : loose > 0.001 ? mix(COLOR.rgb, other, 0.8) * grain * 0.75 : c * 0.6;
	}
	if (made.z > 0.0) {
		float up = NORMAL.y * 0.8 - NORMAL.x * 0.35;
		float sky = smoothstep(-0.15, 0.5, up), edge = smoothstep(0.62, 0.72, up) * (1.0 - smoothstep(0.8, 0.92, up));
		c = painted ? mix(c, c * mix(0.75, 1.15, sky) + 0.05 * smoothstep(0.5, 0.62, up + (tone - 0.5) * 0.2), made.z) : mix(c, c * mix(0.62, 1.12, sky) + 0.28 * edge, made.z);
	}
	ALBEDO = mix(c * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	EMISSION = c * made.w * (painted ? 0.4 : 1.0);
	if (!studio) {
		AO = open_to(rays);
		EMISSION += ALBEDO * back_from(SCREEN_UV);
	}
}

void light() {
	DIFFUSE_LIGHT += (painted ? laid(dot(NORMAL, LIGHT), tone) : soft(dot(NORMAL, LIGHT))) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
