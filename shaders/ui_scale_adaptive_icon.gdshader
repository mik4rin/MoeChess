shader_type canvas_item;

// Scale-adaptive 4-tap RGSS mip downsampling for UI icons
uniform bool use_circle_mask = false;
uniform float sharpness : hint_range(0.0, 1.0) = 0.25;

varying vec4 v_modulate;

void vertex() {
	v_modulate = COLOR;
}

void fragment() {
	vec2 tex_size = vec2(textureSize(TEXTURE, 0));
	vec2 dx = dFdx(UV);
	vec2 dy = dFdy(UV);
	vec2 px_footprint = max(abs(dx) * tex_size, abs(dy) * tex_size);
	float texels_per_px = max(px_footprint.x, px_footprint.y);

	vec4 sampled;
	if (texels_per_px > 1.25) {
		// Rotated-grid 4-tap supersampling weighted with derivative-driven mip LOD
		float mip = max(0.0, log2(texels_per_px) - 0.5 - sharpness * 0.35);
		vec2 o1 = dx * 0.375 + dy * 0.125;
		vec2 o2 = -dx * 0.375 - dy * 0.125;
		vec2 o3 = -dx * 0.125 + dy * 0.375;
		vec2 o4 = dx * 0.125 - dy * 0.375;

		sampled = (
			textureLod(TEXTURE, UV + o1, mip) +
			textureLod(TEXTURE, UV + o2, mip) +
			textureLod(TEXTURE, UV + o3, mip) +
			textureLod(TEXTURE, UV + o4, mip)
		) * 0.25;
	} else {
		sampled = texture(TEXTURE, UV);
	}

	vec4 final_col = sampled * v_modulate;
	if (use_circle_mask) {
		vec2 p = UV - vec2(0.5);
		float dist = length(p);
		float aa = max(fwidth(dist), 0.01);
		float mask = 1.0 - smoothstep(0.5 - aa, 0.5, dist);
		if (mask <= 0.001) {
			discard;
		}
		final_col.a *= mask;
	}

	COLOR = final_col;
}
