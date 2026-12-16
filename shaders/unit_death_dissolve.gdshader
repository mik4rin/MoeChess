shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, diffuse_lambert, specular_disabled;

uniform sampler2D albedo_texture : source_color, filter_linear_mipmap, repeat_enable;
uniform vec4 albedo_tint : source_color = vec4(1.0);
uniform float alpha_cut : hint_range(0.0, 1.0) = 0.5;
instance uniform float front_y = 1000.0;                 // world Y of the erase front, drops from head to feet
uniform float ash_band : hint_range(0.0, 1.0) = 0.35; // world-space height of the dust crust under the front
uniform vec4 ash_color : source_color = vec4(0.45, 0.4, 0.36, 1.0);

varying vec3 world_pos;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

float hash21(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

void fragment() {
	vec4 tex = texture(albedo_texture, UV);
	if (tex.a < alpha_cut) discard;

	// Offset erase line per fragment for a ragged dissolve edge.
	float ragged = (hash21(UV * 61.0) - 0.5) * 0.16;
	if (world_pos.y > front_y + ragged) discard;

	// Dust crust just under the front, normal albedo below it.
	float crust = smoothstep(front_y - ash_band, front_y, world_pos.y);
	ALBEDO = mix(tex.rgb * albedo_tint.rgb, ash_color.rgb, crust * 0.9);
	ROUGHNESS = 0.9;
}
