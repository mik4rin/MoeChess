shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_lambert, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D roughness_tex : filter_linear_mipmap, repeat_enable;
uniform sampler2D fissure_noise_tex : filter_linear_mipmap, repeat_enable;

uniform vec3 white_tint : source_color = vec3(0.93, 0.91, 0.90);
uniform vec3 fissure_core_void : source_color = vec3(0.02, 0.004, 0.008);
uniform vec3 fissure_wall_color : source_color = vec3(0.18, 0.14, 0.16);
uniform vec3 fissure_lip_dust : source_color = vec3(0.56, 0.50, 0.52);
uniform vec3 edge_char_color : source_color = vec3(0.11, 0.035, 0.05);
uniform vec3 crack_crimson_deep : source_color = vec3(0.62, 0.02, 0.04);
uniform vec3 crack_crimson_bright : source_color = vec3(1.0, 0.12, 0.09);
uniform vec3 crack_crimson_hot : source_color = vec3(1.0, 0.55, 0.34);

uniform float uv_tiling = 6.0;
uniform float normal_depth : hint_range(0.0, 2.0) = 0.95;
uniform float parallax_depth : hint_range(0.0, 0.6) = 0.22;
uniform float pulse_speed : hint_range(0.2, 6.0) = 2.15;
uniform float glow_intensity : hint_range(0.5, 5.0) = 2.85;
instance uniform float combat_calm : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_local_pos;
varying vec3 v_world_pos;

