using Godot;

// Renders all unit health bars in one MultiMesh draw call.
public partial class HealthBarRenderer : Node3D
{
	public static HealthBarRenderer Instance { get; private set; }

	private const int MaxInstances = 128;

	private MultiMesh _mm;
	private MultiMeshInstance3D _mmi;
	private Shader _shader;
	private ShaderMaterial _mat;
	private QuadMesh _quad;
	private readonly Vector3[] _cachedPositions = new Vector3[MaxInstances];
	private readonly Color[] _cachedColors = new Color[MaxInstances];
	private readonly Color[] _cachedCustom = new Color[MaxInstances];
	private int _cachedVisibleCount = -1;

	public static void Ensure()
	{
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;
		var tree = Engine.GetMainLoop() as SceneTree;
		Node parent = tree?.CurrentScene ?? tree?.Root;
		if (parent == null) return;
		var renderer = new HealthBarRenderer { Name = "HealthBarRenderer" };
		Instance = renderer;
		if (parent.IsInsideTree())
		{
			parent.CallDeferred(Node.MethodName.AddChild, renderer);
		}
		else
		{
			parent.AddChild(renderer);
		}
	}

	public override void _Ready()
	{
		Instance = this;

		_shader = ResourceLoader.Load<Shader>("res://shaders/unit_healthbar.gdshader");
		_mat = new ShaderMaterial { Shader = _shader };
		_mat.RenderPriority = 20;
		_mat.SetShaderParameter("plate_px", new Vector2(CombatUiStyle.BarPlateWidth, CombatUiStyle.BarPlateHeight));
		_mat.SetShaderParameter("plate_bg", CombatUiStyle.BarPlateBg);
		_mat.SetShaderParameter("outline_col", CombatUiStyle.BarOutline);
		_mat.SetShaderParameter("hp_bg", CombatUiStyle.BarHpBg);
		_mat.SetShaderParameter("mana_bg", CombatUiStyle.BarManaBg);
		_mat.SetShaderParameter("mana_fill", CombatUiStyle.BarManaFill);
		_mat.SetShaderParameter("mana_fill_reaved", CombatUiStyle.BarManaFillReaved);
		_mat.SetShaderParameter("star1", CombatUiStyle.StarBronze);
		_mat.SetShaderParameter("star2", CombatUiStyle.StarSilver);
		_mat.SetShaderParameter("star3", CombatUiStyle.StarGold);
		_mat.SetShaderParameter("star3_pulse_period", CombatUiStyle.Star3PulsePeriod);

		_quad = new QuadMesh
		{
			Size = new Vector2(
				CombatUiStyle.BarPlateWidth * CombatUiStyle.BarPixelSize,
				CombatUiStyle.BarPlateHeight * CombatUiStyle.BarPixelSize),
			CenterOffset = Vector3.Zero
		};

		_mm = new MultiMesh
		{
			TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
			UseColors = true,
			UseCustomData = true,
			Mesh = _quad,
			InstanceCount = MaxInstances
		};

		_mmi = new MultiMeshInstance3D
		{
			Name = "HealthBarMultiMesh",
			Multimesh = _mm,
			MaterialOverride = _mat,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_mmi);

		_mm.VisibleInstanceCount = 0;
	}

	public override void _ExitTree()
	{
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	public override void _Process(double delta)
	{
		if (_mm == null) return;

		int viewedBoard = PovRenderOptimizer.ViewedBoardId;
		var units = UnitBase.GetUnitsForBoard(viewedBoard);
		int gi = 0;
		if (units != null)
		{
			for (int i = 0; i < units.Count && gi < MaxInstances; i++)
			{
				var unit = units[i];
				if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) continue;
				if (unit.CurrentPovTier != PovVisibilityTier.Full) continue;
				var bar = unit.HealthBar3D;
				if (bar == null || !bar.ShouldRender) continue;

				// Anchor to interpolated VisualRoot so bars glide with units.
				Vector3 barPos = unit.GetVisualWorldPosition() + bar.Position;
				Color barColor = new Color(bar.FillColor.R, bar.FillColor.G, bar.FillColor.B, bar.IsReaved ? 1.0f : 0.0f);
				Color barCustom = new Color(bar.HpRatio, bar.ManaRatio, bar.DivSpacingRatio, bar.Star);

				if (gi >= _cachedVisibleCount || !barPos.IsEqualApprox(_cachedPositions[gi]))
				{
					_cachedPositions[gi] = barPos;
					_mm.SetInstanceTransform(gi, new Transform3D(Basis.Identity, barPos));
				}
				if (gi >= _cachedVisibleCount || !barColor.IsEqualApprox(_cachedColors[gi]))
				{
					_cachedColors[gi] = barColor;
					_mm.SetInstanceColor(gi, barColor);
				}
				if (gi >= _cachedVisibleCount || !barCustom.IsEqualApprox(_cachedCustom[gi]))
				{
					_cachedCustom[gi] = barCustom;
					_mm.SetInstanceCustomData(gi, barCustom);
				}
				gi++;
			}
		}

		if (gi != _cachedVisibleCount)
		{
			_cachedVisibleCount = gi;
			_mm.VisibleInstanceCount = gi;
		}
	}
}
