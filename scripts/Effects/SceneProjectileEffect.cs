using System;
using Godot;

public partial class SceneProjectileEffect : ProjectileEffect
{
	private static readonly StringName FlyOnReadyKey = "fly_on_ready", AutostartKey = "autostart", MotionSpeedKey = "speed", VelocityKey = "velocity", TravelSpeedKey = "travel_speed", FlyingKey = "_flying";
	public string ScenePath { get; set; } = string.Empty;
	public float ImpactHoldTime { get; set; } = 0.5f;

	public Action<Node3D> SceneConfigurator { get; set; }

	public Color OverrideColor { get; set; } = default;

	private Node3D _customVisual;
	private bool _impactStarted;
	private bool _cleanupDone;
	private int _impactGeneration;

	protected override void ApplyVisualColor()
	{
	}

	public override void _Ready()
	{
		GlobalPosition = StartPos;

		if (PovRenderOptimizer.IsBoardViewed(ResolveBoardId()))
		{
			EnsureVisualsBuilt();
		}
		else if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			_customVisual.Visible = false;
		}

		HitTarget -= OnHitTarget;
		HitTarget += OnHitTarget;
		base._Ready();
	}

	protected override void EnsureVisualsBuilt()
	{
		base.EnsureVisualsBuilt();

		// Reuse retained visual or lazily instantiate when transitioning to view.
		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			if (!_customVisual.Visible)
			{
				_customVisual.Visible = true;
				ReplaySceneChild(_customVisual);
				SceneConfigurator?.Invoke(_customVisual);
				if (_customVisual is StarGlowEffect starVisual && OverrideColor != default)
				{
					starVisual.ApplyColor(OverrideColor);
				}
			}
		}
		else if (MoeChess.Common.ResourceCache.Exists(ScenePath))
		{
			PackedScene scene = VFX.LoadCachedScene(ScenePath);
			if (scene != null)
			{
				_customVisual = scene.Instantiate<Node3D>();
				if (_customVisual != null)
				{
					DisableIndependentMotion(_customVisual);
					SceneConfigurator?.Invoke(_customVisual);

					if (_customVisual is StarGlowEffect starVisual && OverrideColor != default)
					{
						starVisual.ApplyColor(OverrideColor);
					}

					if (_customVisual is SpecialEffect customEffect)
					{
						customEffect.NoDuration = true;
						customEffect.AutoFreeOnEnd = false;
					}
					AddChild(_customVisual);
					DisableIndependentMotion(_customVisual);
					_customVisual.Visible = true;
				}
			}
		}
	}

	public override string GetPoolKey() => string.IsNullOrEmpty(ScenePath) ? "" : ScenePath;

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		_impactGeneration++;
		_impactStarted = false;
		_cleanupDone = false;
		OverrideColor = default;
		HitTarget -= OnHitTarget;
		HitTarget += OnHitTarget;
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		// Replay on pooled re-entry only if viewed; culled boards defer replay.
		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			if (PovRenderOptimizer.IsBoardViewed(ResolveBoardId()))
			{
				_customVisual.Visible = true;
				ReplaySceneChild(_customVisual);
				SceneConfigurator?.Invoke(_customVisual);
			}
			else
			{
				_customVisual.Visible = false;
			}
		}
	}

	protected override void UpdateEffect(float dt)
	{
		if (_impactStarted)
		{
			return;
		}

		base.UpdateEffect(dt);
	}

	public override void EndEffect(bool immediate = false)
	{
		if (immediate)
		{
			base.EndEffect(immediate: true);
			return;
		}

		// Register locked hit on timeout so target still takes damage.
		NotifyLockedHitOnEnd();
		TriggerImpact();
	}

	protected override void ApplyTransition(float factor)
	{
		// Custom scenes handle their own birth/death transitions.
	}

	private void OnHitTarget(Node3D target)
	{
		// Only locked projectiles stop on hit; skillshots keep travelling.
		if (!TargetLocked) return;
		TriggerImpact();
	}

	private void TriggerImpact()
	{
		if (_impactStarted)
		{
			return;
		}

		_impactStarted = true;
		VfxSimulationManager.Unregister(this);
		SetProcess(false);
		// Fire OnFinished at impact tick to match headless projectile timing.
		NotifyFinishedEarly();

		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			if (_customVisual is SpecialEffect effect)
			{
				effect.EndEffect(immediate: false);
			}
			else if (_customVisual.HasMethod("stop"))
			{
				_customVisual.Call("stop");
			}
			else
			{
				_customVisual.Visible = false;
			}
		}

		ScheduleFinish(Mathf.Max(0.05f, ImpactHoldTime));
	}

	private void ScheduleFinish(float delay)
	{
		if (!IsInsideTree())
		{
			FinishImpact();
			return;
		}

		SceneTreeTimer timer = GetTree()?.CreateTimer(delay);
		if (timer != null)
		{
			int generation = _impactGeneration;
			timer.Timeout += () =>
			{
				if (GodotObject.IsInstanceValid(this) && generation == _impactGeneration) FinishImpact();
			};
		}
		else
		{
			FinishImpact();
		}
	}

	private void FinishImpact()
	{
		if (!GodotObject.IsInstanceValid(this) || IsQueuedForDeletion() || _cleanupDone)
		{
			return;
		}
		// Ignore stale timer from a previous pooled cycle.
		if (!_impactStarted)
		{
			return;
		}

		_cleanupDone = true;
		base.EndEffect(immediate: true);
	}

	internal static void DisableIndependentMotion(Node node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;

		if (node.Get(FlyOnReadyKey).VariantType != Variant.Type.Nil)
			node.Set(FlyOnReadyKey, false);
		if (node.Get(AutostartKey).VariantType != Variant.Type.Nil)
			node.Set(AutostartKey, false);
		if (node.Get(MotionSpeedKey).VariantType != Variant.Type.Nil)
			node.Set(MotionSpeedKey, 0f);
		if (node.Get(VelocityKey).VariantType != Variant.Type.Nil)
			node.Set(VelocityKey, Vector3.Zero);
		if (node.Get(TravelSpeedKey).VariantType != Variant.Type.Nil)
			node.Set(TravelSpeedKey, 0f);
		if (node.Get(FlyingKey).VariantType != Variant.Type.Nil)
			node.Set(FlyingKey, false);

		if (node is Area3D area)
		{
			area.Monitoring = false;
			area.Monitorable = false;
		}
		if (node is Node3D n3d && n3d.TopLevel)
			n3d.TopLevel = false;

		int childCount = node.GetChildCount();
		for (int i = 0; i < childCount; i++) DisableIndependentMotion(node.GetChild(i));
	}
}
