shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D glyph_atlas : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D deck_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D deck_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D deck_rough : hint_roughness_r, filter_linear_mipmap, repeat_enable;

uniform float tile_size = 1.60;
uniform float char_size = 0.40;
uniform float type_speed = 6.2;
uniform float normal_strength : hint_range(0.0, 2.0) = 1.15;
instance uniform float combat_calm : hint_range(0.0, 1.0) = 0.0;

varying vec3 local_pos;
varying vec3 local_nrm;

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
	// Zero outside [0,1] to prevent bleeding into neighbor atlas glyphs
	if (cell_uv.x < 0.01 || cell_uv.x > 0.99 || cell_uv.y < 0.01 || cell_uv.y > 0.99) {
		return vec2(0.0);
	}
	float idx = mod(floor(glyph_idx), 64.0);
	float col = mod(idx, 8.0);
	float row = floor(idx / 8.0);
	vec2 pad_uv = clamp(cell_uv, vec2(0.03), vec2(0.97));
	vec2 atlas_uv = (vec2(col, row) + pad_uv) / 8.0;
	return texture(glyph_atlas, atlas_uv).rg;
}

// Returns (trail, head_pulse, glyph_idx) for a 1D typewriter lane
vec3 eval_typewriter_lane(float lane_id, float axis_coord, float seed_offset) {
	float lane_h = hash11(lane_id * 17.31 + seed_offset);
	// Activate ~22% of lanes so units and VFX stay readable
	if (lane_h < 0.78) {
		return vec3(0.0);
	}
	float dir = (hash11(lane_id * 43.17 + seed_offset + 7.1) > 0.5) ? 1.0 : -1.0;
	float speed = type_speed * (0.68 + 0.58 * hash11(lane_id * 29.7 + seed_offset + 19.3));
	float cycle_len = floor(34.0 + 22.0 * hash11(lane_id * 11.9 + seed_offset + 3.7));
	float trail_len = floor(6.0 + 6.0 * hash11(lane_id * 53.3 + seed_offset + 5.9));
	float phase = hash11(lane_id * 91.1 + seed_offset + 13.7) * cycle_len;

	// Cell-by-cell typing head advancing along dir (+1 or -1)
	float travel_pos = axis_coord * dir;
	float head_step = floor(TIME * speed + phase);
	float behind = mod(head_step - travel_pos, cycle_len);

	if (behind > trail_len) {
		return vec3(0.0);
	}

	float is_head = 1.0 - step(0.5, behind);
	float fade = pow(clamp(1.0 - behind / max(trail_len, 1.0), 0.0, 1.0), 1.45);

	// Lock typed characters; rapidly glitch the newest 2 cells
	float cycle_id = floor((TIME * speed + phase - behind) / cycle_len);
	float fast_glitch = (behind < 1.5) ? floor(TIME * 32.0) : floor(TIME * 1.4 + hash11(axis_coord * 19.7 + lane_id * 3.1) * 4.0);
	float g_seed = hash12(vec2(axis_coord + cycle_id * 13.0, lane_id * 7.0 + fast_glitch * 0.37 + seed_offset));
	float glyph_idx = floor(g_seed * 64.0);

	return vec3(fade, is_head, glyph_idx);
}

void vertex() {
	local_pos = VERTEX;
	local_nrm = NORMAL;
}

