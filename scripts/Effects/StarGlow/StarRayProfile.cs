using Godot;

// Static ray-shell configuration for the main star (no spin).
[GlobalClass]
public partial class StarRayProfile : Resource
{
	[Export] public Color Color { get; set; } = Colors.White;
	[Export] public float Size { get; set; } = 2.3f;
	[Export] public int Count { get; set; } = 10;
	[Export] public float Length { get; set; } = 0.9f;
	[Export] public float Width { get; set; } = 0.05f;
	[Export] public float Intensity { get; set; } = 0.95f;
	[Export] public float Opacity { get; set; } = 0.35f;
	[Export] public float GlowStrength { get; set; } = 0.18f;
	[Export] public float GlowRadius { get; set; } = 0.2f;
}
