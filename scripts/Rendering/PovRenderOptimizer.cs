using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Players;

public enum PovVisibilityTier
{
	Full = 0,    // On viewed board and inside expanded camera frustum
	Reduced = 1, // On viewed board but outside camera frustum
	Culled = 2   // On a non-viewed board
}

// Per-peer POV render optimizer; never alters 30 Hz combat simulation.
public partial class PovRenderOptimizer : Node
{
	private const string NodeName = "PovRenderOptimizer";
	private const float SweepInterval = 0.20f;
	private const float DefaultFrustumMargin = 8.0f;
	private const float BoardSwitchGraceDuration = 0.40f;
	private const int EffectPromotionsPerFrame = 2;
	private const ulong EffectPromotionBudgetUsec = 1000;

	public const float ReducedLodBias = 0.25f;
	public const float CulledLodBias = 0.10f;
	public const float ReducedTickInterval = 0.10f; // 10 Hz visual tick when off-frustum
	public const float CulledTickInterval = 0.20f;  // 5 Hz visual tick when on non-viewed board

	private static PovRenderOptimizer _instance;
	private static bool _creationQueued;
	private static int _viewedBoardId = 1;
	private static int _renderedBoardId;
	private static float _boardSwitchGraceTimer;

	private static readonly List<SpecialEffect> ActiveEffects = new(128);
	private static readonly Queue<SpecialEffect> PendingEffectPromotions = new();
	private static readonly HashSet<SpecialEffect> QueuedEffectPromotions = new();
	private static readonly List<CombatProjectile> ActiveBasicProjectiles = new(64);
	private static readonly List<SpecialEffect> RefreshEffectsBuffer = new(128);
	private static readonly List<CombatProjectile> RefreshProjectilesBuffer = new(64);
	private static readonly Plane[] CachedFrustumPlanes = new Plane[6];
	private static bool _hasValidFrustum;

	private float _sweepTimer;
	private Transform3D _lastCamTransform;
	private float _lastCamFov = -1f;
	private bool _hasLastCamTransform;

	public static int ViewedBoardId => _viewedBoardId;

	public static IReadOnlyList<SpecialEffect> GetActiveEffectsReadOnly() => ActiveEffects;
	public static IReadOnlyList<CombatProjectile> GetActiveBasicProjectilesReadOnly() => ActiveBasicProjectiles;

