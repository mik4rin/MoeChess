shader_type canvas_item;

uniform vec4 outline_color : source_color = vec4(1.0, 0.84, 0.15, 1.0);
uniform float outline_width_px : hint_range(0.5, 8.0) = 1.15;
uniform float alpha_threshold : hint_range(0.01, 0.9) = 0.08;

void fragment() {
	vec2 px = TEXTURE_PIXEL_SIZE;
	float center_a = texture(TEXTURE, UV).a;

	// Suppress interior pixels while preserving AA boundary pixels
	float outside_mask = 1.0 - smoothstep(0.18, 0.92, center_a);
	if (outside_mask <= 0.005) {
		discard;
	}

	// 16-direction multi-ring sampling avoids diagonal stair-stepping
	const float STEP_16 = 0.39269908169; // PI / 8
	float r_inner = max(outline_width_px * 0.55, 0.45);
	float r_outer = max(outline_width_px, 0.75);
	float r_aa = r_outer + 0.55;

	float inner_max = 0.0;
	float outer_max = 0.0;
	float outer_sum = 0.0;
	float aa_sum = 0.0;

	for (int i = 0; i < 16; i++) {
		float ang = float(i) * STEP_16;
		vec2 dir = vec2(cos(ang), sin(ang));
		float a_in = texture(TEXTURE, UV + dir * px * r_inner).a;
		float a_out = texture(TEXTURE, UV + dir * px * r_outer).a;
		float a_aa = texture(TEXTURE, UV + dir * px * r_aa).a;
		inner_max = max(inner_max, a_in);
		outer_max = max(outer_max, a_out);
		outer_sum += a_out;
		aa_sum += a_aa;
	}

	// Blend core coverage with smooth outer AA falloff
	float core_cov = smoothstep(alpha_threshold, alpha_threshold + 0.48, max(inner_max, outer_max * 0.88));
	float smooth_rim = smoothstep(0.04, 0.32, (outer_sum * 0.65 + aa_sum * 0.35) / 16.0);
	float coverage = max(core_cov, smooth_rim * 0.72) * outside_mask;

	if (coverage <= 0.01) {
		discard;
	}

	COLOR = vec4(outline_color.rgb, outline_color.a * coverage);
}
