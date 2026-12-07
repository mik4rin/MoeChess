using System.Collections.Generic;
using Godot;

// Applies a 1.5s head-to-feet dissolve shader to dead unit meshes.
public static class UnitDeathFade
{
	private static Shader _shader;
	private static readonly Dictionary<UnitBase, Tween> _activeTweens = new();
	private static readonly Dictionary<MeshInstance3D, Material> _savedOverrides = new();

	public static void CleanupForUnit(UnitBase unit)
	{
		if (unit == null) return;

		if (_activeTweens.Remove(unit, out var tween) && GodotObject.IsInstanceValid(tween))
		{
			tween.Kill();
		}

		var meshes = unit.CachedMeshInstances;
		if (meshes != null)
		{
			for (int i = 0; i < meshes.Count; i++)
			{
				var meshInst = meshes[i];
				if (meshInst != null)
				{
					_savedOverrides.Remove(meshInst);
				}
			}
		}
	}

	public static void Start(UnitBase unit, float delay = 0f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.VisualModel == null) return;

		if (_activeTweens.TryGetValue(unit, out var oldTw) && GodotObject.IsInstanceValid(oldTw))
		{
			oldTw.Kill();
			_activeTweens.Remove(unit);
		}

		// Off-board culled corpses skip shader allocation & tweens.
		if (unit.CurrentPovTier == PovVisibilityTier.Culled)
		{
			unit.SetOutlineVisible(false);
			UnitReadabilityManager.ClearFromUnit(unit);
			unit.DissolveProgress = 1.0f;
			unit.VisualModel.Visible = false;
			ShadowLightingManager.ApplyToUnit(unit);
			return;
		}

		if (delay > 0.001f)
		{
			var delayTween = unit.CreateTween();
			_activeTweens[unit] = delayTween;
			delayTween.TweenInterval(delay);
			delayTween.TweenCallback(Callable.From(() =>
			{
				_activeTweens.Remove(unit);
				if (GodotObject.IsInstanceValid(unit) && unit.Stats != null && unit.Stats.IsDead)
				{
					Start(unit, 0f);
				}
			}));
			return;
		}

		if (_shader == null)
		{
			_shader = GD.Load<Shader>("res://shaders/unit_death_dissolve.gdshader");
		}
		if (_shader == null) return;

		unit.SetOutlineVisible(false);
		UnitReadabilityManager.ClearFromUnit(unit);

		if (unit.CachedMeshInstances.Count == 0 && unit.VisualModel != null)
		{
			unit.CacheMeshInstances();
		}

		float headY = unit.GlobalPosition.Y + Mathf.Max(unit.GetHeadHeight(), 2.0f) + 0.35f;
		float feetY = unit.GlobalPosition.Y - 0.35f;
		float spanY = Mathf.Max(headY - feetY, 0.01f);
		float duration = CombatTuning.DeathFadeDuration;

		var dissolveMaterials = new List<ShaderMaterial>();
		var meshes = unit.CachedMeshInstances;
		for (int i = 0; i < meshes.Count; i++)
		{
			var meshInst = meshes[i];
			if (meshInst == null || !GodotObject.IsInstanceValid(meshInst) || meshInst.Mesh == null) continue;

			BaseMaterial3D overrideSource = meshInst.MaterialOverride as BaseMaterial3D;
			if (meshInst.MaterialOverride != null)
			{
				if (!_savedOverrides.ContainsKey(meshInst))
				{
					_savedOverrides[meshInst] = meshInst.MaterialOverride;
				}
				meshInst.MaterialOverride = null;
			}

			int surfaces = meshInst.Mesh.GetSurfaceCount();
			for (int s = 0; s < surfaces; s++)
			{
				var dissolve = new ShaderMaterial { Shader = _shader };
				var source = overrideSource ?? (meshInst.GetActiveMaterial(s) as BaseMaterial3D);
				if (source != null)
				{
					float alphaCut = 0f;
					if (source.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor) alphaCut = source.AlphaScissorThreshold;
					else if (source.Transparency == BaseMaterial3D.TransparencyEnum.Alpha) alphaCut = 0.5f;

					dissolve.SetShaderParameter("albedo_texture", source.AlbedoTexture);
					dissolve.SetShaderParameter("albedo_tint", source.AlbedoColor);
					dissolve.SetShaderParameter("alpha_cut", alphaCut);
				}
				else
				{
					dissolve.SetShaderParameter("albedo_tint", new Color(1f, 1f, 1f, 1f));
					dissolve.SetShaderParameter("alpha_cut", 0f);
				}

				dissolve.SetShaderParameter("front_y", headY);
				meshInst.SetSurfaceOverrideMaterial(s, dissolve);
				dissolveMaterials.Add(dissolve);
			}
		}

		if (dissolveMaterials.Count == 0) return;

		unit.DissolveProgress = 0.0f;
		bool dynamicShadowCleared = false;
		var tween = unit.CreateTween();
		_activeTweens[unit] = tween;
		tween.TweenMethod(Callable.From<float>(y =>
		{
			if (!GodotObject.IsInstanceValid(unit)) return;
			float progress = Mathf.Clamp((headY - y) / spanY, 0.0f, 1.0f);
			unit.DissolveProgress = progress;
			for (int i = 0; i < dissolveMaterials.Count; i++)
			{
				dissolveMaterials[i].SetShaderParameter("front_y", y);
			}
			if (!dynamicShadowCleared && progress >= 0.72f)
			{
				dynamicShadowCleared = true;
				ShadowLightingManager.ApplyToUnit(unit);
			}
		}), headY, feetY, duration);
		tween.TweenCallback(Callable.From(() =>
		{
			_activeTweens.Remove(unit);
			// Hide fully dissolved corpse unless revived mid-fade.
			if (GodotObject.IsInstanceValid(unit) && GodotObject.IsInstanceValid(unit.VisualModel) && unit.Stats != null && unit.Stats.IsDead)
			{
				unit.DissolveProgress = 1.0f;
				unit.VisualModel.Visible = false;
				ShadowLightingManager.ApplyToUnit(unit);
			}
		}));
	}

	// Restores original materials and visibility for a revived unit.
	public static void Revert(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;

		unit.CancelDeathSequence();
		unit.DissolveProgress = 0.0f;

		if (_activeTweens.TryGetValue(unit, out var tween))
		{
			if (GodotObject.IsInstanceValid(tween)) tween.Kill();
			_activeTweens.Remove(unit);
		}

		// Clear only our dissolve overrides; keep other surface overrides.
		var meshes = unit.CachedMeshInstances;
		for (int i = 0; i < meshes.Count; i++)
		{
			var meshInst = meshes[i];
			if (meshInst == null || !GodotObject.IsInstanceValid(meshInst) || meshInst.Mesh == null) continue;

			if (_savedOverrides.Remove(meshInst, out var origOverride))
			{
				meshInst.MaterialOverride = origOverride;
			}

			int surfaces = meshInst.Mesh.GetSurfaceCount();
			for (int s = 0; s < surfaces; s++)
			{
				if (meshInst.GetActiveMaterial(s) is ShaderMaterial material && material.Shader == _shader)
				{
					meshInst.SetSurfaceOverrideMaterial(s, null);
				}
			}
		}

		if (GodotObject.IsInstanceValid(unit.VisualModel))
		{
			unit.VisualModel.Visible = true;
		}
		ShadowLightingManager.ApplyToUnit(unit);
		UnitReadabilityManager.ApplyToUnit(unit);
		unit.HealthBar3D?.UpdateBars();
	}
}
