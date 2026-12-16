using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Settings;

// Applies material filtering, AA, anisotropy, and mesh LOD profiles.
public static class MaterialQualityManager
{
	private const int MaxMaterialPasses = 8;
	private static readonly Dictionary<ulong, HashSet<string>> ShaderUniformNames = new();
	public const BaseMaterial3D.TextureFilterEnum MaterialTextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps;
	public const float BaseMeshLodBias = 1f;
	public const float ViewportMeshLodThreshold = 1f;
	public const float TextureMipmapBias = 0f;

	public readonly struct QualityProfile
	{
		public BaseMaterial3D.TextureFilterEnum TextureFilter { get; init; }
		public Viewport.AnisotropicFiltering Anisotropy { get; init; }
		public float LodBias { get; init; }
		public float MeshLodThreshold { get; init; }
		public float MipmapBias { get; init; }
	}

	public static CharacterVfxQualitySetting GetCurrentQuality() =>
		SettingsManager.Instance?.Current?.CharacterVfxQuality ?? CharacterVfxQualitySetting.High;

	public static QualityProfile GetProfile(CharacterVfxQualitySetting quality)
	{
		var settings = SettingsManager.Instance?.Current;
		return new QualityProfile
		{
			TextureFilter = MaterialTextureFilter,
			Anisotropy = (settings?.AnisotropicFiltering ?? 16) switch
			{
				2 => Viewport.AnisotropicFiltering.Anisotropy2X,
				4 => Viewport.AnisotropicFiltering.Anisotropy4X,
				8 => Viewport.AnisotropicFiltering.Anisotropy8X,
				16 => Viewport.AnisotropicFiltering.Anisotropy16X,
				_ => Viewport.AnisotropicFiltering.Disabled
			},
			LodBias = BaseMeshLodBias,
			MeshLodThreshold = ViewportMeshLodThreshold,
			MipmapBias = TextureMipmapBias
		};
	}

	public static void ApplyToViewport(Viewport viewport, CharacterVfxQualitySetting quality)
	{
		if (viewport == null) return;
		QualityProfile profile = GetProfile(quality);
		viewport.AnisotropicFilteringLevel = profile.Anisotropy;
		viewport.MeshLodThreshold = profile.MeshLodThreshold;
		viewport.TextureMipmapBias = TextureMipmapBias;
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

		foreach (Node vfx in tree.GetNodesInGroup("active_vfx"))
		{
			if (vfx != null && GodotObject.IsInstanceValid(vfx))
			{
				ApplyRecursive(vfx, in profile, isCharacter: false);
				if (vfx is SpecialEffect se) se.RefreshFullLodBiasCache();
			}
		}

		Node scene = tree.CurrentScene;
		if (scene != null && GodotObject.IsInstanceValid(scene))
		{
			ApplyToPlayerAvatars(scene, in profile);
		}

		if (PlayerManager.Instance != null)
			foreach (var board in PlayerManager.Instance.GetAllBoards().Values)
				board.RefreshBoardViewQuality();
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
		Span<ulong> visited = stackalloc ulong[MaxMaterialPasses];
		for (int pass = 0; mat != null && pass < MaxMaterialPasses; pass++, mat = mat.NextPass)
		{
			ulong id = mat.GetInstanceId();
			if (visited[..pass].Contains(id)) break;
			visited[pass] = id;

			if (mat is BaseMaterial3D baseMat)
				ApplyToBaseMaterial(baseMat, in profile);
			else if (mat is ShaderMaterial shaderMat && shaderMat.Shader is Shader shader)
				ApplyToShaderMaterial(shaderMat, shader, in profile, isCharacter);
		}
	}

	private static void ApplyToBaseMaterial(BaseMaterial3D baseMat, in QualityProfile profile)
	{

		if (baseMat.TextureFilter != profile.TextureFilter)
		{
			baseMat.TextureFilter = profile.TextureFilter;
		}

		if (baseMat.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor)
		{
			baseMat.AlphaAntialiasingMode = BaseMaterial3D.AlphaAntiAliasing.Off;
		}
	}

	private static void ApplyToShaderMaterial(ShaderMaterial material, Shader shader, in QualityProfile profile, bool isCharacter)
	{
		ulong id = shader.GetInstanceId();
		if (!ShaderUniformNames.TryGetValue(id, out var names))
		{
			names = new HashSet<string>();
			foreach (var uniform in shader.GetShaderUniformList())
				names.Add(uniform.AsGodotDictionary()["name"].AsString());
			ShaderUniformNames.Add(id, names);
		}

		if (names.Contains("minification_aa"))
			material.SetShaderParameter("minification_aa", isCharacter ? 0.35f : 0.25f);
		if (names.Contains("mipmap_bias"))
			material.SetShaderParameter("mipmap_bias", profile.MipmapBias);
	}
}
