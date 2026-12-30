shader_type spatial;
// Plain things in a painter's hand: blades, grips and hats. Nothing mirrors; what shines is painted on.
#include "common.gdshaderinc"
#include "painted.gdshaderinc"
const int CLOTH = 0, METAL = 1, BLADE = 2, WRAPPED = 3, MAIL = 4, WOOD = 5, STONE = 6, SAIL = 7;
uniform int part = 0;
uniform vec3 color : source_color = vec3(1.0);
uniform float glow = 0.0;
// Whether a blade has a groove, or boards stand upright
uniform bool groove = false;
uniform float flash = 0.0;
// For a picture of it alone, where no rays go
uniform bool studio = false;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
varying vec3 at;
varying vec3 way;
varying float seen;
varying float tone;

void vertex() {
	at = VERTEX;
	way = NORMAL;
	if (part == SAIL) {
		// Cloth that moves takes its strokes along: UV says where each point is when it lies still.
		at = vec3(UV.x, 0.0, UV.y);
		way = vec3(0.0, 1.0, 0.0);
	}
}

void fragment() {
	vec2 rays = studio ? vec2(1.0) : rays_at(SCREEN_UV);
	seen = rays.x;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	vec3 a = abs(normalize(way));
	float up = clamp((mat3(INV_VIEW_MATRIX) * NORMAL).y * 0.5 + 0.5, 0.0, 1.0);
	vec3 c = color;
	if (part == BLADE) {
		// UV: from the edge at -1 to the back at 1, and from the guard at 0 to the tip at 1
		float u = UV.x, t = UV.y, side = abs(u);
		tone = dab(vec2(u * 1.7 + 4.0, t * 9.0));
		c = pigment(c, tone * 0.8, up) * mix(0.66, 1.1, smoothstep(0.0, 0.75, t));
		// Where the painter saw the sky in it
		float sheen = smoothstep(0.5, 0.62, vnoise(vec2(t * 6.0 + u * 0.55 + 2.0, 3.0)) + (tone - 0.5) * 0.16);
		c = mix(c, c * 1.3 + 0.05, sheen * 0.6);
		if (groove)
			c *= 1.0 - 0.34 * smoothstep(0.2, 0.13, side + (tone - 0.5) * 0.05) * smoothstep(0.66, 0.56, t);
		c = mix(c, c * 1.28 + 0.04, smoothstep(0.6, 0.64, side));
		c = mix(c, vec3(0.86, 0.87, 0.85), 0.5 * smoothstep(0.88, 0.95, side + (tone - 0.5) * 0.08));
	} else if (part == WOOD) {
		// Long strokes along the boards, and a few dark ones where the grain is
		vec2 uv = a.y > 0.8 ? at.zx : a.x > a.z ? at.yz : at.yx;
		if (groove && a.y <= 0.8) uv = uv.yx;
		tone = dab(uv * vec2(34.0, 13.0));
		c = pigment(c, tone, up) * mix(0.9, 1.08, vnoise(uv * vec2(5.0, 1.5)));
		float grain = dab(uv * vec2(58.0, 7.0) + 31.0);
		c *= mix(1.0, 0.66, smoothstep(0.62, 0.8, grain) * smoothstep(0.5, 0.75, vnoise(uv * vec2(9.0, 2.0) + 5.0)));
	} else if (part == STONE) {
		// Laid on with the flat of the brush, darker here and there
		tone = mix(dab(at.zx * 15.0), mix(dab(at.yx * 15.0), dab(at.yz * 15.0 + 7.0), smoothstep(-0.3, 0.3, a.x - a.z)), smoothstep(0.88, 0.7, a.y));
		float worn = vnoise(vec2(at.x + at.z, at.y * 1.3 + at.z * 0.4) * 5.0);
		c = pigment(c, tone, up) * mix(0.8, 1.1, smoothstep(0.2, 0.75, worn + (tone - 0.5) * 0.4));
	} else {
		// Strokes from the front run into those from the side, without a seam.
		float often = part == CLOTH ? 24.0 : part == SAIL ? 11.0 : 60.0;
		tone = mix(dab(at.zx * often), mix(dab(at.yx * often), dab(at.yz * often + 7.0), smoothstep(-0.3, 0.3, a.x - a.z)), smoothstep(0.88, 0.7, a.y));
		c = pigment(c, tone, up);
		if (part == SAIL) c *= COLOR.rgb * 0.68; // The sun is right above it.
		if (part == MAIL) {
			// Rings, each row between those of the last
			vec2 q = vec2(atan(at.x, -at.z) * 14.0, at.y * 120.0);
			q.x += 0.5 * mod(floor(q.y), 2.0);
			float far = length(fract(q) - 0.5), blur = smoothstep(0.7, 2.0, length(fwidth(q)));
			c *= mix(mix(0.55, 1.2, smoothstep(0.16, 0.0, abs(far - 0.34))), 0.85, blur);
		}
		if (part == METAL)
			c = mix(c, c * 1.35 + 0.05, smoothstep(0.62, 0.8, up + (tone - 0.5) * 0.25));
		if (part == WRAPPED) {
			// Leather wound around it
			float turn = fract((at.z + at.y * 0.35) * 46.0);
			c *= mix(0.5, 1.08, smoothstep(0.0, 0.3, turn) * smoothstep(1.0, 0.86, turn));
		}
	}
	ALBEDO = mix(c * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	EMISSION = c * glow * (part == BLADE ? 1.0 - 0.6 * abs(UV.x) : 1.0);
	if (!studio) {
		AO = open_to(rays);
		EMISSION += ALBEDO * back_from(SCREEN_UV);
	}
}

void light() {
	DIFFUSE_LIGHT += laid(dot(NORMAL, LIGHT), tone) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
