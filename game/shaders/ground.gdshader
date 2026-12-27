shader_type spatial;
#include "land.gdshaderinc"
// For islands, so that the pattern moves along with them. Their vertices say what color they have, and how much of the meadow's green to use.
// Those of the land say where a road is in red, and where water is that is too far away to be drawn in green.
uniform bool rides = false;
varying vec3 world;
varying vec3 up;
varying float sunlit;

void vertex() {
	world = rides ? VERTEX : (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	up = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	float n = fbm(world.xz * 0.35);
	float steep = 1.0 - up.y + (n - 0.5) * 0.12;
	vec3 c;
	sunlit = 1.0;
	if (rides) {
		vec3 rock = mix(vec3(0.115, 0.095, 0.085), vec3(0.24, 0.20, 0.165), fbm(vec2(world.x + world.z, world.y * 2.5) * 0.4));
		vec3 soil = mix(vec3(0.105, 0.062, 0.032), vec3(0.18, 0.115, 0.062), n);
		vec3 base = mix(COLOR.rgb * (0.85 + n * 0.3), meadow(world.xz), COLOR.a);
		// Red ground, as in the canyon, has rock to match.
		rock = mix(rock, COLOR.rgb * (0.55 + n * 0.5), smoothstep(1.4, 1.9, COLOR.r / max(COLOR.g, 0.01)));
		soil = mix(base * 0.8, soil, COLOR.a);
		c = mix(base, soil, smoothstep(0.16, 0.24, steep)) * 0.9;
		c = mix(c, rock, smoothstep(0.34, 0.46, steep));
	} else {
		vec2 uv = land_uv(world.xz);
		vec4 floor_color = land_at(uv, FLOOR), marks = land_at(uv, MARKS);
		// Finer the closer one looks, or it would be a blur in front of one's feet.
		float far = length(CAMERA_POSITION_WORLD - world), grain = 0.0;
		if (far < 90.0)
			grain = ((vnoise(world.xz * 2.7) - 0.5) * 0.6 + (vnoise(world.xz * 8.3 + 2.0) - 0.5) * 0.4 * smoothstep(40.0, 10.0, far)) * smoothstep(90.0, 25.0, far);
		vec3 bare = floor_color.rgb * (0.68 + n * 0.64) * (1.0 + grain * 0.9);
		// Ripples in sand
		bare *= 1.0 + marks.r * 0.10 * sin(dot(world.xz, vec2(1.3, 2.1)) + vnoise(world.xz * 0.21) * 7.0);
		// Puddles of mud shine a little.
		float mud = marks.b * smoothstep(0.56, 0.68, vnoise(world.xz * 0.16 + 9.0));
		float cover = floor_color.a * mix(smoothstep(0.30, 0.55, vnoise(world.xz * 0.27) * 0.6 + n * 0.4), 1.0, smoothstep(0.75, 1.0, floor_color.a)) * (1.0 - mud);
		vec3 base = mix(bare, grass_at(world.xz, uv) * (1.0 + grain * 0.55), cover);
		base = mix(base, floor_color.rgb * 0.55, mud * 0.8);
		// Where it gets steep, the grass ends.
		c = mix(base, bare * 0.85, smoothstep(0.16, 0.24, steep)) * 0.9;
		float cliff = smoothstep(0.32, 0.44, steep);
		if (cliff > 0.0) {
			vec4 stone = land_at(uv, ROCK);
			float around = abs(up.x) > abs(up.z) ? world.z : world.x;
			float brush = fbm(vec2(around * 0.45, world.y * 0.9)), layers = vnoise(vec2(world.y * 0.55 + vnoise(world.xz * 0.03) * 5.0, 3.7));
			vec3 rock = stone.rgb * mix(0.55, 1.35, brush);
			rock *= mix(1.0, mix(0.55, 1.5, smoothstep(0.3, 0.7, layers)), marks.r);
			// Furrows run down it, broad ones and narrow ones.
			float furrows = vnoise(vec2(around * 0.16 + 5.0, world.y * 0.018)) * 0.6 + vnoise(vec2(around * 0.62, world.y * 0.035 + 11.0)) * 0.4;
			rock *= mix(0.66, 1.16, smoothstep(0.28, 0.66, furrows)) * (1.0 + grain * 0.5);
			c = mix(c, rock, cliff);
		}
		float snow = snow_at(world.y, n, marks.a) * (1.0 - smoothstep(0.36, 0.52, steep));
		c = mix(c, vec3(0.74, 0.80, 0.88), snow);
		// Old roads, trodden into whatever is there
		float edge = (vnoise(world.xz * 1.1) - 0.5) * 0.5 + (vnoise(world.xz * 3.3) - 0.5) * 0.22;
		float road = smoothstep(0.38, 0.62, COLOR.r + edge * smoothstep(0.02, 0.3, COLOR.r) * (1.0 - smoothstep(0.75, 1.0, COLOR.r)));
		vec3 trodden = mix(vec3(0.27, 0.185, 0.11), floor_color.rgb * 1.5 + 0.03, 0.2) * (0.78 + 0.3 * n + 0.14 * vnoise(world.xz * 5.0)) * (1.0 + grain * 0.4);
		c = mix(c, trodden, road);
		c = mix(c, vec3(0.045, 0.13, 0.18), COLOR.g);
		// Glowing cracks where the ground is hot
		if (marks.g > 0.05) {
			float vein = abs(vnoise(world.xz * 0.19 + n * 0.7) - 0.5), hot = smoothstep(0.52, 0.72, vnoise(world.xz * 0.017 + 3.0)) * smoothstep(0.55, 1.0, marks.g) * (1.0 - road);
			float glow = smoothstep(0.018, 0.003, vein) * hot;
			c = mix(c, vec3(0.02, 0.016, 0.016), smoothstep(0.075, 0.015, vein) * hot * 0.8);
			EMISSION = vec3(1.0, 0.24, 0.035) * glow * (1.5 + 0.5 * sin(TIME * 0.8 + world.x * 0.1 + world.z * 0.13));
		}
		sunlit = under_clouds(world.xz, TIME);
	}
	ALBEDO = c;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += cel(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit : 1.0) * LIGHT_COLOR / PI;
}
