shader_type canvas_item;

uniform vec4 glow_color : source_color = vec4(1.0, 0.85, 0.25, 1.0);
uniform vec2 rect_size = vec2(190.0, 152.0);
uniform float border_width : hint_range(1.0, 5.0) = 2.0;
uniform float trail_length : hint_range(0.05, 0.45) = 0.22;
uniform float speed : hint_range(0.1, 4.0) = 0.35;
uniform float base_alpha : hint_range(0.0, 0.5) = 0.04;

float get_perimeter_pos(vec2 p, vec2 size) {
	float w = size.x;
	float h = size.y;
	float total = 2.0 * (w + h);
	float d = 0.0;
	
	if (p.y <= p.x && p.y <= (w - p.x) && p.y <= (h * 0.5)) {
		// Top edge (left to right)
		d = p.x;
	} else if ((w - p.x) <= p.y && (w - p.x) <= (h - p.y)) {
		// Right edge (top to bottom)
		d = w + p.y;
	} else if ((h - p.y) <= p.x && (h - p.y) <= (w - p.x)) {
		// Bottom edge (right to left)
		d = w + h + (w - p.x);
	} else {
		// Left edge (bottom to top)
		d = 2.0 * w + h + (h - p.y);
	}
	return clamp(d / total, 0.0, 1.0);
}

void fragment() {
	vec2 pixel_pos = UV * rect_size;
	
	// Distance to closest outer edge of rectangle
	float dist_x = min(pixel_pos.x, rect_size.x - pixel_pos.x);
	float dist_y = min(pixel_pos.y, rect_size.y - pixel_pos.y);
	float dist = min(dist_x, dist_y);
	
	// Render only along the outer border_width outline
	if (dist > border_width + 0.5) {
		COLOR = vec4(0.0);
	} else {
		// Crisp outline with subpixel anti-aliasing
		float edge_falloff = 1.0 - smoothstep(border_width - 0.5, border_width + 0.5, dist);
		
		// Normalized perimeter coordinate [0..1]
		float p = get_perimeter_pos(pixel_pos, rect_size);
		
		// Two trail heads orbiting opposite sides of the card (0.5 offset)
		float head1 = fract(TIME * speed);
		float head2 = fract(head1 + 0.5);
		
		float trail_dist1 = fract(head1 - p);
		float trail_dist2 = fract(head2 - p);
		
		float trail = 0.0;
		if (trail_dist1 <= trail_length) {
			float t1 = 1.0 - (trail_dist1 / trail_length);
			trail += pow(t1, 1.8) * (1.0 + 2.0 * pow(t1, 4.0));
		}
		if (trail_dist2 <= trail_length) {
			float t2 = 1.0 - (trail_dist2 / trail_length);
			trail += pow(t2, 1.8) * (1.0 + 2.0 * pow(t2, 4.0));
		}
		
		float intensity = base_alpha + trail;
		if (intensity <= 0.001) {
			COLOR = vec4(0.0);
		} else {
			float alpha = clamp(glow_color.a * edge_falloff * min(intensity, 2.5), 0.0, 1.0);
			COLOR = vec4(glow_color.rgb * (1.0 + trail * 0.35), alpha);
		}
	}
}
