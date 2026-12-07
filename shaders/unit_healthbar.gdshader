shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, depth_test_disabled, fog_disabled;

// Batched MultiMesh healthbar; INSTANCE_CUSTOM=(hp,mana,div,star+pulse).
uniform vec2 plate_px = vec2(140.0, 20.0);

// Appearance (driven from CombatUiStyle.cs).
uniform vec4 plate_bg : source_color = vec4(0.06, 0.07, 0.09, 0.95);
uniform vec4 outline_col : source_color = vec4(0.00, 0.00, 0.00, 1.00);
uniform vec4 hp_bg : source_color = vec4(0.08, 0.10, 0.12, 0.95);
uniform vec4 mana_bg : source_color = vec4(0.04, 0.06, 0.10, 0.95);
uniform vec4 mana_fill : source_color = vec4(0.06, 0.36, 0.76, 1.00);
uniform vec4 mana_fill_reaved : source_color = vec4(0.45, 0.82, 1.00, 1.00);
uniform vec4 star1 : source_color = vec4(0.82, 0.45, 0.15, 1.00); // Bronze
uniform vec4 star2 : source_color = vec4(0.78, 0.84, 0.90, 1.00); // Silver
uniform vec4 star3 : source_color = vec4(1.00, 0.78, 0.08, 1.00); // Gold
uniform float star3_pulse_period = 2.0;

const float COS_THETA = 0.70710678; // 1.0 / sqrt(2.0)

varying vec4 v_custom;

void vertex() {
	v_custom = INSTANCE_CUSTOM;
	vec4 p = MODELVIEW_MATRIX[3];
	MODELVIEW_MATRIX = mat4(
		vec4(1.0, 0.0, 0.0, 0.0),
		vec4(0.0, 1.0, 0.0, 0.0),
		vec4(0.0, 0.0, 1.0, 0.0),
		vec4(p.xyz, 1.0)
	);

	// Distance scale keeps healthbar size steady across camera zoom
	float cam_dist = length(p.xyz);
	float dist_scale = clamp(cam_dist / 28.5, 0.70, 1.25);
	VERTEX.xy *= dist_scale;
}

