shader_type spatial;
render_mode blend_add, depth_draw_never, cull_back, unshaded, fog_disabled;

// Volumetric glow shell hugging the 3D "1" / "0" voxel geometry.
uniform vec3 glow_color : source_color = vec3(0.08, 0.96, 0.34);
uniform float glow_strength : hint_range(0.0, 2.0) = 0.42;
uniform float shell_expand : hint_range(0.005, 0.12) = 0.036;

void vertex() {
	// Expand along face normal and radial axis to bridge flat voxel corners
	vec3 radial = normalize(VERTEX + vec3(0.0001));
	VERTEX += NORMAL * (shell_expand * 0.65) + radial * (shell_expand * 0.55);
}

void fragment() {
	float ndotv = clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0);
	// Soft rim falloff brightest along the silhouette, fading across faces
	float edge_glow = pow(1.0 - ndotv, 1.55) * 0.85 + 0.15;
	float pulse = 0.90 + 0.10 * sin(TIME * 2.8);
	float alpha = edge_glow * glow_strength * pulse;
	ALBEDO = glow_color * alpha;
	ALPHA = clamp(alpha, 0.0, 1.0);
}
