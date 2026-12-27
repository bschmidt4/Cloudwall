shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, world_vertex_coords;
// Embers that rise from a fire, or puffs of smoke. One mesh holds them all (Flames.Bits), and where each is follows from the time alone.
#include "common.gdshaderinc"
instance uniform vec4 own : instance_index(5) = vec4(0.0, 1.0, 0.0, 0.0);
uniform bool many = false;
global uniform vec3 sky_shine;
uniform bool smoke = false;
// How high they rise and how far apart they begin, in meters, how large they are, and how many times a second each begins anew
uniform float rise = 2.2;
uniform float apart = 0.35;
uniform float size = 0.027;
uniform float pace = 0.55;
varying vec2 at;
varying float life;
varying flat float strong;
varying flat vec2 luck;

void vertex() {
	vec4 mine = many ? INSTANCE_CUSTOM : own;
	strong = mine.y;
	float which = UV2.x, seed = mine.x * 91.7 + which * 7.31;
	float time = TIME * pace + hash21(vec2(seed, 3.0)) * 10.0;
	float turn = floor(time);
	life = time - turn;
	luck = vec2(hash21(vec2(seed, turn * 0.37)), hash21(vec2(turn * 0.61, seed)));
	vec3 foot = MODEL_MATRIX[3].xyz;
	float up = smoke ? life : 1.0 - pow(1.0 - life, 1.6);
	vec3 way = vec3((luck.x - 0.5) * 2.0 * apart, 0.25, (luck.y - 0.5) * 2.0 * apart);
	way.y += up * rise * (0.6 + 0.6 * luck.x);
	// They swirl, and the wind takes them along.
	way.x += sin(life * 7.0 + seed) * 0.13 * life * rise * 0.5 + mine.z * life * rise;
	way.z += cos(life * 6.0 + seed * 1.7) * 0.13 * life * rise * 0.5 + mine.w * life * rise;
	at = UV * 2.0 - 1.0;
	float large = size * (0.6 + 0.8 * luck.y) * (smoke ? 0.5 + 1.6 * life : 1.0 - life * life * 0.8);
	VERTEX = foot + way + (INV_VIEW_MATRIX[0].xyz * at.x + INV_VIEW_MATRIX[1].xyz * at.y) * large;
	NORMAL = INV_VIEW_MATRIX[2].xyz;
}

void fragment() {
	if (smoke) {
		float ragged = vnoise(at * 1.8 + luck * 40.0) * 0.5 + vnoise(at * 4.0 - luck * 40.0) * 0.25;
		float thick = smoothstep(1.0, 0.35, length(at) + ragged * 0.7);
		// As dark as the night around it
		ALBEDO = mix(vec3(0.16, 0.14, 0.13), vec3(0.42, 0.41, 0.40), life) * clamp(dot(sky_shine, vec3(0.5)), 0.10, 1.0);
		ALPHA = thick * 0.42 * smoothstep(0.0, 0.18, life) * (1.0 - smoothstep(0.45, 1.0, life)) * strong;
	} else {
		float round_ = abs(at.x) + abs(at.y);
		if (round_ > 1.0) discard;
		ALBEDO = mix(vec3(1.0, 0.52, 0.10), vec3(1.0, 0.16, 0.02), smoothstep(0.1, 0.8, life)) * 1.5;
		ALPHA = (1.0 - smoothstep(0.75, 1.0, life)) * strong;
	}
}
