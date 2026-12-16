shader_type spatial;
render_mode unshaded, cull_front, depth_draw_never, shadows_disabled;

uniform vec4 outline_color : source_color = vec4(0.03, 0.03, 0.04, 1.0);
uniform float outline_thickness : hint_range(0.001, 0.1) = 0.012;
uniform float depth_threshold : hint_range(0.001, 2.0) = 0.015;
uniform float view_depth_bias : hint_range(0.0, 0.05) = 0.008;

void vertex() {
	float model_scale = max(length(MODEL_MATRIX[0].xyz), 0.0001);
	vec3 world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float cam_dist = length(CAMERA_POSITION_WORLD - world_pos);
	float zoom_scale = clamp(cam_dist / 15.0, 0.45, 2.25);
	float world_extrude = outline_thickness * zoom_scale;
	vec3 cam_to_vert = normalize(world_pos - CAMERA_POSITION_WORLD + vec3(0.00001));
	vec3 local_push = (inverse(mat3(MODEL_MATRIX)) * cam_to_vert) * (view_depth_bias * zoom_scale);
	VERTEX += (NORMAL * (world_extrude / model_scale)) + local_push;
}

void fragment() {
	ALBEDO = outline_color.rgb;
}
