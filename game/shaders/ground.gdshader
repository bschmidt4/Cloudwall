shader_type spatial;
#include "land.gdshaderinc"
#include "wind.gdshaderinc"
#include "burnt.gdshaderinc"
uniform sampler2DArray pictures : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
// Islands are of one region, and the pattern moves along with them.
uniform bool rides = false;
uniform int region = 0;
// Another one that lies among it in patches, if it isn't below 0, and a color that the bare ground takes on, with how much in w
uniform int patches = -1;
uniform vec4 earth = vec4(1.0, 1.0, 1.0, 0.0);
// The color of the grass there, and how thickly it grows
uniform vec4 turf = vec4(0.085, 0.165, 0.029, 1.0);
// Where fires burn there for good in red, and how close lava is in green, with how many meters the picture is wide
uniform sampler2D scorch : filter_linear, repeat_disable, hint_default_black;
uniform float scorch_span = 0.0;
// How far around the middle a volcano has burned the ground, or 0 without one
uniform float burned = 0.0;
// What shines there at night, and how much moss grows on steep rock
uniform vec3 gleam = vec3(0.0);
uniform float moss = 0.0;
// A shaft in the middle: how wide it is, and how deep
uniform vec2 shaft = vec2(0.0);
// The vertices of the land say where a road is in red, and where water is that is too far away to be drawn in green.
varying vec3 world;
varying vec3 up;
varying float sunlit;
// How much this passes for a field of grass seen from far away
varying float meadow;

// How much of the sun rays reach from here
varying float seen;

