using System;
using System.Collections.Generic;
using Godot;

// Merges character mesh surfaces sharing a material, preserving skinning.
public static class UnitMeshOptimizer
{
	private static readonly Dictionary<ulong, Mesh> OptimizedMeshes = new();

	public static Mesh Optimize(Mesh source)
	{
		if (source == null || source.GetSurfaceCount() < 2)
		{
			return source;
		}

		ulong sourceId = source.GetInstanceId();
		if (OptimizedMeshes.TryGetValue(sourceId, out Mesh cached))
		{
			return cached;
		}

		if (source is ArrayMesh arrayMesh && arrayMesh.GetBlendShapeCount() > 0)
		{
			OptimizedMeshes[sourceId] = source;
			return source;
		}

		var groups = new Dictionary<ulong, List<int>>();
		int surfaceCount = source.GetSurfaceCount();
		for (int surface = 0; surface < surfaceCount; surface++)
		{
			Material material = source.SurfaceGetMaterial(surface);
			ulong materialId = material?.GetInstanceId() ?? 0;
			if (!groups.TryGetValue(materialId, out List<int> surfaces))
			{
				surfaces = new List<int>();
				groups.Add(materialId, surfaces);
			}
			surfaces.Add(surface);
		}

		bool hasMergeCandidate = false;
		foreach (List<int> surfaces in groups.Values)
		{
			if (surfaces.Count > 1)
			{
				hasMergeCandidate = true;
				break;
			}
		}

		if (!hasMergeCandidate)
		{
			OptimizedMeshes[sourceId] = source;
			return source;
		}

		var optimized = new ArrayMesh();
		foreach (KeyValuePair<ulong, List<int>> group in groups)
		{
			List<int> surfaces = group.Value;
			var surfaceTool = new SurfaceTool();
			surfaceTool.Begin(Mesh.PrimitiveType.Triangles);
			for (int i = 0; i < surfaces.Count; i++)
			{
				surfaceTool.AppendFrom(source, surfaces[i], Transform3D.Identity);
			}

			optimized.AddSurfaceFromArrays(
				Mesh.PrimitiveType.Triangles,
				surfaceTool.CommitToArrays());
			int optimizedSurface = optimized.GetSurfaceCount() - 1;
			optimized.SurfaceSetMaterial(optimizedSurface, source.SurfaceGetMaterial(surfaces[0]));
		}

		OptimizedMeshes[sourceId] = optimized;
		return optimized;
	}

	public static void ApplySuigintouMaterialFixes(Node node)
	{
		if (node == null) return;
		if (node is MeshInstance3D mesh && mesh.Mesh != null)
		{
			for (int s = 0; s < mesh.Mesh.GetSurfaceCount(); s++)
			{
				var mat = mesh.GetSurfaceOverrideMaterial(s) ?? mesh.Mesh.SurfaceGetMaterial(s);
				if (mat is BaseMaterial3D baseMat)
				{
					var dup = (BaseMaterial3D)baseMat.Duplicate();
					string name = dup.ResourceName;
					if (name.Contains("facewing", StringComparison.OrdinalIgnoreCase) ||
						name.Contains("wing", StringComparison.OrdinalIgnoreCase) ||
						name.Contains("feather", StringComparison.OrdinalIgnoreCase))
					{
						dup.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
						dup.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
						dup.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Always;
					}
					else if (name.Contains("cloth", StringComparison.OrdinalIgnoreCase))
					{
						dup.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
						dup.AlphaScissorThreshold = 0.15f;
						dup.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
					}
					mesh.SetSurfaceOverrideMaterial(s, dup);
				}
			}
		}
		for (int i = 0; i < node.GetChildCount(); i++)
		{
			ApplySuigintouMaterialFixes(node.GetChild(i));
		}
	}
}
