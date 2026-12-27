shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;
// A ward: a thin shell of light with bands that run up it, and bright edges.
#include "common.gdshaderinc"
uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_enable;
uniform vec4 color : source_color = vec4(0.45, 0.75, 1.0, 0.18);
varying vec3 at;

void vertex() {
	at = VERTEX;
}

void fragment() {
	float edge = pow(1.0 - abs(dot(NORMAL, VIEW)), 2.5);
	float veins = texture(picture, vec2(atan(at.z, at.x) * 1.6, at.y * 0.22 - TIME * 0.12)).g;
	float band = smoothstep(0.9, 1.0, fract(at.y * 0.35 - TIME * 0.6));
	ALBEDO = mix(color.rgb, vec3(0.92, 0.98, 1.0), clamp(edge * 0.7 + band * 0.5 + smoothstep(0.35, 0.8, veins) * 0.4, 0.0, 1.0));
	ALPHA = clamp(color.a * (0.45 + edge * 3.0 + band * 1.2 + smoothstep(0.3, 0.8, veins) * 1.6), 0.0, 0.9);
}
