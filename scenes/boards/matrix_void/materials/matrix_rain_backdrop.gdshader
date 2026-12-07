shader_type spatial;
render_mode unshaded, fog_disabled, cull_back, depth_draw_opaque;

uniform sampler2D glyph_atlas : source_color, filter_linear_mipmap, repeat_disable;
uniform float col_density = 46.0;
uniform float row_density = 26.0;
uniform float fall_speed = 9.5;
uniform float brightness = 1.35;
uniform float stream_coverage = 0.72;
uniform float time_offset = 0.0;
uniform bool opaque_black_void = true;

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
	// UV.x wraps around cylinder; UV.y increases downward
	vec2 grid = vec2(UV.x * col_density, UV.y * row_density);
	vec2 cell_id = floor(grid);
	vec2 cell_uv = fract(grid);

	float col_seed = hash11(cell_id.x * 31.73 + time_offset * 7.13);
	float active_col = step(1.0 - stream_coverage, col_seed);

	// Single falling drop per active column with dark void spacing
	float spd1 = fall_speed * (0.62 + 0.82 * hash11(cell_id.x * 19.19 + time_offset));
	float cycle1 = floor(36.0 + 26.0 * hash11(cell_id.x * 47.23 + time_offset));
	float trail1 = floor(9.0 + 10.0 * hash11(cell_id.x * 61.11 + time_offset));
	float phase1 = hash11(cell_id.x * 83.71 + time_offset) * cycle1;
	float head1 = floor((TIME + time_offset) * spd1 + phase1);
	float behind1 = mod(head1 - cell_id.y, cycle1);

	float trail = ((behind1 <= trail1) ? pow(clamp(1.0 - behind1 / max(trail1, 1.0), 0.0, 1.0), 1.55) : 0.0) * active_col;
	float head = ((behind1 < 0.5) ? 1.0 : 0.0) * active_col;

	// Rapid per-frame random glyph mutation
	float ms_tick = floor(TIME * 120.0 + hash12(cell_id) * 97.0);
	float fast_seed = hash12(cell_id + vec2(ms_tick * 0.173, mod(ms_tick * 1.37, 113.0)));
	float glyph_idx = floor(fast_seed * 64.0);

	// Shape-conforming 2D glyph glow along character strokes
	vec2 g = sample_glyph(glyph_idx, cell_uv);
	float shape = g.r * 1.05 + g.g * 0.34;

	// Soft vertical fade at top and bottom cylinder rims
	float v_norm = clamp(UV.y, 0.0, 1.0);
	float rim_fade = smoothstep(0.0, 0.05, v_norm) * (1.0 - smoothstep(0.93, 1.0, v_norm));

	vec3 emerald = vec3(0.04, 0.94, 0.28);
	vec3 deep_g = vec3(0.01, 0.38, 0.10);
	vec3 head_white = vec3(0.82, 0.98, 0.86);

	vec3 rain_col = mix(deep_g, emerald, clamp(trail * 1.25, 0.0, 1.0));
	rain_col = mix(rain_col, head_white, head);

	float intensity = shape * (trail * 0.92 + head * 1.35) * brightness * rim_fade;
	vec3 bg_col = opaque_black_void ? vec3(0.002, 0.006, 0.003) : vec3(0.0);
	ALBEDO = bg_col + rain_col * intensity;
	if (!opaque_black_void) {
		ALPHA = clamp(intensity * 0.95, 0.0, 1.0);
	}
}
