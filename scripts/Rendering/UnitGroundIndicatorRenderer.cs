using Godot;
using MoeChess.Players;

// Batched soft contact shadows for units on the viewed board.
public partial class UnitGroundIndicatorRenderer : Node3D
{
	public static UnitGroundIndicatorRenderer Instance { get; private set; }

	private const int MaxInstances = 128;
	private const float FloorLiftY = 0.016f;
	private const float BoardHalfBoundX = 22.5f;
	private const float BoardHalfBoundZ = 15.5f;
	private const string ShaderPath = "res://shaders/unit_ground_indicator.gdshader";


	private MultiMesh _mm;
	private MultiMeshInstance3D _mmi;
	private ShaderMaterial _mat;
	private QuadMesh _quad;
	private int _lastBoardId = -1;
	private Vector3 _currentBoardCenter = Vector3.Zero;

	private readonly Transform3D[] _cachedTransforms = new Transform3D[MaxInstances];
	private readonly Color[] _cachedCustom = new Color[MaxInstances];
	private int _cachedVisibleCount = -1;

	public int ActiveIndicatorCount => _cachedVisibleCount > 0 ? _cachedVisibleCount : 0;

	public static void Ensure(Node parent = null)
	{
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;

		var tree = Engine.GetMainLoop() as SceneTree;
		Node targetParent = parent ?? tree?.CurrentScene ?? tree?.Root;
		if (targetParent == null || !GodotObject.IsInstanceValid(targetParent)) return;

		var existing = targetParent.GetNodeOrNull<UnitGroundIndicatorRenderer>("UnitGroundIndicatorRenderer");
		if (existing != null && GodotObject.IsInstanceValid(existing))
		{
			Instance = existing;
			return;
		}

		var node = new UnitGroundIndicatorRenderer { Name = "UnitGroundIndicatorRenderer" };
		Instance = node;
		if (targetParent.IsInsideTree())
			targetParent.CallDeferred(Node.MethodName.AddChild, node);
		else
			targetParent.AddChild(node);
	}

	public override void _Ready()
	{
		Instance = this;

		var shader = ResourceLoader.Load<Shader>(ShaderPath);
		_mat = new ShaderMaterial
		{
			Shader = shader,
			RenderPriority = -4 // Above pads/blob shadows (-10..-5), below units (0)
		};

		_quad = new QuadMesh
		{
			Size = new Vector2(2.0f, 2.0f),
			Orientation = PlaneMesh.OrientationEnum.Y
		};

		_mm = new MultiMesh
		{
			TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
			UseCustomData = true,
			Mesh = _quad,
			InstanceCount = MaxInstances,
			VisibleInstanceCount = 0
		};

		_mmi = new MultiMeshInstance3D
		{
			Name = "UnitGroundIndicatorMultiMesh",
			Multimesh = _mm,
			MaterialOverride = _mat,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			CustomAabb = new Aabb(new Vector3(-28.0f, -2.0f, -24.0f), new Vector3(56.0f, 8.0f, 48.0f))
		};
		AddChild(_mmi);
	}

	public override void _ExitTree()
	{
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	public override void _Process(double delta)
	{
		if (_mm == null) return;
		UpdateIndicatorsNow();
	}

	public void UpdateIndicatorsNow()
	{
		if (_mm == null) return;

		int viewedBoard = PovRenderOptimizer.ResolveCurrentViewedBoardId();
		Vector3 boardCenter = PlayerManager.GetBoardCenter(viewedBoard);
		if (viewedBoard != _lastBoardId || !boardCenter.IsEqualApprox(_currentBoardCenter))
		{
			_lastBoardId = viewedBoard;
			_currentBoardCenter = boardCenter;
			if (IsInsideTree()) GlobalPosition = boardCenter;
			else Position = boardCenter;
			_cachedVisibleCount = -1;
		}

		float floorY = boardCenter.Y + FloorLiftY;
		bool hasFixedBlob = ShadowLightingManager.IsFixed;
		int idx = 0;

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
			float heightFade = Mathf.Exp(-height * 0.70f);
			if (heightFade * dissolveFade <= 0.02f) continue;

			Vector2 foot = u.GetLiveShadowFootprint();
			float radius = Mathf.Clamp(Mathf.Max(foot.X, foot.Y) * 1.06f, 0.68f, 1.48f);

			// Soft contact shadow under feet (lighter with fixed blob shadows)
			float contactShadow = (hasFixedBlob ? 0.24f : 0.44f) * heightFade * dissolveFade;
			if (u.IsBeingDragged) contactShadow *= 0.45f;

			Vector3 localPos = new Vector3(visPos.X, floorY, visPos.Z) - _currentBoardCenter;
			if (Mathf.Abs(localPos.X) > BoardHalfBoundX || Mathf.Abs(localPos.Z) > BoardHalfBoundZ)
			{
				contactShadow = 0f;
			}

			Basis b = Basis.FromScale(new Vector3(radius, 1.0f, radius));
			Transform3D xform = new Transform3D(b, localPos);
			Color custom = new Color(contactShadow, 0f, 0f, 0f);

			if (idx >= _cachedVisibleCount || !xform.IsEqualApprox(_cachedTransforms[idx]))
			{
				_cachedTransforms[idx] = xform;
				_mm.SetInstanceTransform(idx, xform);
			}
			if (idx >= _cachedVisibleCount || !custom.IsEqualApprox(_cachedCustom[idx]))
			{
				_cachedCustom[idx] = custom;
				_mm.SetInstanceCustomData(idx, custom);
			}
			idx++;
		}

		if (idx != _cachedVisibleCount)
		{
			_cachedVisibleCount = idx;
			_mm.VisibleInstanceCount = idx;
		}
	}
}
