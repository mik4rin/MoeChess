shader_type spatial;
render_mode blend_mix, unshaded, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

// MultiMesh ground contrast backing (CUSTOM.r) and spell spill (COLOR).
varying vec4 v_spill;
varying float v_dark_op;

void vertex() {
	v_spill = COLOR;
	v_dark_op = INSTANCE_CUSTOM.r;
}

void fragment() {
	if (v_dark_op <= 0.002 && v_spill.a <= 0.002) {
		discard;
	}

	vec2 p = (UV - vec2(0.5)) * 2.0;
	float r = length(p);
	if (r >= 1.0) {
		discard;
	}

	// Dark contrast pool anchors bright VFX on pale stone floors
	float dark_falloff = pow(clamp(1.0 - r, 0.0, 1.0), 1.70);
	float dark_a = dark_falloff * v_dark_op;

	// Colored core spill anchors major spells to the floor
	float spill_falloff = exp(-r * r * 3.8);
	float spill_a = spill_falloff * v_spill.a;

	float out_a = clamp(spill_a + dark_a * (1.0 - spill_a), 0.0, 0.72);
	if (out_a <= 0.004) {
		discard;
	}

	vec3 dark_col = vec3(0.03, 0.04, 0.07);
	vec3 out_rgb = (v_spill.rgb * spill_a + dark_col * dark_a * (1.0 - spill_a)) / max(out_a, 0.0001);
	ALBEDO = out_rgb;
	ALPHA = out_a;
}
