shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D arch_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D arch_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D arch_rough : hint_roughness_r, filter_linear_mipmap, repeat_enable;
uniform sampler2D glyph_atlas : source_color, filter_linear_mipmap, repeat_disable;

uniform float edge_glow_strength = 1.65;
uniform float code_glow_strength = 0.58;

instance uniform float phase_progress : hint_range(0.0, 1.0) = 1.0;
instance uniform float phase_seed = 0.0;

varying vec3 v_local_pos;
varying vec3 v_local_nrm;

float hash11(float p) {
	p = fract(p * 0.1031);
	p *= p + 33.33;
	p *= p + p;
	return fract(p);
}

float hash12(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

vec2 sample_glyph(float glyph_idx, vec2 cell_uv) {
	float idx = mod(floor(glyph_idx), 64.0);
	float col = mod(idx, 8.0);
	float row = floor(idx / 8.0);
	vec2 pad_uv = clamp(cell_uv, vec2(0.04), vec2(0.96));
	vec2 atlas_uv = (vec2(col, row) + pad_uv) / 8.0;
	return texture(glyph_atlas, atlas_uv).rg;
}

void vertex() {
	v_local_pos = VERTEX;
	v_local_nrm = NORMAL;
}

void fragment() {
	if (phase_progress <= 0.002) {
		discard;
	}

	// Column-quantized symbol wipe across debris during phase transitions
	float in_transition = smoothstep(0.995, 0.96, phase_progress);
	vec2 col_id = floor(v_local_pos.xz * 2.4 + vec2(phase_seed * 3.1, phase_seed * 1.7));
	float col_jit = hash12(col_id) * 0.42;
	float norm_y = clamp((v_local_pos.y + 1.35) / 3.10, 0.0, 1.0);
	float wipe_val = norm_y * 0.68 + col_jit;
	float cutoff = mix(-0.18, 1.24, phase_progress);
	float dist_to_front = cutoff - wipe_val;

	if (in_transition > 0.001 && dist_to_front < 0.0) {
		discard;
	}

	vec3 alb = texture(arch_albedo, UV).rgb;
	vec3 nrm = texture(arch_normal, UV).rgb;
	float rgh = texture(arch_rough, UV).r;

	// Highlight beveled rims strictly on sculpted ridges and chamfer edges
	float ny = abs(v_local_nrm.y);
	float bevel_edge = smoothstep(0.18, 0.62, ny) * (1.0 - smoothstep(0.76, 0.96, ny));
	float top_lip = smoothstep(-0.14, 0.04, v_local_pos.y) * (1.0 - smoothstep(0.86, 0.98, ny));
	float neon_edge = clamp(bevel_edge * 1.22 + top_lip * 0.72, 0.0, 1.0);

	// Ambient subtle digital glyphs etched on upward-facing facets
	vec2 g_grid = v_local_pos.xz * 2.2;
	vec2 cid = floor(g_grid);
	vec2 cuv = fract(g_grid);
	float tick = floor(TIME * 6.0 + hash12(cid) * 20.0);
	float gidx = floor(hash12(cid + vec2(tick * 0.21, 3.7)) * 64.0);
	float g_val = sample_glyph(gidx, cuv).r * smoothstep(0.78, 0.96, v_local_nrm.y);
	float pulse = 0.55 + 0.45 * sin(TIME * 2.2 + cid.x * 0.8 + cid.y * 0.6);

	// Mutating glyph burn band illuminating the dissolve front
	vec3 phase_em = vec3(0.0);
	if (in_transition > 0.001) {
		float band = 1.0 - smoothstep(0.0, 0.42, dist_to_front);
		float hot_front = 1.0 - smoothstep(0.0, 0.11, dist_to_front);
		vec2 tri_uv = (abs(v_local_nrm.y) > 0.65) ? v_local_pos.xz : vec2(v_local_pos.x + v_local_pos.z, -v_local_pos.y);
		vec2 t_grid = tri_uv * 2.85;
		vec2 t_cell = floor(t_grid);
		vec2 t_uv = fract(t_grid);
		float fast_tick = floor(TIME * 38.0 + hash12(t_cell + vec2(phase_seed)) * 64.0);
		float t_glyph = floor(hash12(t_cell + vec2(fast_tick * 0.29, phase_seed * 5.3)) * 64.0);
		vec2 tg = sample_glyph(t_glyph, t_uv);
		float t_shape = tg.r * 1.35 + tg.g * 0.55;
		vec3 trail_col = mix(vec3(0.05, 0.96, 0.30), vec3(0.78, 1.0, 0.84), hot_front);
		phase_em = trail_col * in_transition * (band * (0.45 + t_shape * 2.2) + hot_front * 2.1);
	}

	ALBEDO = vec3(0.018, 0.032, 0.022) + alb * 0.52;
	NORMAL_MAP = nrm;
	NORMAL_MAP_DEPTH = 1.15;
	ROUGHNESS = 0.28 + 0.44 * rgh;
	METALLIC = 0.34;
	EMISSION = vec3(0.06, 1.0, 0.30) * neon_edge * edge_glow_strength
		+ vec3(0.04, 0.84, 0.26) * g_val * pulse * code_glow_strength
		+ phase_em;
}
