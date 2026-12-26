shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never, skip_vertex_transform, fog_disabled;
// Rain or snow around the camera. Each drop falls through a box that follows the camera, and none shows below a roof.
uniform vec3 around;
// How far everything has fallen and drifted, wrapped to the box.
uniform vec3 moved;
uniform vec3 speed = vec3(0.0, -14.0, 0.0);
uniform vec3 box = vec3(28.0, 18.0, 28.0);
uniform float amount = 0.0;
uniform float snow = 0.0;
uniform vec3 light = vec3(1.0);
uniform vec3 tint = vec3(0.72, 0.80, 0.88);
// How much a streak hides.
uniform float dense = 0.38;
uniform float flake = 0.035;
// The height of whatever is highest over each square meter, repeating every 32 m.
uniform sampler2D tops : filter_nearest, repeat_enable;
varying float fade;

void vertex() {
	vec4 seed = INSTANCE_CUSTOM;
	vec3 p = mod(seed.xyz * box + moved - around, box) - box * 0.5;
	if (snow > 0.5) p.xz += sin(TIME * 1.3 + seed.xy * 40.0) * 0.25;
	vec3 world = around + p;
	// The highest of the four nearest, or it would rain into the rim of a house whose wall runs through a square.
	float top = -1e6;
	for (int i = 0; i < 4; i++)
		top = max(top, texture(tops, (floor(world.xz + vec2(i % 2 == 0 ? -0.5 : 0.5, i < 2 ? -0.5 : 0.5)) + 0.5) / 32.0).r);
	float away = length(p.xz);
	fade = (1.0 - smoothstep(box.x * 0.38, box.x * 0.5, away)) * smoothstep(0.4, 1.2, length(p));
	vec3 toward = normalize(CAMERA_POSITION_WORLD - world);
	vec3 along = snow > 0.5 ? INV_VIEW_MATRIX[1].xyz : normalize(speed);
	vec3 side = normalize(cross(along, toward));
	vec2 size = snow > 0.5 ? vec2(flake) * (0.6 + seed.x * 0.8) : vec2(0.007, 0.35 + seed.x * 0.25);
	if (seed.w > amount || world.y < top) size = vec2(0.0);
	world += side * VERTEX.x * size.x + along * VERTEX.y * size.y;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = vec3(0.0, 0.0, 1.0);
}

void fragment() {
	float round = 1.0 - smoothstep(0.5, 1.0, length(UV * 2.0 - 1.0));
	ALBEDO = tint * light;
	ALPHA = fade * (snow > 0.5 ? round * 0.9 : dense);
}
