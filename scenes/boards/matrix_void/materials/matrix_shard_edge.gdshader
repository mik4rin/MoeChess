shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D arch_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D arch_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D arch_rough : hint_roughness_r, filter_linear_mipmap, repeat_enable;
uniform sampler2D glyph_atlas : source_color, filter_linear_mipmap, repeat_disable;

uniform float edge_glow_strength = 1.65;
uniform float code_glow_strength = 0.55;

varying vec3 v_local_pos;
varying vec3 v_local_nrm;

float hash12(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

void vertex() {
	v_local_pos = VERTEX;
	v_local_nrm = NORMAL;
}

void fragment() {
	vec3 alb = texture(arch_albedo, UV).rgb;
	vec3 nrm = texture(arch_normal, UV).rgb;
	float rgh = texture(arch_rough, UV).r;

	// Highlight beveled edges on the deck slab rim only
	float ny = abs(v_local_nrm.y);
	float slab_zone = 1.0 - smoothstep(0.03, 0.14, v_local_pos.y);
	float bevel_edge = smoothstep(0.18, 0.55, ny) * (1.0 - smoothstep(0.75, 0.96, ny)) * slab_zone;
	float top_lip = smoothstep(-0.12, 0.0, v_local_pos.y) * slab_zone * (1.0 - smoothstep(0.88, 0.98, ny));
	float bollard_ring = smoothstep(0.42, 0.47, v_local_pos.y) * 0.55;
	float neon_edge = clamp(bevel_edge * 1.25 + top_lip * 0.80 + bollard_ring, 0.0, 1.0);

	// Subtle streaming digital glyphs etched on top faces of floating shards
	vec2 g_grid = v_local_pos.xz * 2.2;
	vec2 cid = floor(g_grid);
	vec2 cuv = fract(g_grid);
	float tick = floor(TIME * 6.0 + hash12(cid) * 20.0);
	float gidx = floor(hash12(cid + vec2(tick * 0.21, 3.7)) * 64.0);
	vec2 atlas_uv = (vec2(mod(gidx, 8.0), floor(gidx / 8.0)) + clamp(cuv, 0.05, 0.95)) / 8.0;
	float g_val = texture(glyph_atlas, atlas_uv).r * smoothstep(0.85, 0.98, v_local_nrm.y);
	float pulse = 0.55 + 0.45 * sin(TIME * 2.2 + cid.x * 0.8 + cid.y * 0.6);

	ALBEDO = vec3(0.014, 0.026, 0.018) + alb * 0.45;
	NORMAL_MAP = nrm;
	NORMAL_MAP_DEPTH = 1.15;
	ROUGHNESS = 0.28 + 0.45 * rgh;
	METALLIC = 0.36;
	EMISSION = vec3(0.06, 1.0, 0.30) * neon_edge * edge_glow_strength
		+ vec3(0.04, 0.82, 0.24) * g_val * pulse * code_glow_strength;
}
