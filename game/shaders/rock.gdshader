shader_type spatial;
// Cliffs, boulders and island undersides, with a mossy top.
#include "common.gdshaderinc"
uniform float moss = 1.0;
// For islands, so that the pattern moves along with them.
uniform bool rides = false;
varying vec3 world;
varying vec3 up;

void vertex() {
	world = rides ? VERTEX : (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	up = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	float around = (abs(up.x) > abs(up.z)) ? world.z : world.x;
	float layers = vnoise(vec2(around * 0.05, world.y * 0.45 + vnoise(vec2(around, world.y) * 0.12) * 3.0));
	float brush = fbm(vec2(around * 0.5, world.y * 0.22));
	vec3 c = mix(vec3(0.095, 0.080, 0.085), vec3(0.27, 0.215, 0.165), smoothstep(0.2, 0.8, layers * 0.6 + brush * 0.4));
	c = mix(c, vec3(0.38, 0.31, 0.23), smoothstep(0.62, 0.7, brush) * 0.5);
	float top = smoothstep(0.55, 0.78, up.y + (brush - 0.5) * 0.4) * moss;
	ALBEDO = mix(c, meadow(world.xz), top);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0) * 0.25;
	DIFFUSE_LIGHT += (cel(dot(NORMAL, LIGHT)) + rim * step(0.0, dot(NORMAL, LIGHT))) * ATTENUATION * LIGHT_COLOR / PI;
}
