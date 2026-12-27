shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;
// One of several stacked layers filling the void. Gaps show deeper layers, then only haze.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 crest : source_color = vec3(1.0, 0.98, 0.95);
uniform vec3 trough : source_color = vec3(0.60, 0.71, 0.86);
uniform float cover = 0.5;
uniform vec2 drift = vec2(2.0, 0.7);
// How much light falls on it: white by day, dark blue by night.
uniform vec3 light = vec3(1.0);
varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	VERTEX.y += (vnoise(world.xz * 0.006 + TIME * 0.004) - 0.5) * 36.0;
}

void fragment() {
	vec2 p = world.xz + drift * TIME;
	float far = smoothstep(150.0, 1100.0, length(VERTEX));
	vec3 painted = mix(texture(picture, p / 170.0).rgb, texture(picture, p.yx / 610.0 + 0.3).rgb, 0.3 + far * 0.6);
	float body = vnoise(p * 0.0044 + 3.0) * 0.6 + vnoise(p * 0.0115) * 0.4;
	float heap = clamp((painted.r - 0.72) / 0.28, 0.0, 1.0), d = body * 0.72 + heap * 0.28;
	ALBEDO = mix(trough, crest, clamp(heap * 0.85 + (d - 0.45) * 0.5, 0.0, 1.0)) * light;
	ALPHA = smoothstep(1.0 - cover - 0.09, 1.0 - cover + 0.06, d);
}
