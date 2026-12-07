shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_back, shadows_disabled, fog_disabled;

// Dual-contrast Fresnel rim and dark edge contour for unit readability
uniform vec3 rim_color : source_color = vec3(0.76, 0.90, 1.0);
uniform float rim_strength : hint_range(0.0, 1.0) = 0.30;
uniform float rim_power : hint_range(1.2, 6.0) = 2.75;
uniform vec3 dark_edge_color : source_color = vec3(0.04, 0.05, 0.08);
uniform float dark_edge_strength : hint_range(0.0, 0.8) = 0.24;

void fragment() {
	float ndotv = clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0);
	float fresnel = 1.0 - ndotv;

	float outer_dark = smoothstep(0.76, 0.96, fresnel) * dark_edge_strength;
	float inner_rim = pow(fresnel, rim_power) * (1.0 - smoothstep(0.84, 0.98, fresnel) * 0.65) * rim_strength;

	float out_a = clamp(outer_dark + inner_rim, 0.0, 0.65);
	if (out_a <= 0.008) {
		discard;
	}

	vec3 out_rgb = (rim_color * inner_rim + dark_edge_color * outer_dark) / max(inner_rim + outer_dark, 0.0001);
	ALBEDO = out_rgb;
	ALPHA = out_a;
}
