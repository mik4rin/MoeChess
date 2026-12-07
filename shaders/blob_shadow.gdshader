shader_type spatial;
render_mode blend_mix, unshaded, depth_draw_never, cull_disabled, shadows_disabled;

uniform vec4 shadow_color : source_color = vec4(0.05, 0.06, 0.11, 1.0);

varying float v_opacity;
varying float v_softness;
varying vec2 v_stretch;

void vertex() {
	// INSTANCE_CUSTOM: x=opacity, y=softness, zw=sun lean offset
	v_opacity = INSTANCE_CUSTOM.r;
	v_softness = clamp(INSTANCE_CUSTOM.g, 0.08, 0.90);
	v_stretch = INSTANCE_CUSTOM.ba;
}

void fragment() {
	if (v_opacity <= 0.002) {
		discard;
	}

	// Centered [-1, 1] SDF radial ellipse with smooth quadratic penumbra
	vec2 p = (UV - vec2(0.5)) * 2.0;
	p -= v_stretch * 0.12;
	float r = length(p);
	if (r >= 1.0) {
		discard;
	}

	float core = 1.0 - smoothstep(v_softness * 0.35, 1.0, r);
	float penumbra = pow(clamp(1.0 - r, 0.0, 1.0), 1.65);
	float alpha = mix(penumbra, core, 0.55) * v_opacity;
	if (alpha <= 0.003) {
		discard;
	}

	ALBEDO = shadow_color.rgb;
	ALPHA = alpha;
}
