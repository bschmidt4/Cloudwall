shader_type spatial;
// Trees in the distance: one simple shape each, in the colors of the region, with snow on them high up.
#include "land.gdshaderinc"
uniform vec3 color : source_color = vec3(0.30, 0.50, 0.17);
// Whether each tree has a color of its own.
uniform bool varied = false;
// On islands everything is as in the meadow, whatever land they drift past.
instance uniform bool rides = false;
varying flat vec3 tint;
varying flat float snowy;
varying float lift;
varying vec3 up;
varying float sunlit;

void vertex() {
	vec3 root = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	vec2 uv = land_uv(root.xz);
	tint = varied ? INSTANCE_CUSTOM.rgb : color;
	snowy = 0.0;
	if (!rides) {
		tint *= mix(vec3(1.0), land_at(uv, GRASS).rgb / vec3(0.085, 0.165, 0.029), 0.55);
		snowy = snow_at(root.y, 0.5, land_at(uv, MARKS).a);
	}
	up = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	lift = clamp((VERTEX.y - 2.5) / 4.0, 0.0, 1.0);
	sunlit = rides ? 1.0 : under_clouds(root.xz, TIME);
}

void fragment() {
	ALBEDO = mix(tint * mix(0.6, 1.15, lift), vec3(0.74, 0.80, 0.88), smoothstep(0.25, 0.6, up.y) * snowy);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	DIFFUSE_LIGHT += cel(dot(NORMAL, LIGHT)) * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? sunlit : 1.0) * LIGHT_COLOR / PI;
}
