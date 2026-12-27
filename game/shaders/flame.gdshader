shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, world_vertex_coords, blend_premul_alpha;
// Painted tongues of flame. Each stands on its lower edge and turns to the viewer. No two are alike: every one has its own build, number of
// licks, pace and color, and flares up and sinks again by itself. Rising noise tears its licks off, and streaks run through it.
#include "common.gdshaderinc"
// For a flame by itself. In a crowd of them (Flames.Many) these come with each: a number of its own, how strongly it burns, and which way it leans.
instance uniform vec4 own : instance_index(5) = vec4(0.0, 1.0, 0.0, 0.0);
uniform bool many = false;
varying vec2 at;
varying flat float seed;
varying flat float strong;
varying flat float slim;
// From 0 to 1 each: how stout it is, how many licks it has, how ragged, and how red
varying flat vec4 build;

void vertex() {
	vec4 mine = many ? INSTANCE_CUSTOM : own;
	seed = mine.x * 57.0;
	strong = mine.y;
	build = vec4(hash21(vec2(seed, 1.7)), hash21(vec2(seed, 5.1)), hash21(vec2(seed, 9.3)), hash21(vec2(seed, 13.9)));
	vec3 foot = MODEL_MATRIX[3].xyz, to_eye = CAMERA_POSITION_WORLD - foot;
	// It flares up and sinks, never in step with the others.
	float flares = 0.80 + 0.26 * sin(TIME * (2.3 + 2.6 * build.y) + seed * 3.1) * sin(TIME * (1.1 + 0.9 * build.x) + seed) + 0.09 * sin(TIME * (7.0 + 4.0 * build.z) + seed * 7.0);
	float wide = length(MODEL_MATRIX[0].xyz) * mix(1.06, 0.94, flares), tall = length(MODEL_MATRIX[1].xyz) * (0.35 + 0.65 * strong) * flares;
	slim = tall / max(wide, 0.01);
	at = vec2(UV.x * 2.0 - 1.0, 1.0 - UV.y);
	vec3 right = normalize(cross(vec3(0.0, 1.0, 0.0), to_eye) + vec3(1e-4, 0.0, 0.0));
	// Seen from above it leans away from the viewer a little, or it would look flat.
	vec3 up = normalize(vec3(0.0, 1.0, 0.0) + INV_VIEW_MATRIX[1].xyz * 0.35 + vec3(mine.z, 0.0, mine.w) * at.y);
	VERTEX = foot + right * at.x * wide * 0.5 + up * (at.y - 0.04) * tall;
	NORMAL = normalize(to_eye);
}

void fragment() {
	float t = TIME * mix(0.85, 1.25, build.y) + seed;
	vec2 p = at;
	// Everything rises, small things faster.
	float slow = vnoise(vec2(p.x * 1.4 + seed, p.y * 1.0 * slim - t * 1.8));
	float quick = vnoise(vec2(p.x * mix(3.0, 5.5, build.y) - seed, p.y * 1.7 * slim - t * 3.2));
	float fine = vnoise(vec2(p.x * 8.5 + seed * 2.0, p.y * 3.4 * slim - t * 5.0));
	float finest = vnoise(vec2(p.x * 17.0 - seed, p.y * 6.0 * slim - t * 7.0));
	// It sways more the higher up, as one body, and curls at the point.
	p.x += (slow - 0.5) * 1.35 * p.y + sin(t * 2.3 + p.y * 3.5) * 0.10 * p.y + (build.x - 0.5) * 0.45 * p.y * p.y;
	// Round at the foot, then narrower to the point: a thin one, or a broad one that splits
	float body = mix(0.42, 0.64, build.x) * sqrt(clamp(p.y * 8.0, 0.0, 1.0)) * pow(max(1.0 - p.y, 0.0), mix(1.15, 0.65, build.x));
	float ragged = mix(0.75, 1.25, build.z);
	float full = body - abs(p.x) * 0.84 + (quick - 0.5) * (0.12 + 0.95 * p.y) * ragged + (fine - 0.5) * (0.07 + 0.50 * p.y) * ragged + (finest - 0.5) * 0.16 * p.y - 0.06 * p.y;
	// Nothing may touch the edge of the card. The licks run out into points well before its upper one, each at a height of its own.
	full = min(full, (1.0 - abs(at.x)) * 0.8);
	full -= smoothstep(0.42 + 0.40 * quick, 1.02, at.y) * 0.62;
	full = min(full, min(at.y * 3.0, (0.97 - at.y) * 2.0));
	float soft_ = max(fwidth(full), 0.010);
	float shape = smoothstep(0.0, soft_ * 1.5, full);
	if (shape * strong < 0.01) discard;
	// Hotter at the bottom, with bright threads that run up through it and darker gaps between them
	float thread = 1.0 - abs(2.0 * vnoise(vec2(p.x * 6.0 + seed * 1.3, p.y * 1.5 * slim - t * 2.9)) - 1.0);
	float heat = full * 1.05 + (0.22 - p.y) * 0.26 + (slow - 0.5) * 0.08 + (thread - 0.62) * 0.24 + (fine - 0.5) * 0.14 - (build.w - 0.4) * 0.10;
	// Each color passes softly into the next, but quickly enough that they still read as painted.
	float blur = max(soft_, 0.03);
	vec3 c = vec3(0.74, 0.08, 0.02);
	c = mix(c, vec3(0.95, 0.22, 0.03), smoothstep(-0.04, -0.04 + blur, heat));
	c = mix(c, vec3(1.0, 0.38, 0.045), smoothstep(0.07, 0.07 + blur, heat));
	c = mix(c, vec3(1.0, 0.54, 0.08), smoothstep(0.17, 0.17 + blur, heat));
	c = mix(c, vec3(1.0, 0.72, 0.19), smoothstep(0.28, 0.28 + blur, heat));
	c = mix(c, vec3(1.0, 0.89, 0.48), smoothstep(0.42, 0.42 + blur * 1.5, heat));
	// The reds let what is behind them through.
	float solid = mix(0.50, 0.94, smoothstep(-0.02, 0.18, heat)) * shape * smoothstep(0.0, 0.25, strong);
	ALBEDO = c * c * mix(1.15, 1.45, smoothstep(0.1, 0.5, heat)) * solid;
	ALPHA = solid;
	PREMUL_ALPHA_FACTOR = 1.0;
}
