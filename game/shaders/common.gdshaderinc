// Shared by all looks: noise, and light.

float hash21(vec2 p) {
	// The factors are small, so that kilometers away from the middle there are still digits left behind the point.
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash21(i), hash21(i + vec2(1, 0)), f.x),
			mix(hash21(i + vec2(0, 1)), hash21(i + vec2(1, 1)), f.x), f.y);
}

float fbm(vec2 p) {
	return vnoise(p) * 0.5 + vnoise(p * 2.03 + 7.1) * 0.25 + vnoise(p * 4.1 + 3.7) * 0.15 + vnoise(p * 8.2) * 0.1;
}

// Light as it falls on models with few corners: even from the front, and fading a little way around the edge.
float soft(float d) {
	return clamp((d + 0.25) / 1.25, 0.0, 1.0);
}

// What real rays found out about each point of the picture, where the card can follow them. See Rays.cs.
// How much of the sun is seen from there, and how much of the sky
global uniform sampler2D ray_sun : repeat_disable, filter_nearest;
// The light that comes back from what lies around
global uniform sampler2D ray_light : repeat_disable, filter_nearest;
// What water shows there, and whether it shows anything but sky
global uniform sampler2D ray_mirror : repeat_disable, filter_linear;
global uniform float rays_on;

vec2 rays_at(vec2 screen) {
	return rays_on > 0.5 ? textureLod(ray_sun, screen, 0.0).rg : vec2(1.0);
}

// Light from the sky that is left in a place this open
float open_to(vec2 rays) {
	return mix(0.58, 1.0, rays.y);
}

vec3 back_from(vec2 screen) {
	return rays_on > 0.5 ? textureLod(ray_light, screen, 0.0).rgb : vec3(0.0);
}
