using Godot;
using MoeChess.Players;

// Instanced ground contrast backing under bright VFX and spell auras.
public partial class VfxGroundContrastRenderer : Node3D
{
	public static VfxGroundContrastRenderer Instance { get; private set; }

	private const int MaxInstances = 128;
	private const float FloorLiftY = 0.018f;
	private const float BoardHalfBoundX = 22.5f;
	private const float BoardHalfBoundZ = 15.5f;
	private const string ShaderPath = "res://shaders/vfx_ground_contrast.gdshader";

	private MultiMesh _mm;
	private MultiMeshInstance3D _mmi;
	private ShaderMaterial _mat;
	private QuadMesh _quad;
	private int _lastBoardId = -1;
	private Vector3 _currentBoardCenter = Vector3.Zero;

	private readonly Transform3D[] _cachedTransforms = new Transform3D[MaxInstances];
	private readonly Color[] _cachedColors = new Color[MaxInstances];
	private readonly Color[] _cachedCustom = new Color[MaxInstances];
	private int _cachedVisibleCount = -1;

	public int ActiveCount => _cachedVisibleCount > 0 ? _cachedVisibleCount : 0;

	public static void Ensure(Node parent = null)
	{
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;

		var tree = Engine.GetMainLoop() as SceneTree;
		Node targetParent = parent ?? tree?.CurrentScene ?? tree?.Root;
		if (targetParent == null || !GodotObject.IsInstanceValid(targetParent)) return;

		var existing = targetParent.GetNodeOrNull<VfxGroundContrastRenderer>("VfxGroundContrastRenderer");
		if (existing != null && GodotObject.IsInstanceValid(existing))
		{
			Instance = existing;
			return;
		}

		var node = new VfxGroundContrastRenderer { Name = "VfxGroundContrastRenderer" };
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
			RenderPriority = -3 // Above unit ground indicators (-4), strictly below units (0) & VFX
		};

		_quad = new QuadMesh
		{
			Size = new Vector2(2.0f, 2.0f),
			Orientation = PlaneMesh.OrientationEnum.Y
		};

		_mm = new MultiMesh
		{
			TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
			UseColors = true,
			UseCustomData = true,
			Mesh = _quad,
			InstanceCount = MaxInstances,
			VisibleInstanceCount = 0
		};

		_mmi = new MultiMeshInstance3D
		{
			Name = "VfxGroundContrastMultiMesh",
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
		UpdatePoolsNow();
	}

	public void UpdatePoolsNow()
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
		int idx = 0;

		var effects = PovRenderOptimizer.GetActiveEffectsReadOnly();
		for (int i = 0; i < effects.Count && idx < MaxInstances; i++)
		{
			var fx = effects[i];
			if (fx == null || !GodotObject.IsInstanceValid(fx) || fx.IsQueuedForDeletion() || fx.IsPooled || !fx.Visible) continue;
			if (fx.CurrentPovTier == PovVisibilityTier.Culled || !fx.IsInsideTree()) continue;
			if (fx.ResolveBoardId() != viewedBoard) continue;
			if (fx is BeamEffect3D) continue;

			float visAlpha = fx.CurrentVisualAlpha;
			if (visAlpha <= 0.03f) continue;

			Vector3 pos = fx.GlobalPosition;
			float height = Mathf.Max(0.0f, pos.Y - (floorY - FloorLiftY));
			if (height > 5.5f) continue;

			VfxHitbox hb = fx.GetEffectiveHitbox();
			float baseR = Mathf.Clamp(Mathf.Max(hb.HalfWidth, hb.HalfLength), 0.55f, 2.8f);
			float heightFade = Mathf.Exp(-height * 0.32f) * visAlpha;
			if (heightFade <= 0.02f) continue;

			float darkBacking;
			Color spillCol;
			if (fx is SceneEffect sceneFx)
			{
				baseR = Mathf.Clamp(Mathf.Max(baseR, sceneFx.Radius * 1.15f), 1.05f, 2.6f);
				darkBacking = 0.34f * heightFade;
				spillCol = new Color(sceneFx.TintColor.R, sceneFx.TintColor.G, sceneFx.TintColor.B, 0.16f * heightFade);
			}
			else if (fx is ProjectileEffect proj)
			{
				baseR = Mathf.Clamp(baseR * 0.85f, 0.55f, 1.35f);
				darkBacking = 0.24f * heightFade;
				spillCol = new Color(proj.VisualColor.R, proj.VisualColor.G, proj.VisualColor.B, 0.14f * heightFade);
			}
			else
			{
				// Impacts, lightning strikes, portals, explosions
				baseR = Mathf.Clamp(baseR * 1.15f, 0.85f, 2.85f);
				darkBacking = 0.30f * heightFade;
				spillCol = new Color(0.55f, 0.72f, 1.0f, 0.15f * heightFade);
			}

			Vector3 localPos = new Vector3(pos.X, floorY, pos.Z) - _currentBoardCenter;
			if (Mathf.Abs(localPos.X) > BoardHalfBoundX || Mathf.Abs(localPos.Z) > BoardHalfBoundZ)
			{
				darkBacking = 0f;
				spillCol.A = 0f;
			}

			Basis b = Basis.FromScale(new Vector3(baseR, 1.0f, baseR));
			Transform3D xform = new Transform3D(b, localPos);
			Color custom = new Color(darkBacking, 0.5f, 0f, 0f);

			if (idx >= _cachedVisibleCount || !xform.IsEqualApprox(_cachedTransforms[idx]))
			{
				_cachedTransforms[idx] = xform;
				_mm.SetInstanceTransform(idx, xform);
			}
			if (idx >= _cachedVisibleCount || !spillCol.IsEqualApprox(_cachedColors[idx]))
			{
				_cachedColors[idx] = spillCol;
				_mm.SetInstanceColor(idx, spillCol);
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
