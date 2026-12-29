// Depth for flat pictures: what is dark in them lies deeper, and shifts against the rest as one moves.
// Derivatives have to be taken in fragment(), so they are handed over.
// Whoever includes this says before where the picture is: #define RELIEF_PICTURE(uv, layer, dx, dy) ...

// How far apart the places are that tell how steep it is
#ifndef RELIEF_STEPS
#define RELIEF_STEPS 10
#endif
#ifndef RELIEF_STEP
#define RELIEF_STEP 0.008
#endif

float relief_height(vec2 uv, float layer, vec2 dx, vec2 dy, float bright) {
	return clamp(sqrt(dot(RELIEF_PICTURE(uv, layer, dx, dy).rgb, vec3(0.3, 0.6, 0.1))) * bright, 0.0, 1.0);
}

// at: the place as seen from the eye. depth: in meters. reach: how far from here it is shown at all. bright: what makes the lightest parts about 1.
// Gives back where to look in the picture and how deep that is, from 0 to 1. Bends the normal too.
vec3 relief(vec2 uv, float layer, vec2 dx, vec2 dy, vec3 at, vec3 px, vec3 py, float depth, float reach, float bright, inout vec3 normal) {
	float near = 1.0 - smoothstep(reach * 0.5, reach, length(at));
	if (near <= 0.0 || depth <= 0.0)
		return vec3(uv, 0.0);
	depth *= near;
	vec3 n = normalize(cross(px, py));
	n *= -sign(dot(n, at));
	vec3 r1 = cross(py, n), r2 = cross(n, px);
	float det = dot(px, r1);
	if (abs(det) < 1e-12)
		return vec3(uv, 0.0);
	// How the picture runs along the surface, for each meter
	vec3 along_u = (r1 * dx.x + r2 * dy.x) / det, along_v = (r1 * dx.y + r2 * dy.y) / det;
	vec3 way = normalize(at);
	vec2 whole = vec2(dot(along_u, way), dot(along_v, way)) * depth / max(-dot(way, n), 0.3);
	const int STEPS = RELIEF_STEPS;
	float last = 0.0, was = 0.0;
	vec2 found = uv;
	float down = 0.0;
	for (int i = 0; i <= STEPS; i++) {
		float now = float(i) / float(STEPS);
		float ground = 1.0 - relief_height(uv + whole * now, layer, dx, dy, bright);
		if (now >= ground) {
			// Between the last two
			float over = now - ground, under = was - last;
			float k = i == 0 ? 0.0 : under / max(under + over, 1e-4);
			down = mix(last, now, k);
			break;
		}
		last = now;
		was = ground;
		down = now;
	}
	found = uv + whole * down;
	vec2 e = vec2(RELIEF_STEP);
	float here = relief_height(found, layer, dx, dy, bright);
	vec2 slope = vec2(relief_height(found + vec2(e.x, 0.0), layer, dx, dy, bright) - here, relief_height(found + vec2(0.0, e.y), layer, dx, dy, bright) - here) / e;
	normal = normalize(normal - (along_u * slope.x + along_v * slope.y) * depth * 0.7);
	return vec3(found, down * near);
}
