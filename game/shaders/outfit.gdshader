shader_type spatial;
render_mode cull_disabled;
// Everything someone wears, in one mesh. Each corner knows what it is made of: COLOR and CUSTOM0 are its two colors, the last part of COLOR is how little it can be blown about, CUSTOM1 is which cloth, which pattern, how much it shines like metal and how much it glows.
#include "common.gdshaderinc"
#include "painted.gdshaderinc"
uniform sampler2DArray cloths : source_color, filter_linear_mipmap, repeat_enable;
// For a picture of it alone, where no rays go
uniform bool studio = false;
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

// How dark a place of a cloth is by how it was made, which is given in steps of 10 cm. Below 0 it is lighter.
float worked(vec2 p, float which, float blur) {
	float s = blur * 0.7 + 0.03, far = smoothstep(0.7, 0.2, blur);
	if (which < 6.5) { // Wound around: only the shadow below each turn
		return 0.45 * smoothstep(0.75, 1.0, fract(p.y * 2.4 + p.x * 0.4));
	}
	if (which < 7.5) { // Quilted: seams that cross, and soft cushions between them
		vec2 q = abs(fract(vec2(p.x + p.y, p.x - p.y) * 1.25) - 0.5);
		float seam = max(q.x, q.y);
		return (0.42 * smoothstep(0.44 - s, 0.47, seam) + 0.16 * smoothstep(0.2, 0.44, seam) - 0.06) * far;
	}
	if (which < 8.5) { // Studs, each row between those of the last
		vec2 q = p * vec2(2.5, 2.8);
		q.x += 0.5 * mod(floor(q.y), 2.0);
		vec2 o = fract(q) - 0.5;
		return (0.4 * smoothstep(0.2 + s, 0.14, length(o + vec2(0.0, 0.05))) - 1.1 * smoothstep(0.13 + s, 0.13 - s, length(o))) * far;
	}
	if (which < 9.5) { // Knit: small tilted stitches in columns
		float x = p.x * 4.6, side = abs(fract(x) - 0.5) * 2.0;
		return (0.3 * smoothstep(0.6, 1.0, fract(p.y * 4.6 + side * 0.55)) + 0.3 * smoothstep(0.75, 1.0, side)) * far;
	}
	if (which < 10.5) { // Lames: each lies over the one below it
		float y = fract(p.y * 1.9);
		return (0.55 * smoothstep(0.2 + s, 0.02, y) - 0.22 * smoothstep(0.75, 0.95, y)) * far;
	}
	// Plates behind cloth: only their rivets are seen, in pairs of rows
	vec2 q = p * vec2(2.4, 1.6);
	vec2 o = vec2(fract(q.x) - 0.5, (fract(q.y) - 0.5) * 1.5);
	return (0.3 * smoothstep(0.1 + s, 0.0, abs(fract(q.y + 0.5) - 0.5)) - 1.2 * smoothstep(0.17 + s, 0.17 - s, length(o))) * far;
}

// Checks, for kilts: how much of the second color is at a place
float checks(vec2 p, float blur) {
	vec2 c = smoothstep(0.27 + blur, 0.23 - blur, abs(fract(p) - 0.5));
	return (c.x + c.y) * 0.5;
}

void fragment() {
	vec2 rays = studio ? vec2(1.0) : rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 grain = texture(cloths, vec3(UV * 0.8, made.x)).rgb;
	float blur = clamp(length(fwidth(UV)) * 1.5, 0.0, 0.5);
	tone = dab(UV * vec2(2.4, 2.0));
	float high = clamp((mat3(INV_VIEW_MATRIX) * NORMAL).y * 0.5 + 0.5, 0.0, 1.0);
	// Mail and scales are still told apart, and all other cloth hardly.
	vec3 c = (made.y > 1.5 && made.y < 2.5 ? mix(COLOR.rgb, other, checks(UV, blur)) : COLOR.rgb) * mix(vec3(1.0), grain * 1.1, made.x > 9.5 ? 0.7 : 0.25);
	// Folds that hang down
	float fold = vnoise(vec2(UV.x * 1.5 + 0.12 * UV.y, UV.y * 0.16)) + (tone - 0.5) * 0.2;
	c = pigment(c, tone, high) * mix(0.74, 1.05, smoothstep(0.24, 0.5, fold));
	if (made.y > 5.5) {
		float dark = worked(UV, made.y, blur);
		c = dark > 0.0 ? c * (1.0 - dark) : mix(c, c * 1.35 + 0.07, min(1.0, -dark));
	}
	if (!FRONT_FACING) {
		NORMAL = -NORMAL;
		// Its inside. That of a cape has the other color.
		c = mix(COLOR.rgb, other, loose > 0.001 ? 0.8 : 0.0) * mix(0.55, 0.85, tone);
	}
	if (made.z > 0.0) {
		float up = NORMAL.y * 0.8 - NORMAL.x * 0.35;
		float sky = smoothstep(-0.15, 0.5, up);
		c = mix(c, c * mix(0.75, 1.15, sky) + 0.05 * smoothstep(0.5, 0.62, up + (tone - 0.5) * 0.2), made.z);
	}
	ALBEDO = mix(c * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	EMISSION = c * made.w * 0.4;
	if (!studio) {
		AO = open_to(rays);
		EMISSION += ALBEDO * back_from(SCREEN_UV);
	}
}

void light() {
	DIFFUSE_LIGHT += laid(dot(NORMAL, LIGHT), tone) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