void fragment() {
	float hp_ratio = clamp(v_custom.x, 0.0, 1.0);
	float mana_ratio = clamp(v_custom.y, 0.0, 1.0);
	float div_u = v_custom.z;
	int star = clamp(int(floor(v_custom.w + 0.05)), 1, 3);
	float pulse = (star >= 3) ? (0.5 + 0.5 * sin(TIME * 6.2831853 / max(star3_pulse_period, 0.01))) : 0.0;
	vec4 hp_fill = vec4(COLOR.rgb, 1.0);
	float is_reaved = step(0.5, COLOR.a);
	vec4 active_mana_fill = mix(mana_fill, mana_fill_reaved, is_reaved);

	vec2 px = vec2(UV.x * plate_px.x, UV.y * plate_px.y);
	float midY = plate_px.y * 0.5;
	float dy = abs(px.y - midY);

	// Screen-space anti-aliasing pixel step
	float aa = clamp(length(fwidth(px)) * 0.707, 0.3, 1.5);

	// Outer silhouette: pointed left chevron cap and rectangular body
	float left_tip_x = 3.5;
	float left_edge_x = left_tip_x + dy;
	float d_left = (px.x - left_edge_x) * COS_THETA;
	float d_right = (plate_px.x - 2.0) - px.x;
	float d_top = px.y - 1.2;
	float d_bottom = (plate_px.y - 2.4) - px.y;
	float d_outer = min(min(d_left, d_right), min(d_top, d_bottom));

	if (d_outer < -aa) {
		discard;
	}

	vec4 col = plate_bg;

	// Badge area separator vertical bar
	float x_sep = 24.0;

	if (px.x < x_sep) {
		// BADGE AREA (Chevron rank + vertical divider bar)
		vec4 metal = star1;
		if (star == 2) metal = star2;
		if (star >= 3) metal = star3;

		// Specular bevel along chevron arm
		float bevel = 1.0 - dy / midY;
		vec4 lit_metal = mix(metal * 0.85, metal * 1.15, bevel);

		// Pulsing golden aura glow for star 3
		if (star >= 3) {
			float glow_rad = length(px - vec2(10.0, midY));
			float glow = clamp(1.0 - glow_rad / 20.0, 0.0, 1.0) * (0.25 + 0.40 * pulse);
			col = mix(col, vec4(1.0, 0.82, 0.15, 1.0), glow);
			lit_metal = mix(lit_metal, vec4(1.0, 0.98, 0.85, 1.0), 0.30 * pulse);
		}

		// Chevrons (1, 2, or 3 based on star level)
		float arm_w = 4.2;
		float arm_len = 7.5;
		for (int i = 0; i < 3; i++) {
			if (i >= star) break;
			float tipX = 0.0;
			if (star == 1) tipX = 8.5;
			else if (star == 2) tipX = 5.0 + float(i) * 6.5;
			else tipX = 3.5 + float(i) * 5.5;

			float d_out = (px.x - (tipX + dy)) * COS_THETA;
			float d_in = ((tipX + arm_w + dy) - px.x) * COS_THETA;
			float d_y = arm_len - dy;
			float d_chev = min(d_out, min(d_in, d_y));

			float chev_outer = smoothstep(-0.8 - aa, -0.8 + aa, d_chev);
			float chev_fill = smoothstep(-aa, aa, d_chev);

			if (chev_outer > 0.0) {
				col = mix(col, outline_col, chev_outer);
				col = mix(col, lit_metal, chev_fill);
			}
		}

		// Vertical divider bar at separator edge (matching Reference image)
		float d_sep = abs(px.x - (x_sep - 1.5));
		float sep_mask = 1.0 - smoothstep(1.0 - aa, 1.0 + aa, d_sep);
		col = mix(col, outline_col, sep_mask);
	} else {
		// RESOURCE BARS (HP + Mana)
		float bar_x0 = x_sep + 0.8;
		float bar_x1 = plate_px.x - 2.8;
		float bar_w = bar_x1 - bar_x0;

		float hp_top = 2.0;
		float hp_bottom = 12.2;
		float mana_top = 13.2;
		float mana_bottom = 18.0;

		if (px.y >= hp_top && px.y <= hp_bottom && px.x >= bar_x0 && px.x <= bar_x1) {
			// HP Bar
			float u = clamp((px.x - bar_x0) / bar_w, 0.0, 1.0);
			col = (u <= hp_ratio) ? hp_fill : hp_bg;

			// Anti-aliased vertical divider lines every 1200 HP
			if (div_u > 0.01 && div_u < 0.99) {
				for (float dt = div_u; dt < 0.98; dt += div_u) {
					float line_x = bar_x0 + dt * bar_w;
					float d_line = abs(px.x - line_x);
					float line_mask = 1.0 - smoothstep(1.1 - aa, 1.1 + aa, d_line);
					col = mix(col, outline_col, line_mask);
				}
			}
		} else if (px.y >= mana_top && px.y <= mana_bottom && px.x >= bar_x0 && px.x <= bar_x1) {
			// Mana Bar (solid deep blue, or lighter shade if reaved)
			float u = clamp((px.x - bar_x0) / bar_w, 0.0, 1.0);
			col = (u <= mana_ratio) ? active_mana_fill : mana_bg;
		} else {
			// Plate separator line between HP and Mana
			col = outline_col;
		}
	}

	// Crisp black outer border outline framing the entire resource bar
	float border_mask = 1.0 - smoothstep(1.4 - aa, 1.4 + aa, d_outer);
	col = mix(col, outline_col, border_mask);

	// Edge anti-aliasing
	float outer_alpha = smoothstep(-aa, aa, d_outer);
	col.a *= outer_alpha;

	if (col.a < 0.05) {
		discard;
	}

	ALBEDO = col.rgb;
	ALPHA = col.a;
}
