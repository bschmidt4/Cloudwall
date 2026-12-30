shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, shadows_disabled, cull_back;
// A faint white light along the edges of someone whom nothing hurts for a moment, as they parried a blow. It dims before it ends.
uniform float strength = 1.0;

void vertex() {
	VERTEX += NORMAL * 0.004;
}

void fragment() {
	float edge = pow(1.0 - clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0), 3.6);
	ALBEDO = vec3(0.95, 0.97, 1.0) * edge * 0.55 * strength;
}
