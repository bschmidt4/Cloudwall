// What the ground of each region looks like. LandColors paints one picture of the whole land that says which region is where.
#include "common.gdshaderinc"

global uniform sampler2DArray land_look;
global uniform float land_span;
// How clearly the shadows of clouds show on the ground.
global uniform float cloud_shade;

// What the picture of the land says, layer by layer. The last two are how much of each of the eight regions there is.
const float GRASS = 0.0, ROCK = 1.0, MARKS = 2.0, REGIONS = 3.0, MORE_REGIONS = 4.0;
// Pictures of ground after those of the eight regions. See art/bake.json.
const float SNOW = 8.0, ROAD = 9.0, SOIL = 10.0, LAVA = 11.0, GREY_ROCK = 12.0, RED_ROCK = 13.0, BASALT = 14.0, ISLAND_ROCK = 15.0;
const vec3 MEADOW_GRASS = vec3(0.085, 0.165, 0.029);

// Where in the picture a place is. Shifted a little here and there, so that borders wander.
vec2 land_uv(vec2 xz) {
	vec2 wander = vec2(vnoise(xz * 0.021), vnoise(xz * 0.021 + 31.7)) - 0.5;
	return (xz + wander * 34.0) / max(land_span, 1.0) + 0.5;
}

vec4 land_at(vec2 uv, float what) {
	return textureLod(land_look, vec3(clamp(uv, 0.001, 0.999), what), 0.0);
}

// How the color of what grows there differs from that in a meadow
vec3 region_tint(vec2 uv, float how) {
	return mix(vec3(1.0), clamp(land_at(uv, GRASS).rgb / MEADOW_GRASS, 0.3, 2.4), how);
}

float snow_at(float height, float n, float snowy) {
	return smoothstep(66.0, 84.0, height + (n - 0.5) * 22.0) * snowy;
}

// Shadows of clouds that drift across the land
float under_clouds(vec2 xz, float time) {
	vec2 p = xz * 0.0032 + vec2(time * 0.011, time * 0.005);
	float d = vnoise(p) * 0.62 + vnoise(p * 2.7 + 5.3) * 0.38;
	return 1.0 - smoothstep(0.50, 0.66, d) * 0.55 * cloud_shade;
}

// One picture, and further away the same one much larger, so that it isn't seen to repeat.
vec3 laid(sampler2DArray pictures, vec2 p, vec2 dx, vec2 dy, float layer, float meters, float far) {
	vec3 c = vec3(0.0);
	if (far < 0.99)
		c += textureGrad(pictures, vec3(p / meters, layer), dx / meters, dy / meters).rgb * (1.0 - far);
	if (far > 0.01) {
		float wide = meters * 5.3;
		// And once more, turned and larger still, as from high up even that would be seen to repeat.
		const mat2 aslant = mat2(vec2(0.83, 0.56), vec2(-0.56, 0.83));
		c += textureGrad(pictures, vec3((p.yx + 3.7) / wide, layer), dx.yx / wide, dy.yx / wide).rgb * far * 0.5;
		wide *= 1.63;
		c += textureGrad(pictures, vec3(aslant * p / wide, layer), aslant * dx / wide, aslant * dy / wide).rgb * far * 0.5;
	}
	return c;
}

// How much the ground shows of its larger picture
float far_off(float away) {
	return smoothstep(18.0, 130.0, away) * 0.75;
}

vec3 ground_of(sampler2DArray pictures, vec2 p, vec2 dx, vec2 dy, vec4 some, vec4 more, float far) {
	vec3 c = vec3(0.0);
	float all = 0.0;
	// In half of all places the picture lies turned and in another size, with narrow borders between.
	float other = smoothstep(0.46, 0.54, vnoise(p * 0.19 + 7.0));
	const mat2 turn = mat2(vec2(0.62, 0.78), vec2(-0.78, 0.62));
	for (int i = 0; i < 8; i++) {
		float much = i < 4 ? some[i] : more[i - 4];
		if (much < 0.04) continue;
		much *= much;
		// The mud of the swamp is painted darker than anything else.
		vec3 bright = vec3(i == 5 ? 1.7 : i == 7 ? 1.35 : 1.0) * much;
		if (other < 0.99)
			c += laid(pictures, p, dx, dy, float(i), 4.5, far) * bright * (1.0 - other);
		if (other > 0.01)
			c += laid(pictures, turn * p + 1.7, turn * dx, turn * dy, float(i), 5.6, far) * bright * other;
		all += much;
	}
	return all > 0.0 ? c / all : laid(pictures, p, dx, dy, 0.0, 4.5, far);
}

