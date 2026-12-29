shader_type spatial;
// For everything of wood in whole buildings in one mesh, in the look of wood.gdshader. There, each plank is a box of its own. Here one side has many, which are cut here.
// UV says how many meters across the grain and along it something is, and COLOR tints it, half as bright as it looks.
#include "common.gdshaderinc"
// Its alpha is how high the wood stands: cracks, open grain and knots lie deeper.
uniform sampler2D picture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
#define RELIEF_PICTURE(uv, layer, dx, dy) (textureGrad(picture, uv, dx, dy).aaaa)
#define RELIEF_STEP 0.002
#define RELIEF_STEPS 16
#include "relief.gdshaderinc"
// Whether it is one beam rather than planks next to each other
uniform bool beam = false;
uniform float lit = 1.0;
// Small things that rays needn't know about
uniform bool fine = false;
// How many meters the picture shows, how deep its cracks are, and how wide and long planks are
const float WIDE = 2.0;
const float DEEP = 0.03;
const float BOARD = 0.24;
const float LONG = 3.2;

varying float seen;

float some(vec2 of) {
	return fract(sin(dot(of, vec2(41.3, 289.1))) * 4375.85);
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec2 cut = vec2(0.0), on = vec2(0.0);
	if (!beam) {
		cut.x = floor(UV.x / BOARD);
		float along = UV.y / LONG + some(vec2(cut.x, 3.0));
		cut.y = floor(along);
		// Meters from its middle
		on = vec2(UV.x - (cut.x + 0.5) * BOARD, (along - cut.y - 0.5) * LONG);
	}
	vec2 start = vec2(some(cut), some(cut + 17.0));
	vec2 uv = (beam ? UV : on) / WIDE + start;
	// As it goes on, not as it jumps from one plank to the next
	vec2 dx = dFdx(UV) / WIDE, dy = dFdy(UV) / WIDE;
	vec3 normal = NORMAL;
	vec3 there = relief(uv, 0.0, dx, dy, VERTEX, dFdx(VERTEX), dFdy(VERTEX), DEEP, 12.0, 1.0, normal);
	NORMAL = normal;
	vec3 c = textureGrad(picture, there.xy, dx, dy).rgb * COLOR.rgb * 2.0 * lit * mix(1.0, 0.45, there.z);
	if (beam)
		c *= vec3(0.105, 0.068, 0.042);
	else {
		// Old wood goes grey, some of it stays brown or red.
		float kind = some(cut + 5.0);
		vec3 hue = kind < 0.45 ? vec3(0.264, 0.2, 0.147) : kind < 0.75 ? vec3(0.2, 0.152, 0.113) : kind < 0.91 ? vec3(0.33, 0.243, 0.151) : vec3(0.233, 0.144, 0.1);
		c *= hue * vec3(1.14, 1.0, 0.76) * mix(0.92, 1.14, some(cut + 9.0));
		vec2 left = vec2(BOARD, LONG) * 0.5 - abs((there.xy - start) * WIDE);
		// Seams that are thinner than a pixel blur into the rest.
		float pixel = length(vec2(dx.x, dy.x)) * WIDE;
		float edge = left.x + 0.004 - there.z * 0.012;
		c *= mix(0.42, 1.0, smoothstep(0.0, 0.012 + pixel, edge + pixel * 0.35));
		c *= 1.0 + 0.16 * smoothstep(0.008, 0.014, edge) * (1.0 - smoothstep(0.016, 0.028, edge)) * (1.0 - smoothstep(0.004, 0.012, pixel));
		c *= mix(0.6, 1.0, smoothstep(0.0, 0.03 + pixel, left.y));
		// Two nails at each end
		vec2 nail = vec2(BOARD * 0.5 - left.x - BOARD * 0.27, left.y - 0.07);
		float far = length(nail);
		c = mix(c, vec3(0.03, 0.022, 0.018), 1.0 - smoothstep(0.004, 0.0075 + pixel * 0.5, far));
	}
	ALBEDO = c;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION = ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
