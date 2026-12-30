shader_type spatial;
render_mode cull_disabled, shadows_disabled;
// Two layers of painted lines that follow the current, foam along the shore, and the sky on it from a low angle.
#include "land.gdshaderinc"
#include "ripples.gdshaderinc"
global uniform vec3 sky_shine;
uniform sampler2D picture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float falling = 0.0;
// On an island, which carries its rivers along, and whether it is lava
uniform bool rides = false;
uniform bool molten = false;
varying vec3 world;
varying float mud;
// Measured from the middle of the island, if it is on one
varying vec3 lies_at;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	lies_at = rides ? VERTEX : world;
	mud = rides ? 0.0 : land_at(land_uv(world.xz), MARKS).b;
	float stirs = rides || falling > 0.5 ? 0.0 : rippled(world.xz);
	if (stirs > 0.0) {
		// Waves shorter than two corners apart only show in the light.
		float lift = ripple(world.xz).x * 0.4 + (ripple(world.xz + vec2(0.25, 0.0)).x + ripple(world.xz - vec2(0.25, 0.0)).x + ripple(world.xz + vec2(0.0, 0.25)).x + ripple(world.xz - vec2(0.0, 0.25)).x) * 0.15;
		// Not through the floor of a boat
		float hull = ripple(world.xz).w;
		VERTEX.y += mix(lift, -0.3, hull) * stirs;
	}
}

// The picture carried along for a while, and then again from the start, twice at different times so that nobody sees it.
vec3 carried(vec2 p, vec2 flow, float size) {
	float a = fract(TIME * 0.25), b = fract(TIME * 0.25 + 0.5);
	return mix(texture(picture, (p - flow * a * 4.0) / size).rgb, texture(picture, (p - flow * b * 4.0) / size + 0.37).rgb, abs(a * 2.0 - 1.0));
}