void fragment() {
	vec2 xz = local_pos.xz;
	float is_top = smoothstep(0.65, 0.92, local_nrm.y);

	// 1. Checkered Square Tile Pattern (world-aligned 1.60m squares)
	vec2 tile_id = floor(xz / tile_size);
	vec2 tile_coord = xz / tile_size;
	vec2 tile_uv = fract(tile_coord);
	vec2 tile_dx = dFdx(tile_coord);
	vec2 tile_dy = dFdy(tile_coord);
	float checker = mod(tile_id.x + tile_id.y, 2.0);

	// Sample carbon-etched PBR textures per tile
	vec3 tex_alb = textureGrad(deck_albedo, tile_uv, tile_dx, tile_dy).rgb;
	vec3 tex_nrm = textureGrad(deck_normal, tile_uv, tile_dx, tile_dy).rgb;
	float tex_rgh = textureGrad(deck_rough, tile_uv, tile_dx, tile_dy).r;

	// Obsidian/emerald checker; soften central contrast during combat
	float cz_x = 1.0 - smoothstep(12.2, 14.8, abs(xz.x));
	float cz_z = 1.0 - smoothstep(10.0, 12.8, abs(xz.y));
	float combat_zone = cz_x * cz_z;
	float calm_mix = combat_calm * combat_zone;

	vec3 dark_sq = vec3(0.008, 0.014, 0.010) + tex_alb * 0.14;
	vec3 light_sq = vec3(0.020, 0.036, 0.026) + tex_alb * 0.22;
	vec3 mid_sq = mix(dark_sq, light_sq, 0.42);
	vec3 board_col = mix(mix(dark_sq, light_sq, checker), mid_sq, calm_mix * 0.35);

	// Crisp subtle square border bevel + muted emerald circuit seam
	vec2 edge_d = min(tile_uv, 1.0 - tile_uv);
	float min_edge = min(edge_d.x, edge_d.y);
	float seam_aa = max(max(fwidth(tile_coord.x), fwidth(tile_coord.y)), 0.0001);
	float seam_line = (1.0 - smoothstep(0.0115 - seam_aa * 0.5, 0.0115 + seam_aa * 0.5, min_edge)) * min(1.0, 0.023 / seam_aa);
	float corner_node = (1.0 - smoothstep(0.012, 0.038, length(edge_d))) * 0.45;

	// Sleek restrained outer deck neon border hairline (never glaring)
	float border_dist = max(abs(xz.x) - 15.82, abs(xz.y) - 13.86);
	float outer_trim = smoothstep(-0.06, 0.01, border_dist) * (1.0 - smoothstep(0.07, 0.18, border_dist));
	float skirt_glow = (1.0 - is_top) * smoothstep(-0.76, -0.56, local_pos.y) * (1.0 - smoothstep(-0.36, -0.18, local_pos.y));

	// 2. Bidirectional horizontal and vertical typewriter streams
	vec2 char_cell = floor(xz / char_size);
	vec2 char_uv = fract(xz / char_size);

	vec3 h_stream = eval_typewriter_lane(char_cell.y, char_cell.x, 11.7);
	vec3 v_stream = eval_typewriter_lane(char_cell.x, char_cell.y, 137.3);

	float h_strength = h_stream.x * (1.0 + h_stream.y * 0.9);
	float v_strength = v_stream.x * (1.0 + v_stream.y * 0.9);

	float use_h = step(v_strength, h_strength);
	vec3 win = mix(v_stream, h_stream, use_h);

	// 3. Shape-conforming 2D glyph glow along glyph strokes
	float glyph_core = 0.0;
	float shape_glow = 0.0;
	if (win.x > 0.001) {
		vec2 c_rg = sample_glyph(win.z, char_uv);
		glyph_core = c_rg.r;
		// Tight phosphor halo sampled along glyph strokes
		float g_halo = c_rg.g * 0.50;
		g_halo += sample_glyph(win.z, char_uv + vec2(0.075, 0.0)).g * 0.125;
		g_halo += sample_glyph(win.z, char_uv - vec2(0.075, 0.0)).g * 0.125;
		g_halo += sample_glyph(win.z, char_uv + vec2(0.0, 0.075)).g * 0.125;
		g_halo += sample_glyph(win.z, char_uv - vec2(0.0, 0.075)).g * 0.125;
		shape_glow = clamp(g_halo, 0.0, 1.0);
	}

	// Subtle checker modulation so tiles stay legible under text
	float sq_mod = mix(0.84, 1.06, checker);
	vec3 green_body = vec3(0.04, 0.86, 0.26);
	vec3 green_head = vec3(0.56, 0.96, 0.68);
	vec3 typed_col = mix(green_body, green_head, win.y);

	// Subtle phosphor spill onto tile bevels and seams under strokes
	vec3 surf_nrm = normalize(vec3((tex_nrm.rg * 2.0 - 1.0) * normal_strength, 1.0));
	float relief_catch = 0.65 + 0.35 * clamp(surf_nrm.z, 0.0, 1.0);
	vec3 stroke_spill = mix(vec3(0.03, 0.72, 0.22), vec3(0.28, 0.92, 0.44), win.y)
		* shape_glow * win.x * (0.26 + win.y * 0.22 + seam_line * 0.35) * relief_catch;

	// Sleek retro blinking typewriter underline cursor
	float cursor_bar = win.y * step(0.82, char_uv.y) * step(0.14, char_uv.x) * step(char_uv.x, 0.86) * (0.65 + 0.35 * sin(TIME * 32.0));

	float glyph_calm = mix(1.0, 0.66, calm_mix);
	vec3 top_emission = vec3(0.0);
	top_emission += vec3(0.014, 0.22, 0.07) * (seam_line * 0.18 + corner_node * 0.22) * mix(1.0, 0.72, calm_mix);
	top_emission += stroke_spill * glyph_calm;
	top_emission += typed_col * (glyph_core * win.x * sq_mod * (0.56 + win.y * 0.36) + cursor_bar * 0.34) * glyph_calm;
	top_emission += vec3(0.04, 0.76, 0.24) * outer_trim * 0.48;

	// Beveled side skirt with dark casing and green power band
	vec3 skirt_col = vec3(0.010, 0.018, 0.013) + tex_alb * 0.18;
	vec3 skirt_em = vec3(0.04, 0.76, 0.24) * skirt_glow * 0.58 + vec3(0.04, 0.76, 0.24) * outer_trim * 0.48;

	ALBEDO = mix(skirt_col, board_col, is_top);
	EMISSION = mix(skirt_em, top_emission, is_top);
	NORMAL_MAP = tex_nrm;
	NORMAL_MAP_DEPTH = normal_strength;
	ROUGHNESS = mix(0.42, mix(0.36, 0.58, checker) * (0.72 + 0.45 * tex_rgh), is_top);
	METALLIC = mix(0.30, mix(0.22, 0.12, checker), is_top);
}
