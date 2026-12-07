shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D arch_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D arch_normal : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D arch_rough : hint_roughness_r, filter_linear_mipmap, repeat_enable;
uniform sampler2D glyph_atlas : source_color, filter_linear_mipmap, repeat_disable;

varying vec3 v_pos;
varying vec3 v_nrm;

float hash12(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

void vertex() {
	v_pos = VERTEX;
	v_nrm = NORMAL;
}

void fragment() {
	vec3 alb = texture(arch_albedo, UV).rgb;
	vec3 nrm = texture(arch_normal, UV).rgb;
	float rgh = texture(arch_rough, UV).r;

	// Falling binary code streams along monolith sides
	float side_mask = 1.0 - smoothstep(0.45, 0.80, abs(v_nrm.y));
	vec2 side_uv = vec2((v_pos.x + v_pos.z) * 1.9, -v_pos.y * 2.1);
	vec2 cid = floor(side_uv);
	vec2 cuv = fract(side_uv);

	float spd = 4.5 + 3.0 * hash12(vec2(cid.x, 1.7));
	float head = floor(TIME * spd + hash12(vec2(cid.x, 9.3)) * 18.0);
	float behind = mod(head - cid.y, 18.0);
	float stream = (behind < 7.0) ? pow(1.0 - behind / 7.0, 1.4) : 0.0;

	float tick = floor(TIME * 22.0 + hash12(cid) * 40.0);
	float gidx = floor(hash12(cid + vec2(tick * 0.31, 1.1)) * 4.0); // mostly 0s and 1s!
	vec2 atlas_uv = (vec2(mod(gidx, 8.0), floor(gidx / 8.0)) + clamp(cuv, 0.05, 0.95)) / 8.0;
	float glyph = texture(glyph_atlas, atlas_uv).r;

	// Glowing collar trim rings at Y=1.85, 3.35, 4.85
	float ring = exp(-pow((v_pos.y - 1.85) / 0.13, 2.0))
		+ exp(-pow((v_pos.y - 3.35) / 0.13, 2.0))
		+ exp(-pow((v_pos.y - 4.85) / 0.13, 2.0));

	ALBEDO = vec3(0.018, 0.032, 0.022) + alb * 0.45;
	NORMAL_MAP = nrm;
	NORMAL_MAP_DEPTH = 1.2;
	ROUGHNESS = 0.26 + 0.48 * rgh;
	METALLIC = 0.42;
	EMISSION = vec3(0.06, 0.98, 0.30) * (glyph * stream * side_mask * 1.45 + ring * 0.75);
}
