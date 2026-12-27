// Wind over grass, near and far, from two patterns drifting at different speeds, so that gusts cross the land like swell.
// Only their broad shapes count: anything finer drifting past a blade many times a second would make it shiver.
global uniform sampler2D paint : repeat_enable, filter_linear_mipmap;
// How many meters away the last blades stand, or 0 without any
global uniform float blades_reach;

float wind_at(vec2 at, float time) {
	float broad = textureLod(paint, at / 256.0 - time * vec2(0.024, 0.014), 3.5).r;
	float fine = textureLod(paint, at / 64.0 - time * vec2(0.045, 0.026), 5.0).r;
	return smoothstep(0.40, 0.70, broad * 0.7 + fine * 0.3);
}

// Broad drifts of cooler and warmer green, the same on blades and on the ground beneath
vec3 drifts(vec3 c, float patchy) {
	return mix(c * vec3(0.80, 0.90, 0.90), c * vec3(1.18, 1.08, 0.82), smoothstep(0.36, 0.62, patchy));
}
