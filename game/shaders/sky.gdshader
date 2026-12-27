shader_type sky;
// A smooth sky with painted clouds around the horizon, as on the inside of a dome.
#include "common.gdshaderinc"
uniform sampler2D clouds : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D moon_picture : source_color, filter_linear_mipmap, repeat_disable;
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

// One ring of painted clouds. "around" is how often the picture goes around.
vec4 ring(vec3 way, float around, float low, float tall, float drift) {
	float up = degrees(asin(clamp(way.y, -1.0, 1.0)));
	vec2 uv = vec2(atan(way.z, way.x) / TAU * around + TIME * drift, 1.0 - (up - low) / tall);
	vec3 c = textureLod(clouds, uv, 0.0).rgb;
	// Some places stay empty, so that the picture isn't seen to repeat. Taken along a circle, so that both ends of it meet.
	float a = uv.x / around * TAU;
	float some = smoothstep(0.62, 0.36, vnoise(vec2(cos(a), sin(a)) * around * 0.366 + vec2(around * 3.7, uv.y * 3.0))) * (1.0 - overcast);
	// The clouds at the sides of the picture are cut off.
	float side = 0.5 - abs(fract(uv.x) - 0.5);
	some = max(some, smoothstep(0.16, 0.04, side));
	float there = smoothstep(0.02, 0.07, side) * smoothstep(low, low + 3.0, up) * (1.0 - smoothstep(low + tall - 9.0, low + tall, up));
	return vec4(c, smoothstep(0.22 + some * 0.75, 0.5 + some * 0.75, c.g) * there);
}

void sky() {
	float h = max(EYEDIR.y, 0.0);
	vec3 c = mix(horizon, middle, smoothstep(0.0, 0.22, h));
	c = mix(c, zenith, smoothstep(0.15, 0.8, h));
	if (night > 0.0 && EYEDIR.y > 0.0) {
		// One star in some of the cells of a grid around the viewer
		vec3 p = EYEDIR * 90.0, cell = floor(p);
		float pick = hash21(cell.xy + cell.z * 17.3);
		vec3 at = cell + 0.5 + (vec3(hash21(cell.yz + 3.1), hash21(cell.zx + 7.7), hash21(cell.xy + 1.3)) - 0.5) * 0.6;
		float star = step(0.955, pick) * smoothstep(0.17, 0.02, length(p - at)) * (0.4 + 0.6 * hash21(cell.zy)) * (0.75 + 0.25 * sin(TIME * 3.0 + pick * 900.0));
		c += vec3(0.85, 0.92, 1.0) * star * 1.4 * night * smoothstep(0.02, 0.25, EYEDIR.y) * (1.0 - overcast);
	}
	vec3 to = normalize(to_moon);
	float moon = max(dot(EYEDIR, to), 0.0);
	c += vec3(0.5, 0.65, 1.0) * pow(moon, 40.0) * 0.16 * night;
	if (moon > 0.99 && night > 0.0) {
		vec3 side = normalize(cross(to, vec3(0.0, 1.0, 0.01))), up = cross(side, to);
		vec4 disc = textureLod(moon_picture, vec2(dot(EYEDIR, side), -dot(EYEDIR, up)) / 0.13 + 0.5, 0.0);
		c = mix(c, disc.rgb * 1.15, disc.a * night * (1.0 - overcast));
	}
	float sun = max(dot(EYEDIR, normalize(to_sun)), 0.0);
	c += vec3(1.0, 0.82, 0.55) * (pow(sun, 8.0) * 0.18 + pow(sun, 180.0) * 0.6) * (1.0 - night) * (1.0 - overcast * 0.9);
	c = mix(c, vec3(1.0, 0.98, 0.9) * 2.5, smoothstep(0.9990, 0.9995, sun) * (1.0 - overcast));
	if (EYEDIR.y > 0.0) {
		vec3 on = light * mix(1.0, 0.4, night);
		vec4 far = ring(EYEDIR, 9.0, 0.5, 17.0, 0.0006), near = ring(EYEDIR, 4.0, 8.0, 42.0, 0.0011);
		c = mix(c, mix(far.rgb * on, c, 0.35), far.a * 0.85);
		c = mix(c, near.rgb * on, near.a * 0.95);
		// In bad weather a gray ceiling
		if (overcast > 0.02) {
			vec2 p = EYEDIR.xz / (EYEDIR.y + 0.12) * 1.3 + TIME * 0.006;
			float d = fbm(p + vnoise(p * 1.4) * 0.8);
			vec3 heavy = mix(vec3(0.62, 0.68, 0.76), vec3(1.0, 0.98, 0.95), smoothstep(0.25, 0.75, d)) * on;
			c = mix(c, heavy, smoothstep(mix(0.75, 0.05, overcast), mix(0.9, 0.35, overcast), d) * smoothstep(0.0, 0.2, EYEDIR.y) * smoothstep(0.02, 0.3, overcast) * 0.92);
		}
	}
	COLOR = c;
}
