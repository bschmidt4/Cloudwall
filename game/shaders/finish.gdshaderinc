// What a surface is like, apart from its picture: how it mirrors the sky, how sharp its highlights are, and what is hammered, grown or worn into it.
// Mirrors are not real ones. They show a sky, a horizon and a ground, as on the chrome of twenty years ago. Needs common.gdshaderinc.
global uniform vec3 sky_shine;

const int MATTE = 0, STEEL = 1, CAST = 2, HAMMERED = 3, FOLDED = 4, POLISHED = 5, BONE = 6, GLASS = 7, EMBER = 8, PEARL = 9, COPPER = 10, VARNISH = 11, TIMBER = 12,
		LEATHER = 13, SCALES = 14, CLOTH = 15, VOIDED = 16, AMBER = 17, ENAMEL = 18, STONE = 19;

struct Finish {
	vec3 color;
	// How much it mirrors, whether that has its own color as metals do, and how much of the light comes back as a highlight
	float mirror;
	float metal;
	float gloss;
	// How small highlights are, and how clear what it mirrors is
	float sharp;
	float clear;
	// How high it stands here, in meters, for light to fall on
	float high;
	vec3 shines;
};

// The nearest middle of a cell, how far away that is, and how far the edge between it and the next is
vec4 cells(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	float one = 8.0, two = 8.0;
	vec2 which = vec2(0.0);
	for (int y = -1; y <= 1; y++)
		for (int x = -1; x <= 1; x++) {
			vec2 g = vec2(float(x), float(y));
			float d = length(g + vec2(hash21(i + g), hash21(i + g + 57.3)) * 0.8 + 0.1 - f);
			if (d < one) {
				two = one;
				one = d;
				which = i + g;
			} else if (d < two)
				two = d;
		}
	return vec4(which, one, two - one);
}

// What the sky and the ground look like in this direction. clear: from 0, as in dull metal, to 1, as in chrome
vec3 mirrored(vec3 way, float clear) {
	float wide = mix(0.55, 0.05, clear), bright = dot(sky_shine, vec3(0.33));
	vec3 high = sky_shine * mix(0.95, 0.32, smoothstep(0.05, 0.95, way.y)), edge = mix(sky_shine, vec3(bright), 0.55) * 1.75, ground = vec3(0.34, 0.26, 0.17) * bright * mix(0.75, 0.2, smoothstep(0.0, 0.8, -way.y));
	// A few clouds
	vec2 at = way.xz / (abs(way.y) + 0.35);
	high = mix(high, vec3(bright) * 1.7, smoothstep(0.5, 0.72, fbm(at * 1.3 + 4.0)) * clear * smoothstep(0.02, 0.3, way.y));
	vec3 c = mix(ground, high, smoothstep(-wide, wide, way.y));
	return c + edge * exp(-way.y * way.y / (wide * wide * 0.6 + 0.012)) * mix(0.35, 1.15, clear);
}

