shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_opaque, cull_back, shadows_disabled, fog_disabled;

// High-contrast projectile orb: luminous core with dark rim.
uniform vec3 core_color : source_color = vec3(1.0, 0.96, 0.72);
uniform vec3 mid_color : source_color = vec3(1.0, 0.74, 0.18);
uniform vec3 rim_color : source_color = vec3(0.24, 0.08, 0.02);

void fragment() {
	float ndotv = clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0);
	float rim_t = smoothstep(0.52, 0.18, ndotv);
	float core_t = smoothstep(0.56, 0.92, ndotv);

	vec3 col = mix(mid_color, core_color * 1.35, core_t);
	col = mix(col, rim_color, rim_t * 0.92);
	ALBEDO = col;
}
