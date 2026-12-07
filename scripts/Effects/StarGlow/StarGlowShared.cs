using Godot;

// Lazily loaded assets shared across all star glow effect instances.
public static class StarGlowShared
{
	public const string RayShaderPath = "res://assets/effects/hit/star_rays.gdshader";
	public const string ParticleTexturePath = "res://assets/effects/textures/star_particle.png";

	public static Shader RayShader { get; private set; }
	public static QuadMesh RayQuad { get; private set; }
	public static QuadMesh ParticleQuad { get; private set; }
	public static GradientTexture1D ParticleFade { get; private set; }
	public static CurveTexture ParticleScale { get; private set; }

	// Releases shared Godot resources for clean .NET assembly reload.
	public static void Reset()
	{
		RayShader = null;
		RayQuad = null;
		ParticleQuad = null;
		ParticleFade = null;
		ParticleScale = null;
	}

	public static void Ensure()
	{
		if (RayShader != null
			&& RayQuad != null
			&& ParticleQuad != null
			&& ParticleFade != null
			&& ParticleScale != null)
		{
			return;
		}

		RayShader ??= ResourceLoader.Load<Shader>(RayShaderPath);

		RayQuad ??= new QuadMesh
		{
			Size = Vector2.One
		};

		if (ParticleQuad == null)
		{
			Texture2D texture = ResourceLoader.Load<Texture2D>(ParticleTexturePath);
			StandardMaterial3D material = new()
			{
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				VertexColorUseAsAlbedo = true,
				AlbedoTexture = texture,
				BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
				BillboardKeepScale = true,
				NoDepthTest = false
			};

			ParticleQuad = new QuadMesh
			{
				Size = Vector2.One,
				Material = material
			};
		}

		ParticleFade ??= CreateFadeGradient();
		ParticleScale ??= CreateScaleCurve();
	}

	public static MeshInstance3D FindFirstMesh(Node node)
	{
		if (node == null)
		{
			return null;
		}

		foreach (Node child in node.GetChildren())
		{
			if (child is MeshInstance3D mesh)
			{
				return mesh;
			}

			MeshInstance3D nested = FindFirstMesh(child);
			if (nested != null)
			{
				return nested;
			}
		}

		return null;
	}

	private static GradientTexture1D CreateFadeGradient()
	{
		Gradient gradient = new()
		{
			Offsets = new[] { 0.0f, 0.18f, 1.0f },
			Colors = new[]
			{
				new Color(1.0f, 1.0f, 1.0f, 1.0f),
				new Color(1.0f, 1.0f, 1.0f, 1.0f),
				new Color(1.0f, 1.0f, 1.0f, 0.0f)
			}
		};

		return new GradientTexture1D
		{
			Gradient = gradient,
			UseHdr = false
		};
	}

	private static CurveTexture CreateScaleCurve()
	{
		Curve curve = new();
		curve.ClearPoints();
		curve.AddPoint(new Vector2(0.0f, 0.35f));
		curve.AddPoint(new Vector2(0.25f, 1.0f));
		curve.AddPoint(new Vector2(1.0f, 0.0f));

		return new CurveTexture
		{
			Curve = curve
		};
	}
}
