shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D metal_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D metal_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D metal_rough : hint_roughness_r, filter_linear_mipmap, repeat_enable;

uniform vec3 base_tint : source_color = vec3(0.06, 0.98, 0.32);
uniform vec3 emission_tint : source_color = vec3(0.08, 1.0, 0.35);
uniform float emission_energy = 1.95;
uniform float scanline_speed = 3.5;

varying vec3 v_pos;

void vertex() {
	v_pos = VERTEX;
}

void fragment() {
	vec3 alb = texture(metal_albedo, UV).rgb;
	vec3 nrm = texture(metal_normal, UV).rgb;
	float rgh = texture(metal_rough, UV).r;

	// Upward-rolling retro CRT scanline shimmer across the digit
	float scan = 0.82 + 0.18 * sin(v_pos.y * 42.0 - TIME * scanline_speed * 6.0);
	float pulse = 0.90 + 0.10 * sin(TIME * 2.8);
	float fres = pow(1.0 - clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0), 2.2);

	ALBEDO = alb * base_tint;
	NORMAL_MAP = nrm;
	NORMAL_MAP_DEPTH = 1.05;
	ROUGHNESS = 0.20 + 0.38 * rgh;
	METALLIC = 0.45;
	EMISSION = emission_tint * emission_energy * scan * pulse * (0.78 + 0.65 * fres);
}