// m: meters along the surface, the second one down. lean: how much one looks along it, from 0 to 1. at: the place on the thing itself.
Finish finish_of(int kind, vec3 color, vec2 m, vec3 at, float lean) {
	Finish f = Finish(color, 0.0, 0.0, 0.0, 20.0, 0.0, 0.0, vec3(0.0));
	float rim = pow(lean, 3.0);
	if (kind == STEEL) {
		float lines = vnoise(vec2(m.x * 14.0, m.y * 420.0)) * 0.6 + vnoise(vec2(m.x * 5.0, m.y * 130.0)) * 0.4;
		f.color *= 0.78 + 0.35 * lines;
		f = Finish(f.color, 0.74, 1.0, 1.0, 38.0, 0.72, lines * 0.0007, f.shines);
	} else if (kind == CAST) {
		// Pits, and rust where rain stays
		float pits = vnoise(m * 95.0) * 0.6 + vnoise(m * 210.0) * 0.4, rust = smoothstep(0.6, 0.84, fbm(m * 6.0 + at.xy * 0.7) + 0.12 * pits);
		f.color = mix(color * (0.55 + 0.5 * pits), vec3(0.20, 0.075, 0.03) * (0.6 + pits), rust * 0.7);
		f = Finish(f.color, mix(0.5, 0.05, rust), 1.0, mix(0.8, 0.08, rust), 16.0, 0.4, pits * 0.0022, f.shines);
	} else if (kind == HAMMERED) {
		vec4 dent = cells(m * 26.0);
		f.color *= 0.75 + 0.35 * smoothstep(0.0, 0.25, dent.w);
		f = Finish(f.color, 0.8, 1.0, 1.1, 34.0, 0.8, dent.z * dent.z * 0.012, f.shines);
	} else if (kind == FOLDED) {
		// Layers of it that were folded over and over, and etched
		float wave = sin((m.y * 90.0 + fbm(m * vec2(9.0, 16.0)) * 16.0) * 1.6) * 0.5 + 0.5, dark = smoothstep(0.25, 0.8, wave);
		f.color *= mix(0.68, 1.08, dark);
		f = Finish(f.color, mix(0.62, 0.86, dark), 1.0, 1.1, 55.0, 0.85, dark * 0.0006, f.shines);
	} else if (kind == POLISHED) {
		float worn = fbm(m * 11.0);
		f.color *= 0.88 + 0.2 * worn;
		f = Finish(f.color, 0.9 - 0.25 * smoothstep(0.5, 0.75, worn), 1.0, 1.4, 80.0, 0.95, worn * 0.0008, f.shines);
	} else if (kind == BONE) {
		// Long pores, and dirt that never comes off
		float pores = smoothstep(0.62, 0.8, vnoise(vec2(m.x * 160.0, m.y * 34.0))), old = fbm(m * 9.0);
		f.color = mix(color, color * vec3(0.72, 0.52, 0.32), smoothstep(0.35, 0.75, old) * 0.75) * (1.0 - 0.45 * pores);
		f = Finish(f.color, 0.05 + 0.18 * rim, 0.0, 0.4, 24.0, 0.4, old * 0.004 - pores * 0.002, f.shines);
	} else if (kind == GLASS) {
		// Cut into faces, with others behind them
		vec4 face = cells(m * 15.0), within = cells(m * 9.0 + lean * 1.4 + 3.0);
		float tone = hash21(face.xy), behind = hash21(within.xy + 11.0);
		f.color *= 0.35 + 0.5 * tone + 0.35 * behind;
		f.shines = color * (0.12 + 0.4 * behind * behind + 0.5 * rim) + vec3(0.5) * smoothstep(0.05, 0.0, face.w);
		f = Finish(f.color, 0.4 + 0.5 * rim, 0.25, 2.2, 120.0, 1.0, (tone - 0.5) * dot(fract(m * 15.0), vec2(0.7, 0.5)) * 0.02, f.shines);
	} else if (kind == EMBER) {
		// A dark crust that has cracked over what still glows
		vec4 crust = cells(m * 11.0 + fbm(m * 14.0) * 0.8);
		float crack = smoothstep(0.16, 0.0, crust.w), beats = 0.75 + 0.25 * sin(TIME * 1.7 + hash21(crust.xy) * 6.3);
		f.color = mix(color * 0.13, color, crack);
		f.shines = mix(color, vec3(1.0, 0.75, 0.3), crack * crack) * crack * beats * 1.9 + color * 0.05;
		f = Finish(f.color, 0.06, 0.0, 0.25, 12.0, 0.1, smoothstep(0.0, 0.3, crust.w) * 0.008, f.shines);
	} else if (kind == PEARL) {
		// It has another color from each side.
		float layer = lean * 1.6 + fbm(m * 7.0) * 0.9 + at.y * 0.8;
		vec3 play = 0.5 + 0.5 * cos(6.283 * (layer + vec3(0.0, 0.33, 0.67)));
		f.color = mix(color, play, 0.38);
		f.shines = f.color * (0.08 + 0.4 * rim);
		f = Finish(f.color, 0.28 + 0.3 * rim, 0.0, 1.2, 44.0, 0.6, 0.0, f.shines);
	} else if (kind == COPPER) {
		// Bare where hands and wind rub it, and green everywhere else
		float green = smoothstep(0.36, 0.62, fbm(m * 7.0 + at.yz * 0.6) + 0.1 * vnoise(m * 60.0));
		vec3 bare = vec3(0.86, 0.36, 0.16);
		f.color = mix(bare, color * (0.7 + 0.4 * vnoise(m * 40.0)), green);
		f = Finish(f.color, mix(0.75, 0.04, green), 1.0, mix(1.1, 0.12, green), mix(48.0, 10.0, green), mix(0.8, 0.1, green), green * 0.0018, f.shines);
	} else if (kind == VARNISH || kind == TIMBER) {
		float rings = fbm(vec2(m.x * 46.0, m.y * 3.2)), line = smoothstep(0.42, 0.62, fract(rings * 5.0)), pore = smoothstep(0.7, 0.86, vnoise(vec2(m.x * 300.0, m.y * 16.0)));
		if (kind == VARNISH) {
			f.color *= (0.78 + 0.34 * line) * (1.0 - 0.3 * pore);
			f = Finish(f.color, 0.07 + 0.3 * rim, 0.0, 0.75, 46.0, 0.75, line * 0.0004, f.shines);
		} else {
			f.color *= (0.7 + 0.42 * line) * (1.0 - 0.4 * pore);
			f = Finish(f.color, 0.0, 0.0, 0.05, 8.0, 0.0, line * 0.0018 - pore * 0.002, f.shines);
		}
	} else if (kind == LEATHER) {
		vec4 grain = cells(m * 75.0);
		float worn = fbm(m * 5.0);
		f.color *= (0.72 + 0.35 * smoothstep(0.0, 0.3, grain.w)) * (0.85 + 0.35 * worn);
		f = Finish(f.color, 0.03 + 0.08 * rim, 0.0, 0.28, 14.0, 0.1, smoothstep(0.0, 0.4, grain.w) * 0.0022, f.shines);
	} else if (kind == SCALES) {
		f = Finish(f.color, 0.1 + 0.3 * rim, 0.3, 0.7, 30.0, 0.5, 0.0, f.shines);
	} else if (kind == CLOTH) {
		vec2 thread = m * 190.0;
		float over = mod(floor(thread.x) + floor(thread.y), 2.0), weave = over > 0.5 ? sin(fract(thread.x) * 3.14) : sin(fract(thread.y) * 3.14);
		f.color *= 0.84 + 0.2 * weave;
		// Fine hairs catch the light at the edge.
		f.shines = color * sky_shine * pow(lean, 2.0) * 0.22;
		f.high = weave * 0.0007;
	} else if (kind == VOIDED) {
		vec4 star = cells(m * 34.0 + lean * 0.8);
		float lit = step(0.8, hash21(star.xy + 5.0));
		f.color *= 0.22 + 0.25 * fbm(m * 6.0);
		f.shines = color * (0.55 * rim + 0.18 * fbm(m * 5.0 + lean)) + vec3(0.85, 0.8, 1.0) * lit * smoothstep(0.14, 0.0, star.z) * (0.6 + 0.4 * sin(TIME * 2.0 + hash21(star.xy) * 6.3)) * 1.6;
		f = Finish(f.color, 0.5, 0.7, 1.2, 60.0, 0.9, 0.0, f.shines);
	} else if (kind == AMBER) {
		float within = fbm(m * 6.0 + lean * 0.8), speck = smoothstep(0.78, 0.86, vnoise(m * 48.0 + lean * 2.0));
		f.color *= 0.6 + 0.6 * within;
		f.shines = color * vec3(1.0, 0.75, 0.5) * (0.15 + 0.7 * within * within) * (1.0 - 0.8 * speck);
		f = Finish(f.color, 0.12 + 0.55 * rim, 0.0, 1.8, 90.0, 0.95, 0.0, f.shines);
	} else if (kind == ENAMEL) {
		// Paint with a gloss, chipped here and there down to what is below it
		float chip = smoothstep(0.84, 0.85, fbm(m * 26.0 + at.zx) + 0.12 * vnoise(m * 90.0));
		f.color = mix(color * (0.92 + 0.12 * fbm(m * 5.0)), vec3(0.17, 0.15, 0.15), chip);
		f = Finish(f.color, (0.08 + 0.35 * rim) * (1.0 - chip), 0.0, mix(0.95, 0.15, chip), 62.0, 0.85, -chip * 0.0012, f.shines);
	} else if (kind == STONE) {
		float grain = vnoise(m * 130.0);
		f.color *= 0.9 + 0.2 * grain;
		f = Finish(f.color, 0.0, 0.0, 0.12 * step(0.75, grain), 22.0, 0.0, grain * 0.0012, f.shines);
	}
	return f;
}

// Lets light fall on it as if it were as high here as it says. at: the place as seen from the eye.
vec3 raised(vec3 normal, vec3 at, float high) {
	vec3 px = dFdx(at), py = dFdy(at), r1 = cross(py, normal), r2 = cross(normal, px);
	float det = dot(px, r1), near = 1.0 - smoothstep(5.0, 13.0, length(at));
	if (near <= 0.0 || abs(det) < 1e-12)
		return normal;
	return normalize(abs(det) * normal - sign(det) * (dFdx(high) * r1 + dFdy(high) * r2) * near);
}
