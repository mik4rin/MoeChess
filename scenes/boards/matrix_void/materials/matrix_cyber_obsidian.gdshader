shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D arch_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D arch_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D arch_rough : hint_roughness_r, filter_linear_mipmap, repeat_enable;

varying vec3 v_pos;
varying vec3 v_nrm;

void vertex() {
	v_pos = VERTEX;
	v_nrm = NORMAL;
}

void fragment() {
	vec3 alb = texture(arch_albedo, UV).rgb;
	vec3 nrm = texture(arch_normal, UV).rgb;
	float rgh = texture(arch_rough, UV).r;

	// Obsidian body with glowing emerald bevel edges and step nosings
	float ny = abs(v_nrm.y);
	float bevel_ring = smoothstep(0.16, 0.52, ny) * (1.0 - smoothstep(0.76, 0.95, ny));
	// Crisp thin horizontal glow strips on vertical step risers (every 0.20m)
	float step_line = (1.0 - smoothstep(0.55, 0.85, ny)) * smoothstep(0.88, 0.98, fract(v_pos.y * 5.0 + 0.05));
	// Subtle emerald circuit trace highlight from albedo green excess
	float trace = clamp((alb.g - alb.r * 1.35) * 3.8, 0.0, 1.0);

	ALBEDO = vec3(0.014, 0.022, 0.017) + alb * 0.28;
	NORMAL_MAP = nrm;
	NORMAL_MAP_DEPTH = 1.25;
	ROUGHNESS = 0.24 + 0.46 * rgh;
	METALLIC = 0.48;
	EMISSION = vec3(0.05, 0.98, 0.30) * (bevel_ring * 1.15 + step_line * 0.95 + trace * 0.35);
}
