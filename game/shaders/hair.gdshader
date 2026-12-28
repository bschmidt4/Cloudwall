shader_type spatial;
render_mode cull_disabled;
// Hair and beards: strands painted along each lock, dark at the root and between them. See HairCut.cs for what the colors of its points mean.
#include "common.gdshaderinc"
uniform vec3 color : source_color = vec3(0.3, 0.2, 0.12);
// What it turns to towards its ends
uniform vec3 tips : source_color = vec3(0.3, 0.2, 0.12);
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
instance uniform float flash : instance_index(1) = 0.0;
instance uniform float glow : instance_index(2) = 0.0;
// Below a hat only what is lower than this can be seen, in the space of the plain head.
instance uniform float below : instance_index(3) = 100.0;

varying vec3 plain;
varying float seen;

void vertex() {
	plain = CUSTOM0.xyz;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	float strands = vnoise(vec2(UV.x * 9.0, UV.y * 1.3)) * 0.6 + vnoise(vec2(UV.x * 23.0, UV.y * 2.1)) * 0.4;
	// The edge of a layer frays.
	if (COLOR.b + (strands - 0.5) * 0.36 < 0.42 || plain.y > below) discard;
	float light = COLOR.r * mix(0.68, 1.28, strands);
	// Even black hair is not quite black, or its strands could not be seen.
	vec3 its = mix(color, tips, smoothstep(0.35, 0.75, COLOR.a + (strands - 0.5) * 0.25));
	vec3 c = (its * mix(1.5, 0.95, smoothstep(0.02, 0.45, max(its.r, max(its.g, its.b)))) + vec3(0.012)) * light;
	if (!FRONT_FACING) { NORMAL = -NORMAL; c *= 0.7; }
	// A band of shine across the strands, as painted hair had it
	float up = dot(NORMAL, normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.25, 0.0)).xyz));
	c += (its * 0.8 + vec3(0.05)) * smoothstep(0.20, 0.0, abs(up - 0.62)) * strands * 0.75;
	ALBEDO = mix(c * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION = ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
