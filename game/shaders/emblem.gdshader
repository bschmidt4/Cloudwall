shader_type spatial;
render_mode cull_disabled;
// Something painted on a sail. In its picture red is how light the paint is, green what gets the first color rather than the second, and alpha where there is paint.
#include "common.gdshaderinc"
uniform sampler2D picture : filter_linear_mipmap, repeat_disable;
uniform vec3 color : source_color = vec3(1.0);
uniform vec3 field : source_color = vec3(0.2, 0.3, 0.5);
// How strongly the creature shines by itself.
uniform float glow = 0.0;
varying vec3 at;

void vertex() {
	at = VERTEX;
}

void fragment() {
	vec4 paint = texture(picture, UV);
	if (paint.a < 0.5)
		discard;
	vec2 thread = at.xy * 150.0;
	// The weave shows through it, and it has worn off a little.
	float over = mod(floor(thread.x) + floor(thread.y), 2.0), weave = over > 0.5 ? sin(fract(thread.x) * 3.14) : sin(fract(thread.y) * 3.14);
	vec3 c = mix(field, color, smoothstep(0.3, 0.7, paint.g)) * mix(0.1, 1.0, paint.r);
	c *= (0.88 + 0.14 * weave) * (0.86 + 0.22 * vnoise(at.xy * 14.0));
	ALBEDO = c;
	EMISSION = color * glow * smoothstep(0.3, 0.7, paint.g) * paint.r * (0.8 + 0.2 * sin(TIME * 1.6 + at.y * 3.0));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * LIGHT_COLOR / PI;
}
