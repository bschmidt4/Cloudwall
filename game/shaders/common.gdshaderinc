// Shared look: soft two-tone light, and colors that ground and grass agree on.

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

vec3 meadow(vec2 xz) {
	float broad = vnoise(xz * 0.018), fine = vnoise(xz * 0.11 + 40.0);
	vec3 c = mix(vec3(0.050, 0.130, 0.022), vec3(0.120, 0.200, 0.036), smoothstep(0.25, 0.8, broad));
	return mix(c, vec3(0.230, 0.235, 0.060), smoothstep(0.55, 0.95, fine) * 0.35);
}

float cel(float d) {
	return smoothstep(-0.05, 0.28, d) * 0.85 + smoothstep(0.45, 0.75, d) * 0.15;
}

// Light as it falls on models with few corners: even from the front, and fading a little way around the edge.
float soft(float d) {
	return clamp((d + 0.25) / 1.25, 0.0, 1.0);
}