void vertex() {
	v_local_pos = VERTEX;
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

// Returns vec2(perpendicular_dist, along_t_0_to_1) for segment a->b
vec2 seg_dist_t(vec2 p, vec2 a, vec2 b) {
	vec2 pa = p - a;
	vec2 ba = b - a;
	float len2 = max(dot(ba, ba), 0.0001);
	float t = clamp(dot(pa, ba) / len2, 0.0, 1.0);
	return vec2(length(pa - ba * t), t);
}

// True 2D multi-octave rocky warp sampled from seamless Perlin noise
vec2 sample_rock_warp(vec2 p) {
	vec2 n1 = texture(fissure_noise_tex, p * 0.11 + vec2(0.17, 0.41)).rg;
	vec2 n2 = texture(fissure_noise_tex, p * 0.29 + vec2(0.63, 0.19)).rg;
	vec2 n3 = texture(fissure_noise_tex, p * 0.72 + vec2(0.29, 0.83)).rg;
	vec2 raw = (n1 - 0.5) * 0.78 + (n2 - 0.5) * 0.36 + (n3 - 0.5) * 0.15;
	return raw;
}

// Jagged crack segment; taper_mode 0 = both ends, 1 = root to tip
float crack_seg(vec2 p, vec2 w2, vec2 a, vec2 b, float base_w, float warp_amp, float width_n, int taper_mode) {
	vec2 dir = normalize(b - a);
	vec2 perp = vec2(-dir.y, dir.x);
	// Warp along both axes so any crack angle kinks jaggedly
	vec2 wp = p + perp * (w2.x * warp_amp) + dir * (w2.y * warp_amp * 0.45);
	vec2 dt = seg_dist_t(wp, a, b);
	float dist = dt.x;
	float t = dt.y;

	float taper;
	if (taper_mode == 1) {
		// Thick root at a (t=0), razor needle taper at tip b (t=1)
		taper = pow(clamp(1.0 - t, 0.0, 1.0), 1.35) * smoothstep(0.0, 0.08, t + 0.06);
	} else {
		// Sharp needle points at BOTH ends with slight uneven pinching
		taper = pow(sin(t * 3.14159265), 0.78);
	}
	float mod_w = base_w * max(0.015, taper) * mix(0.48, 1.38, width_n);
	return 1.0 - smoothstep(mod_w * 0.18, mod_w, dist);
}

// Evaluates ground fissures and edge cracks; returns vec2(depth, phase)
vec2 sample_fissure_field(vec2 p) {
	bool in_c1 = (p.x >= -11.8 && p.x <= -4.9 && p.y >= 2.1 && p.y <= 8.3);
	bool in_c2 = (p.x >= 3.7 && p.x <= 11.0 && p.y >= -6.1 && p.y <= -0.5);
	bool in_c3 = (p.x >= -5.0 && p.x <= 0.8 && p.y >= -9.6 && p.y <= -4.6);
	bool in_c4 = (p.x >= 6.2 && p.x <= 12.5 && p.y >= 5.0 && p.y <= 9.8);
	bool in_c5 = (p.x >= -12.3 && p.x <= -6.6 && p.y >= -7.4 && p.y <= -2.2);
	bool in_c6 = (p.x >= -0.7 && p.x <= 4.7 && p.y >= 0.5 && p.y <= 4.8);
	bool in_c7 = (abs(p.x) >= 12.0 || abs(p.y) >= 10.5);
	if (!(in_c1 || in_c2 || in_c3 || in_c4 || in_c5 || in_c6 || in_c7)) {
		return vec2(0.0);
	}

	float wn = texture(fissure_noise_tex, p * 0.38 + vec2(0.31, 0.77)).r;
	vec2 w2 = sample_rock_warp(p);
	float f = 0.0;
	float phase = 0.0;

	// 1. SW 3-way impact rift with asymmetric needle forks
	if (in_c1) {
		float c = 0.0;
		c = max(c, crack_seg(p, w2, vec2(-10.1, 3.3), vec2(-8.1, 4.7), 0.25, 0.62, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(-8.3, 4.6), vec2(-6.1, 5.2), 0.22, 0.58, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(-8.2, 4.6), vec2(-7.4, 7.1), 0.16, 0.52, wn, 1));
		c = max(c, crack_seg(p, w2, vec2(-9.0, 4.1), vec2(-10.6, 5.3), 0.11, 0.42, wn, 1));
		if (c > f) { f = c; phase = 0.4; }
	}

	// 2. NE zig-zag fault with hairline splinters
	if (in_c2) {
		float c = 0.0;
		c = max(c, crack_seg(p, w2, vec2(4.9, -4.8), vec2(6.9, -3.5), 0.22, 0.55, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(6.7, -3.6), vec2(8.1, -4.2), 0.24, 0.54, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(7.9, -4.1), vec2(9.8, -2.3), 0.19, 0.52, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(7.0, -3.6), vec2(6.3, -1.7), 0.12, 0.48, wn, 1));
		c = max(c, crack_seg(p, w2, vec2(8.3, -3.8), vec2(9.7, -4.9), 0.10, 0.40, wn, 1));
		if (c > f) { f = c; phase = 1.9; }
	}

	// 3. North-center crescent fracture arc
	if (in_c3) {
		float c = 0.0;
		c = max(c, crack_seg(p, w2, vec2(-3.8, -8.4), vec2(-2.1, -7.2), 0.18, 0.48, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(-2.3, -7.3), vec2(-0.4, -7.4), 0.16, 0.44, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(-2.2, -7.3), vec2(-2.9, -5.8), 0.10, 0.40, wn, 1));
		if (c > f) { f = c; phase = 3.2; }
	}

	// 4. SE twin offset cracks with fracture bridge
	if (in_c4) {
		float c = 0.0;
		c = max(c, crack_seg(p, w2, vec2(7.6, 6.2), vec2(10.4, 7.3), 0.20, 0.54, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(8.9, 7.6), vec2(11.3, 8.6), 0.14, 0.46, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(9.2, 6.9), vec2(9.5, 7.9), 0.11, 0.36, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(8.3, 6.5), vec2(7.4, 8.2), 0.09, 0.42, wn, 1));
		if (c > f) { f = c; phase = 4.5; }
	}

	// 5. NW Jagged Forked Scarring (compact sharp claw-like split)
	if (in_c5) {
		float c = 0.0;
		c = max(c, crack_seg(p, w2, vec2(-11.1, -6.2), vec2(-9.2, -4.9), 0.19, 0.50, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(-9.4, -5.0), vec2(-7.8, -5.4), 0.13, 0.42, wn, 1));
		c = max(c, crack_seg(p, w2, vec2(-9.5, -5.0), vec2(-9.9, -3.4), 0.11, 0.42, wn, 1));
		if (c > f) { f = c; phase = 5.4; }
	}

	// 6. Center-south narrow hairline fracture
	if (in_c6) {
		float c = 0.0;
		c = max(c, crack_seg(p, w2, vec2(0.5, 1.7), vec2(2.2, 2.7), 0.14, 0.46, wn, 0));
		c = max(c, crack_seg(p, w2, vec2(2.0, 2.6), vec2(3.5, 2.3), 0.11, 0.42, wn, 1));
		c = max(c, crack_seg(p, w2, vec2(1.4, 2.2), vec2(1.1, 3.6), 0.08, 0.36, wn, 1));
		if (c > f) { f = c; phase = 2.6; }
	}

	// 7. Outer perimeter cracks tearing inward from borders
	if (in_c7) {
		float c = 0.0;
		if (p.x < -12.0 && p.y < -7.0) {
			c = max(c, crack_seg(p, w2, vec2(-16.2, -10.8), vec2(-13.3, -9.8), 0.28, 0.62, wn, 1));
			c = max(c, crack_seg(p, w2, vec2(-14.6, -10.3), vec2(-13.8, -8.5), 0.14, 0.46, wn, 1));
		}
		if (p.x > 12.0 && p.y > 7.0) {
			c = max(c, crack_seg(p, w2, vec2(16.2, 10.6), vec2(13.2, 9.6), 0.28, 0.62, wn, 1));
			c = max(c, crack_seg(p, w2, vec2(14.5, 10.1), vec2(13.6, 8.3), 0.14, 0.46, wn, 1));
		}
		if (p.x < -12.0 && p.y > 10.0) {
			c = max(c, crack_seg(p, w2, vec2(-16.2, 12.2), vec2(-13.4, 11.3), 0.25, 0.58, wn, 1));
		}
		if (p.x > 12.0 && p.y < -10.0) {
			c = max(c, crack_seg(p, w2, vec2(16.2, -12.1), vec2(13.3, -11.2), 0.25, 0.58, wn, 1));
		}
		if (p.y < -10.5 && p.x < -4.0) {
			c = max(c, crack_seg(p, w2, vec2(-7.8, -14.3), vec2(-6.5, -11.7), 0.26, 0.58, wn, 1));
			c = max(c, crack_seg(p, w2, vec2(-7.1, -13.0), vec2(-5.5, -12.3), 0.12, 0.42, wn, 1));
		}
		if (p.y < -10.5 && p.x > 3.5) {
			c = max(c, crack_seg(p, w2, vec2(6.4, -14.3), vec2(5.1, -11.8), 0.26, 0.58, wn, 1));
		}
		if (p.y > 10.5 && p.x < -2.5) {
			c = max(c, crack_seg(p, w2, vec2(-5.2, 14.3), vec2(-3.9, 11.9), 0.24, 0.55, wn, 1));
		}
		if (p.y > 10.5 && p.x > 5.5) {
			c = max(c, crack_seg(p, w2, vec2(8.1, 14.3), vec2(6.9, 11.8), 0.25, 0.58, wn, 1));
		}
		if (c > f) { f = c; phase = 1.1; }
	}

	return vec2(clamp(f, 0.0, 1.0), phase);
}

void fragment() {
	vec2 p = v_local_pos.xz;
	vec2 tiled_uv = p / uv_tiling;
	vec2 detail_uv = p / (uv_tiling * 0.42);

	vec3 base_alb = texture(albedo_tex, tiled_uv).rgb;
	vec3 fine_alb = texture(albedo_tex, detail_uv).rgb;
	vec3 n_main = texture(normal_tex, tiled_uv).rgb;
	vec3 n_fine = texture(normal_tex, detail_uv).rgb;
	float rough_sample = texture(roughness_tex, tiled_uv).r;

	// Horizontal view-ray parallax offset for recessed fissure depth
	vec3 cam_world = INV_VIEW_MATRIX[3].xyz;
	vec3 to_cam = normalize(cam_world - v_world_pos);
	vec2 parallax_dir = -to_cam.xz / max(0.38, abs(to_cam.y));

	vec2 f0_data = sample_fissure_field(p);
	float f0 = f0_data.x;
	float phase = f0_data.y;

	// Skip parallax and gradient samples outside fissures
	float f_mid = 0.0;
	float f_deep = 0.0;
	vec2 crack_grad = vec2(0.0);
	if (f0 > 0.01) {
		f_mid = sample_fissure_field(p + parallax_dir * (parallax_depth * 0.45)).x;
		f_deep = sample_fissure_field(p + parallax_dir * parallax_depth).x;

		float eps = 0.035;
		float fx = sample_fissure_field(p + vec2(eps, 0.0)).x;
		float fz = sample_fissure_field(p + vec2(0.0, eps)).x;
		crack_grad = vec2(fx - f0, fz - f0) * 18.0;
	}

	// Layered fissure masks: chipped rim, opening, inner wall, deep core
	float outer_stress = smoothstep(0.02, 0.34, f0);
	float open_mouth = smoothstep(0.32, 0.56, f0);
	float deep_opening = smoothstep(0.46, 0.78, min(f0, mix(f_mid, f_deep, 0.65)));
	float inner_wall = clamp(open_mouth * (1.0 - deep_opening * 0.85), 0.0, 1.0);

	// Flowing energy noise and pulsing waves inside the core
	float pulse = 0.0;
	vec3 core_glow_col = vec3(0.0);
	float core_mask = 0.0;
	float wall_bounce = 0.0;
	if (f0 > 0.01) {
		vec2 deep_p = p + parallax_dir * (parallax_depth * 1.15);
		float flow_a = texture(fissure_noise_tex, deep_p * 0.55 + vec2(TIME * 0.08, -TIME * 0.11)).r;
		float flow_b = texture(fissure_noise_tex, deep_p * 1.25 + vec2(-TIME * 0.14, TIME * 0.09)).r;
		float veins = smoothstep(0.28, 0.84, flow_a * 0.58 + flow_b * 0.42);
		float hot_filaments = pow(clamp(flow_a * flow_b * 2.4, 0.0, 1.0), 2.4);

		float breath = 0.56 + 0.44 * sin(TIME * pulse_speed + phase);
		float surge_wave = 0.72 + 0.28 * sin(dot(p, vec2(0.55, 0.42)) * 1.15 - TIME * (pulse_speed * 1.35) + flow_a * 3.8);
		pulse = breath * surge_wave;

		// Layered crimson glow from deep veins to hot knots and wall bounce
		core_glow_col = mix(crack_crimson_deep, crack_crimson_bright, veins);
		core_glow_col = mix(core_glow_col, crack_crimson_hot, hot_filaments * (0.45 + 0.55 * breath));
		core_mask = deep_opening * (0.35 + 0.65 * veins);
		// Soft crimson underglow reflected onto the steep dark inner crack walls
		wall_bounce = inner_wall * (0.14 + 0.24 * f_mid) * (0.65 + 0.35 * flow_a);
	}

	// Outer perimeter fracture darkening
	vec2 edge_ratio = abs(p) / vec2(15.947, 14.0);
	float edge_max = max(edge_ratio.x, edge_ratio.y);
	float edge_fracture = smoothstep(0.92, 1.00, edge_max);
	float side_cliff = smoothstep(-0.04, -0.28, v_local_pos.y);

	// Slightly soften center floor contrast for unit and spell clarity
	float cx = 1.0 - smoothstep(12.2, 14.8, abs(p.x));
	float cz = 1.0 - smoothstep(10.0, 12.8, abs(p.y));
	float combat_zone = cx * cz;
	float stone_value_scale = mix(1.0, 0.84 - combat_calm * 0.12, combat_zone);
	float crack_soften = mix(1.0, 0.72 - combat_calm * 0.14, combat_zone);

	// Compose multi-layered non-flat albedo
	vec3 stone_col = mix(base_alb, fine_alb, 0.28) * white_tint * stone_value_scale;
	// Subtle chipped dusty edge just outside the crack mouth
	stone_col = mix(stone_col, fissure_lip_dust * stone_value_scale, outer_stress * (1.0 - open_mouth) * 0.48 * crack_soften);
	// Dark basalt wall descending into the crack
	vec3 wall_col = fissure_wall_color * (0.55 + 0.65 * fine_alb.r) * (0.65 + 0.35 * (1.0 - f_mid));
	stone_col = mix(stone_col, wall_col, inner_wall * 0.86 * crack_soften);
	// Deepest abyssal chasm floor
	stone_col = mix(stone_col, fissure_core_void, deep_opening * 0.88 * crack_soften);
	stone_col = mix(stone_col, edge_char_color, clamp(edge_fracture * 0.55 + side_cliff * 0.82, 0.0, 0.92));

	float side_edge_ember = side_cliff * smoothstep(0.58, 0.85, 1.0 - rough_sample) * 0.35 * (0.7 + 0.3 * sin(TIME * 1.8));
	float emit_calm = mix(1.0, 1.0 - combat_calm * 0.32, combat_zone);

	vec3 emit = (core_glow_col * core_mask * glow_intensity * pulse
		+ crack_crimson_bright * wall_bounce * (0.75 * pulse)) * emit_calm
		+ crack_crimson_deep * side_edge_ember;

	// Carved crack wall normals for directional lip lighting
	vec3 base_n = mix(n_main, n_fine, 0.35) * 2.0 - 1.0;
	vec3 wall_n = vec3(crack_grad.x, crack_grad.y, 0.0) * (1.0 - deep_opening * 0.55);
	vec3 carved_n = normalize(vec3(base_n.x + wall_n.x, base_n.y + wall_n.y, max(0.22, base_n.z)));

	ALBEDO = stone_col;
	NORMAL_MAP = carved_n * 0.5 + 0.5;
	NORMAL_MAP_DEPTH = normal_depth;
	ROUGHNESS = clamp(mix(rough_sample, 0.94, outer_stress * 0.55) - deep_opening * 0.42, 0.28, 0.98);
	METALLIC = 0.03 + inner_wall * 0.10;
	EMISSION = emit;
}
