shader_type spatial;
render_mode blend_add, unshaded, cull_disabled, depth_draw_never, shadows_disabled;

uniform int shape : hint_enum("Soft Dot", "Flare", "Streak", "Ring") = 0;
uniform int facing : hint_enum("Camera", "Velocity") = 0;
uniform float emission_energy : hint_range(0.0, 20.0) = 3.0;
uniform float softness : hint_range(0.01, 1.0) = 0.6;
uniform float ring_width : hint_range(0.01, 1.0) = 0.15;

void vertex() {
	if (facing == 0) {
		float angle = INSTANCE_CUSTOM.x;
		mat4 world = mat4(normalize(INV_VIEW_MATRIX[0]), normalize(INV_VIEW_MATRIX[1]), normalize(INV_VIEW_MATRIX[2]), MODEL_MATRIX[3]);
		world *= mat4(
			vec4(cos(angle), -sin(angle), 0.0, 0.0),
			vec4(sin(angle), cos(angle), 0.0, 0.0),
			vec4(0.0, 0.0, 1.0, 0.0),
			vec4(0.0, 0.0, 0.0, 1.0));
		MODELVIEW_MATRIX = VIEW_MATRIX * world * mat4(
			vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0),
			vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0),
			vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0),
			vec4(0.0, 0.0, 0.0, 1.0));
	} else {
		vec3 position = MODEL_MATRIX[3].xyz;
		vec3 axis = MODEL_MATRIX[1].xyz;
		float axis_length = length(axis);
		axis = axis_length > 0.00001 ? axis / axis_length : vec3(0.0, 1.0, 0.0);
		vec3 side = cross(axis, normalize(CAMERA_POSITION_WORLD - position));
		float side_length = length(side);
		side = side_length > 0.0001 ? side / side_length : normalize(INV_VIEW_MATRIX[0].xyz);
		float scale = length(MODEL_MATRIX[0].xyz);
		mat4 world = mat4(vec4(side * scale, 0.0), vec4(axis * axis_length, 0.0), vec4(cross(side, axis) * scale, 0.0), vec4(position, 1.0));
		MODELVIEW_MATRIX = VIEW_MATRIX * world;
	}
	MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
}

float shape_mask(vec2 uv) {
	vec2 p = uv * 2.0 - 1.0;
	float radius = length(p);
	if (shape == 1) {
		float core = exp(-radius * radius * 9.0);
		float rays = max(exp(-abs(p.x) * 28.0) * (1.0 - abs(p.y)), exp(-abs(p.y) * 28.0) * (1.0 - abs(p.x)));
		return clamp(core + rays * 0.9, 0.0, 1.0);
	} else if (shape == 2) {
		return pow(clamp(1.0 - abs(p.x), 0.0, 1.0), 2.5) * pow(clamp(1.0 - abs(p.y), 0.0, 1.0), 0.6);
	} else if (shape == 3) {
		float distance = abs(radius - (1.0 - ring_width));
		return (1.0 - smoothstep(0.0, ring_width, distance)) * step(radius, 1.0);
	}
	return smoothstep(0.0, softness, clamp(1.0 - radius, 0.0, 1.0));
}

void fragment() {
	vec3 color = mix(pow((COLOR.rgb + vec3(0.055)) / 1.055, vec3(2.4)), COLOR.rgb / 12.92, lessThan(COLOR.rgb, vec3(0.04045)));
	ALBEDO = color * emission_energy;
	ALPHA = clamp(shape_mask(UV) * COLOR.a, 0.0, 1.0);
}
