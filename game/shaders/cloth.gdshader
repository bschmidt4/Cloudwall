shader_type spatial;
#include "common.gdshaderinc"
uniform vec3 color : source_color = vec3(0.2, 0.45, 0.75);
uniform float flash = 0.0;

void fragment() {
	ALBEDO = mix(color, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0) * 0.6;
	DIFFUSE_LIGHT += (cel(dot(NORMAL, LIGHT)) + rim * step(-0.2, dot(NORMAL, LIGHT))) * ATTENUATION * LIGHT_COLOR / PI;
}
