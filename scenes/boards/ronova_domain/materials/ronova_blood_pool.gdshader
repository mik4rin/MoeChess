shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, specular_schlick_ggx;

uniform sampler2D normal_tex : hint_normal, repeat_enable;
uniform vec3 deep_blood : source_color = vec3(0.18, 0.01, 0.015);
uniform vec3 bright_blood : source_color = vec3(0.95, 0.07, 0.08);
uniform float ripple_speed = 2.6;

void fragment() {
	vec2 c = UV - vec2(0.5);
	float dist = length(c) * 2.0;
	if (dist > 0.98) {
		discard;
	}
	float ring1 = sin(dist * 14.0 - TIME * ripple_speed) * 0.5 + 0.5;
	float ring2 = sin(dist * 22.0 - TIME * ripple_speed * 1.45) * 0.5 + 0.5;
	float ripple = (ring1 * 0.65 + ring2 * 0.35) * (1.0 - smoothstep(0.1, 0.96, dist));

	vec3 n_wave = texture(normal_tex, UV * 2.0 + vec2(TIME * 0.06, -TIME * 0.08)).rgb;
	ALBEDO = mix(deep_blood, bright_blood * 0.65, ripple * 0.6);
	NORMAL_MAP = n_wave;
	NORMAL_MAP_DEPTH = 0.65 + ripple * 0.6;
	ROUGHNESS = 0.12;
	METALLIC = 0.08;
	EMISSION = bright_blood * (0.45 + ripple * 1.35);
}
