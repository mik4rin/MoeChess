using Godot;

// One-shot explosion-star particle emitter used by the standalone explode SFX.
public partial class StarBurstPart : GpuParticles3D
{
	private StarExplodeProfile _profile = new();
	private ParticleProcessMaterial _process;
	private Color _color = Colors.White;

	public float LifetimeSeconds => Mathf.Clamp(_profile.Lifetime, 0.05f, 10.0f);

	public override void _Ready()
	{
		StarGlowShared.Ensure();

		_process = new ParticleProcessMaterial();
		ProcessMaterial = _process;
		DrawPass1 = StarGlowShared.ParticleQuad;
		OneShot = true;
		Explosiveness = 1.0f;
		LocalCoords = true;
		Emitting = false;
		CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		VisibilityAabb = new Aabb(
			new Vector3(-5.0f, -5.0f, -5.0f),
			new Vector3(10.0f, 10.0f, 10.0f));

		Apply(_profile);
	}

	public void Apply(StarExplodeProfile profile)
	{
		_profile = profile ?? new StarExplodeProfile();
		if (_profile.Color != Colors.White || _color == Colors.White)
		{
			_color = _profile.Color;
		}

		if (_process == null)
		{
			return;
		}

		float speed = Mathf.Max(0.0f, _profile.Speed);
		float size = Mathf.Max(0.001f, _profile.Size);

		_process.Gravity = Vector3.Zero;
		_process.EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere;
		_process.EmissionSphereRadius = Mathf.Max(0.0f, _profile.EmissionRadius);
		_process.Direction = Vector3.Up;
		_process.Spread = Mathf.Clamp(_profile.Spread, 0.0f, 180.0f);
		_process.InitialVelocityMin = speed * 0.35f;
		_process.InitialVelocityMax = speed;
		_process.ScaleMin = size * 0.55f;
		_process.ScaleMax = size;
		_process.Color = _color;
		_process.ColorRamp = StarGlowShared.ParticleFade;
		_process.ScaleCurve = StarGlowShared.ParticleScale;

		Amount = Mathf.Clamp(_profile.Amount, 1, 256);
		Lifetime = LifetimeSeconds;
	}

	public void Emit()
	{
		Apply(_profile);
		if (_process == null || _profile.Amount <= 0)
		{
			return;
		}

		Restart();
		Emitting = true;
	}

	public void Stop()
	{
		Emitting = false;
	}

	public void SetTint(Color color)
	{
		_color = color;
		if (_process != null)
		{
			_process.Color = _color;
		}
	}
}
