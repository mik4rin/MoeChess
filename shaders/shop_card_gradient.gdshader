shader_type canvas_item;

// Dark edge gradient for card text readability, keeping center clear.

uniform vec4 dark_color : source_color = vec4(0.015, 0.02, 0.035, 0.90);
uniform float h_reach : hint_range(0.2, 0.8) = 0.6;
uniform float v_reach : hint_range(0.2, 0.8) = 0.2;
uniform float bottom_reach : hint_range(0.1, 0.5) = 0.3;
uniform float bottom_opacity : hint_range(0.0, 1.0) = 0.85;

void fragment() {
	// Factor from left edge to half point (covering left-top-bottom)
	float fx = 1.0 - smoothstep(0.0, h_reach, UV.x);
	// Factor from top edge to half point (covering top-left-right)
	float fy = 1.0 - smoothstep(0.0, v_reach, UV.y);
	
	// Blend for top-left texts (traits & origins)
	float top_mask = max(fx * 0.80, fy * 0.74) + (fx * fy) * 0.20;
	
	// Bottom gradient: smooth dark fade behind unit name & cost
	float fb = smoothstep(1.0 - bottom_reach, 1.0, UV.y) * bottom_opacity;
	
	// Combine top-left text gradient with bottom name/cost gradient
	float mask = clamp(max(top_mask, fb), 0.0, 1.0);
	
	COLOR = vec4(dark_color.rgb, dark_color.a * mask);
}
