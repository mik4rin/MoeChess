using Godot;
using MoeChess.Settings;

// Applies material filtering, AA, anisotropy, and mesh LOD profiles.
public static class MaterialQualityManager
{
	public readonly struct QualityProfile
	{
		public BaseMaterial3D.TextureFilterEnum TextureFilter { get; init; }
		public BaseMaterial3D.AlphaAntiAliasing AlphaAntialiasing { get; init; }
		public Viewport.AnisotropicFiltering Anisotropy { get; init; }
		public float LodBias { get; init; }
		public float MeshLodThreshold { get; init; }
		public float MipmapBias { get; init; }
	}

	public static CharacterVfxQualitySetting GetCurrentQuality() =>
		SettingsManager.Instance?.Current?.CharacterVfxQuality ?? CharacterVfxQualitySetting.High;

	public static QualityProfile GetProfile(CharacterVfxQualitySetting quality) => quality switch
	{
		CharacterVfxQualitySetting.Low => new QualityProfile
		{
			TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
			AlphaAntialiasing = BaseMaterial3D.AlphaAntiAliasing.Off,
			Anisotropy = Viewport.AnisotropicFiltering.Anisotropy4X,
			LodBias = 1.0f,
			MeshLodThreshold = 1.5f,
			MipmapBias = 0.0f
		},
		CharacterVfxQualitySetting.Medium => new QualityProfile
		{
			TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
			AlphaAntialiasing = BaseMaterial3D.AlphaAntiAliasing.AlphaToCoverage,
			Anisotropy = Viewport.AnisotropicFiltering.Anisotropy8X,
			LodBias = 1.75f,
			MeshLodThreshold = 0.5f,
			MipmapBias = 0.0f
		},
		CharacterVfxQualitySetting.Ultra => new QualityProfile
		{
			TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
			AlphaAntialiasing = BaseMaterial3D.AlphaAntiAliasing.AlphaToCoverage,
			Anisotropy = Viewport.AnisotropicFiltering.Anisotropy16X,
			LodBias = 3.5f,
			MeshLodThreshold = 0.0f,
			MipmapBias = -0.1f
		},
		_ => new QualityProfile
		{
			TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
			AlphaAntialiasing = BaseMaterial3D.AlphaAntiAliasing.AlphaToCoverage,
			Anisotropy = Viewport.AnisotropicFiltering.Anisotropy16X,
			LodBias = 2.5f,
			MeshLodThreshold = 0.0f,
			MipmapBias = 0.0f
		}
	};

	public static void ApplyToViewport(Viewport viewport, CharacterVfxQualitySetting quality)
	{
		if (viewport == null) return;
		QualityProfile profile = GetProfile(quality);
		viewport.AnisotropicFilteringLevel = profile.Anisotropy;
		viewport.MeshLodThreshold = profile.MeshLodThreshold;
		viewport.TextureMipmapBias = profile.MipmapBias;
	}

	public static void ApplyToNode(Node root, CharacterVfxQualitySetting quality, bool isCharacter)
	{
		if (root == null || !GodotObject.IsInstanceValid(root)) return;
		QualityProfile profile = GetProfile(quality);
		ApplyRecursive(root, in profile, isCharacter);
	}

	public static void ApplyToSceneTree(SceneTree tree, CharacterVfxQualitySetting quality)
	{
		if (tree == null) return;
		QualityProfile profile = GetProfile(quality);

		var units = UnitBase.AllUnits;
		for (int i = 0; i < units.Count; i++)
		{
			var unit = units[i];
			if (unit != null && GodotObject.IsInstanceValid(unit) && unit.VisualModel != null)
			{
				ApplyRecursive(unit.VisualModel, in profile, isCharacter: true);
				unit.RefreshFullLodBiasCache();
			}
		}

		foreach (Node sfx in tree.GetNodesInGroup("active_sfx"))
		{
			if (sfx != null && GodotObject.IsInstanceValid(sfx))
			{
				ApplyRecursive(sfx, in profile, isCharacter: false);
				if (sfx is SpecialEffect se) se.RefreshFullLodBiasCache();
			}
		}

		Node scene = tree.CurrentScene;
		if (scene != null && GodotObject.IsInstanceValid(scene))
		{
			ApplyToPlayerAvatars(scene, in profile);
		}

		PovRenderOptimizer.RefreshAllNow();
	}

