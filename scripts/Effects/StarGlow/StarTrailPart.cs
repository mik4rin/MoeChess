using Godot;

// Continuous trail-star particle emitter used by the standalone trail VFX.
public partial class StarTrailPart : GpuParticles3D
{
	private StarTrailProfile _profile = new();
	private ParticleProcessMaterial _process;
	private Color _color = Colors.White;
	private float _mainScale = 1.0f;

	public float LifetimeSeconds => Mathf.Clamp(_profile.Lifetime, 0.05f, 10.0f);

	public override void _Ready()
	{
		StarGlowShared.Ensure();

		_process = new ParticleProcessMaterial
		{
			Gravity = Vector3.Zero,
			EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
			EmissionSphereRadius = Mathf.Max(0.0f, _profile.Spread),
			Direction = Vector3.Zero,
			Spread = 180.0f,
			InitialVelocityMin = 0.0f,
			InitialVelocityMax = Mathf.Max(0.0f, _profile.Drift),
			Color = _color,
			ColorRamp = StarGlowShared.ParticleFade,
			ScaleCurve = StarGlowShared.ParticleScale
		};

		ProcessMaterial = _process;
		DrawPass1 = StarGlowShared.ParticleQuad;
		OneShot = false;
		LocalCoords = false;
		Emitting = false;
		CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		VisibilityAabb = new Aabb(
			new Vector3(-5.0f, -5.0f, -5.0f),
			new Vector3(10.0f, 10.0f, 10.0f));

		Apply(_profile);
	}

	public void Apply(StarTrailProfile profile)
	{
		_profile = profile ?? new StarTrailProfile();
		_color = _profile.Color;

		if (_process == null)
		{
			return;
		}

		_process.Color = _color;
		_process.EmissionSphereRadius = Mathf.Max(0.0f, _profile.Spread);
		_process.InitialVelocityMax = Mathf.Max(0.0f, _profile.Drift);

		Amount = Mathf.Clamp(_profile.Amount, 0, 256);
		Lifetime = LifetimeSeconds;
		UpdateScale();
	}

	public void SetMainScale(float mainScale)
	{
		_mainScale = Mathf.Max(0.001f, mainScale);
		UpdateScale();
	}

	public void SetTrailEmitting(bool emitting)
	{
		Emitting = emitting && _profile.Amount > 0;
	}

	public void SetTint(Color color)
	{
		_color = color;
		if (_process != null)
		{
			_process.Color = _color;
		}
	}

	private void UpdateScale()
	{
		if (_process == null)
		{
			return;
		}

		float size = Mathf.Max(0.001f, _mainScale * Mathf.Max(0.0f, _profile.SizeRatio));
		_process.ScaleMin = size * 0.65f;
		_process.ScaleMax = size;
	}
}
