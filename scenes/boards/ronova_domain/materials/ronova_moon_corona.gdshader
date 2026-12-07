shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, shadows_disabled;

uniform sampler2D noise_tex : repeat_enable;
uniform vec3 inner_color : source_color = vec3(1.0, 0.16, 0.12);
uniform vec3 outer_color : source_color = vec3(0.65, 0.02, 0.05);
uniform float emission_strength = 1.9;

void vertex() {
	mat4 m = mat4(
		normalize(INV_VIEW_MATRIX[0]),
		normalize(INV_VIEW_MATRIX[1]),
		normalize(INV_VIEW_MATRIX[2]),
		MODEL_MATRIX[3]
	);
	MODELVIEW_MATRIX = VIEW_MATRIX * m;
	MODELVIEW_MATRIX = MODELVIEW_MATRIX * mat4(
		vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0),
		vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0),
		vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0),
		vec4(0.0, 0.0, 0.0, 1.0)
	);
}

void fragment() {
	vec2 c = UV - vec2(0.5);
	float d = length(c) * 2.0;
	float ang = atan(c.y, c.x) / 6.28318 + 0.5;
	float n = texture(noise_tex, vec2(ang * 3.0 + TIME * 0.04, d * 1.2 - TIME * 0.08)).r;
	float halo = smoothstep(1.0, 0.36, d) * smoothstep(0.28, 0.56, d);
	float wisps = mix(0.65, 1.35, n);
	vec3 col = mix(outer_color, inner_color, smoothstep(0.88, 0.42, d));
	ALBEDO = col * emission_strength;
	ALPHA = clamp(halo * wisps * 0.62, 0.0, 0.88);
}
