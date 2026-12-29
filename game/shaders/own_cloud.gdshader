shader_type spatial;
render_mode depth_draw_never, shadows_disabled, cull_back;
// Rain clouds, banks of fog and blowing sand over a whole island. Thin close to the camera, so that nobody runs into a wall of it.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
uniform vec3 tint : source_color = vec3(1.0);
uniform float dense = 0.9;
uniform float drift = 0.02;
// 1 for what lies on the ground: no picture, only thin veils.
uniform float low = 0.0;
varying vec3 world;

void vertex() {
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float n = vnoise(w.xz * 0.06 + w.y * 0.05) + vnoise(w.xy * 0.13 + w.z * 0.1 + TIME * drift) * 0.5;
	VERTEX *= 0.8 + n * 0.32;
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec3 c = texture(picture, vec2(world.x + world.z + TIME * drift * 40.0, -world.y * 1.6) * 0.012).rgb;
	float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	float thick = facing + (c.r - 0.8) * 0.9;
	if (low > 0.5) {
		thick = facing * (0.35 + 0.65 * vnoise(world.xz * 0.09 + vec2(TIME * drift * 6.0, world.y * 0.15)));
		c = vec3(0.97);
	}
	ALPHA = smoothstep(0.08, 0.7, thick) * dense * smoothstep(4.0, 26.0, length(VERTEX));
	ALBEDO = c * c * tint;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += smoothstep(-0.7, 0.6, dot(NORMAL, LIGHT)) * 0.8 * ATTENUATION * LIGHT_COLOR / PI;
}
