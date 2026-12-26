shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;
// One of several stacked layers filling the void. Gaps show deeper layers, then only haze.
#include "common.gdshaderinc"
uniform vec3 crest : source_color = vec3(1.0, 0.98, 0.95);
uniform vec3 trough : source_color = vec3(0.60, 0.71, 0.86);
uniform float cover = 0.5;
uniform vec2 drift = vec2(2.0, 0.7);
// How much light falls on it: white by day, dark blue by night.
uniform vec3 light = vec3(1.0);
varying vec3 world;

// Rounded bumps with creases between them, like the tops of cumulus.
float billow(vec2 p) {
	float sum = 0.0, amplitude = 0.55;
	for (int i = 0; i < 4; i++) {
		float n = vnoise(p);
		sum += (1.0 - abs(n * 2.0 - 1.0)) * amplitude;
		p = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8)) * p * 2.1 + 5.3;
		amplitude *= 0.5;
	}
	return sum;
}

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	VERTEX.y += (vnoise(world.xz * 0.006 + TIME * 0.004) - 0.5) * 36.0;
}

void fragment() {
	vec2 p = (world.xz + drift * TIME) * 0.0105;
	float body = vnoise(p * 0.42 + 3.0) * 0.65 + vnoise(p * 1.1) * 0.35;
	float d = body * 0.62 + billow(p * 1.5) * 0.40;
	vec2 q = p + vec2(-0.09, 0.11);
	float toward = (vnoise(q * 0.42 + 3.0) * 0.65 + vnoise(q * 1.1) * 0.35) * 0.62 + billow(q * 1.5) * 0.40;
	float lit = smoothstep(-0.12, 0.12, d - toward);
	ALBEDO = mix(trough, crest, lit * 0.7 + smoothstep(0.45, 0.75, d) * 0.3) * light;
	ALPHA = smoothstep(1.0 - cover - 0.10, 1.0 - cover + 0.10, d);
}
