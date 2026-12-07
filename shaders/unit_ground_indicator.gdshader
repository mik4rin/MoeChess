shader_type spatial;
render_mode blend_mix, unshaded, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

varying float shadow_opacity;

void vertex() {
	shadow_opacity = INSTANCE_CUSTOM.r;
}

void fragment() {
	float radius = length((UV - vec2(0.5)) * 2.0);
	float opacity = pow(clamp(1.0 - radius / 0.86, 0.0, 1.0), 1.75) * shadow_opacity;
	if (opacity <= 0.004) {
		discard;
	}
	ALBEDO = vec3(0.03, 0.04, 0.07);
	ALPHA = opacity;
}
