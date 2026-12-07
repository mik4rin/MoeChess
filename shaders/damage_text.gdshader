shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, depth_test_disabled, shadows_disabled, fog_disabled;

// Batched damage glyph shader; INSTANCE_CUSTOM=UV rect, COLOR=tint+alpha.
uniform sampler2D atlas : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform vec2 atlas_size = vec2(1024.0, 1024.0);
uniform float outline_px = 1.5;
uniform vec4 outline_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);

varying vec4 v_uv;

void vertex() {
	v_uv = INSTANCE_CUSTOM;
}

float alpha_at(vec2 uv, vec2 lo, vec2 hi) {
	if (uv.x < lo.x || uv.x > hi.x || uv.y < lo.y || uv.y > hi.y) {
		return 0.0;
	}
	return texture(atlas, uv).a;
}

void fragment() {
	vec2 uv = v_uv.xy + UV * v_uv.zw;
	vec2 lo = v_uv.xy;
	vec2 hi = v_uv.xy + v_uv.zw;

	float a = texture(atlas, uv).a;

	vec3 glyph_col = COLOR.rgb;
	float lum = dot(glyph_col, vec3(0.2126, 0.7152, 0.0722));
	glyph_col = mix(vec3(lum), glyph_col, 1.25);

	if (outline_px <= 0.01) {
		if (a < 0.01) {
			discard;
		}
		ALBEDO = glyph_col;
		ALPHA = a * COLOR.a;
	} else if (a > 0.98) {
		ALBEDO = glyph_col;
		ALPHA = a * COLOR.a;
	} else {
		vec2 s = vec2(outline_px / atlas_size.x, outline_px / atlas_size.y);
		float o = 0.0;
		// 8 cardinal and diagonal outline samples
		o = max(o, alpha_at(uv + vec2( s.x, 0.0), lo, hi));
		o = max(o, alpha_at(uv + vec2(-s.x, 0.0), lo, hi));
		o = max(o, alpha_at(uv + vec2(0.0,  s.y), lo, hi));
		o = max(o, alpha_at(uv + vec2(0.0, -s.y), lo, hi));
		o = max(o, alpha_at(uv + vec2( s.x * 0.7071,  s.y * 0.7071), lo, hi));
		o = max(o, alpha_at(uv + vec2(-s.x * 0.7071, -s.y * 0.7071), lo, hi));
		o = max(o, alpha_at(uv + vec2( s.x * 0.7071, -s.y * 0.7071), lo, hi));
		o = max(o, alpha_at(uv + vec2(-s.x * 0.7071,  s.y * 0.7071), lo, hi));

		float outline_alpha = clamp(o * 1.5, 0.0, 1.0) * outline_color.a;
		float total_alpha = max(a, outline_alpha);

		if (total_alpha < 0.02) {
			discard;
		}

		vec3 final_col = mix(outline_color.rgb, glyph_col, a);
		ALBEDO = final_col;
		ALPHA = total_alpha * COLOR.a;
	}
}
