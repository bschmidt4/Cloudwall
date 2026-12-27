shader_type spatial;
render_mode unshaded, blend_add, depth_test_disabled, depth_draw_never, shadows_disabled, fog_disabled, cull_disabled;
// Rings and stars of light across the picture while the sun is in it, hidden when something stands in front of the sun.
uniform sampler2D depth : hint_depth_texture, filter_nearest;
uniform vec3 to_sun = vec3(0.0, 1.0, 0.0);
uniform vec3 color : source_color = vec3(1.0, 0.92, 0.75);
uniform float strength = 1.0;
varying flat vec2 sun;
varying flat float seen;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
	vec4 p = PROJECTION_MATRIX * vec4((VIEW_MATRIX * vec4(to_sun, 0.0)).xyz, 1.0);
	sun = p.xy / max(p.w, 0.001);
	seen = 0.0;
	if (p.w > 0.0 && max(abs(sun.x), abs(sun.y)) < 1.15) {
		for (int i = 0; i < 9; i++) {
			vec2 at = sun * 0.5 + 0.5 + vec2(float(i % 3) - 1.0, float(i / 3) - 1.0) * 0.006;
			seen += textureLod(depth, clamp(at, 0.0, 1.0), 0.0).r <= 0.0 ? 1.0 / 9.0 : 0.0;
		}
		seen *= 1.0 - smoothstep(0.75, 1.15, max(abs(sun.x), abs(sun.y)));
	}
}

float spot(vec2 p, vec2 at, float size, float soft_edge) {
	return smoothstep(size, size * (1.0 - soft_edge), length(p - at));
}

void fragment() {
	if (seen * strength <= 0.0) discard;
	vec2 wide = vec2(VIEWPORT_SIZE.x / VIEWPORT_SIZE.y, 1.0);
	vec2 p = (SCREEN_UV * 2.0 - 1.0) * wide, s = sun * wide;
	vec2 away = p - s;
	float d = length(away), turn = atan(away.y, away.x);
	vec3 c = color * (0.10 / (d * 7.0 + 0.25)) * (1.0 - smoothstep(0.3, 1.1, d));
	// Six thin rays and one long streak
	c += color * pow(abs(cos(turn * 3.0 + 0.4)), 60.0) * 0.30 * (1.0 - smoothstep(0.0, 0.5, d));
	c += vec3(0.35, 0.6, 1.0) * 0.16 * exp(-abs(away.y) * 90.0) * (1.0 - smoothstep(0.0, 1.3, abs(away.x)));
	// Discs on the line through the middle
	c += vec3(0.25, 0.9, 0.5) * spot(p, -s * 0.35, 0.07, 0.15) * 0.09;
	c += vec3(0.3, 0.5, 1.0) * spot(p, -s * 0.6, 0.15, 0.1) * 0.07;
	c += vec3(1.0, 0.5, 0.2) * spot(p, s * 0.45, 0.045, 0.2) * 0.12;
	c += vec3(0.8, 0.3, 1.0) * (spot(p, -s * 1.05, 0.26, 0.08) - spot(p, -s * 1.05, 0.23, 0.08)) * 0.09;
	c += vec3(1.0, 0.8, 0.4) * spot(p, -s * 0.15, 0.025, 0.3) * 0.14;
	ALBEDO = c * seen * strength;
}
