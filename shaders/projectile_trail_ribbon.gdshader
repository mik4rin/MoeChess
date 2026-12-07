shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

// Tapered two-layer trail ribbon (UV.x across width, UV.y head to tail).
uniform vec3 core_color : source_color = vec3(1.0, 0.92, 0.56);
uniform vec3 sheath_color : source_color = vec3(0.32, 0.12, 0.03);
uniform float opacity : hint_range(0.0, 1.0) = 0.88;

void fragment() {
	float along = clamp(UV.y, 0.0, 1.0);
	float across = abs(UV.x - 0.5) * 2.0; // 0 at center, 1 at ribbon border
	float width_taper = 1.0 - along * 0.85;
	float norm_across = across / max(width_taper, 0.08);
	if (norm_across >= 1.0) {
		discard;
	}

	float tail_fade = pow(clamp(1.0 - along, 0.0, 1.0), 1.45);
	float core_mask = 1.0 - smoothstep(0.18, 0.58, norm_across);
	float sheath_mask = 1.0 - smoothstep(0.55, 1.0, norm_across);

	float alpha = sheath_mask * tail_fade * opacity;
	if (alpha <= 0.01) {
		discard;
	}

	vec3 col = mix(sheath_color, core_color * 1.25, core_mask);
	ALBEDO = col;
	ALPHA = alpha;
}
