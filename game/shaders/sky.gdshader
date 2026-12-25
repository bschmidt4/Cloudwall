shader_type sky;
#include "common.gdshaderinc"
uniform vec3 zenith : source_color = vec3(0.20, 0.43, 0.76);
uniform vec3 middle : source_color = vec3(0.47, 0.70, 0.90);
uniform vec3 horizon : source_color = vec3(0.86, 0.90, 0.90);

void sky() {
	float h = max(EYEDIR.y, 0.0);
	vec3 c = mix(horizon, middle, smoothstep(0.0, 0.22, h));
	c = mix(c, zenith, smoothstep(0.15, 0.8, h));
	float sun = max(dot(EYEDIR, LIGHT0_DIRECTION), 0.0);
	c += vec3(1.0, 0.82, 0.55) * (pow(sun, 8.0) * 0.18 + pow(sun, 180.0) * 0.5);
	c = mix(c, vec3(1.0, 0.98, 0.9) * 2.5, smoothstep(0.9994, 0.9997, sun));
	if (EYEDIR.y > 0.01) {
		// High brushed clouds
		vec2 p = EYEDIR.xz / (EYEDIR.y + 0.12) * 1.3 + TIME * 0.004;
		float d = fbm(p + vnoise(p * 1.4) * 0.8);
		float shade = fbm(p + vec2(0.12, 0.05) + vnoise(p * 1.4) * 0.8);
		vec3 cloud = mix(vec3(0.76, 0.83, 0.92), vec3(1.0, 0.98, 0.95), smoothstep(-0.08, 0.1, d - shade));
		c = mix(c, cloud, smoothstep(0.52, 0.68, d) * smoothstep(0.02, 0.25, EYEDIR.y) * 0.85);
	}
	COLOR = c;
}
