shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, unshaded, shadows_disabled;

uniform sampler2D noise_tex : repeat_enable;
uniform vec3 void_black : source_color = vec3(0.025, 0.004, 0.008);
uniform vec3 abyss_crimson : source_color = vec3(0.34, 0.03, 0.045);
uniform vec3 blood_glow : source_color = vec3(0.92, 0.08, 0.10);

void fragment() {
	vec2 centered = UV - vec2(0.5);
	float rad = length(centered) * 2.0;
	float ang = atan(centered.y, centered.x);

	vec2 swirl_uv1 = vec2(ang / 6.28318 + 0.5 + rad * 0.18 + TIME * 0.008, rad * 1.6 - TIME * 0.018);
	vec2 swirl_uv2 = UV * 3.2 + vec2(TIME * 0.012, -TIME * 0.009);
	float n1 = texture(noise_tex, swirl_uv1).r;
	float n2 = texture(noise_tex, swirl_uv2).r;
	float cloud = smoothstep(0.24, 0.82, n1 * 0.62 + n2 * 0.38);

	float ring = exp(-pow((rad - 0.56) * 4.2, 2.0)) * (0.45 + 0.55 * n2);
	float outer_mist = smoothstep(0.35, 0.98, rad) * 0.65;
	float vein = pow(clamp(n1 * n2 * 2.2, 0.0, 1.0), 3.0) * smoothstep(0.2, 0.85, rad);

	vec3 col = mix(void_black, abyss_crimson, clamp(cloud * 0.72 + outer_mist * 0.55, 0.0, 1.0));
	col += blood_glow * (ring * 0.42 + vein * 0.85);
	ALBEDO = col;
}
