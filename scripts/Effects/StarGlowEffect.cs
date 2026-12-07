using Godot;

// Main-star SFX scene; trail and explosion stars compose separately.
public partial class StarGlowEffect : SpecialEffect
{
	public const string ScenePath = "res://scenes/effects/star_glow.tscn";

	private static PackedScene _sharedScene;

	[Export] public StarMainProfile Profile { get; set; } = new();

	private StarMainProfile _profile;
	private bool _profileConfigured;
	private StarMainPart _main;
	private Color _pendingTint;
	private bool _hasPendingTint;

	public override void _Ready()
	{
		StarGlowShared.Ensure();

		_profile = _profileConfigured ? _profile : (Profile ?? new StarMainProfile());
		_profile ??= new StarMainProfile();

		MeshInstance3D model = StarGlowShared.FindFirstMesh(this);

		_main = new StarMainPart { Name = "Main" };
		_main.Initialize(model);
		_main.Apply(_profile);
		AddChild(_main);

		base._Ready();

		if (_hasPendingTint)
		{
			ApplyColor(_pendingTint);
			_hasPendingTint = false;
		}

		if (TargetNode == null && FaceTargetNode == null && NoDuration && !HasHitListeners)
		{
			SetProcess(false);
		}
	}

	// Applies static main-star settings; safe to call before _Ready.
	public void Configure(StarMainProfile profile)
	{
		_profile = profile ?? new StarMainProfile();
		_profileConfigured = true;

		if (_main != null)
		{
			_main.Apply(_profile);
		}
	}

	public void ApplyProfile(StarMainProfile profile)
	{
		Configure(profile);
	}

	public override void ApplyColor(Color color)
	{
		if (_main == null)
		{
			_pendingTint = color;
			_hasPendingTint = true;
			return;
		}

		_main.SetTint(color);
	}

	public void SetMainScale(float scale)
	{
		_profile = _profileConfigured ? _profile : (Profile ?? new StarMainProfile());
		_profile.Scale = scale;
		_profileConfigured = true;

		if (_main != null)
		{
			_main.SetScale(scale);
		}
	}

	public void ApplyRays(StarRayProfile rays)
	{
		_profile = _profileConfigured ? _profile : (Profile ?? new StarMainProfile());
		_profile.Rays = rays ?? new StarRayProfile();
		_profileConfigured = true;

		if (_main != null)
		{
			_main.ApplyRays(_profile.Rays);
		}
	}

	public void SetRayColor(Color color)
	{
		_profile = _profileConfigured ? _profile : (Profile ?? new StarMainProfile());
		_profile.Rays ??= new StarRayProfile();
		_profile.Rays.Color = color;
		_profileConfigured = true;

		if (_main != null)
		{
			_main.SetRayTint(color);
		}
	}

	public void SetRayScale(float scale)
	{
		_profile = _profileConfigured ? _profile : (Profile ?? new StarMainProfile());
		_profile.Rays ??= new StarRayProfile();
		_profile.Rays.Size = scale;
		_profileConfigured = true;

		if (_main != null)
		{
			_main.SetRayScale(scale);
		}
	}

	// Instantiates the main star from the shared scene.
	public static StarGlowEffect Create(
		StarMainProfile profile = null,
		Node parent = null,
		Vector3? globalPosition = null)
	{
		_sharedScene ??= ResourceLoader.Load<PackedScene>(ScenePath);
		if (_sharedScene == null)
		{
			GD.PushError($"StarGlowEffect: missing scene at {ScenePath}.");
			return null;
		}

		StarGlowEffect effect = _sharedScene.Instantiate<StarGlowEffect>();
		effect.Configure(profile);

		if (globalPosition.HasValue)
		{
			effect.Position = (parent is Node3D parent3D && parent3D.IsInsideTree())
				? parent3D.GlobalTransform.AffineInverse() * globalPosition.Value
				: globalPosition.Value;
		}

		if (parent != null)
		{
			parent.AddChild(effect);
		}

		if (globalPosition.HasValue && effect.IsInsideTree())
		{
			effect.GlobalPosition = globalPosition.Value;
			effect.ForceUpdateTransform();
		}

		return effect;
	}
}
