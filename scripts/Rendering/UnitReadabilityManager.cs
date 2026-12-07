using System.Collections.Generic;
using Godot;

// Applies a shared Fresnel rim and contour overlay to unit meshes.
public static class UnitReadabilityManager
{
	private const string RimShaderPath = "res://shaders/unit_readability_rim.gdshader";

	private static Shader _rimShader;
	private static ShaderMaterial _allyMat;
	private static ShaderMaterial _enemyMat;
	private static readonly List<MeshInstance3D> _scratchMeshes = new(16);

	private static Shader GetShader()
	{
		return _rimShader ??= ResourceLoader.Load<Shader>(RimShaderPath);
	}

	private static ShaderMaterial GetMaterial(bool isEnemy)
	{
		Shader sh = GetShader();
		if (sh == null) return null;

		if (isEnemy)
		{
			if (_enemyMat == null)
			{
				_enemyMat = new ShaderMaterial { Shader = sh };
				_enemyMat.SetShaderParameter("rim_color", new Color(1.00f, 0.72f, 0.68f, 1.0f));
				_enemyMat.SetShaderParameter("rim_strength", 0.30f);
				_enemyMat.SetShaderParameter("rim_power", 2.75f);
				_enemyMat.SetShaderParameter("dark_edge_color", new Color(0.05f, 0.03f, 0.05f, 1.0f));
				_enemyMat.SetShaderParameter("dark_edge_strength", 0.24f);
			}
			return _enemyMat;
		}

		if (_allyMat == null)
		{
			_allyMat = new ShaderMaterial { Shader = sh };
			_allyMat.SetShaderParameter("rim_color", new Color(0.76f, 0.92f, 1.00f, 1.0f));
			_allyMat.SetShaderParameter("rim_strength", 0.30f);
			_allyMat.SetShaderParameter("rim_power", 2.75f);
			_allyMat.SetShaderParameter("dark_edge_color", new Color(0.04f, 0.05f, 0.08f, 1.0f));
			_allyMat.SetShaderParameter("dark_edge_strength", 0.24f);
		}
		return _allyMat;
	}

	public static void ApplyToUnit(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return;
		if (unit.DissolveProgress > 0.01f) return;

		int localId = PlayerManager.Instance?.LocalPlayerId ?? 1;
		bool isEnemy = unit.IsEnemyUnit || (unit.OwningPlayerNumber > 0 && unit.OwningPlayerNumber != localId);
		ShaderMaterial mat = GetMaterial(isEnemy);
		if (mat == null) return;

		UnitOutlineManager.CollectSilhouetteMeshes(unit.CachedMeshInstances, _scratchMeshes, unit.ExcludedOutlineMeshes);
		for (int i = 0; i < _scratchMeshes.Count; i++)
		{
			var mesh = _scratchMeshes[i];
			if (mesh != null && GodotObject.IsInstanceValid(mesh))
			{
				if (mesh.MaterialOverlay != null && mesh.MaterialOverlay != _allyMat && mesh.MaterialOverlay != _enemyMat)
					continue;
				// Skip cutout/custom materials to avoid redrawing unmasked geometry.
				if (IsOpaque(mesh)) mesh.MaterialOverlay = mat;
				else if (mesh.MaterialOverlay == _allyMat || mesh.MaterialOverlay == _enemyMat) mesh.MaterialOverlay = null;
			}
		}
		_scratchMeshes.Clear();
	}

	private static bool IsOpaque(MeshInstance3D mesh)
	{
		for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
		{
			var material = mesh.MaterialOverride ?? mesh.GetSurfaceOverrideMaterial(i) ?? mesh.Mesh.SurfaceGetMaterial(i);
			if (material is ShaderMaterial || material is BaseMaterial3D { Transparency: not BaseMaterial3D.TransparencyEnum.Disabled })
				return false;
		}
		return true;
	}

	public static void ClearFromUnit(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;
		var meshes = unit.CachedMeshInstances;
		for (int i = 0; i < meshes.Count; i++)
		{
			var mesh = meshes[i];
			if (mesh != null && GodotObject.IsInstanceValid(mesh) && mesh.MaterialOverlay is ShaderMaterial sm && sm.Shader == _rimShader)
			{
				mesh.MaterialOverlay = null;
			}
		}
	}

	public static void ReleaseShared()
	{
		_allyMat = null;
		_enemyMat = null;
		_rimShader = null;
	}
}
