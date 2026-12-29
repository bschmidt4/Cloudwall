// A painter's hand: broad strokes that differ a little in tone, and light that falls in a few soft steps with ragged borders. Needs common.gdshaderinc.

// The tone of the stroke at a place, from 0 to 1. Strokes are about 1 wide and 3 long, along the second axis.
float dab(vec2 p) {
	float blur = max(length(dFdx(p)), length(dFdy(p)));
	// No hand keeps quite straight.
	p.x += (vnoise(p * vec2(0.45, 0.22)) - 0.5) * 1.6;
	float hairs = vnoise(p * vec2(9.0, 0.9));
	vec2 q = vec2(p.x + (hairs - 0.5) * 0.22, p.y * 0.34), i = floor(q), f = fract(q);
	float sum = 0.0, tone = 0.0;
	for (int y = -1; y <= 1; y++)
		for (int x = -1; x <= 1; x++) {
			vec2 g = vec2(float(x), float(y)), o = g + vec2(hash21(i + g), hash21(i + g + 57.3)) - f;
			// Wet paint: each stroke runs a little into those beside it.
			float w = exp(-dot(o, o) * 13.0);
			sum += w;
			tone += w * hash21(i + g + 13.7);
		}
	// Far away only the mean of them is left.
	return mix(tone / sum * 0.72 + hairs * 0.28, 0.5, smoothstep(0.35, 1.3, blur));
}

// Cool where it is dark and warm where it is light, as painters mix it
vec3 pigment(vec3 c, float tone, float up) {
	float k = clamp(tone * 0.55 + up * 0.45, 0.0, 1.0);
	return c * mix(vec3(0.56, 0.60, 0.76), vec3(1.16, 1.09, 0.96), k);
}

// Light in soft steps. d: how much it faces the light
float laid(float d, float tone) {
	float b = soft(d + (tone - 0.5) * 0.3) * 3.0;
	return mix(b, floor(b) + smoothstep(0.3, 0.7, fract(b)), 0.75) / 3.0;
}