void fragment() {
	vec2 flow = (COLOR.rg - 0.5) * 8.0;
	float depth = COLOR.b, far = smoothstep(20.0, 220.0, length(VERTEX));
	vec2 waves = vec2(TIME * 0.18, TIME * 0.11);
	// Whatever moves in it: which way the surface leans, and foam
	vec2 leans = vec2(0.0);
	float foam = 0.0, stirs = rides || falling > 0.5 ? 0.0 : rippled(world.xz);
	if (stirs > 0.0) {
		const float e = 0.125;
		leans = vec2(ripple(world.xz + vec2(e, 0.0)).x - ripple(world.xz - vec2(e, 0.0)).x, ripple(world.xz + vec2(0.0, e)).x - ripple(world.xz - vec2(0.0, e)).x) / (2.0 * e) * stirs;
		leans /= 1.0 + length(leans) * 0.6;
		vec4 here = ripple(world.xz);
		if (here.w > 0.5) discard;
		foam = here.z * 0.8 * (1.0 - here.w) * stirs;
		NORMAL = normalize((VIEW_MATRIX * vec4(normalize(vec3(-leans.x, 1.0, -leans.y)), 0.0)).xyz);
	}
	// The painted lines are seen through the waves.
	vec2 lies = lies_at.xz + leans * 1.5;
	vec3 near = carried(lies + waves, flow, 5.0), wide = carried(lies.yx - waves * 1.7, flow.yx, 17.0);
	vec3 lines = mix(near * 0.6 + wide * 0.4, wide, far);
	vec3 c = lines * mix(vec3(1.0, 1.05, 1.0), vec3(0.42, 0.52, 0.72), depth);
	c = mix(c, vec3(lines.g) * mix(vec3(0.42, 0.44, 0.20), vec3(0.17, 0.20, 0.11), depth), mud);
	float low = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	c = mix(c, sky_shine * (0.55 + lines.g * 0.35), low * 0.65);
	// Crests catch the sky, and the far side of each is darker.
	float leaning = dot(leans, normalize(vec2(0.6, 0.8)));
	c *= 1.0 + clamp(leaning * 1.9, -0.5, 0.5);
	c = mix(c, sky_shine, smoothstep(0.06, 0.45, leaning) * 0.6);
	// Foam breaks up along the painted lines as it thins out.
	float froth = smoothstep(0.72 - foam * 0.75, 0.86 - foam * 0.62, near.g * 0.55 + wide.g * 0.35 + foam * 0.2) * smoothstep(0.02, 0.2, foam);
	c = mix(c, vec3(0.90, 0.97, 0.99), froth * 0.85 * (1.0 - mud * 0.6));
	// Foam comes and goes along the shore.
	float shore = smoothstep(0.075, 0.02, depth - 0.03 * sin(TIME * 0.9 + vnoise(lies_at.xz * 0.3) * 9.0)) * smoothstep(0.3, 0.55, near.r + near.g * 0.6);
	c = mix(c, vec3(0.88, 0.96, 0.98), shore * 0.85 * (1.0 - mud * 0.85));
	if (falling > 0.5) {
		float s = texture(picture, vec2((lies_at.x + lies_at.z) * 0.07, -lies_at.y * 0.02 - TIME * 0.45)).g * 0.6 + texture(picture, vec2((lies_at.x - lies_at.z) * 0.16, -lies_at.y * 0.035 - TIME * 0.7)).g * 0.4;
		c = mix(vec3(0.20, 0.50, 0.66), vec3(0.95, 0.99, 1.0), smoothstep(0.28, 0.62, s));
		depth = 0.5;
	}
	// What stands around it is mirrored, broken up by the lines.
	if (rays_on > 0.5 && falling < 0.5) {
		vec4 shows = textureLod(ray_mirror, SCREEN_UV + leans * vec2(0.05, 0.09) + (lines.rg - 0.45) * vec2(0.03, 0.06) / (1.0 + length(VERTEX) * 0.03), 0.0);
		float much = clamp(shows.a, 0.0, 1.0) * mix(0.22, 0.75, low) * (1.0 - shore) * (1.0 - mud * 0.5);
		c *= 1.0 - much;
		EMISSION = shows.rgb * much;
	}
	ALBEDO = c;
	ALPHA = falling > 0.5 ? 0.95 * COLOR.a : max(mix(mix(0.6, 0.8, mud), 0.94, clamp(depth * 2.0, 0.0, 1.0)), max(shore * 0.9, low * 0.9));
	if (falling < 0.5 && !molten && CAMERA_POSITION_WORLD.y < world.y) {
		// From below: the sky shines through right above, and further away the surface mirrors the dark water.
		float open = smoothstep(0.35, 0.85, clamp(abs(dot(NORMAL, VIEW)), 0.0, 1.0));
		ALBEDO = mix(vec3(0.10, 0.30, 0.38), sky_shine * (0.7 + lines.g * 0.7), 0.25 + 0.6 * open) * (0.75 + 0.6 * smoothstep(0.35, 0.75, near.g));
		ALPHA = mix(0.92, 0.45, open);
	}
	if (molten) {
		vec3 lava = falling > 0.5 ? texture(picture, vec2((lies_at.x + lies_at.z) * 0.13, -lies_at.y * 0.05 - TIME * 0.22)).rgb : carried(lies_at.xz, flow * 0.4, 6.0);
		// A crust forms along its banks.
		ALBEDO = lava * mix(0.35, 1.0, smoothstep(0.02, 0.12, depth));
		EMISSION = lava * lava * mix(0.4, 2.2, smoothstep(0.02, 0.14, depth)) * (1.0 + 0.2 * sin(TIME * 0.8 + lies_at.x * 0.1));
		ALPHA = falling > 0.5 ? COLOR.a : 1.0;
	}
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float d = dot(NORMAL, LIGHT);
	DIFFUSE_LIGHT += soft(abs(d)) * ATTENUATION * LIGHT_COLOR / PI;
}
