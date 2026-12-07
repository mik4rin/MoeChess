shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_lambert, specular_schlick_ggx;

uniform vec4 base_color : source_color = vec4(0.55, 0.52, 0.46, 1.0);
uniform vec4 border_color : source_color = vec4(0.42, 0.39, 0.35, 1.0);
uniform float roughness : hint_range(0.0, 1.0) = 0.86;
uniform float metallic : hint_range(0.0, 1.0) = 0.0;
instance uniform float combat_calm : hint_range(0.0, 1.0) = 0.0;

void fragment() {
	// Smooth neutral stone floor without grid or tile lines
	vec2 centered = UV - 0.5;
	vec2 edge_dist = abs(centered) * 2.0;
	float max_edge = max(edge_dist.x, edge_dist.y);

	float radial = length(centered * vec2(1.4, 1.5));
	float vignette = 1.0 - smoothstep(0.40, 1.15, radial) * 0.10;
	float border_mask = smoothstep(0.965, 0.985, max_edge);
	float combat_zone = 1.0 - smoothstep(0.75, 0.95, max_edge);
	float calm_scale = 1.0 - combat_calm * combat_zone * 0.12;

	vec3 final_color = mix(base_color.rgb * vignette * calm_scale, border_color.rgb, border_mask);

	ALBEDO = final_color;
	ROUGHNESS = roughness;
	METALLIC = metallic;
}
