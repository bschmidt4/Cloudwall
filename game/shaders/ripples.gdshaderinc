// The waves that whoever is in the water makes (Ripples.cs, gpu/ripples.glsl): height, how fast it rises, foam, and hulls of boats.
global uniform sampler2D ripples : repeat_enable, filter_linear;
// The middle of the window they are kept in, and half of how wide it is, or 0 without any
global uniform vec4 ripples_where;

// 1 where there are waves, less toward the edge of the window
float rippled(vec2 at) {
	if (ripples_where.z <= 0.0) return 0.0;
	vec2 d = abs(at - ripples_where.xy);
	return 1.0 - smoothstep(0.72, 0.94, max(d.x, d.y) / ripples_where.z);
}

vec4 ripple(vec2 at) {
	return textureLod(ripples, at / (ripples_where.z * 2.0), 0.0);
}
