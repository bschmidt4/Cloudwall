shader_type spatial;
render_mode depth_draw_never, shadows_disabled, cull_back;
// Thin green haze that creeps over the ground.
#include "common.gdshaderinc"
varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	float n = vnoise(world.xz * 0.35 + vec2(TIME * 0.12, world.y * 0.5 - TIME * 0.07));
	ALPHA = smoothstep(0.05, 0.9, facing) * (0.16 + 0.2 * n);
	ALBEDO = vec3(0.50, 0.62, 0.20);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += (0.5 + 0.3 * dot(NORMAL, LIGHT)) * LIGHT_COLOR / PI;
}
