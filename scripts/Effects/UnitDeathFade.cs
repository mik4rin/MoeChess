using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

// Applies a 1.5s head-to-feet dissolve shader to dead unit meshes.
public static class UnitDeathFade
{
	private static Shader _shader;
	private static readonly Dictionary<(Texture2D tex, uint tintRgba, int alphaCutMilli), ShaderMaterial> _materialCache = new();
	private static readonly Dictionary<UnitBase, Tween> _activeTweens = new();
	private static readonly Dictionary<MeshInstance3D, Material> _savedOverrides = new();
	private sealed class FadeState { public bool MaterialsApplied; }
	private static readonly ConditionalWeakTable<UnitBase, FadeState> _fadeStates = new();

	private static ShaderMaterial GetOrCreateDissolveMaterial(Texture2D tex, Color tint, float alphaCut)
	{
		uint tintRgba = tint.ToRgba32();
		int alphaCutMilli = Mathf.RoundToInt(alphaCut * 1000f);
		var key = (tex, tintRgba, alphaCutMilli);
		if (_materialCache.TryGetValue(key, out var cached) && GodotObject.IsInstanceValid(cached))
		{
			return cached;
		}

		var mat = new ShaderMaterial { Shader = _shader };
		if (tex != null)
		{
			mat.SetShaderParameter("albedo_texture", tex);
		}
		mat.SetShaderParameter("albedo_tint", tint);
		mat.SetShaderParameter("alpha_cut", alphaCut);
		_materialCache[key] = mat;
		return mat;
	}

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
			_fadeStates.GetValue(unit, static _ => new FadeState()).MaterialsApplied = true;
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
		_fadeStates.GetValue(unit, static _ => new FadeState()).MaterialsApplied = true;
		UnitReadabilityManager.ClearFromUnit(unit);

		if (unit.CachedMeshInstances.Count == 0 && unit.VisualModel != null)
		{
			unit.CacheMeshInstances();
		}

		float headY = unit.GlobalPosition.Y + Mathf.Max(unit.GetHeadHeight(), 2.0f) + 0.35f;
		float feetY = unit.GlobalPosition.Y - 0.35f;
		float spanY = Mathf.Max(headY - feetY, 0.01f);
		float duration = CombatTuning.DeathFadeDuration;

		var dissolveMeshes = new List<MeshInstance3D>();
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
			bool meshDissolved = false;
			for (int s = 0; s < surfaces; s++)
			{
				Texture2D tex = null;
				Color tint = Colors.White;
				float alphaCut = 0f;
				var source = overrideSource ?? (meshInst.GetActiveMaterial(s) as BaseMaterial3D);
				if (source != null)
				{
					if (source.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor) alphaCut = source.AlphaScissorThreshold;
					else if (source.Transparency == BaseMaterial3D.TransparencyEnum.Alpha) alphaCut = 0.5f;

					tex = source.AlbedoTexture;
					tint = source.AlbedoColor;
				}

				var dissolveMat = GetOrCreateDissolveMaterial(tex, tint, alphaCut);
				meshInst.SetSurfaceOverrideMaterial(s, dissolveMat);
				meshDissolved = true;
			}

			if (meshDissolved)
			{
				meshInst.SetInstanceShaderParameter("front_y", headY);
				dissolveMeshes.Add(meshInst);
			}
		}

		if (dissolveMeshes.Count == 0) return;

		unit.DissolveProgress = 0.0f;
		bool dynamicShadowCleared = false;
		var tween = unit.CreateTween();
		_activeTweens[unit] = tween;
		tween.TweenMethod(Callable.From<float>(y =>
		{
			if (!GodotObject.IsInstanceValid(unit)) return;
			float progress = Mathf.Clamp((headY - y) / spanY, 0.0f, 1.0f);
			unit.DissolveProgress = progress;
			for (int i = 0; i < dissolveMeshes.Count; i++)
			{
				var meshInst = dissolveMeshes[i];
				if (GodotObject.IsInstanceValid(meshInst))
				{
					meshInst.SetInstanceShaderParameter("front_y", y);
				}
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

		float previousProgress = unit.DissolveProgress;
		bool wasHidden = GodotObject.IsInstanceValid(unit.VisualModel) && !unit.VisualModel.Visible;
		_fadeStates.TryGetValue(unit, out var fadeState);
		bool needsRestore = fadeState?.MaterialsApplied == true || wasHidden || previousProgress != 0f;
		unit.CancelDeathSequence();
		unit.DissolveProgress = 0.0f;

		if (_activeTweens.TryGetValue(unit, out var tween))
		{
			if (GodotObject.IsInstanceValid(tween)) tween.Kill();
			_activeTweens.Remove(unit);
		}

		if (needsRestore)
		{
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
				meshInst.SetInstanceShaderParameter("front_y", 1000.0f);
			}
			if (fadeState != null) fadeState.MaterialsApplied = false;
		}

		if (wasHidden)
		{
			unit.VisualModel.Visible = true;
		}
		if (needsRestore)
		{
			ShadowLightingManager.ApplyToUnit(unit);
			UnitReadabilityManager.ApplyToUnit(unit);
		}
		unit.HealthBar3D?.UpdateBars();
	}
}
