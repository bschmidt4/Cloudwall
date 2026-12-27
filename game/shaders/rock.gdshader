shader_type spatial;
// Cliffs, boulders and island undersides, with a mossy top where things grow, and snow high up.
#include "land.gdshaderinc"
uniform float moss = 1.0;
// 0 where no snow can get in, such as in caves.
uniform float open = 1.0;
// For islands, so that the pattern moves along with them.
uniform bool rides = false;
varying vec3 world;
varying vec3 up;
varying vec3 stone;
varying flat vec3 green;
varying vec3 kind;
varying float sunlit;

void vertex() {
	world = rides ? VERTEX : (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	up = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	if (rides) {
		stone = vec3(0.215, 0.175, 0.14);
		kind = vec3(1.0, 0.0, 0.0);
		sunlit = 1.0;
	} else {
		vec2 uv = land_uv(world.xz);
		stone = land_at(uv, ROCK).rgb;
		vec4 marks = land_at(uv, MARKS);
		// How much grows on it, how much snow lies there, and how clearly its layers show
		kind = vec3(land_at(uv, GRASS).a, marks.a, marks.r);
		green = grass_at(world.xz, uv);
		sunlit = under_clouds(world.xz, TIME);
	}
}

void fragment() {
	float around = (abs(up.x) > abs(up.z)) ? world.z : world.x;
	float layers = vnoise(vec2(around * 0.05, world.y * 0.45 + vnoise(vec2(around, world.y) * 0.12) * 3.0));
	float brush = fbm(vec2(around * 0.5, world.y * 0.22));
	vec3 c = stone * mix(vec3(0.60, 0.60, 0.68), vec3(1.30, 1.27, 1.22), smoothstep(0.2, 0.8, layers * 0.6 + brush * 0.4));
	c *= mix(1.0, mix(0.7, 1.3, smoothstep(0.35, 0.65, layers)), kind.z);
	c = mix(c, stone * 1.75, smoothstep(0.62, 0.7, brush) * 0.5);
	float top = smoothstep(0.55, 0.78, up.y + (brush - 0.5) * 0.4);
	c = mix(c, rides ? meadow(world.xz) : green, top * moss * kind.x);
	ALBEDO = mix(c, vec3(0.74, 0.80, 0.88), top * open * snow_at(world.y, brush, kind.y));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0) * 0.25;
	DIFFUSE_LIGHT += (cel(dot(NORMAL, LIGHT)) + rim * step(0.0, dot(NORMAL, LIGHT))) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit : 1.0) * LIGHT_COLOR / PI;
}
