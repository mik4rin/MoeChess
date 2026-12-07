using System;
using System.Collections.Generic;
using Godot;

public partial class PlasmaImpactEffect : SpecialEffect
{
	[Export] public Color VisualColor
	{
		get => _color;
		set
		{
			_color = value;
			ApplyColors();
		}
	}

	private Color _color = new Color(0.35f, 0.85f, 1.0f, 1.0f);

	private MeshInstance3D _plasmaMesh;

	private MeshInstance3D _coreMesh;

	private MeshInstance3D[] _sparkMeshes = new MeshInstance3D[3];

	private GpuParticles3D _sparkParticles;
	private ParticleProcessMaterial _sparkProcessMat;
	private readonly RandomNumberGenerator _visualRng = new();
	private float _sparkJitterAccum = 0.034f;

	private static Shader _plasmaShader;
	private static Texture2D _sparkTexture;
	private static ShaderMaterial _sharedPlasmaMat;
	private static readonly Dictionary<Color, StandardMaterial3D> _coreMatCache = new();
	private static readonly Dictionary<Color, StandardMaterial3D> _sparkMatCache = new();

	public void SetColor(Color c) => VisualColor = c;

	public override void _Ready()
	{
		_visualRng.Randomize();
		Duration = Duration > 0.05f ? Duration : 0.45f;

		_plasmaShader ??= ResourceLoader.Load<Shader>("res://shaders/plasma_hit.gdshader");
		_sparkTexture ??= ResourceLoader.Load<Texture2D>("res://assets/effects/textures/spark_burst.png");

		BuildVisuals();
		ApplyColors();

		base._Ready();

		Vector3 effScale = (ScaleOnUnit && ScaleUnit != null)
			? BaseScale * GetEffectiveUnitScaleMultiplier()
			: (BaseScale != Vector3.Zero ? BaseScale : Vector3.One);
		ApplyScaleToParticles(effScale);
		ApplyTransition(CalculateTransitionFactor());
	}

	public override void ApplyScaleUpdate()
	{
		base.ApplyScaleUpdate();
		Vector3 effScale = ScaleOnUnit ? BaseScale * GetEffectiveUnitScaleMultiplier() : (BaseScale != Vector3.Zero ? BaseScale : Vector3.One);
		ApplyScaleToParticles(effScale);
	}

	public override void SetScale(Vector3 scale)
	{
		base.SetScale(scale);
		ApplyScaleToParticles(scale);
		ApplyTransition(CalculateTransitionFactor());
	}

