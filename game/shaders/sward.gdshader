shader_type spatial;
render_mode cull_disabled, specular_disabled, world_vertex_coords;
// Blades of grass. What stands for a tuft's transform is really twelve numbers about it, chosen by gpu/sward_pick.glsl. Sward.Blades
// has strips for eight blades, and each is grown here: where it stands in the tuft, how tall, which way it leans, and the curve that
// wind and feet bend it into.
#include "land.gdshaderinc"
#include "wind.gdshaderinc"
#include "wake.gdshaderinc"
#include "burnt.gdshaderinc"
// Where the island that it grows on is by now
uniform vec3 adrift = vec3(0.0);
varying float tip;     // 0 at the root, 1 at the point
varying float gust;
varying float patchy;
varying float near;    // 0 far away, where the field is one soft surface
varying vec3 round_n;
varying float sunlit;
varying vec2 scorched; // how black, and how much it still glows

uvec3 pcg(uvec3 v) {
	v = v * 1664525u + 1013904223u;
	v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
	v ^= v >> uvec3(16u);
	v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
	return v;
}
vec3 chance(uvec3 h) { return vec3(h >> uvec3(8u)) / 16777216.0; }

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	uint id = uint(MODEL_MATRIX[0].x);
	uint hue = uint(MODEL_MATRIX[0].y);
	float grow = MODEL_MATRIX[0].z;
	vec2 slope = MODEL_MATRIX[1].xy;
	float height = MODEL_MATRIX[1].z;
	vec2 lean = MODEL_MATRIX[2].xy;
	float spread = MODEL_MATRIX[2].z;
	vec3 grows_at = MODEL_MATRIX[3].xyz, root = grows_at + adrift;
	vec3 eye = CAMERA_POSITION_WORLD;
	float d = distance(root, eye);
	// eight blades spread evenly over the tuft's ground, none like another
	float b = floor(UV2.x + 0.5);
	uvec3 dice = pcg(uvec3(id, uint(b), 9u));
	vec3 luck = chance(dice);
	vec3 more = chance(pcg(dice));
	vec2 off = (fract(vec2(0.7549, 0.5698) * b + chance(pcg(uvec3(id, 3u, 5u))).xy) - 0.5 + (luck.xy - 0.5) * 0.3) * spread;
	root += vec3(off.x, dot(slope, off) - 0.02, off.y);
	d = distance(root, eye);
	float tall = height * (0.52 + 0.62 * luck.z * (0.4 + 0.6 * more.x)) * grow;
	// What fire leaves of it are short black stubs, some a little longer.
	scorched = adrift == vec3(0.0) ? burnt_at(root.xz) : vec2(0.0);
	tall *= 1.0 - scorched.x * (0.66 + 0.24 * luck.y);
	tall *= smoothstep(0.15, 0.7, d - tall); // never fill the lens
	float round_ = more.y * 6.2832;
	vec2 face = vec2(cos(round_), sin(round_));
	vec2 bend = lean + face * (0.10 + 0.34 * more.z * more.z);

	// wind: a gust lays blades over, ripples run through it, and each blade rocks at its own steady pace.
	// The pace may not follow the gust: TIME is large, and the least change to what it is multiplied by is a jolt.
	gust = wind_at(root.xz, TIME - luck.z * 0.35);
	float sway = gust * 0.66 + sin(TIME * 2.1 - dot(root.xz, vec2(154.0, 90.0)) * 6.28318 / 1024.0 + luck.x) * (0.02 + gust * 0.10) + sin(TIME * (1.3 + luck.x) + luck.y * 6.28) * (0.03 + gust * 0.04);
	bend += vec2(0.86, 0.5) * sway * (0.55 + 0.45 * luck.y);
	vec3 trod = trodden(root, luck.z);
	bend = mix(bend, trod.xy, min(trod.z, 1.0));
	tall *= 1.0 - 0.9 * clamp(trod.z - 1.0, 0.0, 1.0); // something lies on it
	bend *= min(1.0, 1.5 / max(length(bend), 0.01));
	float droop = 1.0 / sqrt(1.0 + dot(bend, bend)); // bent, not stretched

	// a curve from the root, straight up at first, through to the point
	float t = clamp(UV.y, 0.0, 1.0);
	vec3 p1 = vec3(bend.x * 0.12, 0.62 * mix(1.0, droop, 0.4), bend.y * 0.12) * tall;
	vec3 p2 = vec3(bend.x * droop, droop, bend.y * droop) * tall;
	vec3 at = 2.0 * t * (1.0 - t) * p1 + t * t * p2;
	vec3 along = normalize(2.0 * (1.0 - t) * p1 + 2.0 * t * (p2 - p1) + vec3(0.0, 1e-4, 0.0));
	// ease into the straighter strips that stand further off, so nobody sees them change
	float far = smoothstep(12.0, 45.0, d);

	// a blade seen edge-on would vanish: turn it to the eye by as much as it lacks, more so far away
	vec3 to_eye = normalize(eye - root);
	vec3 side = normalize(vec3(-face.y, 0.0, face.x));
	vec3 right = INV_VIEW_MATRIX[0].xyz;
	right *= sign(dot(right, side) + 1e-4);
	side = normalize(mix(side, right, clamp(abs(dot(side, to_eye)) * 0.75 + far * 0.6, 0.0, 1.0)));
	float wide = spread * (0.080 + 0.030 * luck.x);
	wide = max(wide, d * 0.55 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y)); // no thinner than half a pixel
	wide *= mix(1.0 - t * t * 0.85, 1.0 - t * 0.75, far) * step(t, 0.999) * min(grow * 3.0, 1.0);
	VERTEX = root + at + side * UV.x * wide;

	vec3 flat_ = normalize(cross(side, along));
	if (dot(flat_, to_eye) < 0.0) flat_ = -flat_;
	vec3 ground = normalize(vec3(-slope.x, 1.0, -slope.y));
	round_n = normalize(mix(ground, normalize(flat_ + side * UV.x * 0.7 + ground * 0.9), 0.12 * (1.0 - far)));
	NORMAL = round_n;
	tip = t * mix(1.0, clamp(tall / 0.45, 0.45, 1.15), 1.0 - far);
	near = max(1.0 - smoothstep(20.0, 70.0, d), (1.0 - smoothstep(60.0, 170.0, d)) * smoothstep(0.2, 0.6, to_eye.y) * 0.8);
	patchy = textureLod(paint, grows_at.xz / 128.0, 0.0).r * 0.7 + textureLod(paint, grows_at.xz / 16.0, 0.0).r * 0.3;
	sunlit = under_clouds(root.xz, TIME);
	COLOR = vec4(vec3(float(hue & 255u), float(hue >> 8u & 255u), float(hue >> 16u & 255u)) / 255.0 * (0.97 + 0.06 * more.x), 1.0);
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	// A point that only grazes a blade reads what lies past its edge, so nothing may be taken as it comes.
	float up = clamp(tip, 0.0, 1.0), close = clamp(near, 0.0, 1.0), blows = clamp(gust, 0.0, 1.0);
	vec3 c = drifts(pow(clamp(COLOR.rgb, vec3(0.0), vec3(1.0)), vec3(2.2)), patchy);
	c *= 1.0 + blows * 0.20 * up; // Light runs over the tips where the wind bends them.
	ALBEDO = c * mix(mix(vec3(0.86, 0.90, 0.86), vec3(0.56, 0.70, 0.66), close), mix(vec3(1.06, 1.04, 0.98), vec3(1.14, 1.12, 0.98), close), smoothstep(0.0, 0.9, up));
	float black = clamp(scorched.x, 0.0, 1.0);
	ALBEDO = mix(ALBEDO, vec3(0.012, 0.010, 0.009), smoothstep(0.0, 0.55, black));
	// The points glow while it burns.
	EMISSION = vec3(1.0, 0.26, 0.03) * clamp(scorched.y, 0.0, 1.0) * smoothstep(0.02, 0.35, black) * up * 1.0;
	vec3 n = (VIEW_MATRIX * vec4(round_n, 0.0)).xyz;
	NORMAL = n / max(length(n), 0.0001);
	ROUGHNESS = 1.0;
	AO = (mix(1.0, 0.55 + 0.45 * up, close)) * open_to(rays);
	AO_LIGHT_AFFECT = 0.3;
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	float sunny = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit * seen : 1.0);
	// Each blade is asked about every lamp around, and most of them don't reach it.
	if (sunny > 0.0) {
		float up = clamp(tip, 0.0, 1.0);
		// The sun shines through the points of blades that stand between it and the viewer, and runs along others.
		float through = pow(clamp(dot(-LIGHT, VIEW), 0.0, 1.0), 3.0) * up * 0.45;
		vec3 half_way = LIGHT + VIEW;
		float sheen = pow(clamp(dot(NORMAL, half_way / max(length(half_way), 0.0001)), 0.0, 1.0), 24.0) * up * (0.25 + clamp(gust, 0.0, 1.0)) * clamp(near, 0.0, 1.0) * 0.5;
		DIFFUSE_LIGHT += (max(dot(NORMAL, LIGHT), 0.0) + through + sheen) * sunny * LIGHT_COLOR / PI;
	}
}
