using System;
using System.Collections.Generic;
using Godot;

public partial class SunCrownSphereEffect : ProjectileEffect
{
	[Export] public float PulseFrequency { get; set; } = 8.5f;
	[Export] public float PulseIntensity { get; set; } = 0.22f;

	private MeshInstance3D _coreMesh;
	private MeshInstance3D _crownMesh;
	private MeshInstance3D _haloMesh;

	private GpuParticles3D _trailParticles;
	private ParticleProcessMaterial _trailProcessMat;

	private GpuParticles3D _sparkParticles;
	private ParticleProcessMaterial _sparkProcessMat;

	private float _pulseTimer = 0f;
	private bool _particlesStartedForCycle;
	private Color _currentColor = new Color(0.95f, 0.75f, 0.25f, 1.0f);

	private static Texture2D _crownTexture;
	private static Texture2D _glowTexture;
	private static Texture2D _sparkTexture;
	private static readonly Dictionary<Color, StandardMaterial3D> _coreMatCache = new();
	private static readonly Dictionary<Color, StandardMaterial3D> _haloMatCache = new();
	private static readonly Dictionary<Color, StandardMaterial3D> _crownMatCache = new();

	public override Color VisualColor
	{
		get => _currentColor;
		set
		{
			_currentColor = value;
			base.VisualColor = value;
			ApplyColors();
		}
	}

	public void SetColor(Color color) => VisualColor = color;

	protected override void ApplyVisualColor()
	{
	}

	public override void _Ready()
	{
		if (PovRenderOptimizer.IsBoardViewed(ResolveBoardId()))
		{
			EnsureVisualsBuilt();
		}

		base._Ready();

		if (_coreMesh != null && GodotObject.IsInstanceValid(_coreMesh))
		{
			ApplyScaleToParticles(CurrentEffectScale());
			ApplyTransition(CalculateTransitionFactor());
		}
	}

