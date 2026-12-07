using Godot;

// Standalone star-trail SFX attached to projectiles via SFXSystem.
public partial class StarTrailEffect : SpecialEffect
{
	public const string ScenePath = "res://scenes/effects/star_trail.tscn";

	[Export] public StarTrailProfile Profile { get; set; } = new();

	private StarTrailProfile _profile;
	private bool _profileConfigured;
	private StarTrailPart _trail;
	private Color _pendingTint;
	private bool _hasPendingTint;

	public override void _Ready()
	{
		StarGlowShared.Ensure();

		NoDuration = true;
		AutoFreeOnEnd = false;

		_profile = _profileConfigured ? _profile : (Profile ?? new StarTrailProfile());
		_profile ??= new StarTrailProfile();

		_trail = new StarTrailPart { Name = "Trail" };
		_trail.Apply(_profile);
		AddChild(_trail);

		base._Ready();

		if (_hasPendingTint)
		{
			ApplyColor(_pendingTint);
			_hasPendingTint = false;
		}

		_trail.SetTrailEmitting(true);
		if (TargetNode == null && FaceTargetNode == null && !HasHitListeners)
		{
			SetProcess(false);
		}
	}

	public void Configure(StarTrailProfile profile)
	{
		_profile = profile ?? new StarTrailProfile();
		_profileConfigured = true;

		if (_trail != null)
		{
			_trail.Apply(_profile);
			_trail.SetTrailEmitting(true);
		}
	}

	public void ApplyProfile(StarTrailProfile profile)
	{
		Configure(profile);
	}

	public override void ApplyColor(Color color)
	{
		if (_trail == null)
		{
			_pendingTint = color;
			_hasPendingTint = true;
			return;
		}

		_trail.SetTint(color);
	}

	public void SetTrailScale(float scale)
	{
		SetScale(scale, scale, scale);
	}
}
