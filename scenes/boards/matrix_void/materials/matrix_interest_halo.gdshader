shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, fog_disabled, cull_disabled;

uniform vec3 halo_color : source_color = vec3(0.08, 1.0, 0.36);
uniform float halo_strength = 1.15;

void vertex() {
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
		MAIN_CAM_INV_VIEW_MATRIX[0],
		MAIN_CAM_INV_VIEW_MATRIX[1],
		MAIN_CAM_INV_VIEW_MATRIX[2],
		MODEL_MATRIX[3]
	);
	MODELVIEW_MATRIX = MODELVIEW_MATRIX * mat4(
		vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0),
		vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0),
		vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0),
		vec4(0.0, 0.0, 0.0, 1.0)
	);
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float d = length(p);
	float core = exp(-d * d * 5.2);
	float outer = pow(clamp(1.0 - d, 0.0, 1.0), 2.4) * 0.55;
	float pulse = 0.86 + 0.14 * sin(TIME * 3.2);
	float alpha = (core + outer) * halo_strength * pulse;
	ALBEDO = halo_color * alpha * 1.4;
	ALPHA = clamp(alpha, 0.0, 1.0);
}