	protected override void EnsureVisualsBuilt()
	{
		base.EnsureVisualsBuilt();
		if (_coreMesh == null || !GodotObject.IsInstanceValid(_coreMesh))
		{
			_crownTexture ??= ResourceLoader.Load<Texture2D>("res://assets/effects/textures/ping4.png");
			_glowTexture ??= ResourceLoader.Load<Texture2D>("res://assets/effects/textures/genericglow64.png");
			_sparkTexture ??= ResourceLoader.Load<Texture2D>("res://assets/effects/textures/star2.png");

			BuildVisuals();
		}

		ApplyColors();
		ApplyScaleToParticles(CurrentEffectScale());
		ApplyTransition(CalculateTransitionFactor());

		if (!_particlesStartedForCycle)
		{
			_particlesStartedForCycle = true;
			if (_trailParticles != null && GodotObject.IsInstanceValid(_trailParticles))
			{
				_trailParticles.Restart();
				_trailParticles.Emitting = true;
			}
			if (_sparkParticles != null && GodotObject.IsInstanceValid(_sparkParticles))
			{
				_sparkParticles.Restart();
				_sparkParticles.Emitting = true;
			}
		}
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

		if (_trailProcessMat != null)
		{
			_trailProcessMat.ScaleMin = 0.20f * maxDim;
			_trailProcessMat.ScaleMax = 0.30f * maxDim;
		}
		if (_sparkProcessMat != null)
		{
			_sparkProcessMat.ScaleMin = 0.08f * maxDim;
			_sparkProcessMat.ScaleMax = 0.16f * maxDim;
		}
	}

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		_pulseTimer = 0f;
		_particlesStartedForCycle = false;
		VisualColor = new Color(0.95f, 0.75f, 0.25f, 1.0f);
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		if (PovRenderOptimizer.IsBoardViewed(ResolveBoardId()) && _coreMesh != null && GodotObject.IsInstanceValid(_coreMesh))
		{
			EnsureVisualsBuilt();
		}
	}

	private Vector3 CurrentEffectScale()
	{
		return (ScaleOnUnit && ScaleUnit != null)
			? BaseScale * GetEffectiveUnitScaleMultiplier()
			: (BaseScale != Vector3.Zero ? BaseScale : Vector3.One);
	}

	private static readonly SphereMesh SharedCoreMesh = new() { Radius = 0.18f, Height = 0.36f, RadialSegments = 12, Rings = 6 };
	private static readonly QuadMesh SharedHaloMesh = new() { Size = new Vector2(0.70f, 0.70f) };
	private static readonly QuadMesh SharedCrownMesh = new() { Size = new Vector2(0.95f, 0.95f) };
	private static readonly QuadMesh SharedTrailQuadMesh = new() { Size = new Vector2(0.30f, 0.30f) };
	private static readonly QuadMesh SharedSparkQuadMesh = new() { Size = new Vector2(0.14f, 0.14f) };

	private static StandardMaterial3D _sharedTrailQuadMat;
	private static StandardMaterial3D _sharedSparkQuadMat;

	private void BuildVisuals()
	{
		if (_coreMesh != null && GodotObject.IsInstanceValid(_coreMesh)) return;

		// 1. Core Solid Sphere (solid unshaded mix blend, 100% opaque)
		_coreMesh = new MeshInstance3D
		{
			Name = "CoreSphere",
			Mesh = SharedCoreMesh,
			MaterialOverride = GetCoreMaterial(_currentColor),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_coreMesh);

		// 2. Soft Corona Halo
		_haloMesh = new MeshInstance3D
		{
			Name = "CoronaHalo",
			Mesh = SharedHaloMesh,
			MaterialOverride = GetHaloMaterial(_currentColor),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_haloMesh);

		// 3. Sun Crown (Solar Corona Rays)
		_crownMesh = new MeshInstance3D
		{
			Name = "SunCrown",
			Mesh = SharedCrownMesh,
			MaterialOverride = GetCrownMaterial(_currentColor),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_crownMesh);

		// 4. Continuous Plasma Trail (in world space)
		if (_sharedTrailQuadMat == null)
		{
			_sharedTrailQuadMat = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				BlendMode = BaseMaterial3D.BlendModeEnum.Add,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
				AlbedoTexture = _glowTexture,
				VertexColorUseAsAlbedo = true
			};
			SharedTrailQuadMesh.Material = _sharedTrailQuadMat;
		}

		_trailProcessMat = new ParticleProcessMaterial
		{
			Gravity = Vector3.Zero,
			ScaleMin = 0.20f,
			ScaleMax = 0.30f,
			Color = _currentColor
		};

		_trailParticles = new GpuParticles3D
		{
			Name = "TrailParticles",
			Amount = 20,
			Lifetime = 0.35f,
			LocalCoords = false,
			ProcessMaterial = _trailProcessMat,
			DrawPass1 = SharedTrailQuadMesh,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			Emitting = true
		};
		AddChild(_trailParticles);

		// 5. Sparkling Motes / Flares along Trail
		if (_sharedSparkQuadMat == null)
		{
			_sharedSparkQuadMat = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				BlendMode = BaseMaterial3D.BlendModeEnum.Add,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
				AlbedoTexture = _sparkTexture,
				VertexColorUseAsAlbedo = true
			};
			SharedSparkQuadMesh.Material = _sharedSparkQuadMat;
		}

		_sparkProcessMat = new ParticleProcessMaterial
		{
			Spread = 70.0f,
			InitialVelocityMin = 0.3f,
			InitialVelocityMax = 1.4f,
			Gravity = new Vector3(0f, -0.8f, 0f),
			ScaleMin = 0.08f,
			ScaleMax = 0.16f,
			Color = _currentColor
		};

		_sparkParticles = new GpuParticles3D
		{
			Name = "SparkParticles",
			Amount = 12,
			Lifetime = 0.45f,
			LocalCoords = false,
			ProcessMaterial = _sparkProcessMat,
			DrawPass1 = SharedSparkQuadMesh,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			Emitting = true
		};
		AddChild(_sparkParticles);
	}

	protected override void UpdateVisualFrame(float dt)
	{
		if (CurrentPovTier == PovVisibilityTier.Culled) return;

		// Pulsating animation & rotation at full monitor FPS on viewed boards
		float animRate = AnimationSpeed <= 0.001f ? 1.0f : AnimationSpeed;
		_pulseTimer += dt * PulseFrequency * animRate;

		float crownPulse = 1.0f + PulseIntensity * Mathf.Sin(_pulseTimer);
		float haloPulse = 1.0f + (PulseIntensity * 0.7f) * Mathf.Cos(_pulseTimer * 1.15f);
		float corePulse = 1.0f + (PulseIntensity * 0.35f) * Mathf.Sin(_pulseTimer * 1.8f);

		if (_crownMesh != null)
		{
			_crownMesh.Scale = Vector3.One * crownPulse;
			_crownMesh.RotateObjectLocal(Vector3.Back, dt * 2.4f * animRate);
		}

		if (_haloMesh != null)
		{
			_haloMesh.Scale = Vector3.One * haloPulse;
		}

		if (_coreMesh != null)
		{
			_coreMesh.Scale = Vector3.One * corePulse;
		}
	}

	private void ApplyColors()
	{
		Color glowColor = BoostColor(_currentColor);

		if (_coreMesh != null)
		{
			_coreMesh.MaterialOverride = GetCoreMaterial(_currentColor);
		}
		if (_crownMesh != null)
		{
			_crownMesh.MaterialOverride = GetCrownMaterial(_currentColor);
		}
		if (_haloMesh != null)
		{
			_haloMesh.MaterialOverride = GetHaloMaterial(_currentColor);
		}
		if (_trailProcessMat != null)
		{
			_trailProcessMat.Color = glowColor;
		}
		if (_sparkProcessMat != null)
		{
			_sparkProcessMat.Color = glowColor;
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

	private static StandardMaterial3D GetHaloMaterial(Color color)
	{
		if (!_haloMatCache.TryGetValue(color, out var mat))
		{
			_glowTexture ??= ResourceLoader.Load<Texture2D>("res://assets/effects/textures/genericglow64.png");
			mat = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				BlendMode = BaseMaterial3D.BlendModeEnum.Add,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
				AlbedoTexture = _glowTexture,
				AlbedoColor = BoostColor(color) * 1.2f
			};
			_haloMatCache[color] = mat;
		}
		return mat;
	}

	private static StandardMaterial3D GetCrownMaterial(Color color)
	{
		if (!_crownMatCache.TryGetValue(color, out var mat))
		{
			_crownTexture ??= ResourceLoader.Load<Texture2D>("res://assets/effects/textures/ping4.png");
			mat = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				BlendMode = BaseMaterial3D.BlendModeEnum.Add,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
				AlbedoTexture = _crownTexture,
				AlbedoColor = BoostColor(color) * 1.6f
			};
			_crownMatCache[color] = mat;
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
		_coreMatCache.Clear();
		_haloMatCache.Clear();
		_crownMatCache.Clear();
		_crownTexture = null;
		_glowTexture = null;
		_sparkTexture = null;
		_sharedTrailQuadMat = null;
		_sharedSparkQuadMat = null;
	}
}
