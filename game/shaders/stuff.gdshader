shader_type spatial;
// For things built in code out of simple shapes: a repeating picture laid onto each side, upright on walls and flat on floors.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
// How often the picture repeats within a meter
uniform float often = 0.67;
// How deep the dark parts of the picture lie, in meters
uniform float deep = 0.0;
#define RELIEF_PICTURE(uv, layer, dx, dy) textureGrad(picture, uv, dx, dy)
#include "relief.gdshaderinc"
uniform vec3 color : source_color = vec3(1.0);
uniform float flash = 0.0;
// How strongly it shines by itself.
uniform float glow = 0.0;
// Whether it is polished metal, which has bright and dark bands wherever one stands.
uniform float shine = 0.0;
// Shows it lying on its side.
uniform bool turned = false;
// Whether each part says itself where in the picture it was cut from (red and green), and how light (blue) and how brown it is (alpha)
uniform bool mixed = false;
// The same for beams and loose boards, whose grain runs along them: UV is measured from the middle of each, and red says how far its edges are from there.
uniform bool loose = false;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
varying vec3 at;
varying vec3 way;
varying flat vec4 cut;

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	at = VERTEX;
	way = NORMAL;
	cut = COLOR;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 n = normalize(way), a = abs(n);
	vec2 uv = a.y > 0.92 ? at.xz : vec2(a.x > a.z ? at.z * sign(n.x) : at.x * -sign(n.z), -at.y / max(sqrt(1.0 - n.y * n.y), 0.3));
	uv = (loose ? UV : turned ? uv.yx : uv) * often;
	if (mixed)
		uv += loose ? vec2(cut.g, 0.0) : cut.rg;
	vec2 dx = dFdx(uv), dy = dFdy(uv);
	vec3 normal = NORMAL;
	vec3 there = relief(uv, 0.0, dx, dy, VERTEX, dFdx(VERTEX), dFdy(VERTEX), deep, 14.0, 1.7, normal);
	NORMAL = normal;
	vec3 c = textureGrad(picture, there.xy, dx, dy).rgb * color * tint * mix(1.0, 0.7, there.z);
	if (mixed) {
		c = mix(c, vec3(dot(c, vec3(0.4, 0.45, 0.15))) * vec3(1.1, 1.0, 0.88), 1.0 - cut.a) * cut.b;
		if (loose) {
			float edge = cut.r - abs(UV.x);
			c *= mix(0.5, 1.0, smoothstep(0.0, 0.014, edge)) + 0.14 * smoothstep(0.008, 0.016, edge) * (1.0 - smoothstep(0.018, 0.03, edge));
		}
	}
	if (shine > 0.0) {
		float up = normal.y * 0.8 - normal.x * 0.35;
		float sky = smoothstep(-0.15, 0.5, up), edge = smoothstep(0.62, 0.72, up) * (1.0 - smoothstep(0.8, 0.92, up));
		c = mix(c, c * mix(0.62, 1.12, sky) + 0.28 * edge, shine);
	}
	ALBEDO = mix(c, vec3(0.9, 0.1, 0.05), flash);
	EMISSION = c * glow;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
