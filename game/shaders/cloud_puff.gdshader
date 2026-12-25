shader_type spatial;
render_mode depth_draw_opaque, shadows_disabled;
// Solid-looking cumulus with edges that dissolve.
#include "common.gdshaderinc"
varying vec3 world;

void vertex() {
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float n = vnoise(w.xz * 0.06 + w.y * 0.05) + vnoise(w.xy * 0.13 + w.z * 0.1 + TIME * 0.02) * 0.5;
	VERTEX *= 0.8 + n * 0.32;
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	float n = vnoise(world.xy * 0.16 + world.z * 0.1) * 0.35;
	ALPHA = smoothstep(0.08 + n, 0.6 + n * 0.6, facing);
	ALBEDO = vec3(0.86, 0.87, 0.90);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += smoothstep(-0.5, 0.6, dot(NORMAL, LIGHT)) * 0.8 * LIGHT_COLOR / PI;
}
