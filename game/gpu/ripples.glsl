#[compute]
#version 450
// One step of the waves on water around the viewer. Every point has a height, how fast that rises, and foam. The picture is a window onto
// the world that wraps around, so that nothing has to be moved when the viewer does. See Ripples.cs.
layout(local_size_x = 8, local_size_y = 8) in;

struct Touch {
	vec4 at;   // where (in points of the world), how wide, foam
	vec4 does; // how far it pushes water ahead of it (xz), and how deep a dent it makes. For the hull of a boat, which way it points (xz), and half its length
};
layout(set = 0, binding = 0, rgba16f) uniform readonly restrict image2D from;
layout(set = 0, binding = 1, rgba16f) uniform writeonly restrict image2D to;
layout(set = 0, binding = 2, std430) readonly buffer Touches { Touch touch[]; };
layout(push_constant, std430) uniform Step {
	ivec2 corner; // the first point of the window
	ivec2 was;    // and where it was the last time
	int touches;
	int number;
	float rain;
	float pull;   // how much of the difference to its neighbors a point makes up for in this step
	float dt;
	int first;    // whether what touches the water still has to be told, or only hulls
	int pad0, pad1;
} s;

const int N = 512;

vec3 before(ivec2 p) {
	ivec2 in_ = p - s.was;
	if (any(lessThan(in_, ivec2(0))) || any(greaterThanEqual(in_, ivec2(N)))) return vec3(0.0);
	return imageLoad(from, p & (N - 1)).xyz;
}

uvec3 pcg(uvec3 v) {
	v = v * 1664525u + 1013904223u;
	v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
	v ^= v >> 16u;
	v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
	return v;
}

void main() {
	ivec2 slot = ivec2(gl_GlobalInvocationID.xy);
	ivec2 p = s.corner + ((slot - s.corner) & (N - 1));
	vec3 c = before(p);
	vec3 sides = before(p + ivec2(1, 0)) + before(p - ivec2(1, 0)) + before(p + ivec2(0, 1)) + before(p - ivec2(0, 1));
	vec3 corners = before(p + ivec2(1, 1)) + before(p + ivec2(1, -1)) + before(p + ivec2(-1, 1)) + before(p - ivec2(1, 1));
	vec3 bend = (4.0 * sides + corners - 20.0 * c) / 6.0;

	float speed = (c.y + s.pull * bend.x / s.dt) * exp(-0.9 * s.dt);
	float height = c.x + speed * s.dt + 0.012 * bend.x;
	float foam = max(0.0, c.z + 0.05 * bend.z) * exp(-1.1 * s.dt) - 0.02 * s.dt;

	float hull = 0.0;
	vec2 at = vec2(p) + 0.5;
	for (int i = 0; i < s.touches; i++) {
		if (touch[i].does.w > 0.0) {
			vec2 off = at - touch[i].at.xy, way = touch[i].does.xy;
			float along = dot(off, way) / touch[i].does.z;
			hull = max(hull, smoothstep(0.7, -0.7, abs(dot(off, vec2(-way.y, way.x))) - touch[i].at.z * (1.0 - along * along)));
			continue;
		}
		vec2 d = (at - touch[i].at.xy) / touch[i].at.z;
		float r = dot(d, d);
		if (r > 5.0) continue;
		if (s.first == 0) continue;
		float g = exp(-r * 1.6);
		// Up ahead of it and down behind it, or down in its middle and up all around, so that no water comes or goes.
		height += g * (dot(touch[i].does.xy, d) - touch[i].does.z * (1.0 - 1.6 * r));
		foam += touch[i].at.w * g;
	}
	if (s.rain > 0.0) {
		// At most one drop in each square meter at a time
		ivec2 square = p >> 3;
		uvec3 luck = pcg(uvec3(uvec2(square + 65536), uint(s.number)));
		if (float(luck.x >> 8u) / 16777216.0 < s.rain * s.dt * 5.0) {
			vec2 d = vec2(p & 7) - 2.0 - vec2(luck.yz >> 8u) / 16777216.0 * 3.0;
			float r = dot(d, d);
			height -= 0.075 * exp(-r * 0.8) * (1.0 - 0.8 * r);
		}
	}
	// Waves leave at the edge instead of coming back from it.
	ivec2 in_ = p - s.corner;
	float edge = float(min(min(in_.x, in_.y), min(N - 1 - in_.x, N - 1 - in_.y)));
	float keep = mix(0.94, 1.0, smoothstep(0.0, 48.0, edge));
	vec4 result = vec4(clamp(height, -0.7, 0.7) * keep, clamp(speed, -7.0, 7.0) * keep, clamp(foam, 0.0, 1.0), hull);
	imageStore(to, slot, any(isnan(result)) || any(isinf(result)) ? vec4(0.0) : result);
}
