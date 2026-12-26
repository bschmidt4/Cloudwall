shader_type sky;
#include "common.gdshaderinc"
uniform vec3 zenith : source_color = vec3(0.20, 0.43, 0.76);
uniform vec3 middle : source_color = vec3(0.47, 0.70, 0.90);
uniform vec3 horizon : source_color = vec3(0.86, 0.90, 0.90);
uniform vec3 to_sun = vec3(0.485, 0.616, -0.621);
uniform vec3 to_moon = vec3(0.0, -1.0, 0.0);
// How much light falls on the clouds, and how clearly the stars show.
uniform vec3 light = vec3(1.0);
uniform float night = 0.0;
// How much of the sky is covered by clouds in bad weather.
uniform float overcast = 0.0;

void sky() {
	float h = max(EYEDIR.y, 0.0);
	vec3 c = mix(horizon, middle, smoothstep(0.0, 0.22, h));
	c = mix(c, zenith, smoothstep(0.15, 0.8, h));
	if (night > 0.0 && EYEDIR.y > 0.0) {
		// One star in some of the cells of a grid around the viewer
		vec3 p = EYEDIR * 90.0, cell = floor(p);
		float pick = hash21(cell.xy + cell.z * 17.3);
		vec3 at = cell + 0.5 + (vec3(hash21(cell.yz + 3.1), hash21(cell.zx + 7.7), hash21(cell.xy + 1.3)) - 0.5) * 0.6;
		float star = step(0.965, pick) * smoothstep(0.16, 0.02, length(p - at)) * (0.4 + 0.6 * hash21(cell.zy));
		c += vec3(0.85, 0.92, 1.0) * star * night * smoothstep(0.02, 0.25, EYEDIR.y) * (1.0 - overcast);
	}
	float moon = max(dot(EYEDIR, normalize(to_moon)), 0.0);
	c += vec3(0.5, 0.65, 1.0) * pow(moon, 60.0) * 0.12 * night;
	c = mix(c, vec3(0.80, 0.86, 0.95) * (0.85 + 0.25 * vnoise(EYEDIR.xy * 60.0)), smoothstep(0.9990, 0.9992, moon) * night * (1.0 - overcast));
	float sun = max(dot(EYEDIR, normalize(to_sun)), 0.0);
	c += vec3(1.0, 0.82, 0.55) * (pow(sun, 8.0) * 0.18 + pow(sun, 180.0) * 0.5) * (1.0 - night) * (1.0 - overcast * 0.9);
	c = mix(c, vec3(1.0, 0.98, 0.9) * 2.5, smoothstep(0.9994, 0.9997, sun) * (1.0 - overcast));
	if (EYEDIR.y > 0.01) {
		// High brushed clouds
		vec2 p = EYEDIR.xz / (EYEDIR.y + 0.12) * 1.3 + TIME * 0.004;
		float d = fbm(p + vnoise(p * 1.4) * 0.8);
		float shade = fbm(p + vec2(0.12, 0.05) + vnoise(p * 1.4) * 0.8);
		vec3 cloud = mix(vec3(0.76, 0.83, 0.92), vec3(1.0, 0.98, 0.95), smoothstep(-0.08, 0.1, d - shade)) * light;
		c = mix(c, cloud, smoothstep(mix(0.52, 0.05, overcast), mix(0.68, 0.4, overcast), d) * smoothstep(0.02, 0.25, EYEDIR.y) * 0.85);
	}
	COLOR = c;
}
