shader_type spatial;
// For things built in code out of simple shapes: a repeating picture laid onto each side, upright on walls and flat on floors.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
// How often the picture repeats within a meter
uniform float often = 0.67;
uniform vec3 color : source_color = vec3(1.0);
uniform float flash = 0.0;
// How strongly it shines by itself.
uniform float glow = 0.0;
// Shows it lying on its side.
uniform bool turned = false;
instance uniform vec3 tint : source_color = vec3(1.0);
varying vec3 at;
varying vec3 way;

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	at = VERTEX;
	way = NORMAL;
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 n = normalize(way), a = abs(n);
	vec2 uv = a.y > 0.92 ? at.xz : vec2(a.x > a.z ? at.z * sign(n.x) : at.x * -sign(n.z), -at.y / max(sqrt(1.0 - n.y * n.y), 0.3));
	vec3 c = texture(picture, (turned ? uv.yx : uv) * often).rgb * color * tint;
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