	public static int ResolveCurrentViewedBoardId()
	{
		if (PlayerManager.Instance != null)
		{
			_viewedBoardId = PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId);
		}
		return _viewedBoardId > 0 ? _viewedBoardId : 1;
	}

	public static bool IsBoardViewed(int boardId)
	{
		int viewed = ResolveCurrentViewedBoardId();
		return boardId <= 0 || boardId == viewed;
	}

	public static void EnsureInstance(Node context = null)
	{
		if (_instance != null && GodotObject.IsInstanceValid(_instance)) return;
		if (_creationQueued) return;

		SceneTree tree = context?.GetTree() ?? Engine.GetMainLoop() as SceneTree;
		Node root = tree?.Root;
		if (root == null) return;

		_creationQueued = true;
		_instance = new PovRenderOptimizer { Name = NodeName };
		root.CallDeferred(Node.MethodName.AddChild, _instance);
	}

	public static void RegisterEffect(SpecialEffect effect)
	{
		if (effect == null) return;
		if (!ActiveEffects.Contains(effect))
		{
			ActiveEffects.Add(effect);
		}
		EnsureInstance(effect);
	}

	public static void UnregisterEffect(SpecialEffect effect)
	{
		if (effect != null) ActiveEffects.Remove(effect);
	}

	public static void RegisterBasicProjectile(CombatProjectile proj)
	{
		if (proj == null) return;
		if (!ActiveBasicProjectiles.Contains(proj))
		{
			ActiveBasicProjectiles.Add(proj);
		}
		EnsureInstance(proj);
	}

	public static void UnregisterBasicProjectile(CombatProjectile proj)
	{
		if (proj != null) ActiveBasicProjectiles.Remove(proj);
	}

	public static int ResolveNearestBoardId(Vector3 worldPos)
	{
		var pm = PlayerManager.Instance;
		if (pm == null) return 1;

		int bestBoard = _viewedBoardId > 0 ? _viewedBoardId : 1;
		float bestDistSq = float.MaxValue;
		foreach (var kvp in pm.GetAllBoards())
		{
			Vector3 center = PlayerManager.GetBoardCenter(kvp.Key);
			float dx = worldPos.X - center.X;
			float dz = worldPos.Z - center.Z;
			float dSq = dx * dx + dz * dz;
			if (dSq < bestDistSq)
			{
				bestDistSq = dSq;
				bestBoard = kvp.Key;
			}
		}
		// Off-grid nodes (e.g. preview rigs) default to the viewed board.
		if (bestDistSq > 60f * 60f)
		{
			return _viewedBoardId > 0 ? _viewedBoardId : 1;
		}
		return bestBoard;
	}

	public static int ResolveBoardIdFromHierarchy(Node node)
	{
		Node cur = node;
		while (cur != null)
		{
			if (cur is PlayerBoard pb && pb.BoardId > 0) return pb.BoardId;
			if (cur is UnitBase u && u.BoardId > 0) return u.BoardId;
			cur = cur.GetParent();
		}
		return -1;
	}

	public static void NotifyViewedBoardChanged(int activeBoardId)
	{
		_viewedBoardId = activeBoardId > 0 ? activeBoardId : 1;
		EnsureInstance();
		ApplyBoardSwitch(GetActiveCamera());
	}

	private static void ApplyBoardSwitch(Camera3D cam)
	{
		if (_renderedBoardId == _viewedBoardId) return;
		int previous = _renderedBoardId;
		PendingEffectPromotions.Clear();
		QueuedEffectPromotions.Clear();
		_renderedBoardId = _viewedBoardId;
		_boardSwitchGraceTimer = BoardSwitchGraceDuration;
		UpdateFrustumCache(cam);
		if (previous == 0)
		{
			RefreshAllTrackedEntities(cam, forceFullOnViewedBoard: true);
			return;
		}
		var pm = PlayerManager.Instance;
		pm?.GetBoard(previous)?.ApplyPovVisibility(false);
		pm?.GetBoard(_viewedBoardId)?.ApplyPovVisibility(true);
		foreach (var unit in UnitBase.GetUnitsForBoard(previous))
		{
			if (GodotObject.IsInstanceValid(unit) && !unit.IsQueuedForDeletion() && !unit.IsBeingDragged)
				unit.ApplyPovTier(PovVisibilityTier.Culled);
		}
		if (pm != null)
			ShadowLightingManager.ApplyToAvatar(pm.LocalPlayerAvatar, pm.GetActiveBoardForScouting(pm.LocalPlayerId) == _viewedBoardId);
		RefreshViewedBoardAndDynamicEntities(cam, _viewedBoardId, forceFullOnViewedBoard: true);
		if (ShadowLightingManager.IsFixed) BlobShadowRenderer.Instance?.UpdateShadowsNow();
	}

	public static void RefreshAllNow(bool forceFullOnViewedBoard = false)
	{
		ResolveCurrentViewedBoardId();
		_renderedBoardId = _viewedBoardId;
		Camera3D cam = GetActiveCamera();
		UpdateFrustumCache(cam);
		RefreshAllTrackedEntities(cam, forceFullOnViewedBoard || _boardSwitchGraceTimer > 0f);
	}

	public static PovVisibilityTier EvaluateTier(int boardId, Vector3 worldPos, float radius = 1.5f, Camera3D camera = null)
	{
		int viewed = ResolveCurrentViewedBoardId();
		if (boardId > 0 && boardId != viewed)
		{
			return PovVisibilityTier.Culled;
		}

		// Keep viewed-board entities full quality during board-switch grace.
		if (_boardSwitchGraceTimer > 0f)
		{
			return PovVisibilityTier.Full;
		}

		if (camera == null || !GodotObject.IsInstanceValid(camera))
		{
			return PovVisibilityTier.Full;
		}

		// Refresh frustum on-demand to avoid stale planes during camera moves.
		UpdateFrustumCache(camera);
		if (!_hasValidFrustum)
		{
			return PovVisibilityTier.Full;
		}

		return IsSphereInCachedFrustum(worldPos, radius + DefaultFrustumMargin)
			? PovVisibilityTier.Full
			: PovVisibilityTier.Reduced;
	}

	private static Camera3D GetActiveCamera()
	{
		if (_instance != null && GodotObject.IsInstanceValid(_instance) && _instance.IsInsideTree())
		{
			return _instance.GetViewport()?.GetCamera3D();
		}
		if (Engine.GetMainLoop() is SceneTree tree)
		{
			return tree.Root?.GetCamera3D();
		}
		return null;
	}

	private static void UpdateFrustumCache(Camera3D cam)
	{
		_hasValidFrustum = false;
		if (cam == null || !GodotObject.IsInstanceValid(cam) || !cam.IsInsideTree()) return;

		var planes = cam.GetFrustum();
		if (planes == null || planes.Count < 6) return;

		for (int i = 0; i < 6; i++)
		{
			CachedFrustumPlanes[i] = planes[i];
		}
		_hasValidFrustum = true;
	}

	private static bool IsSphereInCachedFrustum(Vector3 center, float radius)
	{
		for (int i = 0; i < 6; i++)
		{
			// Frustum plane normals point outward; distance > radius is outside.
			if (CachedFrustumPlanes[i].DistanceTo(center) > radius)
			{
				return false;
			}
		}
		return true;
	}

	private static void RefreshAllTrackedEntities(Camera3D cam, bool forceFullOnViewedBoard = false)
	{
		int viewed = _viewedBoardId > 0 ? _viewedBoardId : 1;

		// 1. Units (models, shadows, animations, health bar ticks)
		var units = UnitBase.AllUnits;
		for (int i = units.Count - 1; i >= 0; i--)
		{
			var u = units[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;

			PovVisibilityTier tier;
			if (u.IsBeingDragged)
			{
				tier = PovVisibilityTier.Full;
			}
			else if (u.BoardId > 0 && u.BoardId != viewed)
			{
				tier = PovVisibilityTier.Culled;
			}
			else if (forceFullOnViewedBoard)
			{
				tier = PovVisibilityTier.Full;
			}
			else if (cam != null && _hasValidFrustum && u.IsInsideTree())
			{
				float r = Mathf.Max(2.5f, u.CollisionRadius * u.ModelScale * 3.0f);
				Vector3 pos = u.GlobalPosition + Vector3.Up * (u.GetHeadHeight() * 0.5f);
				tier = IsSphereInCachedFrustum(pos, r + DefaultFrustumMargin)
					? PovVisibilityTier.Full
					: PovVisibilityTier.Reduced;
			}
			else
			{
				tier = PovVisibilityTier.Full;
			}

			u.ApplyPovTier(tier);
		}

		// 2. Active SpecialEffects (VFX, projectiles, beams, auras, particles, lights)
		RefreshEffectsBuffer.Clear();
		RefreshEffectsBuffer.AddRange(ActiveEffects);
		try
		{
			for (int i = 0; i < RefreshEffectsBuffer.Count; i++)
			{
				var fx = RefreshEffectsBuffer[i];
				if (fx == null || !GodotObject.IsInstanceValid(fx) || fx.IsQueuedForDeletion() || fx.IsPooled)
				{
					ActiveEffects.Remove(fx);
					continue;
				}
				if (!ActiveEffects.Contains(fx)) continue;

				int bId = fx.ResolveBoardId();
				PovVisibilityTier tier;
				if (bId > 0 && bId != viewed)
				{
					tier = PovVisibilityTier.Culled;
				}
				else if (forceFullOnViewedBoard)
				{
					tier = PovVisibilityTier.Full;
				}
				else if (cam != null && _hasValidFrustum && fx.IsInsideTree())
				{
					tier = IsSphereInCachedFrustum(fx.GlobalPosition, 6.0f + DefaultFrustumMargin)
						? PovVisibilityTier.Full
						: PovVisibilityTier.Reduced;
				}
				else
				{
					tier = PovVisibilityTier.Full;
				}

				ApplyEffectTier(fx, tier);
			}
		}
		finally
		{
			RefreshEffectsBuffer.Clear();
		}

		// 3. Basic attack CombatProjectiles
		RefreshProjectilesBuffer.Clear();
		RefreshProjectilesBuffer.AddRange(ActiveBasicProjectiles);
		try
		{
			for (int i = 0; i < RefreshProjectilesBuffer.Count; i++)
			{
				var proj = RefreshProjectilesBuffer[i];
				if (proj == null || !GodotObject.IsInstanceValid(proj) || proj.IsQueuedForDeletion())
				{
					ActiveBasicProjectiles.Remove(proj);
					continue;
				}
				if (!ActiveBasicProjectiles.Contains(proj)) continue;

				int bId = proj.ResolveBoardId();
				PovVisibilityTier tier = (bId > 0 && bId != viewed)
					? PovVisibilityTier.Culled
					: (forceFullOnViewedBoard
						? PovVisibilityTier.Full
						: (cam != null && _hasValidFrustum && proj.IsInsideTree()
							? (IsSphereInCachedFrustum(proj.GlobalPosition, 4.0f + DefaultFrustumMargin) ? PovVisibilityTier.Full : PovVisibilityTier.Reduced)
							: PovVisibilityTier.Full));

				proj.ApplyPovTier(tier);
			}
		}
		finally
		{
			RefreshProjectilesBuffer.Clear();
		}

		// 4. Boards & non-local player avatars / objects
		var pm = PlayerManager.Instance;
		if (pm != null)
		{
			if (pm.LocalPlayerAvatar != null && GodotObject.IsInstanceValid(pm.LocalPlayerAvatar))
			{
				int localBoard = pm.GetActiveBoardForScouting(pm.LocalPlayerId);
				ShadowLightingManager.ApplyToAvatar(pm.LocalPlayerAvatar, localBoard == viewed);
			}
			foreach (var kvp in pm.GetAllBoards())
			{
				var board = kvp.Value;
				if (board == null || !GodotObject.IsInstanceValid(board)) continue;
				board.ApplyPovVisibility(kvp.Key == viewed);
			}
		}

		if (ShadowLightingManager.IsFixed)
		{
			BlobShadowRenderer.Instance?.UpdateShadowsNow();
		}
	}

	private static void ApplyEffectTier(SpecialEffect effect, PovVisibilityTier tier)
	{
		if (tier != PovVisibilityTier.Culled && effect.CurrentPovTier == PovVisibilityTier.Culled)
		{
			if (QueuedEffectPromotions.Contains(effect)) return;
			if (_boardSwitchGraceTimer > 0f)
			{
				QueuedEffectPromotions.Add(effect);
				PendingEffectPromotions.Enqueue(effect);
				return;
			}
		}
		effect.ApplyPovTier(tier);
	}

	private static void PromoteQueuedEffects(Camera3D camera, int viewed)
	{
		if (PendingEffectPromotions.Count == 0) return;
		ulong start = Time.GetTicksUsec();
		int promoted = 0;
		while (PendingEffectPromotions.TryDequeue(out var effect))
		{
			QueuedEffectPromotions.Remove(effect);
			if (!GodotObject.IsInstanceValid(effect) || effect.IsQueuedForDeletion() || !effect.IsInsideTree()
				|| effect.IsPooled || effect.CurrentPovTier != PovVisibilityTier.Culled) continue;
			int board = effect.ResolveBoardId();
			if (board > 0 && board != viewed) continue;
			effect.ApplyPovTier(EvaluateTier(board, effect.GlobalPosition, 6f, camera));
			if (++promoted >= EffectPromotionsPerFrame || Time.GetTicksUsec() - start >= EffectPromotionBudgetUsec) break;
		}
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		if (_boardSwitchGraceTimer > 0f)
		{
			_boardSwitchGraceTimer = Mathf.Max(0f, _boardSwitchGraceTimer - dt);
		}

		int viewed = ResolveCurrentViewedBoardId();
		Camera3D cam = GetViewport()?.GetCamera3D();

		// Reevaluate visibility on board/camera changes; promotions are budgeted.
		bool boardChanged = _renderedBoardId != viewed;
		bool camMoved = false;
		if (cam != null && GodotObject.IsInstanceValid(cam) && cam.IsInsideTree())
		{
			if (!_hasLastCamTransform
				|| !cam.GlobalTransform.IsEqualApprox(_lastCamTransform)
				|| !Mathf.IsEqualApprox(cam.Fov, _lastCamFov))
			{
				_lastCamTransform = cam.GlobalTransform;
				_lastCamFov = cam.Fov;
				_hasLastCamTransform = true;
				camMoved = true;
			}
		}

		if (boardChanged)
		{
			_sweepTimer = 0f;
			ApplyBoardSwitch(cam);
			return;
		}

		PromoteQueuedEffects(cam, viewed);
		if (camMoved)
		{
			_sweepTimer = 0f;
			UpdateFrustumCache(cam);
			RefreshViewedBoardAndDynamicEntities(cam, viewed, forceFullOnViewedBoard: _boardSwitchGraceTimer > 0f);
			return;
		}

		_sweepTimer += dt;
		if (_sweepTimer < SweepInterval) return;
		_sweepTimer = 0f;

		bool combatActive = CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsCombatPhase;
		bool isDragging = UnitDragController.Instance != null && UnitDragController.Instance.IsDragging;
		bool hasDynamicActors = combatActive || isDragging || ActiveEffects.Count > 0 || ActiveBasicProjectiles.Count > 0;

		// Skip idle Prep sweeps when nothing moved and no dynamic actors exist.
		if (!hasDynamicActors)
		{
			return;
		}

		UpdateFrustumCache(cam);
		RefreshViewedBoardAndDynamicEntities(cam, viewed, forceFullOnViewedBoard: _boardSwitchGraceTimer > 0f);
	}

	private static void RefreshViewedBoardAndDynamicEntities(Camera3D cam, int viewed, bool forceFullOnViewedBoard = false)
	{
		var boardUnits = UnitBase.GetUnitsForBoard(viewed);
		for (int i = 0; i < boardUnits.Count; i++)
		{
			var u = boardUnits[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;

			PovVisibilityTier tier;
			if (u.IsBeingDragged || forceFullOnViewedBoard)
			{
				tier = PovVisibilityTier.Full;
			}
			else if (cam != null && _hasValidFrustum && u.IsInsideTree())
			{
				float r = Mathf.Max(2.5f, u.CollisionRadius * u.ModelScale * 3.0f);
				Vector3 pos = u.GlobalPosition + Vector3.Up * (u.GetHeadHeight() * 0.5f);
				tier = IsSphereInCachedFrustum(pos, r + DefaultFrustumMargin)
					? PovVisibilityTier.Full
					: PovVisibilityTier.Reduced;
			}
			else
			{
				tier = PovVisibilityTier.Full;
			}
			u.ApplyPovTier(tier);
		}

		for (int i = ActiveEffects.Count - 1; i >= 0; i--)
		{
			var fx = ActiveEffects[i];
			if (fx == null || !GodotObject.IsInstanceValid(fx) || fx.IsQueuedForDeletion() || fx.IsPooled)
			{
				ActiveEffects.RemoveAt(i);
				continue;
			}
			int bId = fx.ResolveBoardId();
			PovVisibilityTier tier = (bId > 0 && bId != viewed)
				? PovVisibilityTier.Culled
				: (forceFullOnViewedBoard
					? PovVisibilityTier.Full
					: (cam != null && _hasValidFrustum && fx.IsInsideTree()
						? (IsSphereInCachedFrustum(fx.GlobalPosition, 6.0f + DefaultFrustumMargin) ? PovVisibilityTier.Full : PovVisibilityTier.Reduced)
						: PovVisibilityTier.Full));
			ApplyEffectTier(fx, tier);
		}

		for (int i = ActiveBasicProjectiles.Count - 1; i >= 0; i--)
		{
			var proj = ActiveBasicProjectiles[i];
			if (proj == null || !GodotObject.IsInstanceValid(proj) || proj.IsQueuedForDeletion())
			{
				ActiveBasicProjectiles.RemoveAt(i);
				continue;
			}
			int bId = proj.ResolveBoardId();
			PovVisibilityTier tier = (bId > 0 && bId != viewed)
				? PovVisibilityTier.Culled
				: (forceFullOnViewedBoard
					? PovVisibilityTier.Full
					: (cam != null && _hasValidFrustum && proj.IsInsideTree()
						? (IsSphereInCachedFrustum(proj.GlobalPosition, 4.0f + DefaultFrustumMargin) ? PovVisibilityTier.Full : PovVisibilityTier.Reduced)
						: PovVisibilityTier.Full));
			proj.ApplyPovTier(tier);
		}
	}

	public override void _ExitTree()
	{
		if (ReferenceEquals(_instance, this))
		{
			_instance = null;
			_creationQueued = false;
		}
		ActiveEffects.Clear();
		PendingEffectPromotions.Clear();
		QueuedEffectPromotions.Clear();
		ActiveBasicProjectiles.Clear();
		_renderedBoardId = 0;
		_hasValidFrustum = false;
		base._ExitTree();
	}
}
