using Godot;

// Static configuration for the standalone trail-star SFX.
[GlobalClass]
public partial class StarTrailProfile : Resource
{
	[Export] public Color Color { get; set; } = Colors.White;
	[Export] public int Amount { get; set; } = 24;
	[Export] public float Lifetime { get; set; } = 0.8f;
	[Export] public float Spread { get; set; } = 0.1f;
	[Export] public float Drift { get; set; } = 0.55f;
	[Export] public float SizeRatio { get; set; } = 0.2f;
}
