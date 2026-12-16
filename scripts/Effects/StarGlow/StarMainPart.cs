using Godot;

// Builds the static main-star mesh and ray shell; VFX host owns lifecycle.
public partial class StarMainPart : Node3D
{
	private MeshInstance3D _model;
	private StandardMaterial3D _material;
	private Vector3 _baseScale = Vector3.One;
	private Vector3 _basePosition = Vector3.Zero;

	private MeshInstance3D _rays;
	private ShaderMaterial _rayMaterial;
	private StarRayProfile _rayProfile = new();
	private StarMainProfile _profile = new();
	private Color _starColor = Colors.White;
	private Color _rayColor = Colors.White;
	private float _starScale = 1.0f;
	private float _rayScale = 1.0f;

	public float WorldScale => Mathf.Max(0.001f, _baseScale.X * _starScale);

	public void Initialize(MeshInstance3D model)
	{
		_model = model;
		if (_model == null)
		{
			return;
		}

		_baseScale = _model.Scale;
		_basePosition = _model.Position;
		_material = CreateStarMaterial();
		_model.MaterialOverride = _material;
	}

	public override void _Ready()
	{
		StarGlowShared.Ensure();

		if (_model == null)
		{
			_model = StarGlowShared.FindFirstMesh(GetParent()) ?? StarGlowShared.FindFirstMesh(this);
			if (_model != null)
			{
				_baseScale = _model.Scale;
				_basePosition = _model.Position;
				_material = CreateStarMaterial();
				_model.MaterialOverride = _material;
			}
		}

		BuildRays();
		Apply(_profile);
	}

	public void Apply(StarMainProfile profile)
	{
		_profile = profile ?? new StarMainProfile();
		_rayProfile = _profile.Rays ?? new StarRayProfile();
		_starColor = _profile.Color;
		_rayColor = _rayProfile.Color;
		_starScale = Mathf.Max(0.001f, _profile.Scale);

		ApplyMaterial();
		ApplyScale();
		ApplyRayNodeScale();
		ApplyRayMaterial();
	}

	public void ApplyRays(StarRayProfile rays)
	{
		_rayProfile = rays ?? new StarRayProfile();
		_rayColor = _rayProfile.Color;
		ApplyRayNodeScale();
		ApplyRayMaterial();
	}

	public void SetScale(float scale)
	{
		_starScale = Mathf.Max(0.001f, scale);
		ApplyScale();
	}

	public void SetTint(Color color)
	{
		_starColor = color;
		ApplyMaterial();
	}

	public void SetRayTint(Color color)
	{
		_rayColor = color;
		ApplyRayMaterial();
	}

	public void SetRayScale(float scale)
	{
		_rayScale = Mathf.Max(0.001f, scale);
		ApplyRayNodeScale();
	}

	public void HideVisuals()
	{
		if (_model != null)
		{
			_model.Visible = false;
		}

		if (_rays != null)
		{
			_rays.Visible = false;
		}
	}

	private StandardMaterial3D CreateStarMaterial()
	{
		return new StandardMaterial3D
		{
			AlbedoColor = _starColor,
			Metallic = 0.35f,
			Roughness = 0.28f,
			EmissionEnabled = true,
			Emission = _starColor,
			EmissionEnergyMultiplier = Mathf.Max(0.0f, _profile.EmissionEnergy)
		};
	}

	private void BuildRays()
	{
		if (StarGlowShared.RayShader == null || StarGlowShared.RayQuad == null)
		{
			GD.PushWarning("StarGlowEffect: ray shader or quad missing; ray shell disabled.");
			return;
		}

		if (_rays != null)
		{
			return;
		}

		_rayMaterial = new ShaderMaterial
		{
			Shader = StarGlowShared.RayShader
		};

		_rays = new MeshInstance3D
		{
			Name = "GlowRays",
			Mesh = StarGlowShared.RayQuad,
			MaterialOverride = _rayMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};

		AddChild(_rays);
	}

	private void ApplyMaterial()
	{
		if (_material == null)
		{
			return;
		}

		_material.AlbedoColor = _starColor;
		_material.Emission = _starColor;
		_material.EmissionEnergyMultiplier = Mathf.Max(0.0f, _profile.EmissionEnergy);
	}

	private void ApplyScale()
	{
		if (_model != null)
		{
			_model.Scale = _baseScale * _starScale;
			_model.Position = _basePosition;
		}
	}

	private void ApplyRayNodeScale()
	{
		if (_rays != null)
		{
			_rays.Scale = Vector3.One * Mathf.Max(0.01f, _rayProfile.Size * _rayScale);
		}
	}

	private void ApplyRayMaterial()
	{
		if (_rayMaterial == null)
		{
			return;
		}

		_rayMaterial.SetShaderParameter("ray_color", _rayColor);
		_rayMaterial.SetShaderParameter("ray_count", Mathf.Max(1, _rayProfile.Count));
		_rayMaterial.SetShaderParameter("ray_length", Mathf.Clamp(_rayProfile.Length, 0.05f, 1.0f));
		_rayMaterial.SetShaderParameter("ray_width", Mathf.Clamp(_rayProfile.Width, 0.001f, 0.2f));
		_rayMaterial.SetShaderParameter("intensity", Mathf.Max(0.0f, _rayProfile.Intensity));
		_rayMaterial.SetShaderParameter("ray_opacity", Mathf.Clamp(_rayProfile.Opacity, 0.0f, 1.0f));
		_rayMaterial.SetShaderParameter("glow_strength", Mathf.Max(0.0f, _rayProfile.GlowStrength));
		_rayMaterial.SetShaderParameter("glow_radius", Mathf.Clamp(_rayProfile.GlowRadius, 0.05f, 1.0f));
		_rayMaterial.SetShaderParameter("spin", 0.0f);
	}
}
