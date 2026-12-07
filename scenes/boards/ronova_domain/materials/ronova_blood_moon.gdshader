shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_lambert, specular_schlick_ggx;

uniform sampler2D moon_albedo : source_color, repeat_enable;
uniform sampler2D moon_normal : hint_normal, repeat_enable;
uniform vec3 core_crimson : source_color = vec3(0.95, 0.11, 0.12);
uniform vec3 rim_scarlet : source_color = vec3(1.0, 0.28, 0.16);
uniform float emission_strength : hint_range(0.2, 6.0) = 2.35;
uniform float pulse_speed = 0.85;
uniform float spin_speed = 0.025;
uniform float fresnel_power : hint_range(1.0, 6.0) = 2.4;

void fragment() {
	vec2 uv = vec2(UV.x + TIME * spin_speed, UV.y);
	vec3 tex_alb = texture(moon_albedo, uv).rgb;
	vec3 tex_nrm = texture(moon_normal, uv).rgb;

	float ndv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
	float fres = pow(1.0 - ndv, fresnel_power);
	float pulse = 0.90 + 0.10 * sin(TIME * pulse_speed);

	vec3 surface = tex_alb * core_crimson * 1.15;
	vec3 glow = (surface * 0.88 + rim_scarlet * fres * 1.50) * emission_strength * pulse;

	ALBEDO = surface * 0.45;
	NORMAL_MAP = tex_nrm;
	NORMAL_MAP_DEPTH = 1.15;
	ROUGHNESS = 0.68;
	METALLIC = 0.05;
	EMISSION = glow;
}
