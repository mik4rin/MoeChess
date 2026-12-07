shader_type spatial;
render_mode unshaded, fog_disabled, cull_back, depth_draw_opaque;

uniform sampler2D glyph_atlas : source_color, filter_linear_mipmap, repeat_disable;

varying vec3 v_pos;

void vertex() {
	v_pos = VERTEX;
}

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

void fragment() {
	// Matrix void floor with cascading green digital rain
	float r = length(v_pos.xz);
	float void_mask = smoothstep(13.0, 21.0, r) * (1.0 - smoothstep(46.0, 64.0, r));

	// Sparse falling rain columns across the dark abyss
	vec2 grid1 = vec2(v_pos.x * 1.05, v_pos.z * 0.90);
	vec2 c1 = floor(grid1);
	vec2 uv1 = fract(grid1);
	float active1 = step(0.76, hash11(c1.x * 29.3 + 4.1));
	float spd1 = 8.5 + 6.5 * hash11(c1.x * 17.7);
	float cyc1 = floor(34.0 + 24.0 * hash11(c1.x * 43.1));
	float trl1 = floor(7.0 + 7.0 * hash11(c1.x * 61.9));
	float hd1 = floor(TIME * spd1 + hash11(c1.x * 73.3) * cyc1);
	float bh1 = mod(hd1 - c1.y, cyc1);
	float vis1 = (bh1 <= trl1) ? pow(clamp(1.0 - bh1 / max(trl1, 1.0), 0.0, 1.0), 1.65) * active1 : 0.0;
	float head1 = (bh1 < 0.5) ? active1 : 0.0;
	float tick1 = floor(TIME * 120.0 + hash12(c1) * 97.0);
	float gidx1 = floor(hash12(c1 + vec2(tick1 * 0.173, mod(tick1 * 1.37, 113.0))) * 64.0);
	vec2 g1 = sample_glyph(gidx1, uv1);
	float s1 = (g1.r * 1.05 + g1.g * 0.38) * (vis1 * 0.85 + head1 * 1.45);

	// Second distant subtle falling rain layer
	vec2 grid2 = vec2(v_pos.x * 1.75 + 11.3, v_pos.z * 1.50 - 7.1);
	vec2 c2 = floor(grid2);
	vec2 uv2 = fract(grid2);
	float active2 = step(0.82, hash11(c2.x * 41.9 + 19.3));
	float spd2 = 11.0 + 8.0 * hash11(c2.x * 23.1 + 5.0);
	float cyc2 = floor(40.0 + 26.0 * hash11(c2.x * 53.7));
	float trl2 = floor(7.0 + 8.0 * hash11(c2.x * 67.3));
	float hd2 = floor(TIME * spd2 + hash11(c2.x * 89.1) * cyc2);
	float bh2 = mod(hd2 - c2.y, cyc2);
	float vis2 = (bh2 <= trl2) ? pow(clamp(1.0 - bh2 / max(trl2, 1.0), 0.0, 1.0), 1.75) * active2 : 0.0;
	float head2 = (bh2 < 0.5) ? active2 : 0.0;
	float tick2 = floor(TIME * 120.0 + hash12(c2) * 83.0);
	float gidx2 = floor(hash12(c2 + vec2(tick2 * 0.191, mod(tick2 * 1.29, 107.0))) * 64.0);
	vec2 g2 = sample_glyph(gidx2, uv2);
	float s2 = (g2.r + g2.g * 0.35) * (vis2 * 0.52 + head2 * 0.95);

	vec3 col1 = mix(vec3(0.03, 0.88, 0.24), vec3(0.76, 1.0, 0.82), head1);
	vec3 col2 = mix(vec3(0.02, 0.58, 0.15), vec3(0.48, 0.95, 0.62), head2);

	ALBEDO = vec3(0.001, 0.002, 0.001) + (col1 * s1 + col2 * s2) * (0.30 + 0.75 * void_mask);
}
