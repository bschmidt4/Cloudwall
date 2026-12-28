shader_type canvas_item;

// Frosted glass for windows and slots: the world behind it, blurred, under the color of the box that is drawn with it. The alpha of that color says how
// much of the world it hides.

uniform sampler2D screen : hint_screen_texture, repeat_disable, filter_linear_mipmap;
uniform float haze = 3.0;

void fragment() {
	// Rings around each point, or the coarse copies of the screen would show their squares.
	vec2 step_size = SCREEN_PIXEL_SIZE * exp2(haze) * 0.9;
	vec3 behind = textureLod(screen, SCREEN_UV, haze).rgb * 2.0;
	for (int i = 0; i < 8; i++) {
		float turn = float(i) * 0.7853982;
		vec2 to = vec2(cos(turn), sin(turn));
		behind += textureLod(screen, SCREEN_UV + to * step_size, haze).rgb + textureLod(screen, SCREEN_UV + to.yx * step_size * 2.0, haze).rgb * 0.5;
	}
	behind /= 14.0;
	vec4 tint = COLOR;
	COLOR = vec4(mix(behind, tint.rgb, tint.a), clamp(tint.a * 2.2, 0.0, 1.0));
}
