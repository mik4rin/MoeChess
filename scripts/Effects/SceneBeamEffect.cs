using System;
using Godot;

[GlobalClass]
public partial class SceneBeamEffect : BeamEffect3D
{
	public string ScenePath { get; set; } = string.Empty;
	public Action<Node3D> SceneConfigurator { get; set; }
	public Node3D CustomVisual => _customVisual;

	private Node3D _customVisual;
	private bool _hasHit;
	private bool _pendingFireOnce;

	public void fire_once()
	{
		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual) && _customVisual.HasMethod("fire_once"))
		{
			_customVisual.Call("fire_once");
		}
		else
		{
			_pendingFireOnce = true;
		}
	}

	public void play()
	{
		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual) && _customVisual.HasMethod("play"))
		{
			_customVisual.Call("play");
		}
	}

	public void stop()
	{
		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual) && _customVisual.HasMethod("stop"))
		{
			_customVisual.Call("stop");
		}
	}

	public override void _Ready()
	{
		// Suppress base BeamEffect3D procedural cylinder mesh
		BeamScale3D = Vector3.Zero;

		if (SourcePos != Vector3.Zero && IsInsideTree())
		{
			GlobalPosition = SourcePos;
		}

		bool isViewed = PovRenderOptimizer.IsBoardViewed(ResolveBoardId());
		if (isViewed)
		{
			EnsureVisualsBuilt();
		}

		base._Ready();

		// Hide procedural mesh if base created one
		var defaultMesh = GetNodeOrNull<MeshInstance3D>("BeamMesh");
		if (defaultMesh != null)
		{
			defaultMesh.Visible = false;
		}

		if (isViewed)
		{
			UpdateBeamAim();
			if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
			{
				_customVisual.Visible = true;
			}
		}
	}

	protected override void EnsureVisualsBuilt()
	{
		if (_customVisual == null || !GodotObject.IsInstanceValid(_customVisual))
		{
			if (!string.IsNullOrWhiteSpace(ScenePath) && ResourceLoader.Exists(ScenePath))
			{
				PackedScene scene = SFX.LoadCachedScene(ScenePath);
				if (scene != null)
				{
					_customVisual = scene.Instantiate<Node3D>();
					if (_customVisual != null)
					{
						_customVisual.Visible = false;

						// Aim via target point for >= 0.5m clamping and live attachment tracking.
						if (_customVisual.HasMethod("clear_target"))
						{
							_customVisual.Call("clear_target");
						}
						else if (_customVisual.Get("target").VariantType != Godot.Variant.Type.Nil)
						{
							_customVisual.Set("target", default(Variant));
						}

						// Targeted unit beams should not be intercepted by world physics raycasts
						if (_customVisual.Get("auto_raycast").VariantType != Godot.Variant.Type.Nil)
						{
							_customVisual.Set("auto_raycast", false);
						}

						AddChild(_customVisual);

						// Configure custom scene after entering tree so _ready has run
						SceneConfigurator?.Invoke(_customVisual);

						if (_pendingFireOnce && _customVisual.HasMethod("fire_once"))
						{
							_customVisual.Call("fire_once");
						}

						// Call play() if custom beam hasn't started yet
						bool isFiring = _customVisual.HasMethod("is_firing") && (bool)_customVisual.Call("is_firing");
						if (!isFiring && !_pendingFireOnce && _customVisual.HasMethod("play"))
						{
							_customVisual.Call("play");
						}
					}
				}
			}
		}

		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			_customVisual.Visible = true;
			UpdateBeamAim();
		}
	}

	public void UpdateBeamAim()
	{
		// Track live source & target positions
		if (SourceNode != null && GodotObject.IsInstanceValid(SourceNode))
		{
			if (SourceNode is UnitBase srcU && srcU.Stats != null && srcU.Stats.IsDead)
			{
				if (!_isEnding) EndEffect(immediate: false);
				return;
			}
			SourcePos = SourceNode is UnitBase srcUnit
				? srcUnit.GetAttachmentWorldPosition(SourceAttachment)
				: ((SourceNode.IsInsideTree() ? SourceNode.GlobalPosition : SourceNode.Position) + new Vector3(0, 1.0f, 0));
			if (IsInsideTree()) GlobalPosition = SourcePos;
		}

		if (TargetNode != null && GodotObject.IsInstanceValid(TargetNode))
		{
			if (TargetNode is UnitBase tgtU && tgtU.Stats != null && tgtU.Stats.IsDead)
			{
				if (!_isEnding) EndEffect(immediate: false);
				return;
			}
			TargetPos = TargetNode is UnitBase tgtUnit
				? tgtUnit.GetAttachmentWorldPosition(TargetAttachment)
				: ((TargetNode.IsInsideTree() ? TargetNode.GlobalPosition : TargetNode.Position) + new Vector3(0, 1.0f, 0));
		}

		Vector3 delta = TargetPos - SourcePos;
		float dist = delta.Length();
		if (dist < 0.5f)
		{
			Vector3 fallbackDir = SourceNode != null && SourceNode.IsInsideTree()
				? -SourceNode.GlobalTransform.Basis.Z
				: Vector3.Forward;
			Vector3 dir = dist > 0.001f ? delta / dist : fallbackDir;
			if (dir.LengthSquared() < 0.001f) dir = Vector3.Forward;
			TargetPos = SourcePos + dir * 0.5f;
			delta = TargetPos - SourcePos;
			dist = 0.5f;
		}

		// Update custom beam aiming
		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			if (IsInsideTree())
			{
				Vector3 dir = delta / dist;
				Vector3 up = Mathf.Abs(dir.Dot(Vector3.Up)) < 0.98f ? Vector3.Up : Vector3.Right;
				Transform3D t = GlobalTransform;
				t.Basis = Basis.LookingAt(dir, up);
				GlobalTransform = t;
			}

			if (TargetNode != null && GodotObject.IsInstanceValid(TargetNode))
			{
				Vector3 currentOffset = TargetPos - (TargetNode.IsInsideTree() ? TargetNode.GlobalPosition : TargetNode.Position);
				if (_customVisual.Get("target_offset").VariantType != Godot.Variant.Type.Nil)
				{
					_customVisual.Set("target_offset", currentOffset);
				}
			}

			if (_customVisual.HasMethod("aim_at"))
			{
				_customVisual.Call("aim_at", TargetPos);
			}
			else if (_customVisual.HasMethod("set_target_point"))
			{
				_customVisual.Call("set_target_point", TargetPos);
			}

			if (_customVisual.HasMethod("_aim"))
			{
				_customVisual.Call("_aim");
			}
			if (_customVisual.HasMethod("_update_visuals"))
			{
				_customVisual.Call("_update_visuals", 0.0f);
			}
		}
	}

	public override void AdvanceBeamSimulation(float dt)
	{
		if (_isEnding || IsFinished) return;
		_elapsed += dt;

		if (SourceNode is UnitBase srcU && GodotObject.IsInstanceValid(srcU) && srcU.Stats?.IsDead == true)
		{
			EndEffect(immediate: false);
			return;
		}
		if (TargetNode is UnitBase tgtU && GodotObject.IsInstanceValid(tgtU) && tgtU.Stats?.IsDead == true)
		{
			EndEffect(immediate: false);
			return;
		}

		Vector3 logicalSrc = SourceNode is UnitBase sU && GodotObject.IsInstanceValid(sU)
			? (sU.IsInsideTree() ? sU.GlobalPosition : sU.Position) + Vector3.Up
			: SourcePos;
		Vector3 logicalTgt = TargetNode is UnitBase tU && GodotObject.IsInstanceValid(tU)
			? (tU.IsInsideTree() ? tU.GlobalPosition : tU.Position) + Vector3.Up
			: TargetPos;

		float dist = Mathf.Max(0.5f, (logicalTgt - logicalSrc).Length());
		float speed = ProjectileSpeed > 0.001f ? ProjectileSpeed : (BeamSpeed > 0.1f ? BeamSpeed : 35f);
		float travelTime = Mathf.Max(0.001f, dist / speed);

		if (!_hasHit && _elapsed >= travelTime)
		{
			_hasHit = true;
			InvokeHitTarget(TargetNode);
		}

		if (Duration > 0f && _elapsed >= Duration && !_isEnding)
		{
			EndEffect(immediate: false);
		}
	}

	protected override void UpdateEffect(float dt)
	{
		if (_isEnding) return;

		UpdateBeamAim();
		if (SfxSimulationManager.IsSimulationActive)
		{
			return;
		}

		Vector3 delta = TargetPos - SourcePos;
		float dist = delta.Length();

		// Trigger HitTarget when beam reaches target based on speed
		float speed = ProjectileSpeed > 0.001f ? ProjectileSpeed : (BeamSpeed > 0.1f ? BeamSpeed : 35f);
		float travelTime = dist / speed;

		if (!_hasHit && _elapsed >= travelTime)
		{
			_hasHit = true;
			InvokeHitTarget(TargetNode);
		}

		// Check duration expiry
		if (_elapsed >= Duration && Duration > 0f)
		{
			EndEffect();
		}
	}

	public override void EndEffect(bool immediate = false)
	{
		SfxSimulationManager.UnregisterBeam(this);
		if (_isEnding) return;
		_isEnding = true;
		SetProcess(false);
		if (!immediate && _elapsed < 0.22f)
		{
			float remaining = 0.22f - _elapsed;
			GetTree()?.CreateTimer(remaining).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
			{
				if (GodotObject.IsInstanceValid(this))
				{
					FinishSceneBeam(immediate: false);
				}
			}));
			return;
		}
		FinishSceneBeam(immediate);
	}

	private void FinishSceneBeam(bool immediate)
	{
		if (!_hasHit)
		{
			_hasHit = true;
			InvokeHitTarget(TargetNode);
		}

		if (immediate)
		{
			base.EndEffect(immediate: true);
			QueueFree();
			return;
		}

		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			if (_customVisual.HasMethod("stop"))
			{
				_customVisual.Call("stop");
			}
		}

		// Allow beam fade / tail cleanup to complete
		SceneTreeTimer timer = GetTree()?.CreateTimer(0.35f);
		if (timer != null)
		{
			timer.Timeout += () =>
			{
				if (GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			};
		}
		else
		{
			QueueFree();
		}
	}

	protected override void ApplyTransition(float factor)
	{
		// Custom visual scenes handle their own transitions
	}
}
