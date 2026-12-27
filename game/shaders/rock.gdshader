shader_type spatial;
// Cliffs, cave walls and the undersides of islands, with whatever grows above it on their tops, and snow high up.
#include "land.gdshaderinc"
uniform sampler2DArray pictures : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
#define RELIEF_PICTURE(uv, layer, dx, dy) textureGrad(pictures, vec3(uv, layer), dx, dy)
#include "relief.gdshaderinc"
uniform float moss = 1.0;
// 0 where no snow can get in, such as in caves.
uniform float open = 1.0;
// For islands, so that the pattern moves along with them.
uniform bool rides = false;
uniform int region = 0;
varying vec3 world;
varying vec3 up;
varying float sunlit;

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
	float far = far_off(length(VERTEX));
	vec4 some = vec4(0.0), more = vec4(0.0);
	float snowy = 0.0;
	if (rides) {
		if (region < 4) some[region] = 1.0; else more[region - 4] = 1.0;
	} else {
		vec2 uv = land_uv(world.xz);
		some = land_at(uv, REGIONS);
		more = land_at(uv, MORE_REGIONS);
		snowy = land_at(uv, MARKS).a;
	}
	vec3 c;
	if (open < 0.5 && abs(up.y) > 0.8)
		c = laid(pictures, world.xz, dx.xz, dy.xz, GREY_ROCK, 5.0, far) * 0.8;
	else {
		bool sideways = abs(up.x) > abs(up.z);
		vec2 p = vec2(sideways ? world.z : world.x, -world.y);
		vec2 px = vec2(sideways ? dx.z : dx.x, -dx.y), py = vec2(sideways ? dy.z : dy.x, -dy.y);
		// Tall walls carry larger pictures than what is close enough to touch.
		float layer = rides ? ISLAND_ROCK : open < 0.5 ? GREY_ROCK : more.x > 0.5 ? RED_ROCK : more.w > 0.5 ? BASALT : GREY_ROCK;
		float meters = rides ? 9.0 : open < 0.5 ? 5.0 : (layer == RED_ROCK ? 13.0 : layer == BASALT ? 9.0 : 8.0) / 0.45;
		vec3 normal = NORMAL;
		vec3 there = relief(p / meters, layer, px / meters, py / meters, VERTEX, dFdx(VERTEX), dFdy(VERTEX), layer == RED_ROCK ? 0.0 : meters * 0.015, meters * 3.5, 1.7, normal);
		NORMAL = normal;
		p = there.xy * meters;
		if (rides) c = laid(pictures, p, px, py, ISLAND_ROCK, 9.0, far);
		else if (open < 0.5) c = laid(pictures, p, px, py, GREY_ROCK, 5.0, far);
		else c = rock_of(pictures, p * 0.45, px * 0.45, py * 0.45, some, more, far);
		c *= mix(1.0, 0.7, there.z);
	}
	float n = vnoise(world.xz * 0.5), top = smoothstep(0.55, 0.75, up.y + (n - 0.5) * 0.3) * open;
	if (top * moss > 0.01)
		c = mix(c, ground_of(pictures, world.xz, dx.xz, dy.xz, some, more, far), top * moss);
	float snow = top * snow_at(world.y, n, snowy);
	if (snow > 0.01)
		c = mix(c, laid(pictures, world.xz, dx.xz, dy.xz, SNOW, 6.0, far), snow);
	// Large lighter and darker patches
	c *= mix(0.74, 1.2, vnoise(vec2((world.x + world.z) * 0.03, world.y * 0.045)));
	ALBEDO = c;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	AO = open_to(rays);
	EMISSION += ALBEDO * back_from(SCREEN_UV);
}

void light() {
	DIFFUSE_LIGHT += soft(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit * seen : 1.0) * LIGHT_COLOR / PI;
}