	private static void ApplyToPlayerAvatars(Node node, in QualityProfile profile)
	{
		if (node is CharacterBody3D && node is not UnitBase)
		{
			Node visual = node.GetNodeOrNull("VisualModel") ?? node;
			ApplyRecursive(visual, in profile, isCharacter: true);
			return;
		}

		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			Node child = node.GetChild(i);
			if (child is UnitBase || child is SpecialEffect || child is CanvasLayer) continue;
			ApplyToPlayerAvatars(child, in profile);
		}
	}

	private static void ApplyRecursive(Node node, in QualityProfile profile, bool isCharacter)
	{
		if (node is MeshInstance3D meshInst)
		{
			meshInst.LodBias = ScaleAdaptiveRenderOptimizer.ComputeAdaptiveLodBias(meshInst, profile.LodBias, isCharacter);
			ApplyToMaterial(meshInst.MaterialOverride, in profile, isCharacter);
			if (meshInst.Mesh != null)
			{
				int surfaces = meshInst.Mesh.GetSurfaceCount();
				for (int s = 0; s < surfaces; s++)
				{
					ApplyToMaterial(meshInst.GetSurfaceOverrideMaterial(s), in profile, isCharacter);
					ApplyToMaterial(meshInst.Mesh.SurfaceGetMaterial(s), in profile, isCharacter);
				}
				if (meshInst.Mesh is PrimitiveMesh prim)
				{
					ApplyToMaterial(prim.Material, in profile, isCharacter);
				}
			}
		}
		else if (node is GpuParticles3D gpu)
		{
			gpu.LodBias = ScaleAdaptiveRenderOptimizer.ComputeAdaptiveLodBias(gpu, profile.LodBias, isCharacter: false);
			ApplyToMaterial(gpu.MaterialOverride, in profile, isCharacter: false);
			int passCount = gpu.DrawPasses;
			for (int p = 0; p < passCount; p++)
			{
				ApplyToMesh(gpu.GetDrawPassMesh(p), in profile, isCharacter: false);
			}
		}
		else if (node is CpuParticles3D cpu)
		{
			cpu.LodBias = ScaleAdaptiveRenderOptimizer.ComputeAdaptiveLodBias(cpu, profile.LodBias, isCharacter: false);
			ApplyToMaterial(cpu.MaterialOverride, in profile, isCharacter: false);
			ApplyToMesh(cpu.Mesh, in profile, isCharacter: false);
		}

		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			ApplyRecursive(node.GetChild(i), in profile, isCharacter);
		}
	}

	private static void ApplyToMesh(Mesh mesh, in QualityProfile profile, bool isCharacter)
	{
		if (mesh == null) return;
		int surfaces = mesh.GetSurfaceCount();
		for (int s = 0; s < surfaces; s++)
		{
			ApplyToMaterial(mesh.SurfaceGetMaterial(s), in profile, isCharacter);
		}
		if (mesh is PrimitiveMesh prim)
		{
			ApplyToMaterial(prim.Material, in profile, isCharacter);
		}
	}

	private static void ApplyToMaterial(Material mat, in QualityProfile profile, bool isCharacter)
	{
		if (mat is not BaseMaterial3D baseMat) return;

		bool isNearest = baseMat.TextureFilter == BaseMaterial3D.TextureFilterEnum.Nearest
			|| baseMat.TextureFilter == BaseMaterial3D.TextureFilterEnum.NearestWithMipmaps
			|| baseMat.TextureFilter == BaseMaterial3D.TextureFilterEnum.NearestWithMipmapsAnisotropic;

		if (!isNearest && baseMat.TextureFilter != profile.TextureFilter)
		{
			baseMat.TextureFilter = profile.TextureFilter;
		}

		if (baseMat.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor)
		{
			if (baseMat.AlphaAntialiasingMode != profile.AlphaAntialiasing)
			{
				baseMat.AlphaAntialiasingMode = profile.AlphaAntialiasing;
			}
		}
	}
}
