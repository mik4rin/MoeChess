using Godot;
using MoeChess.Players;

// Smoothly dims floor contrast and emissives during active combat.
public partial class CombatFloorCalmController : Node
{
	public static CombatFloorCalmController Instance { get; private set; }

	private const float TransitionSpeed = 1.85f;
	private float _currentCalm;
	private float _lastAppliedCalm = -1f;
	private int _lastBoardId = -1;

	public float CurrentCalm => _currentCalm;

	public static void Ensure(Node parent = null)
	{
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;

		var tree = Engine.GetMainLoop() as SceneTree;
		Node targetParent = parent ?? tree?.CurrentScene ?? tree?.Root;
		if (targetParent == null || !GodotObject.IsInstanceValid(targetParent)) return;

		var existing = targetParent.GetNodeOrNull<CombatFloorCalmController>("CombatFloorCalmController");
		if (existing != null && GodotObject.IsInstanceValid(existing))
		{
			Instance = existing;
			return;
		}

		var node = new CombatFloorCalmController { Name = "CombatFloorCalmController" };
		Instance = node;
		if (targetParent.IsInsideTree())
			targetParent.CallDeferred(Node.MethodName.AddChild, node);
		else
			targetParent.AddChild(node);
	}

	public override void _Ready()
	{
		Instance = this;
	}

	public override void _ExitTree()
	{
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	public override void _Process(double delta)
	{
		float target = GameActions.IsCombatOngoing() ? 1.0f : 0.0f;
		_currentCalm = Mathf.MoveToward(_currentCalm, target, (float)delta * TransitionSpeed);

		int viewedBoardId = PovRenderOptimizer.ResolveCurrentViewedBoardId();
		if (viewedBoardId == _lastBoardId && Mathf.Abs(_currentCalm - _lastAppliedCalm) < 0.002f)
			return;

		var board = PlayerManager.Instance?.GetBoard(viewedBoardId);
		if (board != null && GodotObject.IsInstanceValid(board))
		{
			board.SetFloorCombatCalm(_currentCalm);
			_lastBoardId = viewedBoardId;
			_lastAppliedCalm = _currentCalm;
		}
	}
}
