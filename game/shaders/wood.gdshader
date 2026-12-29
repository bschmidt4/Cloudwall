shader_type spatial;
// For what is nailed together from planks: each one is a box of its own, whose grain runs along it.
// UV: meters from its middle, across the grain and along it. UV2: half its width, and where in the picture it was cut from.
// COLOR: what color it is, and in alpha half its length, in quarters of a meter times 1/16.
#include "common.gdshaderinc"
// Its alpha is how high the wood stands: cracks, open grain and knots lie deeper.
uniform sampler2D picture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
#define RELIEF_PICTURE(uv, layer, dx, dy) (textureGrad(picture, uv, dx, dy).aaaa)
#define RELIEF_STEP 0.002
#define RELIEF_STEPS 24
#include "relief.gdshaderinc"
uniform float flash = 0.0;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
// How many meters the picture shows, and how deep its cracks are
const float WIDE = 2.0;
const float DEEP = 0.03;
varying flat vec4 cut;
varying flat vec2 from;
varying float seen;

void vertex() {
	cut = COLOR;
	from = UV2;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec2 start = vec2(from.y, fract(from.y * 7.31)), uv = UV / WIDE + start;
	vec2 dx = dFdx(uv), dy = dFdy(uv);
	vec3 normal = NORMAL;
	vec3 there = relief(uv, 0.0, dx, dy, VERTEX, dFdx(VERTEX), dFdy(VERTEX), DEEP, 12.0, 1.0, normal);
	NORMAL = normal;
	vec3 c = textureGrad(picture, there.xy, dx, dy).rgb * cut.rgb * tint * mix(1.0, 0.45, there.z);
	// Where on the plank that is
	vec2 on = abs((there.xy - start) * WIDE);
	float long_half = cut.a * 4.0;
	float wear = there.z * 0.012, edge = from.x - on.x + 0.004 - wear, end = long_half - on.y;
	c *= mix(0.42, 1.0, smoothstep(0.0, 0.012, edge));
	c *= 1.0 + 0.16 * smoothstep(0.008, 0.014, edge) * (1.0 - smoothstep(0.016, 0.028, edge));
	c *= mix(0.72, 1.0, smoothstep(0.0, 0.09, end));
	// Two nails at each end
	if (from.x > 0.07 && long_half > 0.3) {
		vec2 nail = vec2(on.x - from.x * 0.55, end - 0.09);
		float far = length(nail);
		c = mix(c, vec3(0.03, 0.022, 0.018), 1.0 - smoothstep(0.004, 0.0075, far));
		c *= mix(0.7, 1.0, smoothstep(0.006, 0.02, far));
	}
	ALBEDO = mix(c, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION = ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
