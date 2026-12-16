using Godot;

// Static configuration for the standalone explosion-star VFX.
[GlobalClass]
public partial class StarExplodeProfile : Resource
{
	[Export] public Color Color { get; set; } = Colors.White;
	[Export] public int Amount { get; set; } = 16;
	[Export] public float Speed { get; set; } = 2.6f;
	[Export] public float Size { get; set; } = 0.06f;
	[Export] public float Lifetime { get; set; } = 0.5f;
	[Export] public float Spread { get; set; } = 180.0f;
	[Export] public float EmissionRadius { get; set; } = 0.05f;
}


