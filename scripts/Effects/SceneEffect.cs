using System;
using Godot;

public partial class SceneEffect : SpecialEffect
{
	[Export] public float Radius { get; set; } = 1.2f;
	[Export] public string CustomScenePath { get; set; } = "";
	public Action<Node3D> SceneConfigurator { get; set; }

	[Export] public Color TintColor { get; set; } = new Color(0.2f, 0.6f, 1.0f, 0.8f);

	private Node3D _customVisual;
	private bool _pendingReadyReplay;

	public override string GetPoolKey() => CustomScenePath ?? "";

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		_pendingReadyReplay = true;
		Radius = 1.2f;
		TintColor = new Color(0.2f, 0.6f, 1.0f, 0.8f);
		SceneConfigurator = null;
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		// Replay retained visuals on manual reparenting (pooled reuse replays in _Ready after SceneConfigurator).
		if (!_pendingReadyReplay && IsNodeReady() && _customVisual != null && GodotObject.IsInstanceValid(_customVisual) && !_customVisual.IsQueuedForDeletion())
		{
			ReplaySceneChild(_customVisual);
		}
	}

	public override void ApplyColor(Color color) => TintColor = color;

	private static void PreventSelfFreeOnPooledChild(Node3D child)
	{
		if (child == null) return;
		if (child.Get("auto_free").VariantType != Variant.Type.Nil)
			child.Set("auto_free", false);
		if (child.Get("one_shot").VariantType != Variant.Type.Nil)
			child.Set("one_shot", false);
		if (child.Get("free_when_finished").VariantType != Variant.Type.Nil)
			child.Set("free_when_finished", false);
	}

	public override void _Ready()
	{
		base._Ready();

		if (string.IsNullOrEmpty(CustomScenePath) || !MoeChess.Common.ResourceCache.Exists(CustomScenePath)) return;

		if (_customVisual == null || !GodotObject.IsInstanceValid(_customVisual) || _customVisual.IsQueuedForDeletion())
		{
			_customVisual = null;
			foreach (Node existingChild in GetChildren())
			{
				if (existingChild == null || IsDebugHitboxNode(existingChild)) continue;
				if (GodotObject.IsInstanceValid(existingChild) && !existingChild.IsQueuedForDeletion() && existingChild is Node3D n)
				{
					_customVisual = n;
					break;
				}
			}
		}

		if (_customVisual != null)
		{
			_customVisual.Visible = true;
			PreventSelfFreeOnPooledChild(_customVisual);
			SceneConfigurator?.Invoke(_customVisual);
			ReplaySceneChild(_customVisual);
			_pendingReadyReplay = false;
			ApplyTransition(CalculateTransitionFactor());
			if (VfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
			return;
		}

		var scene = VFX.LoadCachedScene(CustomScenePath);
		if (scene == null) return;

		var child = scene.Instantiate<Node3D>();
		PreventSelfFreeOnPooledChild(child);
		child.Visible = false;
		SceneConfigurator?.Invoke(child);
		_customVisual = child;
		AddChild(child);
		ReplaySceneChild(child);
		ApplyTransition(CalculateTransitionFactor());
		child.Visible = true;
		if (!CustomHitbox.HasValue && !ResolvedBaseHitbox.IsValid && VfxHitbox.TryMeasureRuntimeNode(this, out VfxHitbox measured))
		{
			ResolvedBaseHitbox = measured;
		}
		if (VfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
	}
}
