using System;
using Godot;

[GlobalClass]
public partial class SceneBeamEffect : BeamEffect3D
{
	public string ScenePath { get; set; } = string.Empty;
	public Action<Node3D> SceneConfigurator { get; set; }
	public Node3D CustomVisual => _customVisual;

	private static readonly StringName TargetOffsetKey = "target_offset";
	private bool _hasTargetOffset;
	private static readonly StringName AimAtKey = "aim_at";
	private bool _hasAimAt;
	private static readonly StringName SetTargetPointKey = "set_target_point";
	private bool _hasSetTargetPoint;
	private static readonly StringName AimKey = "_aim";
	private bool _hasAim;
	private static readonly StringName UpdateVisualsKey = "_update_visuals";
	private bool _hasUpdateVisuals;

	private Node3D _customVisual;
	private bool _hasHit;
	private bool _pendingFireOnce;
	private bool _visualsStartedForSpawn;
	private int _beamReleaseGen;

	public override string GetPoolKey() => ScenePath ?? "";

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		_hasHit = false;
		_pendingFireOnce = false;
		_visualsStartedForSpawn = false;
		SceneConfigurator = null;
		_beamReleaseGen++;
		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			if (_customVisual.HasMethod("clear_target")) _customVisual.Call("clear_target");
			if (_customVisual.HasMethod("stop")) _customVisual.Call("stop");
			_customVisual.Visible = false;
		}
	}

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
			if (MoeChess.Common.ResourceCache.Exists(ScenePath))
			{
				PackedScene scene = VFX.LoadCachedScene(ScenePath);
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
						CacheAimCapabilities();
					}
				}
			}
		}

		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual))
		{
			UpdateBeamAim();
			if (!_visualsStartedForSpawn)
			{
				_visualsStartedForSpawn = true;
				// Configure custom scene after entering tree so _ready has run
				if (SceneConfigurator != null)
				{
					SceneConfigurator.Invoke(_customVisual);
					UpdateBeamAim();
				}

				if (_pendingFireOnce && _customVisual.HasMethod("fire_once"))
				{
					_customVisual.Call("fire_once");
					_pendingFireOnce = false;
				}

				else if (_customVisual.HasMethod("play"))
				{
					_customVisual.Call("play");
				}
			}

			_customVisual.Visible = true;
		}
	}

	private void CacheAimCapabilities()
	{
		_hasTargetOffset = _customVisual.Get(TargetOffsetKey).VariantType != Godot.Variant.Type.Nil;
		_hasAimAt = _customVisual.HasMethod(AimAtKey);
		_hasSetTargetPoint = _customVisual.HasMethod(SetTargetPointKey);
		_hasAim = _customVisual.HasMethod(AimKey);
		_hasUpdateVisuals = _customVisual.HasMethod(UpdateVisualsKey);
	}

	public void UpdateBeamAim()
	{
		// Track live source & target positions
		if (SourceNode != null && GodotObject.IsInstanceValid(SourceNode) && !SourceNode.IsQueuedForDeletion()
			&& (SourceNode is not UnitBase srcU || !srcU.IsDead))
		{
			SourcePos = SourceNode is UnitBase srcUnit
				? srcUnit.GetAttachmentWorldPosition(SourceAttachment)
				: ((SourceNode.IsInsideTree() ? SourceNode.GlobalPosition : SourceNode.Position) + new Vector3(0, 1.0f, 0));
			if (IsInsideTree()) GlobalPosition = SourcePos;
		}

		if (TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion()
			&& (TargetNode is not UnitBase tgtU || !tgtU.IsDead))
		{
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
				if (_hasTargetOffset)
				{
					_customVisual.Set(TargetOffsetKey, currentOffset);
				}
			}

			if (_hasAimAt)
			{
				_customVisual.Call(AimAtKey, TargetPos);
			}
			else if (_hasSetTargetPoint)
			{
				_customVisual.Call(SetTargetPointKey, TargetPos);
			}

			if (_hasAim)
			{
				_customVisual.Call(AimKey);
			}
			if (_hasUpdateVisuals)
			{
				_customVisual.Call(UpdateVisualsKey, 0.0f);
			}
		}
	}

	public override void AdvanceBeamSimulation(float dt)
	{
		if (_isEnding || IsFinished) return;
		_elapsed += dt;

		Vector3 logicalSrc = SourceNode is UnitBase sU && GodotObject.IsInstanceValid(sU) && !sU.IsQueuedForDeletion() && !sU.IsDead
			? LogicalAttachment(sU, SourceAttachment)
			: SourcePos;
		Vector3 logicalTgt = TargetNode is UnitBase tU && GodotObject.IsInstanceValid(tU) && !tU.IsQueuedForDeletion() && !tU.IsDead
			? LogicalAttachment(tU, TargetAttachment)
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
		if (VfxSimulationManager.IsSimulationActive)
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
		if (_isEnding)
		{
			if (immediate && HasPendingFinish) { CancelPendingFinish(); FinishSceneBeam(immediate: true); }
			return;
		}
		VfxSimulationManager.UnregisterBeam(this);
		_isEnding = true;
		SetProcess(false);
		if (!immediate && _elapsed < 0.22f)
		{
			float remaining = 0.22f - _elapsed;
			DelayFinish(remaining, () =>
			{
				if (GodotObject.IsInstanceValid(this)) FinishSceneBeam(immediate: false);
			});
			return;
		}
		FinishSceneBeam(immediate);
	}

	private void FinishSceneBeam(bool immediate)
	{
		if (!immediate && !_hasHit)
		{
			_hasHit = true;
			InvokeHitTarget(TargetNode);
		}

		NotifyFinishedEarly();
		VfxSimulationManager.UnregisterBeam(this);
		SetProcess(false);

		if (immediate)
		{
			if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual) && _customVisual.HasMethod("stop"))
			{
				_customVisual.Call("stop");
			}
			SetPhysicsProcess(false);
			OnFinished = null;
			if (AutoFreeOnEnd)
			{
				VFX.ReleaseEffect(this);
			}
			return;
		}

		int gen = _beamReleaseGen;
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
				if (GodotObject.IsInstanceValid(this) && !IsPooled && _beamReleaseGen == gen)
				{
					VFX.ReleaseEffect(this);
				}
			};
		}
		else
		{
			VFX.ReleaseEffect(this);
		}
	}

	protected override void ApplyTransition(float factor)
	{
		// Custom visual scenes handle their own transitions
	}
}