// The same for islands, which are seen from the air as a whole. Each spot shows another piece of the picture, turned another way, so that
// nothing of it is ever seen twice in the same place. That is how Heitz and Neyret do it: three pieces around each place, blended into each other.
vec3 piece_of(sampler2DArray pictures, vec2 p, vec2 dx, vec2 dy, float layer, float meters, vec2 corner) {
	vec3 roll = fract(sin(vec3(dot(corner, vec2(127.1, 311.7)), dot(corner, vec2(269.5, 183.3)), dot(corner, vec2(419.2, 371.9)))) * 43758.5453);
	float s = sin(roll.z * TAU), c = cos(roll.z * TAU);
	mat2 turn = mat2(vec2(c, s), vec2(-s, c)) / meters;
	return textureGrad(pictures, vec3(turn * p + roll.xy, layer), turn * dx, turn * dy).rgb;
}

vec3 strewn(sampler2DArray pictures, vec2 p, vec2 dx, vec2 dy, float layer, float meters, float far) {
	// Triangles a little smaller than the picture
	vec2 q = p / (meters * 0.8), slant = vec2(q.x - q.y * 0.57735027, q.y * 1.15470054), cell = floor(slant), part = slant - cell;
	bool upper = part.x + part.y > 1.0;
	vec3 share = upper ? vec3(part.x + part.y - 1.0, 1.0 - part.y, 1.0 - part.x) : vec3(1.0 - part.x - part.y, part.x, part.y);
	// Which are (1,1), (1,0) and (0,1) or (0,0), (1,0) and (0,1)
	share = pow(share, vec3(5.0));
	share /= share.x + share.y + share.z;
	vec3 c = piece_of(pictures, p, dx, dy, layer, meters, cell + (upper ? vec2(1.0) : vec2(0.0))) * share.x
		+ piece_of(pictures, p, dx, dy, layer, meters, cell + vec2(1.0, 0.0)) * share.y
		+ piece_of(pictures, p, dx, dy, layer, meters, cell + vec2(0.0, 1.0)) * share.z;
	// From high up its larger spots would form a grid, so there only its color is left.
	return mix(c, textureLod(pictures, vec3(0.5, 0.5, layer), 20.0).rgb, far);
}

vec3 island_ground(sampler2DArray pictures, vec2 p, vec2 dx, vec2 dy, vec4 some, vec4 more, float far) {
	vec3 c = vec3(0.0);
	float all = 0.0;
	for (int i = 0; i < 8; i++) {
		float much = i < 4 ? some[i] : more[i - 4];
		if (much < 0.04) continue;
		much *= much;
		c += strewn(pictures, p, dx, dy, float(i), 4.5, far) * (i == 5 ? 1.7 : i == 7 ? 1.35 : 1.0) * much;
		all += much;
	}
	return all > 0.0 ? c / all : strewn(pictures, p, dx, dy, 0.0, 4.5, far);
}

vec3 rock_of(sampler2DArray pictures, vec2 p, vec2 dx, vec2 dy, vec4 some, vec4 more, float far) {
	float red = smoothstep(0.35, 0.65, more.x), black = smoothstep(0.35, 0.65, more.w);
	vec3 c = vec3(0.0);
	if (red + black < 0.99)
		c += laid(pictures, p, dx, dy, GREY_ROCK, 8.0, far) * (1.0 - red - black) * mix(vec3(1.0), vec3(0.95, 1.02, 1.2), some.w);
	if (red > 0.01)
		c += laid(pictures, p, dx, dy, RED_ROCK, 13.0, far * 0.4) * red;
	if (black > 0.01)
		c += laid(pictures, p, dx, dy, BASALT, 9.0, far) * black;
	// Weathered in large blotches, or its blocks would look like masonry.
	float blotch = dot(laid(pictures, p.yx * 0.23 + 1.3, dx.yx * 0.23, dy.yx * 0.23, GREY_ROCK, 8.0, 0.0), vec3(0.34));
	float washed = smoothstep(0.35, 0.65, vnoise(p * vec2(0.09, 0.03) + 5.0)) * (1.0 - red) * 0.55;
	c = mix(c, dot(c, vec3(0.34)) * 0.35 + textureGrad(pictures, vec3(0.5, 0.5, black > 0.5 ? BASALT : GREY_ROCK), vec2(0.4, 0.0), vec2(0.0, 0.4)).rgb * 0.75, washed);
	return c * mix(1.0, clamp(blotch / 0.16, 0.45, 1.7), 0.55);
}
