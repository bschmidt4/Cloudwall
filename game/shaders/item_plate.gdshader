shader_type spatial;
// A flat picture that looks as if it was cut out of something thick. For each pixel this follows the line of sight through the slab that the
// picture would be, so its edge comes into view as the camera moves, and light slides over it.
render_mode unshaded, cull_disabled, shadows_disabled;

uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_disable;
uniform vec4 tint : source_color = vec4(1.0);
// In widths of the picture
uniform float thick = 0.1;
const int STEPS = 18;
const vec3 SUN = vec3(-0.45, 0.75, 0.5);

varying vec3 at;
varying vec3 eye;
varying vec3 sun;

void vertex() {
	mat4 inside = inverse(MODEL_MATRIX);
	at = VERTEX;
	eye = (inside * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
	sun = normalize(mat3(inside) * SUN);
}

float solid(vec2 uv, float lod) {
	return any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0))) ? 0.0 : textureLod(picture, uv, lod).a;
}

void fragment() {
	vec3 way = normalize(at - eye);
	// Seen from its edge, there would be no end to it.
	float side = way.z < 0.0 ? 1.0 : -1.0;
	way.z = -side * max(abs(way.z), 0.12);
	vec3 p = at + way * ((side * thick * 0.5 - at.z) / way.z);
	vec3 along = way * (thick / abs(way.z)) / float(STEPS - 1);
	vec2 texels = fwidth(at.xy) * vec2(textureSize(picture, 0));
	float lod = max(0.0, log2(max(texels.x, texels.y)));
	int hit = -1;
	vec2 uv = vec2(0.0);
	for (int i = 0; i < STEPS; i++) {
		uv = vec2(p.x + 0.5, 0.5 - p.y);
		if (solid(uv, lod) > 0.5) {
			hit = i;
			break;
		}
		p += along;
	}
	if (hit < 0)
		discard;
	vec4 here = textureLod(picture, uv, lod);
	vec3 color = here.rgb * tint.rgb;
	if (hit == 0) {
		// Rounded toward its outline, as the blurred picture tells how far away that is
		const float e = 0.03;
		vec2 slope = vec2(solid(uv + vec2(e, 0.0), 3.5) - solid(uv - vec2(e, 0.0), 3.5), solid(uv - vec2(0.0, e), 3.5) - solid(uv + vec2(0.0, e), 3.5));
		vec3 normal = normalize(vec3(-slope * 1.3, side));
		color *= 0.86 + 0.24 * dot(normal, sun);
		color += pow(max(dot(normal, normalize(sun - way)), 0.0), 22.0) * 0.28;
		// A streak that moves across as one walks past
		float streak = (uv.x + uv.y - 1.0) - (way.x * side - way.y) * 1.6;
		color += exp(-streak * streak * 90.0) * 0.14;
	} else {
		color *= mix(0.62, 0.36, float(hit) / float(STEPS - 1));
	}
	ALBEDO = color;
}
