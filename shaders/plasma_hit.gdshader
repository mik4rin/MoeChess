shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

instance uniform vec4 color_tint = vec4(0.4, 0.8, 1.0, 1.0);
instance uniform float progress = 0.0;
uniform float intensity = 2.5;

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash(i);
	float b = hash(i + vec2(1.0, 0.0));
	float c = hash(i + vec2(0.0, 1.0));
	float d = hash(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void fragment() {
	vec2 centered = UV - vec2(0.5);
	float dist = length(centered) * 2.0;

	float angle = atan(centered.y, centered.x);

	// Multi-frequency plasma noise rotation
	float n1 = noise(vec2(angle * 4.0 + TIME * 14.0, dist * 6.0 - TIME * 8.0));
	float n2 = noise(vec2(angle * 6.0 - TIME * 18.0, dist * 10.0 + TIME * 12.0));
	float e_val = n1 * n2 * 2.4;
	float electric = e_val * e_val;

	// Expanding plasma shockwave ring
	float ring_pos = clamp(progress * 1.05, 0.0, 1.0);
	float ring_diff = (dist - ring_pos) * 5.5;
	float ring = exp(-ring_diff * ring_diff);

	// High energy core - solid in center
	float core = exp(-dist * 3.5) * (1.0 - progress);

	float brightness = (core * 2.2 + ring * 1.6 + electric * 1.5) * (1.0 - progress);
	float edge_fade = smoothstep(1.0, 0.75, dist);

	// Solid core alpha feathered to edges (no discard stall)
	float alpha = clamp((core * 3.0 + ring * 2.0 + electric * 1.5) * edge_fade * (1.0 - progress * 0.8), 0.0, 1.0);

	ALBEDO = color_tint.rgb * clamp(brightness * intensity * 0.7 + 0.3, 0.5, 3.0);
	ALPHA = alpha;
}