void vertex() {
	world = rides ? VERTEX : (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	up = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	sunlit = rides ? 1.0 : under_clouds(world.xz, TIME);
}

void fragment() {
	vec2 rays = rays_at(SCREEN_UV);
	seen = rays.x;
	vec3 dx = dFdx(world), dy = dFdy(world);
	float n = vnoise(world.xz * 0.35), broad = vnoise(world.xz * 0.018);
	float steep = 1.0 - up.y + (n - 0.5) * 0.09;
	float far = far_off(length(VERTEX));
	vec2 uv = land_uv(world.xz);
	vec4 some = vec4(0.0), more = vec4(0.0), marks = vec4(0.0);
	if (rides) {
		if (region < 4) some[region] = 1.0; else more[region - 4] = 1.0;
		if (patches >= 0) {
			float part = smoothstep(0.40, 0.60, vnoise(world.xz * 0.028 + 11.0) * 0.70 + vnoise(world.xz * 0.13) * 0.18 + vnoise(world.xz * 0.9) * 0.12);
			some *= 1.0 - part;
			more *= 1.0 - part;
			if (patches < 4) some[patches] += part; else more[patches - 4] += part;
		}
		marks.a = some.w;
	} else {
		some = land_at(uv, REGIONS);
		more = land_at(uv, MORE_REGIONS);
		marks = land_at(uv, MARKS);
	}
	vec3 c = rides ? island_ground(pictures, world.xz, dx.xz, dy.xz, some, more, far) : ground_of(pictures, world.xz, dx.xz, dy.xz, some, more, far);
	// Large lighter and darker patches, as if painted onto the corners
	c *= mix(0.72, 1.22, smoothstep(0.2, 0.8, broad));
	// Bare soil where it gets steep, and rock where it is steeper still
	float soil = smoothstep(0.15, 0.22, steep) * (1.0 - clamp(more.x + more.w + some.w, 0.0, 1.0));
	if (soil > 0.01)
		c = mix(c, rides ? strewn(pictures, world.xz, dx.xz, dy.xz, SOIL, 3.5, far) : laid(pictures, world.xz, dx.xz, dy.xz, SOIL, 3.5, far), soil * 0.85);
	float cliff = smoothstep(0.28, 0.36, steep);
	if (cliff > 0.01) {
		bool sideways = abs(up.x) > abs(up.z);
		vec2 p = vec2(sideways ? world.z : world.x, -world.y);
		vec2 px = vec2(sideways ? dx.z : dx.x, -dx.y), py = vec2(sideways ? dy.z : dy.x, -dy.y);
		c = mix(c, rides ? strewn(pictures, p, px, py, ISLAND_ROCK, 7.0, far * 0.4) : rock_of(pictures, p, px, py, some, more, far), cliff);
	}
	if (rides && earth.a > 0.0)
		c = mix(c, min(dot(c, vec3(0.3, 0.6, 0.1)) * 2.5, 0.62) * earth.rgb, earth.a * (1.0 - 0.8 * cliff));
	if (moss > 0.0) {
		float grown = smoothstep(0.50, 0.68, vnoise(vec2(world.x + world.z, world.y * 0.45) * 0.42) * 0.65 + vnoise(vec2(world.x - world.z, world.y * 0.8) * 1.5) * 0.35 + up.y * 0.28) * cliff * moss;
		c = mix(c, turf.rgb * (0.45 + 0.9 * vnoise(vec2(world.x - world.z, world.y) * 5.0)), grown * 0.88);
	}
	float snow = (rides ? marks.a : snow_at(world.y, n, marks.a)) * (1.0 - smoothstep(0.36, 0.5, steep));
	if (snow > 0.01)
		c = mix(c, rides ? strewn(pictures, world.xz, dx.xz, dy.xz, SNOW, 6.0, far) : laid(pictures, world.xz, dx.xz, dy.xz, SNOW, 6.0, far), smoothstep(0.35, 0.65, snow));
	float road = 0.0;
	if (!rides)
		road = smoothstep(0.38, 0.62, COLOR.r + (n - 0.5) * 0.5 * smoothstep(0.02, 0.3, COLOR.r) * (1.0 - smoothstep(0.75, 1.0, COLOR.r)));
	// Among blades of grass the ground lies in their shade, and beyond the last of them it takes over their color and the gusts that cross them.
	meadow = 0.0;
	if (blades_reach > 0.0) {
		vec4 grass = rides ? turf : land_at(uv, GRASS);
		float lawn = smoothstep(0.05, 0.75, grass.a) * (1.0 - smoothstep(0.13, 0.24, 1.0 - up.y)) * (1.0 - cliff) * (1.0 - smoothstep(0.05, 0.6, snow)) * (1.0 - road) * (rides ? 1.0 : 1.0 - COLOR.g);
		if (lawn > 0.01) {
			float away = length(VERTEX), down = smoothstep(0.2, 0.7, (INV_VIEW_MATRIX * vec4(VIEW, 0.0)).y);
			float among = 1.0 - smoothstep(5.0, mix(55.0, 130.0, down), away);
			float fine = texture(paint, world.xz / 2.0).r;
			float tuft = texture(paint, world.xz * 0.5 + (fine - 0.5) * 0.7).r * 0.5 + texture(paint, world.zx * 1.7 + fine).r * 0.5;
			float patchy = texture(paint, world.xz / 128.0).r * 0.7 + texture(paint, world.xz / 16.0).r * 0.3;
			vec3 blades = drifts(grass.rgb, patchy) * (1.0 + wind_at(world.xz, TIME) * 0.12);
			vec3 shade = blades * mix(vec3(0.24, 0.30, 0.24), vec3(0.58, 0.64, 0.50), smoothstep(0.30, 0.66, tuft));
			// Its own picture still shows a little, so that it isn't all one color.
			float own = clamp(dot(c, vec3(0.3, 0.6, 0.1)) / max(dot(grass.rgb, vec3(0.3, 0.6, 0.1)), 0.01), 0.5, 1.6);
			c = mix(c, mix(blades * mix(1.0, own, 0.35), shade, among), lawn * 0.92);
			meadow = lawn * (1.0 - among);
		}
	}
	// It is dark inside of rocks.
	if (rides)
		c *= COLOR.r;
	if (!rides) {
		// Old roads, trodden into whatever is there
		if (road > 0.01)
			c = mix(c, laid(pictures, world.xz, dx.xz, dy.xz, ROAD, 4.0, far * 0.5), road);
		c = mix(c, vec3(0.03, 0.16, 0.24), COLOR.g);
		// Black where grass burned, with ash in it, and embers as long as it does
		vec2 scorched = burnt_at(world.xz);
		if (scorched.x > 0.001) {
			float black = scorched.x * (1.0 - cliff) * (1.0 - road * 0.7), crumbs = vnoise(world.xz * 9.0) * 0.6 + vnoise(world.xz * 23.0) * 0.4;
			c = mix(c, mix(vec3(0.010, 0.009, 0.008), vec3(0.030, 0.028, 0.027), smoothstep(0.45, 0.8, crumbs)), black * 0.94);
			meadow *= 1.0 - black;
			EMISSION += vec3(1.0, 0.24, 0.03) * scorched.y * black * smoothstep(0.80, 1.02, vnoise(world.xz * 9.0) * 0.8 + vnoise(world.xz * 2.1 + TIME * 0.25) * 0.4) * 0.8;
		}
		// Lava between the rocks where the ground is hot
		if (marks.g > 0.05) {
			float seam = vnoise(world.xz * 0.021 + 3.0) + (n - 0.5) * 0.12, ashen = smoothstep(0.55, 1.0, marks.g);
			float hot = smoothstep(0.70, 0.76, seam) * ashen * (1.0 - road) * (1.0 - cliff);
			// What lies beside it is lit by it.
			float beside = smoothstep(0.54, 0.73, seam) * ashen;
			EMISSION += c * vec3(1.0, 0.34, 0.08) * beside * (1.0 - hot) * 2.4;
			if (hot > 0.01) {
				vec3 lava = laid(pictures, world.xz + TIME * vec2(0.05, 0.03), dx.xz, dy.xz, LAVA, 7.0, 0.0);
				c = mix(c, lava, hot);
				EMISSION += lava * lava * hot * (1.3 + 0.4 * sin(TIME * 0.8 + world.x * 0.1 + world.z * 0.13));
			}
		}
	}
	if (rides && scorch_span > 0.0) {
		vec2 hot = texture(scorch, world.xz / scorch_span + 0.5).rg;
		float black = smoothstep(0.15, 0.6, max(hot.r, hot.g * 0.8) + (n - 0.5) * 0.35);
		c = mix(c, vec3(0.022, 0.02, 0.019) * (0.6 + 0.8 * vnoise(world.xz * 9.0)), black * 0.92);
		meadow *= 1.0 - black;
		EMISSION += vec3(1.0, 0.24, 0.03) * max(hot.r, hot.g * 0.7) * black * smoothstep(0.78, 1.02, vnoise(world.xz * 9.0) * 0.8 + vnoise(world.xz * 2.1 + TIME * 0.25) * 0.4) * 0.9;
	}
	// How far down in a shaft it is, from 0 to 1. Each layer of rock has a color of its own.
	float down = shaft.y > 0.0 && length(world.xz) < shaft.x * 1.15 ? clamp((-world.y - 2.0) / shaft.y, 0.0, 1.0) : 0.0;
	if (down > 0.0) {
		float wavy = world.y + 1.6 * vnoise(world.xz * 0.12), layer = floor(wavy * 0.42);
		float band = 0.72 + 0.6 * hash21(vec2(layer, 3.0));
		vec3 deep = mix(mix(vec3(1.15, 0.92, 0.72), vec3(0.62, 0.95, 0.72), smoothstep(0.25, 0.42, down)), vec3(0.62, 0.58, 1.05), smoothstep(0.6, 0.78, down));
		vec3 stone = vec3(dot(c, vec3(0.3, 0.6, 0.1))) * deep * mix(1.0, band, max(cliff, 0.35));
		c = mix(c, stone * mix(1.5, 0.55, down), smoothstep(0.0, 0.12, down));
		meadow *= 1.0 - smoothstep(0.0, 0.1, down);
	}
	if (gleam.r + gleam.g + gleam.b > 0.0) {
		// Threads in the ground, and small lights between them
		float dark = max(shaft.y > 0.0 ? 0.0 : 1.0 - smoothstep(0.5, 0.95, cloud_shade), smoothstep(0.35, 0.85, down));
		if (dark > 0.01) {
			vec2 p = up.y > 0.6 ? world.xz : vec2(world.x + world.z, world.y);
			float thread = 1.0 - smoothstep(0.0, 0.05, abs(vnoise(p * 0.55) + vnoise(p * 1.9) * 0.25 - 0.62));
			vec2 cell = floor(p * 1.6);
			vec2 off = fract(p * 1.6) - 0.25 - 0.5 * vec2(hash21(cell), hash21(cell + 7.0));
			float spot = step(0.62, hash21(cell + 3.0)) * (1.0 - smoothstep(0.03, 0.13, length(off)));
			EMISSION += gleam * dark * (thread * 0.35 * smoothstep(0.35, 0.7, vnoise(p * 0.11 + 40.0)) + spot * 0.9) * (0.75 + 0.25 * sin(TIME * 0.8 + p.x * 0.4 + p.y * 0.3)) * COLOR.r;
		}
	}
	if (burned > 0.0) {
		// Black at the top, with tongues that reach down, and it glows close to the crater
		float away = length(world.xz) / burned, turn = atan(world.z, world.x);
		float ash = 1.0 - smoothstep(0.42, 0.72, away + (vnoise(vec2(turn * 5.0 + 20.0, away * 2.0)) - 0.5) * 0.5 + (n - 0.5) * 0.12);
		c = mix(c, vec3(dot(c, vec3(0.3, 0.6, 0.1))) * vec3(0.30, 0.27, 0.27) + vec3(0.008, 0.006, 0.006), ash * 0.93);
		meadow *= 1.0 - ash;
		float near = 1.0 - smoothstep(0.10, 0.27, away);
		EMISSION += vec3(1.0, 0.22, 0.03) * near * smoothstep(0.62, 0.8, vnoise(world.xz * 0.9) * 0.6 + vnoise(world.xz * 2.7 + TIME * 0.1) * 0.4) * 1.6;
	}
	ALBEDO = c;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	float falls = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit * seen : 1.0);
	// Most lamps around don't reach it.
	if (falls > 0.0) {
		// Light comes through the blades toward whoever faces the sun.
		float through = pow(clamp(dot(-LIGHT, VIEW), 0.0, 1.0), 3.0) * clamp(meadow, 0.0, 1.0) * 0.25;
		DIFFUSE_LIGHT += (max(dot(NORMAL, LIGHT), 0.0) + through) * falls * LIGHT_COLOR / PI;
	}
}
