shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, shadows_disabled, fog_disabled, cull_disabled;
// Where a blow meets something: a star that shoots out and thins away, and a ring that runs away from it.
uniform vec3 color : source_color = vec3(1.0, 0.85, 0.5);
instance uniform float age = 0.0;
instance uniform float seed = 0.0;
instance uniform float ring = 0.0;

void vertex() {
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
	MODELVIEW_MATRIX[0] *= length(MODEL_MATRIX[0].xyz);
	MODELVIEW_MATRIX[1] *= length(MODEL_MATRIX[1].xyz);
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float d = length(p), turn = atan(p.y, p.x) + seed;
	float left = 1.0 - age;
	// Long and short points in turn
	float points = pow(abs(cos(turn * 2.0)), 14.0) + 0.55 * pow(abs(cos(turn * 3.5 + seed * 3.0)), 18.0);
	float reach = mix(0.35, 1.0, sqrt(age));
	float star = points * smoothstep(reach, 0.0, d) * left;
	float core = smoothstep(0.34 * left + 0.02, 0.0, d);
	float circle = ring * smoothstep(0.09 * left + 0.015, 0.0, abs(d - mix(0.12, 0.92, sqrt(age)))) * left;
	float light = star * 1.6 + core * 2.0 + circle * 1.3;
	ALBEDO = mix(color, vec3(1.0), clamp(core + star * 0.4, 0.0, 1.0)) * light;
	ALPHA = 1.0;
}
