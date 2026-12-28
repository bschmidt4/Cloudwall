shader_type canvas_item;

// A color that comes in from the edges of the screen and leaves its middle free.

void fragment() {
	COLOR.a *= smoothstep(0.35, 1.05, length((UV - 0.5) * vec2(1.7, 1.5)));
}
