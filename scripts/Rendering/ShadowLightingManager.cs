using Godot;
using MoeChess.Players;
using MoeChess.Settings;

// Optional contract for board props/summons with custom shadow bounds.
public interface IShadowCaster
{
	int ShadowBoardId { get; }
	Vector3 GetShadowWorldPosition();
	Vector2 GetShadowFootprintRadius();
	float GetShadowOpacityMultiplier();
}

// Switches unit, avatar, and prop shadows between Off, Fixed, and Dynamic.
public static class ShadowLightingManager
{
	public static ShadowModeSetting CurrentMode { get; private set; } = ShadowModeSetting.Dynamic;

	public static bool IsDynamic => CurrentMode == ShadowModeSetting.Dynamic;
	public static bool IsFixed => CurrentMode == ShadowModeSetting.Fixed;
	public static bool IsOff => CurrentMode == ShadowModeSetting.Off;

	// True for structural character meshes (excludes decals and VFX cards).
	public static bool IsStructuralCharacterMesh(MeshInstance3D mesh)
	{
		if (mesh == null || !GodotObject.IsInstanceValid(mesh) || mesh.Mesh == null) return false;
		if (SpecialEffect.IsDebugHitboxNode(mesh)) return false;

		string name = mesh.Name.ToString().ToLowerInvariant();
		if (name == "basering" || name == "clickmarker" || name == "strongestunitglowcircle")
		{
			return false;
		}

		if (name.Contains("eye") || name.Contains("brow") || name.Contains("mouth")
			|| name.Contains("tear") || name.Contains("decal") || name.Contains("glass")
			|| name.Contains("aura") || name.Contains("lightning") || name.Contains("vfx"))
		{
			return false;
		}

		Aabb aabb = mesh.GetAabb();
		if (aabb.Size.LengthSquared() < 0.00001f) return false;

		int surfaces = mesh.Mesh.GetSurfaceCount();
		for (int s = 0; s < surfaces; s++)
		{
			Material mat = mesh.MaterialOverride ?? mesh.GetSurfaceOverrideMaterial(s) ?? mesh.Mesh.SurfaceGetMaterial(s);
			if (mat is BaseMaterial3D bm)
			{
				if (bm.BlendMode != BaseMaterial3D.BlendModeEnum.Mix || bm.ShadingMode == BaseMaterial3D.ShadingModeEnum.Unshaded)
				{
					continue;
				}
				return true;
			}
			return true;
		}
		return false;
	}

	// Computes world-space horizontal footprint radius (rx, rz) of a Node3D.
	public static Vector2 ComputeLiveFootprintRadius(Node3D visualRoot, float minRadius = 0.42f, float maxRadius = 2.6f)
	{
		if (visualRoot == null || !GodotObject.IsInstanceValid(visualRoot))
		{
			return new Vector2(minRadius, minRadius);
		}

		bool hasStructural = false;
		Aabb structuralBounds = default;
		bool hasAny = false;
		Aabb anyBounds = default;

		AccumulateBoundsRecursive(visualRoot, Transform3D.Identity, ref hasStructural, ref structuralBounds, ref hasAny, ref anyBounds);

		if (!hasAny)
		{
			return new Vector2(minRadius, minRadius);
		}

		Aabb chosen = hasStructural ? structuralBounds : anyBounds;
		Vector3 rootScale = visualRoot.IsInsideTree()
			? visualRoot.GlobalTransform.Basis.Scale.Abs()
			: visualRoot.Scale.Abs();

		float spanX = chosen.Size.X * rootScale.X;
		float spanZ = chosen.Size.Z * rootScale.Z;

		float rx = Mathf.Clamp(spanX * 0.42f, minRadius, maxRadius);
		float rz = Mathf.Clamp(spanZ * 0.42f, minRadius, maxRadius);
		return new Vector2(rx, rz);
	}

	private static void AccumulateBoundsRecursive(
		Node node,
		Transform3D parentRelTransform,
		ref bool hasStructural,
		ref Aabb structuralBounds,
		ref bool hasAny,
		ref Aabb anyBounds)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;
		if (SpecialEffect.IsDebugHitboxNode(node)) return;

		string name = node.Name.ToString();
		if (name == "BaseRing" || name == "ClickMarker" || name == "StrongestUnitGlowCircle") return;

