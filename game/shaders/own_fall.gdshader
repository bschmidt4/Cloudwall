shader_type spatial;
render_mode cull_disabled, shadows_disabled, depth_draw_never, skip_vertex_transform;
// What falls out of a cloud over an island, as it is seen from outside. Close to the camera it is drawn by the downfall instead, which knows about roofs.
uniform float radius = 30.0;
uniform float top = 50.0;
uniform float bottom = -10.0;
uniform vec3 speed = vec3(0.0, -13.0, 0.0);
uniform float snow = 0.0;
uniform vec3 tint : source_color = vec3(0.72, 0.80, 0.88);
uniform float dense = 0.5;
varying float fade;

void vertex() {
	vec4 seed = INSTANCE_CUSTOM;
	float high = top - bottom;
	float part = fract(seed.y + TIME * -speed.y / high * (0.85 + 0.3 * seed.w));
	// Evenly over a disk
	float away = sqrt(seed.x) * radius, turn = seed.z * TAU;
	vec3 p = vec3(cos(turn) * away, top - part * high, sin(turn) * away);
	if (snow > 0.5) p.xz += sin(TIME * 0.9 + seed.xz * 40.0) * 0.8;
	vec3 world = (MODEL_MATRIX * vec4(p, 1.0)).xyz;
	vec3 toward = CAMERA_POSITION_WORLD - world;
	float far = length(toward);
	toward /= max(far, 0.01);
	fade = smoothstep(11.0, 20.0, far) * smoothstep(0.0, 0.08, part) * (1.0 - smoothstep(0.85, 1.0, part));
	vec3 along = snow > 0.5 ? INV_VIEW_MATRIX[1].xyz : normalize(speed);
	vec3 side = normalize(cross(along, toward));
	// Never thinner than what can still be seen
	vec2 size = snow > 0.5 ? vec2(max(0.05, far * 0.0016)) * (0.7 + seed.w * 0.6) : vec2(max(0.009, far * 0.00035), 0.9 + seed.w * 0.9);
	world += side * VERTEX.x * size.x * 2.0 + along * VERTEX.y * size.y * 2.0;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = vec3(0.0, 0.0, 1.0);
}

void fragment() {
	float round = 1.0 - smoothstep(0.5, 1.0, length(UV * 2.0 - 1.0));
	ALBEDO = tint;
	ALPHA = fade * dense * (snow > 0.5 ? round : 1.0);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += 0.8 * ATTENUATION * LIGHT_COLOR / PI;
}
