// Where grass burned lately (FireField.cs): a picture of squares of 2 m around the viewer that repeats every 256 m.
global uniform sampler2D burnt : filter_linear, repeat_enable;
// The viewer's place, how far around them the picture holds good, and whether anything in it burned at all
global uniform vec4 burnt_from;

// How black a place is, and how much it still burns there. The edge is ragged, as fire takes one tuft and leaves the next.
vec2 burnt_at(vec2 xz) {
	if (burnt_from.w < 0.5) return vec2(0.0);
	vec2 off = abs(xz - burnt_from.xy);
	float within = 1.0 - smoothstep(burnt_from.z - 12.0, burnt_from.z, max(off.x, off.y));
	if (within <= 0.0) return vec2(0.0);
	vec2 ragged = vec2(vnoise(xz * 1.3), vnoise(xz * 1.3 + 19.0)) - 0.5;
	vec2 at = textureLod(burnt, (xz + ragged * 1.9) / 256.0, 0.0).rg;
	return vec2(smoothstep(0.08, 0.75, at.r + (vnoise(xz * 4.7) - 0.5) * 0.35 * step(0.01, at.r)), at.g) * within;
}
