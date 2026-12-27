shader_type spatial;
render_mode depth_draw_opaque, shadows_disabled;
// Heaps of cloud: round shapes with painted billows on them, and edges that dissolve.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
varying vec3 world;

void vertex() {
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float n = vnoise(w.xz * 0.06 + w.y * 0.05) + vnoise(w.xy * 0.13 + w.z * 0.1 + TIME * 0.02) * 0.5;
	VERTEX *= 0.8 + n * 0.32;
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec3 c = texture(picture, vec2(world.x + world.z, -world.y * 1.6) * 0.012).rgb;
	float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	ALPHA = smoothstep(0.1, 0.55, facing + (c.r - 0.8) * 0.9);
	ALBEDO = c * c * 0.95;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += smoothstep(-0.5, 0.6, dot(NORMAL, LIGHT)) * 0.8 * LIGHT_COLOR / PI;
}
