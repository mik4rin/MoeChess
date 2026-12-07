using System.Collections.Generic;
using Godot;
using MoeChess.Players;

// Single-draw batched blob shadow renderer for Fixed shadow mode.
public partial class BlobShadowRenderer : Node3D
{
	public static BlobShadowRenderer Instance { get; private set; }

	private const int MaxInstances = 256;
	private const float FloorLiftY = 0.014f;
	private const float BoardHalfBoundX = 22.5f;
	private const float BoardHalfBoundZ = 15.5f;
	private const string ShaderPath = "res://shaders/blob_shadow.gdshader";

	private MultiMesh _mm;
	private MultiMeshInstance3D _mmi;
	private ShaderMaterial _mat;
	private QuadMesh _quad;
	private bool _isActive;
	private int _lastBoardId = -1;
	private Vector3 _currentBoardCenter = Vector3.Zero;

	private readonly Transform3D[] _cachedTransforms = new Transform3D[MaxInstances];
	private readonly Color[] _cachedCustom = new Color[MaxInstances];
	private int _cachedVisibleCount = -1;

	// Cached footprint radius per avatar (keyed by model ID and scale)
	private readonly Dictionary<ulong, (Vector3 scale, Vector2 radius)> _avatarFootprintCache = new();
	// Cached live footprint radius per VFX instance

	public int ActiveShadowCount => _cachedVisibleCount > 0 ? _cachedVisibleCount : 0;

	public static void Ensure(Node parent = null)
	{
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;

		var tree = Engine.GetMainLoop() as SceneTree;
		Node targetParent = parent ?? tree?.CurrentScene ?? tree?.Root;
		if (targetParent == null || !GodotObject.IsInstanceValid(targetParent)) return;

		var existing = targetParent.GetNodeOrNull<BlobShadowRenderer>("BlobShadowRenderer");
		if (existing != null && GodotObject.IsInstanceValid(existing))
		{
			Instance = existing;
			return;
		}

		var renderer = new BlobShadowRenderer { Name = "BlobShadowRenderer" };
		Instance = renderer;
		if (targetParent.IsInsideTree())
		{
			targetParent.CallDeferred(Node.MethodName.AddChild, renderer);
		}
		else
		{
			targetParent.AddChild(renderer);
		}
	}

	public static void SetActive(bool active)
	{
		if (Instance == null || !GodotObject.IsInstanceValid(Instance)) return;
		Instance.ApplyActiveState(active);
	}

	private void ApplyActiveState(bool active)
	{
		_isActive = active;
		Visible = active;
		SetProcess(active);
		if (!active && _mm != null)
		{
			_mm.VisibleInstanceCount = 0;
			_cachedVisibleCount = 0;
		}
		else if (active && IsInsideTree())
		{
			UpdateShadowsNow();
		}
	}

	public override void _Ready()
	{
		Instance = this;

		var shader = ResourceLoader.Load<Shader>(ShaderPath);
		_mat = new ShaderMaterial
		{
			Shader = shader,
			RenderPriority = -5 // Above hex/bench floor pads (-10..-6), strictly below all units (0)
		};

		// Horizontal unit quad facing +Y in XZ plane
		_quad = new QuadMesh
		{
			Size = new Vector2(2.0f, 2.0f),
			Orientation = PlaneMesh.OrientationEnum.Y
		};

		_mm = new MultiMesh
		{
			TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
			UseColors = false,
			UseCustomData = true,
			Mesh = _quad,
			InstanceCount = MaxInstances,
			VisibleInstanceCount = 0
		};

		_mmi = new MultiMeshInstance3D
		{
			Name = "BlobShadowMultiMesh",
			Multimesh = _mm,
			MaterialOverride = _mat,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			CustomAabb = new Aabb(new Vector3(-28.0f, -2.0f, -24.0f), new Vector3(56.0f, 8.0f, 48.0f))
		};
		AddChild(_mmi);

		ApplyActiveState(ShadowLightingManager.IsFixed);
	}

	public override void _ExitTree()
	{
		if (Instance == this) Instance = null;
		_avatarFootprintCache.Clear();
		base._ExitTree();
	}

	public override void _Process(double delta)
	{
		if (!_isActive || _mm == null) return;
		UpdateShadowsNow();
	}

