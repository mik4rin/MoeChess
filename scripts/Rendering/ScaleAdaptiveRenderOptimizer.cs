using Godot;

// Scale-adaptive 2D icon RGSS shader and 3D world-size LOD bias helper.
public static class ScaleAdaptiveRenderOptimizer
{
	private const string UiIconShaderPath = "res://shaders/ui_scale_adaptive_icon.gdshader";
	private static Shader _uiIconShader;
	private static ShaderMaterial _rectIconMaterial;
	private static ShaderMaterial _circleIconMaterial;

	private const float SmallElementRadiusThreshold = 0.9f;
	private const float FullDetailRadiusThreshold = 1.8f;

	public static Shader UiIconShader =>
		_uiIconShader ??= ResourceLoader.Load<Shader>(UiIconShaderPath);

	public static ShaderMaterial GetUiIconMaterial(bool circularMask = false)
	{
		if (circularMask)
		{
			if (_circleIconMaterial == null && UiIconShader != null)
			{
				_circleIconMaterial = new ShaderMaterial { Shader = UiIconShader };
				_circleIconMaterial.SetShaderParameter("use_circle_mask", true);
			}
			return _circleIconMaterial;
		}

		if (_rectIconMaterial == null && UiIconShader != null)
		{
			_rectIconMaterial = new ShaderMaterial { Shader = UiIconShader };
			_rectIconMaterial.SetShaderParameter("use_circle_mask", false);
		}
		return _rectIconMaterial;
	}

	public static void ApplyToUiIcon(TextureRect rect, bool circularMask = false)
	{
		if (rect == null || !GodotObject.IsInstanceValid(rect)) return;
		rect.TextureFilter = Control.TextureFilterEnum.LinearWithMipmapsAnisotropic;
		ShaderMaterial mat = GetUiIconMaterial(circularMask);
		if (mat != null)
		{
			rect.Material = mat;
		}
	}

	// Computes world-size-adaptive LOD bias to avoid small-mesh shimmer.
	public static float ComputeAdaptiveLodBias(GeometryInstance3D geom, float baseLodBias, bool isCharacter)
	{
		if (geom == null || baseLodBias <= 1.0f) return baseLodBias;

		float radius = EstimateWorldRadius(geom);
		if (radius <= 0.001f) return baseLodBias;

		float sizeT = Mathf.Clamp(
			(radius - SmallElementRadiusThreshold) / (FullDetailRadiusThreshold - SmallElementRadiusThreshold),
			0.0f,
			1.0f);

		float minBias = isCharacter ? Mathf.Min(1.25f, baseLodBias) : 0.85f;
		return Mathf.Lerp(minBias, baseLodBias, sizeT);
	}

	public static float EstimateWorldRadius(GeometryInstance3D geom)
	{
		if (geom == null) return 0f;

		Aabb aabb = geom.GetAabb();
		Vector3 size = aabb.Size;
		if (size.LengthSquared() < 0.00001f) return 0f;

		Vector3 worldScale = Vector3.One;
		if (geom.IsInsideTree())
		{
			worldScale = geom.GlobalTransform.Basis.Scale.Abs();
		}
		else
		{
			worldScale = GetAccumulatedLocalScale(geom);
		}

		Vector3 worldSize = new Vector3(
			size.X * worldScale.X,
			size.Y * worldScale.Y,
			size.Z * worldScale.Z);

		return worldSize.Length() * 0.5f;
	}

	private static Vector3 GetAccumulatedLocalScale(Node3D node)
	{
		Vector3 scale = Vector3.One;
		Node cur = node;
		int depth = 0;
		while (cur is Node3D n3d && depth < 12)
		{
			Vector3 s = n3d.Transform.Basis.Scale.Abs();
			scale = new Vector3(scale.X * s.X, scale.Y * s.Y, scale.Z * s.Z);
			cur = cur.GetParent();
			depth++;
		}
		return scale;
	}
}
