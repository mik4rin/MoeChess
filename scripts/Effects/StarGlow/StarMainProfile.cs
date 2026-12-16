using Godot;

// Appearance settings for the main star VFX.
[GlobalClass]
public partial class StarMainProfile : Resource
{
	[Export] public Color Color { get; set; } = Colors.White;
	[Export] public float Scale { get; set; } = 1.0f;
	[Export] public float EmissionEnergy { get; set; } = 0.4f;
	[Export] public StarRayProfile Rays { get; set; } = new();
}