	public void UpdateShadowsNow()
	{
		if (_mm == null || !_isActive) return;

		int viewedBoard = PovRenderOptimizer.ResolveCurrentViewedBoardId();
		Vector3 boardCenter = PlayerManager.GetBoardCenter(viewedBoard);
		if (viewedBoard != _lastBoardId || !boardCenter.IsEqualApprox(_currentBoardCenter))
		{
			_lastBoardId = viewedBoard;
			_currentBoardCenter = boardCenter;
			if (IsInsideTree())
			{
				GlobalPosition = boardCenter;
			}
			else
			{
				Position = boardCenter;
			}
			// Force full MultiMesh refresh on board switch
			_cachedVisibleCount = -1;
		}

		float floorY = boardCenter.Y + FloorLiftY;
		Vector2 sunLean = ArenaLightingController.SunGroundLean;

		int idx = 0;

		// 1. Current live Units on the viewed board
		var units = UnitBase.GetUnitsForBoard(viewedBoard);
		for (int i = 0; i < units.Count && idx < MaxInstances; i++)
		{
			var u = units[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
			if (!u.Visible || (u.VisualModel != null && !u.VisualModel.Visible)) continue;
			if (u.CurrentPovTier == PovVisibilityTier.Culled) continue;

			float dissolveFade = Mathf.Clamp(1.0f - u.DissolveProgress, 0.0f, 1.0f);
			if (dissolveFade <= 0.01f) continue;

			Vector3 visPos = u.GetVisualWorldPosition();
			float height = Mathf.Max(0.0f, visPos.Y - (floorY - FloorLiftY));
			Vector2 baseRadius = u.GetLiveShadowFootprint();

			float heightExpand = 1.0f + height * 0.14f;
			float heightFade = Mathf.Exp(-height * 0.34f);
			float opacity = 0.54f * heightFade * dissolveFade;
			float softness = Mathf.Clamp(0.28f + height * 0.14f, 0.22f, 0.80f);

			Vector2 offsetXZ = sunLean * Mathf.Clamp(0.14f + height * 0.20f, 0.10f, 0.85f);
			WriteShadowInstance(
				idx++,
				new Vector3(visPos.X + offsetXZ.X, floorY, visPos.Z + offsetXZ.Y),
				baseRadius.X * heightExpand,
				baseRadius.Y * heightExpand,
				opacity,
				softness,
				sunLean);
		}

		// 2. Current live Player Avatars on the viewed board
		var pm = PlayerManager.Instance;
		if (pm != null)
		{
			if (pm.LocalPlayerAvatar != null && GodotObject.IsInstanceValid(pm.LocalPlayerAvatar) && pm.LocalPlayerAvatar.Visible)
			{
				int localBoard = pm.GetActiveBoardForScouting(pm.LocalPlayerId);
				if (localBoard == viewedBoard && idx < MaxInstances)
				{
					EmitAvatarShadow(pm.LocalPlayerAvatar, floorY, sunLean, ref idx);
				}
			}

			var board = pm.GetBoard(viewedBoard);
			if (board != null && GodotObject.IsInstanceValid(board))
			{
				if (board.HostModelNode != null && GodotObject.IsInstanceValid(board.HostModelNode) && board.HostModelNode.Visible && idx < MaxInstances)
				{
					EmitAvatarShadow(board.HostModelNode, floorY, sunLean, ref idx);
				}
				if (board.VisitorModelNode != null && GodotObject.IsInstanceValid(board.VisitorModelNode) && board.VisitorModelNode.Visible && idx < MaxInstances)
				{
					EmitAvatarShadow(board.VisitorModelNode, floorY, sunLean, ref idx);
				}
			}
		}

		// 3. Generic future "shadow_casters" group props on the viewed board
		var tree = GetTree();
		if (tree != null && idx < MaxInstances)
		{
			var casters = tree.GetNodesInGroup("shadow_casters");
			for (int i = 0; i < casters.Count && idx < MaxInstances; i++)
			{
				Node node = casters[i];
				if (node == null || !GodotObject.IsInstanceValid(node)) continue;
				if (node is IShadowCaster sc)
				{
					if (sc.ShadowBoardId > 0 && sc.ShadowBoardId != viewedBoard) continue;
					Vector3 pos = sc.GetShadowWorldPosition();
					Vector2 rad = sc.GetShadowFootprintRadius();
					float op = 0.44f * sc.GetShadowOpacityMultiplier();
					if (op > 0.015f)
					{
						float h = Mathf.Max(0.0f, pos.Y - (floorY - FloorLiftY));
						WriteShadowInstance(idx++, new Vector3(pos.X, floorY, pos.Z), rad.X, rad.Y, op * Mathf.Exp(-h * 0.30f), 0.35f, sunLean);
					}
				}
				else if (node is Node3D n3d && n3d.Visible && n3d.IsInsideTree())
				{
					if (PovRenderOptimizer.ResolveNearestBoardId(n3d.GlobalPosition) != viewedBoard) continue;
					Vector2 rad = ShadowLightingManager.ComputeLiveFootprintRadius(n3d, 0.45f, 3.0f);
					Vector3 pos = n3d.GlobalPosition;
					float h = Mathf.Max(0.0f, pos.Y - (floorY - FloorLiftY));
					WriteShadowInstance(idx++, new Vector3(pos.X, floorY, pos.Z), rad.X, rad.Y, 0.44f * Mathf.Exp(-h * 0.30f), 0.35f, sunLean);
				}
			}
		}

		if (idx != _cachedVisibleCount)
		{
			_cachedVisibleCount = idx;
			_mm.VisibleInstanceCount = idx;
		}
	}

	private void EmitAvatarShadow(Node3D avatarNode, float floorY, Vector2 sunLean, ref int idx)
	{
		if (avatarNode == null || !avatarNode.IsInsideTree()) return;
		Node3D visual = avatarNode.GetNodeOrNull<Node3D>("VisualModel")
			?? avatarNode.FindChild("VisualModel", true, false) as Node3D
			?? avatarNode;
		if (visual == null || !GodotObject.IsInstanceValid(visual) || !visual.Visible) return;

		ulong key = visual.GetInstanceId();
		Vector3 curScale = visual.IsInsideTree() ? visual.GlobalTransform.Basis.Scale.Abs() : visual.Scale.Abs();
		if (!_avatarFootprintCache.TryGetValue(key, out var cached) || !cached.scale.IsEqualApprox(curScale))
		{
			if (_avatarFootprintCache.Count > 64) _avatarFootprintCache.Clear();
			Vector2 rad = ShadowLightingManager.ComputeLiveFootprintRadius(visual, 0.55f, 2.2f);
			cached = (curScale, rad);
			_avatarFootprintCache[key] = cached;
		}

		Vector3 pos = visual.IsInsideTree() ? visual.GlobalPosition : avatarNode.GlobalPosition;
		float h = Mathf.Max(0.0f, pos.Y - (floorY - FloorLiftY));
		float opacity = 0.44f * Mathf.Exp(-h * 0.32f);
		Vector2 offsetXZ = sunLean * 0.14f;

		WriteShadowInstance(
			idx++,
			new Vector3(pos.X + offsetXZ.X, floorY, pos.Z + offsetXZ.Y),
			cached.radius.X * (1.0f + h * 0.12f),
			cached.radius.Y * (1.0f + h * 0.12f),
			opacity,
			0.34f,
			sunLean);
	}

	private void WriteShadowInstance(
		int index,
		Vector3 worldPos,
		float radiusX,
		float radiusZ,
		float opacity,
		float softness,
		Vector2 sunLean)
	{
		// Use viewed board local space for tight bounds and float precision
		Vector3 localPos = worldPos - _currentBoardCenter;
		if (Mathf.Abs(localPos.X) > BoardHalfBoundX || Mathf.Abs(localPos.Z) > BoardHalfBoundZ)
		{
			opacity = 0.0f;
		}

		Basis b = Basis.FromScale(new Vector3(radiusX, 1.0f, radiusZ));
		Transform3D xform = new Transform3D(b, localPos);
		Color custom = new Color(opacity, softness, sunLean.X, sunLean.Y);

		if (index >= _cachedVisibleCount || !xform.IsEqualApprox(_cachedTransforms[index]))
		{
			_cachedTransforms[index] = xform;
			_mm.SetInstanceTransform(index, xform);
		}
		if (index >= _cachedVisibleCount || !custom.IsEqualApprox(_cachedCustom[index]))
		{
			_cachedCustom[index] = custom;
			_mm.SetInstanceCustomData(index, custom);
		}
	}
}
