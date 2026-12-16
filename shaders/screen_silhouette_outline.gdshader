shader_type canvas_item;

uniform vec4 outline_color : source_color = vec4(1.0, 0.84, 0.15, 1.0);
uniform float outline_width_px : hint_range(0.1, 8.0) = 1.15;
uniform float alpha_threshold : hint_range(0.01, 0.9) = 0.08;

void fragment() {
	vec2 px = TEXTURE_PIXEL_SIZE;
	float center_a = texture(TEXTURE, UV).a;

	// Suppress interior pixels while preserving AA boundary pixels
	float outside_mask = 1.0 - smoothstep(0.18, 0.92, center_a);
	if (outside_mask <= 0.005) {
		discard;
	}

	float r_outer = outline_width_px;
	float r_inner = 0.55 * r_outer;
	float r_aa = r_outer + 0.45;

	// Coarse 8-tap pre-check skips empty pixels.
	float coarse = 0.0;
	coarse = max(coarse, texture(TEXTURE, UV + vec2(r_aa, 0.0) * px).a);
	coarse = max(coarse, texture(TEXTURE, UV + vec2(-r_aa, 0.0) * px).a);
	coarse = max(coarse, texture(TEXTURE, UV + vec2(0.0, r_aa) * px).a);
	coarse = max(coarse, texture(TEXTURE, UV + vec2(0.0, -r_aa) * px).a);
	vec2 diag_aa = vec2(0.70710678) * r_aa * px;
	coarse = max(coarse, texture(TEXTURE, UV + diag_aa).a);
	coarse = max(coarse, texture(TEXTURE, UV + vec2(-diag_aa.x, diag_aa.y)).a);
	coarse = max(coarse, texture(TEXTURE, UV + vec2(diag_aa.x, -diag_aa.y)).a);
	coarse = max(coarse, texture(TEXTURE, UV - diag_aa).a);
	if (coarse <= 0.004) {
		discard;
	}

	// 12-direction 3-ring sampling avoids diagonal stair-stepping.
	const float STEP_12 = 0.52359877559; // PI / 6
	float inner_max = 0.0;
	float outer_max = 0.0;
	float outer_sum = 0.0;
	float aa_sum = 0.0;

	for (int i = 0; i < 12; i++) {
		float ang = float(i) * STEP_12;
		vec2 dir = vec2(cos(ang), sin(ang));
		float a_inner = texture(TEXTURE, UV + dir * px * r_inner).a;
		float a_out = texture(TEXTURE, UV + dir * px * r_outer).a;
		float a_aa = texture(TEXTURE, UV + dir * px * r_aa).a;
		inner_max = max(inner_max, a_inner);
		outer_max = max(outer_max, a_out);
		outer_sum += a_out;
		aa_sum += a_aa;
	}

	// Blend core coverage with smooth outer AA falloff
	float core_cov = smoothstep(alpha_threshold, alpha_threshold + 0.48, max(inner_max, outer_max * 0.88));
	float smooth_rim = smoothstep(0.04, 0.32, (outer_sum * 0.65 + aa_sum * 0.35) / 12.0);
	float coverage = max(core_cov, smooth_rim * 0.72) * outside_mask;

	if (coverage <= 0.01) {
		discard;
	}

	COLOR = vec4(outline_color.rgb, outline_color.a * coverage);
}
