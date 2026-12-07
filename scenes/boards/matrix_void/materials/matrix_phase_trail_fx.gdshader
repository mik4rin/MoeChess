shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, fog_disabled;

uniform sampler2D glyph_atlas : source_color, filter_linear_mipmap, repeat_disable;

instance uniform float fx_strength : hint_range(0.0, 1.0) = 0.0;
instance uniform float fx_dir : hint_range(-1.0, 1.0) = 1.0; // +1 appearing (rising), -1 disappearing (falling)
instance uniform float fx_seed = 0.0;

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

void fragment() {
	if (fx_strength <= 0.005) {
		discard;
	}

	// Vertical Matrix symbol-trail streams around debris
	vec2 grid = vec2(UV.x * 16.0, UV.y * 8.0);
	vec2 cell_id = floor(grid);
	vec2 cell_uv = fract(grid);

	float spd = 9.0 + 7.0 * hash11(cell_id.x * 17.3 + fx_seed);
	float cycle = 10.0;
	float trail_len = 5.5;
	float phase = hash11(cell_id.x * 41.7 + fx_seed * 3.1) * cycle;
	float travel = (fx_dir >= 0.0) ? (8.0 - cell_id.y) : cell_id.y;
	float head_step = floor(TIME * spd + phase);
	float behind = mod(head_step - travel, cycle);

	float trail = (behind <= trail_len) ? pow(clamp(1.0 - behind / trail_len, 0.0, 1.0), 1.35) : 0.0;
	float head = 1.0 - step(0.5, behind);

	float fast_tick = floor(TIME * 48.0 + hash12(cell_id + vec2(fx_seed)) * 64.0);
	float glyph_idx = floor(hash12(cell_id + vec2(fast_tick * 0.23, fx_seed * 2.9)) * 64.0);
	vec2 g = sample_glyph(glyph_idx, cell_uv);
	// Shape-conforming glyph glow only (no circular blob)
	float glyph_shape = g.r * 1.08 + g.g * 0.36;

	float v_fade = smoothstep(0.0, 0.16, UV.y) * (1.0 - smoothstep(0.84, 1.0, UV.y));
	vec3 col = mix(vec3(0.05, 0.90, 0.28), vec3(0.74, 0.98, 0.80), head);
	float intensity = glyph_shape * (trail * 1.05 + head * 1.45) * v_fade * fx_strength;

	if (intensity <= 0.01) {
		discard;
	}
	ALBEDO = col * intensity * 1.15;
	ALPHA = clamp(intensity, 0.0, 1.0);
}