		if (node is MeshInstance3D mesh && mesh.Visible && mesh.Mesh != null)
		{
			Aabb localAabb = mesh.GetAabb();
			if (localAabb.Size.LengthSquared() > 0.00001f)
			{
				Aabb relAabb = parentRelTransform * localAabb;
				anyBounds = hasAny ? anyBounds.Merge(relAabb) : relAabb;
				hasAny = true;

				if (IsStructuralCharacterMesh(mesh))
				{
					structuralBounds = hasStructural ? structuralBounds.Merge(relAabb) : relAabb;
					hasStructural = true;
				}
			}
		}

		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			Node child = node.GetChild(i);
			Transform3D nextRel = child is Node3D c3d ? parentRelTransform * c3d.Transform : parentRelTransform;
			AccumulateBoundsRecursive(child, nextRel, ref hasStructural, ref structuralBounds, ref hasAny, ref anyBounds);
		}
	}

	public static void ApplyToUnit(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;

		bool allowDynamicShadow = CurrentMode == ShadowModeSetting.Dynamic
			&& unit.CurrentPovTier == PovVisibilityTier.Full
			&& unit.DissolveProgress < 0.72f
			&& unit.Visible
			&& (unit.VisualModel == null || unit.VisualModel.Visible);

		var meshes = unit.CachedMeshInstances;
		for (int i = 0; i < meshes.Count; i++)
		{
			var mesh = meshes[i];
			if (mesh == null || !GodotObject.IsInstanceValid(mesh)) continue;
			bool cast = allowDynamicShadow && IsStructuralCharacterMesh(mesh);
			mesh.CastShadow = cast
				? GeometryInstance3D.ShadowCastingSetting.On
				: GeometryInstance3D.ShadowCastingSetting.Off;
		}
	}

	public static void ApplyToAvatar(Node avatarRoot, bool isViewed)
	{
		if (avatarRoot == null || !GodotObject.IsInstanceValid(avatarRoot)) return;
		bool allowDynamic = CurrentMode == ShadowModeSetting.Dynamic && isViewed;
		ApplyAvatarShadowsRecursive(avatarRoot, allowDynamic);
	}

	private static void ApplyAvatarShadowsRecursive(Node node, bool allowDynamic)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;
		if (node is MeshInstance3D mesh)
		{
			bool cast = allowDynamic && IsStructuralCharacterMesh(mesh);
			mesh.CastShadow = cast
				? GeometryInstance3D.ShadowCastingSetting.On
				: GeometryInstance3D.ShadowCastingSetting.Off;
		}
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			ApplyAvatarShadowsRecursive(node.GetChild(i), allowDynamic);
		}
	}

	public static void ApplyToSceneTree(SceneTree tree, ShadowModeSetting mode)
	{
		CurrentMode = mode;
		if (tree == null) return;

		Node sceneRoot = tree.CurrentScene ?? tree.Root;
		var dirLight = sceneRoot?.FindChild("DirectionalLight3D", true, false) as DirectionalLight3D;
		if (dirLight != null && GodotObject.IsInstanceValid(dirLight))
		{
			dirLight.ShadowEnabled = mode == ShadowModeSetting.Dynamic;
		}

		BlobShadowRenderer.Ensure(sceneRoot);
		BlobShadowRenderer.SetActive(mode == ShadowModeSetting.Fixed);
		UnitGroundIndicatorRenderer.Ensure(sceneRoot);
		VfxGroundContrastRenderer.Ensure(sceneRoot);
		CombatFloorCalmController.Ensure(sceneRoot);

		// 1. Units (all current live VisualModels)
		var units = UnitBase.AllUnits;
		for (int i = 0; i < units.Count; i++)
		{
			ApplyToUnit(units[i]);
		}

		// 2. Local & Board Avatars
		int viewedBoard = PovRenderOptimizer.ResolveCurrentViewedBoardId();
		var pm = PlayerManager.Instance;
		if (pm != null)
		{
			if (pm.LocalPlayerAvatar != null && GodotObject.IsInstanceValid(pm.LocalPlayerAvatar))
			{
				int localBoard = pm.GetActiveBoardForScouting(pm.LocalPlayerId);
				ApplyToAvatar(pm.LocalPlayerAvatar, localBoard == viewedBoard);
			}
			foreach (var kvp in pm.GetAllBoards())
			{
				var board = kvp.Value;
				if (board == null || !GodotObject.IsInstanceValid(board)) continue;
				bool viewed = kvp.Key == viewedBoard;
				ApplyToAvatar(board.HostModelNode, viewed);
				ApplyToAvatar(board.VisitorModelNode, viewed);
			}
		}

		// 4. Generic future board props / obstacles in "shadow_casters" group
		foreach (Node caster in tree.GetNodesInGroup("shadow_casters"))
		{
			if (caster == null || !GodotObject.IsInstanceValid(caster)) continue;
			bool viewed = true;
			if (caster is IShadowCaster sc && sc.ShadowBoardId > 0)
			{
				viewed = sc.ShadowBoardId == viewedBoard;
			}
			ApplyAvatarShadowsRecursive(caster, mode == ShadowModeSetting.Dynamic && viewed);
		}
	}
}
