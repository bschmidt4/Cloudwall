// Skin of any color. The pictures only say how much lighter or darker it is in each place.
#include "common.gdshaderinc"
uniform vec3 skin : source_color = vec3(0.83, 0.6, 0.45);
uniform float dirt = 0.0;
instance uniform vec3 tint : source_color, instance_index(0) = vec3(1.0);
instance uniform float flash : instance_index(1) = 0.0;
instance uniform float glow : instance_index(2) = 0.0;

// How light the painted bodies are on average, so that heads are not paler than what they sit on
const float usual = 0.84;

// How much of the sun rays reach from here
varying float seen;

// Dark places in skin are redder and not just darker.
vec3 shaded(vec3 color, float light) {
	return color * mix(vec3(light), vec3(pow(max(light, 0.0), 0.82), light, pow(max(light, 0.0), 1.1)), 0.8);
}

vec3 soiled(vec3 color, vec3 at) {
	float where = smoothstep(0.62 - 0.32 * dirt, 0.72, fbm(at.xy * 9.0 + at.z * 6.0));
	return mix(color, color * vec3(0.42, 0.36, 0.30), where * dirt * 0.75);
}
