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