	public void ApplyScaleToParticles(Vector3 scale)
	{
		float maxDim = Mathf.Max(scale.X, Mathf.Max(scale.Y, scale.Z));
		if (maxDim <= 0.001f) maxDim = 1.0f;

		if (_sparkProcessMat != null)
		{
			_sparkProcessMat.ScaleMin = 0.12f * maxDim;
			_sparkProcessMat.ScaleMax = 0.28f * maxDim;
		}
	}

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		_color = new Color(0.35f, 0.85f, 1.0f, 1.0f);
		Duration = 0.45f;
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		ApplyColors();
		ApplyScaleToParticles(CurrentEffectScale());
		if (_sparkParticles != null)
		{
			_sparkParticles.Restart();
			_sparkParticles.Emitting = true;
		}
	}

	private Vector3 CurrentEffectScale()
	{
		return (ScaleOnUnit && ScaleUnit != null)
			? BaseScale * GetEffectiveUnitScaleMultiplier()
			: (BaseScale != Vector3.Zero ? BaseScale : Vector3.One);
	}

	private static readonly SphereMesh SharedCoreMesh = new() { Radius = 0.28f, Height = 0.56f, RadialSegments = 14, Rings = 7 };
	private static readonly QuadMesh SharedPlasmaMesh = new() { Size = new Vector2(1.6f, 1.6f) };
	private static readonly QuadMesh SharedSparkQuadMesh = new() { Size = new Vector2(1.2f, 1.2f) };
	private static readonly QuadMesh SharedParticleQuadMesh = new() { Size = new Vector2(0.20f, 0.20f) };
	private static StandardMaterial3D _sharedParticleMat;

	private void BuildVisuals()
	{
		if (_coreMesh != null && GodotObject.IsInstanceValid(_coreMesh)) return;

		// 1. Central Solid Core Sphere (pops on hit for physical punch)
		_coreMesh = new MeshInstance3D
		{
			Name = "SolidCore",
			Mesh = SharedCoreMesh,
			MaterialOverride = GetCoreMaterial(_color),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_coreMesh);

		// 2. Central plasma shockwave quad (shared material, instance params)
		_plasmaMesh = new MeshInstance3D
		{
			Name = "PlasmaCore",
			Mesh = SharedPlasmaMesh,
			MaterialOverride = SharedPlasmaMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		_plasmaMesh.SetInstanceShaderParameter("color_tint", _color);
		_plasmaMesh.SetInstanceShaderParameter("progress", 0.0f);
		AddChild(_plasmaMesh);

		// 3. Electrical Spark Arcs (Crackle animation)
		StandardMaterial3D sparkMat = GetSparkMaterial(_color);

		for (int i = 0; i < _sparkMeshes.Length; i++)
		{
			_sparkMeshes[i] = new MeshInstance3D
			{
				Name = $"ElectricSpark_{i}",
				Mesh = SharedSparkQuadMesh,
				MaterialOverride = sparkMat,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
			};
			AddChild(_sparkMeshes[i]);
		}

		// 3. Electric Spark Burst Particles
		if (_sharedParticleMat == null)
		{
			_sharedParticleMat = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				BlendMode = BaseMaterial3D.BlendModeEnum.Add,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
				AlbedoTexture = _sparkTexture,
				VertexColorUseAsAlbedo = true
			};
			SharedParticleQuadMesh.Material = _sharedParticleMat;
		}

		_sparkProcessMat = new ParticleProcessMaterial
		{
			Direction = Vector3.Zero,
			Spread = 180.0f,
			InitialVelocityMin = 5.0f,
			InitialVelocityMax = 9.0f,
			DampingMin = 14.0f,
			DampingMax = 22.0f,
			Gravity = new Vector3(0, -2.5f, 0),
			ScaleMin = 0.12f,
			ScaleMax = 0.28f,
			Color = _color
		};

		_sparkParticles = new GpuParticles3D
		{
			Name = "ElectricParticles",
			Amount = 16,
			Lifetime = 0.35f,
			OneShot = true,
			Explosiveness = 0.95f,
			ProcessMaterial = _sparkProcessMat,
			DrawPass1 = SharedParticleQuadMesh,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			Emitting = true
		};
		AddChild(_sparkParticles);
	}

	protected override void UpdateEffect(float dt)
	{
		base.UpdateEffect(dt);

		float progress = Mathf.Clamp(_elapsed / Duration, 0f, 1f);

		// Animate solid core contraction on impact
		if (_coreMesh != null)
		{
			float coreScale = Mathf.Max(0.001f, 1.0f - progress * 2.2f);
			_coreMesh.Scale = Vector3.One * coreScale;
		}

		// Animate plasma shader shockwave expansion and decay (per-instance uniform)
		if (_plasmaMesh != null)
		{
			_plasmaMesh.SetInstanceShaderParameter("progress", progress);
		}

		if (_plasmaMesh != null)
		{
			float expandScale = 0.6f + progress * 0.9f;
			_plasmaMesh.Scale = Vector3.One * expandScale;
		}

		// Fixed 30 Hz spark crackle for consistent jitter across refresh rates
		_sparkJitterAccum += dt;
		if (_sparkJitterAccum >= 0.033f)
		{
			_sparkJitterAccum = 0f;
			float sparkDecay = 1.0f - progress;
			for (int i = 0; i < _sparkMeshes.Length; i++)
			{
				if (_sparkMeshes[i] != null)
				{
					float jitterScale = (0.7f + _visualRng.RandfRange(-0.25f, 0.35f)) * sparkDecay;
					_sparkMeshes[i].Scale = Vector3.One * jitterScale;
					_sparkMeshes[i].RotationDegrees = new Vector3(0, 0, _visualRng.RandfRange(0f, 360f));
				}
			}
		}

		if (progress >= 1.0f)
		{
			EndEffect();
		}
	}

	private void ApplyColors()
	{
		Color glowColor = BoostColor(_color);

		if (_coreMesh != null)
		{
			_coreMesh.MaterialOverride = GetCoreMaterial(_color);
		}
		if (_plasmaMesh != null)
		{
			_plasmaMesh.SetInstanceShaderParameter("color_tint", _color);
		}
		for (int i = 0; i < _sparkMeshes.Length; i++)
		{
			if (_sparkMeshes[i] != null)
			{
				_sparkMeshes[i].MaterialOverride = GetSparkMaterial(_color);
			}
		}
		if (_sparkProcessMat != null)
		{
			_sparkProcessMat.Color = glowColor;
		}
	}

	private static ShaderMaterial SharedPlasmaMaterial
	{
		get
		{
			if (_sharedPlasmaMat == null || !GodotObject.IsInstanceValid(_sharedPlasmaMat))
			{
				_plasmaShader ??= ResourceLoader.Load<Shader>("res://shaders/plasma_hit.gdshader");
				_sharedPlasmaMat = new ShaderMaterial
				{
					Shader = _plasmaShader
				};
				_sharedPlasmaMat.SetShaderParameter("intensity", 3.0f);
			}
			return _sharedPlasmaMat;
		}
	}

	private static StandardMaterial3D GetCoreMaterial(Color color)
	{
		if (!_coreMatCache.TryGetValue(color, out var mat))
		{
			mat = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				BlendMode = BaseMaterial3D.BlendModeEnum.Mix,
				Transparency = BaseMaterial3D.TransparencyEnum.Disabled,
				AlbedoColor = color
			};
			_coreMatCache[color] = mat;
		}
		return mat;
	}

	private static StandardMaterial3D GetSparkMaterial(Color color)
	{
		if (!_sparkMatCache.TryGetValue(color, out var mat))
		{
			_sparkTexture ??= ResourceLoader.Load<Texture2D>("res://assets/effects/textures/spark_burst.png");
			mat = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				BlendMode = BaseMaterial3D.BlendModeEnum.Add,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
				AlbedoTexture = _sparkTexture,
				AlbedoColor = BoostColor(color) * 1.8f
			};
			_sparkMatCache[color] = mat;
		}
		return mat;
	}

	private static Color BoostColor(Color c)
	{
		float maxChannel = Mathf.Max(c.R, Mathf.Max(c.G, c.B));
		if (maxChannel < 0.55f && maxChannel > 0.001f)
		{
			float boost = 0.85f / maxChannel;
			return new Color(c.R * boost, c.G * boost, c.B * boost, c.A);
		}
		return c;
	}

	public static void ReleaseShared()
	{
		_sharedPlasmaMat = null;
		_coreMatCache.Clear();
		_sparkMatCache.Clear();
		_plasmaShader = null;
		_sparkTexture = null;
		_sharedParticleMat = null;
	}
}
