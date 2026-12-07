shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, unshaded, fog_disabled;

// Screen-space AA (fwidth) border outline shader for hex and bench grids
uniform vec4 outline_color : source_color = vec4(0.28, 0.82, 1.0, 0.56);
uniform float fill_ratio : hint_range(0.1, 0.95) = 0.56;
uniform float softness_px : hint_range(0.5, 2.5) = 1.15;

void fragment() {
	// UV.y maps 0.0 (inner edge) -> 0.5 (center) -> 1.0 (outer edge)
	float dist_from_center = abs(UV.y - 0.5);
	float half_fill = fill_ratio * 0.5;
	float fw = max(fwidth(dist_from_center), 0.0005);
	float aa_width = fw * softness_px;

	float edge_alpha = 1.0 - smoothstep(half_fill - aa_width, half_fill + aa_width, dist_from_center);
	if (edge_alpha <= 0.004) {
		discard;
	}

	// Subtle luminous core boost for translucent outline
	float core_boost = 1.0 + 0.16 * (1.0 - smoothstep(0.0, half_fill, dist_from_center));
	ALBEDO = outline_color.rgb * core_boost;
	ALPHA = outline_color.a * edge_alpha;
}
