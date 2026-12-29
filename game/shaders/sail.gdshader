shader_type spatial;
render_mode cull_disabled;
// White cloth without any picture on it: only its folds and the light that comes through it make it look like cloth.
#include "common.gdshaderinc"
// Where the points of moving sails are now, one sail in each row. See SailField.cs.
uniform sampler2D points : filter_nearest, repeat_disable;
// Which row that is. Others stay as they were made.
instance uniform int row : instance_index(1) = -1;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
uniform float flash = 0.0;
const int SIDE = 16;
varying float seen;

vec3 point(int i, int j) {
	return texelFetch(points, ivec2(clamp(j, 0, SIDE - 1) * SIDE + clamp(i, 0, SIDE - 1), row), 0).xyz;
}

void vertex() {
	if (row >= 0) {
		int i = VERTEX_ID % SIDE, j = VERTEX_ID / SIDE;
		VERTEX = point(i, j);
		vec3 n = cross(point(i + 1, j) - point(i - 1, j), point(i, j + 1) - point(i, j - 1));
		NORMAL = length(n) > 1e-6 ? normalize(n) : NORMAL;
	}
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	ALBEDO = mix(vec3(0.88) * tint, vec3(0.9, 0.1, 0.05), flash);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION = ALBEDO * back_from(SCREEN_UV);
}

void light() {
	// Folds show more than on other things, and some of the sun comes through from behind.
	float d = dot(NORMAL, LIGHT);
	float falls = mix(soft(d), pow(clamp(d, 0.0, 1.0), 1.4), 0.7) + 0.42 * clamp(-d, 0.0, 1.0);
	DIFFUSE_LIGHT += falls * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? seen : 1.0) * LIGHT_COLOR / PI;
}
