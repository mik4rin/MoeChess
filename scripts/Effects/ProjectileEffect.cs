using System;
using System.Collections.Generic;
using Godot;

public partial class ProjectileEffect : SpecialEffect
{
	[Export] public Vector3 StartPos { get; set; } = Vector3.Zero;
	[Export]
	public override float ProjectileSpeed
	{
		get => _projectileSpeed > 0.001f ? _projectileSpeed : Speed;
		set
		{
			_projectileSpeed = value;
			_speed = value;
		}
	}

	[Export]
	public float Speed
	{
		get => _speed;
		set
		{
			_speed = value;
			_projectileSpeed = value;
		}
	}
	private float _speed = 18.0f;
	[Export] public float ArcHeight { get; set; } = 0.0f;
	public bool IsHeadlessProxy { get; set; } = false;

	private static QuadMesh _headless2DMesh;
	private static StandardMaterial3D _headless2DMat;
	private static SphereMesh _sharedDefaultSphere;

	public override string GetPoolKey() => IsHeadlessProxy ? "headless_2d" : "";

	[Export] public float HitDistance { get; set; } = 0.25f;
	protected override bool HandlesOwnHitDetection => true;

	public override VfxHitbox GetBaseHitbox()
	{
		VfxHitbox baseBox = base.GetBaseHitbox();
		return HitDistance > 0.251f ? baseBox.WithMinRadius(HitDistance) : baseBox;
	}

	private VfxWorldBox BuildSimWorldBox(Vector3 worldPos, Vector3 travelDir)
	{
		Vector3 dir = HasExplicitFacingDirection ? FacingDirection : travelDir;
		Basis orient = ComputeFacingOrientation(dir);
		return GetWorldHitboxAt(worldPos, orient);
	}
	private Color _visualColor = new Color(1.0f, 0.85f, 0.4f, 1.0f);
	[Export]
	public virtual Color VisualColor
	{
		get => _visualColor;
		set
		{
			_visualColor = value;
			ApplyVisualColor();
		}
	}

	protected virtual void ApplyVisualColor()
	{
		if (IsHeadlessProxy || !IsInsideTree()) return;
		ApplyVisualColor(this);
	}

	private void ApplyVisualColor(Node node)
	{
		if (node == null || IsDebugHitboxNode(node)) return;
		if (node is GeometryInstance3D geom)
		{
			if (geom.MaterialOverride is BaseMaterial3D mat)
			{
				mat.AlbedoColor = _visualColor;
			}
			else if (geom.MaterialOverride is ShaderMaterial sm && sm.Shader != null)
			{
				string path = sm.Shader.ResourcePath ?? "";
				if (path.EndsWith("projectile_contrast_orb.gdshader"))
				{
					sm.SetShaderParameter("core_color", _visualColor.Lerp(Colors.White, 0.55f));
					sm.SetShaderParameter("mid_color", _visualColor);
					sm.SetShaderParameter("rim_color", new Color(_visualColor.R * 0.22f, _visualColor.G * 0.14f, _visualColor.B * 0.10f, 1f));
				}
				else if (path.EndsWith("projectile_trail_ribbon.gdshader"))
				{
					sm.SetShaderParameter("core_color", _visualColor.Lerp(Colors.White, 0.40f));
					sm.SetShaderParameter("sheath_color", new Color(_visualColor.R * 0.30f, _visualColor.G * 0.18f, _visualColor.B * 0.12f, 1f));
				}
			}
		}
		for (int i = 0; i < node.GetChildCount(); i++)
		{
			ApplyVisualColor(node.GetChild(i));
		}
	}

	public override void ApplyColor(Color color) => VisualColor = color;

	[Export] public string TargetAttachmentName { get; set; } = "";

	[Signal] public delegate void TargetHitEventHandler(Node3D target);

	private float _totalDistance = 1.0f;
	private float _traveled = 0f;
	private float _progress = 0f;

	private Vector3 _lastPosition;
	private Vector3 _lastSimPos;
	private Vector3 _currentSimPos;
	private bool _lockedHitNotified;
	private readonly HashSet<ulong> _hitUnitIds = new();

	private bool _skillshotInitialized;
	private Vector3 _skillshotDirection = Vector3.Forward;
	private Vector3 _skillshotEnd;
	private float _skillshotDistance;
	private float _skillshotTraveled;
	private readonly List<UnitBase> _skillshotUnits = new();

	public static float CalculateTrajectoryLength(Vector3 start, Vector3 target, float arcHeight)
	{
		float chord = (target - start).Length();
		if (arcHeight <= 0.001f) return Mathf.Max(0.01f, chord);
		// Parabolic arc length approximation (Ramanujan formula)
		return Mathf.Sqrt(chord * chord + (16.0f / 3.0f) * arcHeight * arcHeight);
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		ResetTrajectory();
		VfxSimulationManager.Register(this);
	}

	public override void _ExitTree()
	{
		VfxSimulationManager.Unregister(this);
		base._ExitTree();
	}

	public override void _Ready()
	{
		if (PovRenderOptimizer.IsBoardViewed(ResolveBoardId()))
		{
			EnsureVisualsBuilt();
		}

		base._Ready();
		ApplyVisualColor();
	}

	protected override void EnsureVisualsBuilt()
	{
		if (GetChildCount() == 0 && GetType() == typeof(ProjectileEffect))
		{
			CreateDefaultVisual();
			ApplyVisualColor();
		}
		if (IsInsideTree() && _currentSimPos != Vector3.Zero)
		{
			GlobalPosition = VfxSimulationManager.IsSimulationActive
				? _lastSimPos.Lerp(_currentSimPos, VfxSimulationManager.InterpolationAlpha)
				: _currentSimPos;
		}
	}

	private void ResetTrajectory()
	{
		GlobalPosition = StartPos;
		_lastPosition = StartPos;
		_lastSimPos = StartPos;
		_currentSimPos = StartPos;
		_progress = 0f;
		_traveled = 0f;
		_lockedHitNotified = false;
		_hitUnitIds.Clear();
		_skillshotInitialized = false;
		_skillshotTraveled = 0f;
		_skillshotUnits.Clear();
		_totalDistance = CalculateTrajectoryLength(StartPos, TargetPos, ArcHeight);
		float effSpeed = ProjectileSpeed > 0.001f ? ProjectileSpeed : (Speed > 0.001f ? Speed : 18.0f);
		float travelDuration = Mathf.Max(0.10f, _totalDistance / effSpeed);
		if (Duration <= 0.05f || Duration >= 3.9f)
		{
			Duration = travelDuration;
		}
		TransitionDuration = Mathf.Clamp(travelDuration * 0.25f, 0.05f, 0.25f);
	}

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		IsHeadlessProxy = false;
		HitDistance = 0.25f;
		VisualColor = new Color(1.0f, 0.85f, 0.4f, 1.0f);
		_lockedHitNotified = false;
		_traveled = 0f;
		_progress = 0f;
		_hitUnitIds.Clear();
		_skillshotUnits.Clear();
		_skillshotInitialized = false;
		_skillshotTraveled = 0f;
	}

	public override void Retarget(Node3D newTarget, Node3D newFaceTarget = null)
	{
		base.Retarget(newTarget, newFaceTarget);
		if (newTarget != null && GodotObject.IsInstanceValid(newTarget))
		{
			StartPos = GlobalPosition;
			TargetPos = newTarget is UnitBase u && !string.IsNullOrWhiteSpace(TargetAttachmentName)
				? u.GetAttachmentWorldPosition(TargetAttachmentName) + Offset
				: newTarget.GlobalPosition + Offset;
			_progress = 0f;
			_traveled = 0f;
			_lastPosition = GlobalPosition;
			_lastSimPos = GlobalPosition;
			_currentSimPos = GlobalPosition;
			_lockedHitNotified = false;
			_hitUnitIds.Clear();
			_skillshotInitialized = false;
			_skillshotTraveled = 0f;
			_totalDistance = CalculateTrajectoryLength(StartPos, TargetPos, ArcHeight);
			float effSpeed = ProjectileSpeed > 0.001f ? ProjectileSpeed : (Speed > 0.001f ? Speed : 18.0f);
			float travelDuration = Mathf.Max(0.10f, _totalDistance / effSpeed);
			Duration = travelDuration;
			TransitionDuration = Mathf.Clamp(travelDuration * 0.25f, 0.05f, 0.25f);
		}
	}

	protected override void UpdateEffect(float dt)
	{
		if (_isEnding || IsFinished) return;

		if (TargetLocked && !_lockedHitNotified
			&& (TargetNode == null || !GodotObject.IsInstanceValid(TargetNode) || TargetNode.IsQueuedForDeletion()
				|| TargetNode is UnitBase lockedTarget && (lockedTarget.IsDead || lockedTarget.CurrentState != UnitState.OnField))
			&& SourceUnit != null && GodotObject.IsInstanceValid(SourceUnit) && !SourceUnit.IsQueuedForDeletion())
		{
			UnitBase replacement = null;
			float nearestDistance = float.MaxValue;
			foreach (var candidate in UnitBase.GetUnitsForBoard(SourceUnit.BoardId))
			{
				if (candidate == null || !GodotObject.IsInstanceValid(candidate) || candidate.IsQueuedForDeletion()
					|| candidate.IsDead || candidate.CurrentState != UnitState.OnField || !candidate.CanBeTargeted
					|| candidate.BoardId != SourceUnit.BoardId || !SourceUnit.IsEnemyTo(candidate)) continue;
				float distance = GlobalPosition.DistanceSquaredTo(candidate.GlobalPosition);
				if (distance >= nearestDistance) continue;
				nearestDistance = distance;
				replacement = candidate;
			}
			if (replacement != null)
			{
				TargetNode = replacement;
				TargetUnit = replacement;
				FaceTargetNode = replacement;
				Retarget(replacement, replacement);
			}
		}

		if (TargetLocked && TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion())
		{
			// Only recompute for an explicit target attachment.
			if (!string.IsNullOrWhiteSpace(TargetAttachmentName) && TargetNode is UnitBase u)
			{
				TargetPos = u.GetAttachmentWorldPosition(TargetAttachmentName) + Offset;
				if (VfxSimulationManager.IsSimulationActive) TargetPos += u.GlobalPosition - u.GetVisualWorldPosition();
			}
		}

		// Initial setup runs with dt == 0 before callers can attach HitTarget.
		if (dt <= 0.0f)
		{
			_lastPosition = GlobalPosition;
			Vector3 initialDir = HasExplicitFacingDirection ? FacingDirection : (TargetPos - StartPos);
			if (initialDir.LengthSquared() > 0.0001f)
			{
				ApplyFacingDirection(initialDir);
			}
			return;
		}

		float effSpeed = ProjectileSpeed > 0.001f ? ProjectileSpeed : (Speed > 0.001f ? Speed : 18.0f);
		if (_totalDistance > 0.001f && (_totalDistance / effSpeed) < 0.08f)
		{
			effSpeed = _totalDistance / 0.08f;
		}

		if (!TargetLocked)
		{
			UpdateSkillshot(dt, effSpeed);
			return;
		}

		_lastSimPos = _currentSimPos;
		float step = effSpeed * dt;
		Vector3 previous = _lastPosition;

		_traveled += step;
		_progress = _totalDistance > 0.001f ? Mathf.Clamp(_traveled / _totalDistance, 0f, 1f) : 1f;

		Vector3 diff = TargetPos - StartPos;
		Vector3 basePos = StartPos.Lerp(TargetPos, _progress);
		if (ArcHeight > 0.001f)
		{
			basePos.Y += 4f * ArcHeight * _progress * (1f - _progress);
		}
		_currentSimPos = basePos;

		float targetRadius = (TargetNode is UnitBase tgtUnit && GodotObject.IsInstanceValid(tgtUnit))
			? Mathf.Max(0.35f, tgtUnit.CollisionRadius * tgtUnit.GetUnitScale())
			: HitDistance;
		float currentDist = (_currentSimPos - TargetPos).Length();
		bool reachedEnd = _progress >= 1.0f || _traveled >= _totalDistance * 1.5f || (_progress >= 0.5f && currentDist <= targetRadius);
		bool canHitSegment = _traveled >= _totalDistance * 0.15f || _elapsed >= 0.05f;
		if (reachedEnd || (canHitSegment && SegmentHitsTarget(_lastSimPos, _currentSimPos)))
		{
			_currentSimPos = TargetPos;
			GlobalPosition = TargetPos;
			_lastPosition = GlobalPosition;
			NotifyHit(TargetNode);
			EndEffect();
			return;
		}

		_lastPosition = _currentSimPos;

		if (!VfxSimulationManager.IsSimulationActive)
		{
			GlobalPosition = _currentSimPos;
			Vector3 tangent = diff + new Vector3(0f, 4f * ArcHeight * (1f - 2f * _progress), 0f);
			Vector3 projDir = HasExplicitFacingDirection ? FacingDirection : tangent;
			if (projDir.LengthSquared() > 0.0001f)
			{
				ApplyFacingDirection(projDir);
			}
			UpdateVisualFrame(dt);
		}
	}

	// Render-FPS visual animation hook decoupled from 30 Hz sim.
	protected virtual void UpdateVisualFrame(float dt)
	{
	}

	public void AdvanceSimulation(float dt)
	{
		if (_isEnding || IsFinished) return;
		_elapsed += dt;
		UpdateEffect(dt);
		if (!NoDuration && Duration > 0f && _elapsed >= Duration && !_isEnding)
		{
			EndEffect();
		}
	}

	protected override bool UsesFixedSimulationClock => true;

	protected override void OnPovTierApplied(PovVisibilityTier tier)
	{
		if (VfxSimulationManager.IsSimulationActive && !_isEnding && !IsPooled)
		{
			bool culled = tier == PovVisibilityTier.Culled;
			SetProcess(!culled);
			if (!culled && IsInsideTree())
			{
				GlobalPosition = _lastSimPos.Lerp(_currentSimPos, VfxSimulationManager.InterpolationAlpha);
			}
		}
	}

	private void UpdateSkillshot(float dt, float effSpeed)
	{
		if (!_skillshotInitialized)
		{
			InitializeSkillshot();
			if (IsFinished || IsQueuedForDeletion()) return;
		}

		float step = effSpeed * dt;
		_lastSimPos = _currentSimPos;
		Vector3 previous = _lastPosition;
		float remaining = _skillshotDistance - _skillshotTraveled;
		Vector3 next;

		if (step >= remaining || remaining <= 0.0001f)
		{
			next = _skillshotEnd;
			_skillshotTraveled = _skillshotDistance;
		}
		else
		{
			next = _currentSimPos + _skillshotDirection * step;
			_skillshotTraveled += step;
		}

		_currentSimPos = next;
		CheckSkillshotHits(_lastSimPos, _currentSimPos);
		_lastPosition = _currentSimPos;

		if (!VfxSimulationManager.IsSimulationActive)
		{
			GlobalPosition = _currentSimPos;
			Vector3 projDir = HasExplicitFacingDirection ? FacingDirection : _skillshotDirection;
			if (projDir.LengthSquared() > 0.0001f)
			{
				ApplyFacingDirection(projDir);
			}
		}

		if (_skillshotTraveled >= _skillshotDistance - 0.0001f)
		{
			EndEffect();
		}
	}

	private void InitializeSkillshot()
	{
		Vector3 aim = TargetPos - StartPos;
		float dist = aim.Length();
		if (dist <= 0.0001f)
		{
			// Point-blank / zero-distance cast: hits at point immediately
			_skillshotDirection = SourceUnit != null ? -SourceUnit.GlobalTransform.Basis.Z : Vector3.Forward;
			_skillshotDistance = 0f;
			_skillshotEnd = StartPos;
			GlobalPosition = StartPos;
			_lastPosition = StartPos;
			_skillshotInitialized = true;
			CheckSkillshotHits(StartPos, StartPos);
			EndEffect();
			return;
		}

		_skillshotDirection = aim / dist;
		_skillshotDistance = dist;
		_skillshotEnd = TargetPos;
		_skillshotTraveled = 0f;
		_lastPosition = GlobalPosition;
		_skillshotInitialized = true;
	}

	private void CheckSkillshotHits(Vector3 from, Vector3 to)
	{
		int boardId = SourceUnit?.BoardId > 0 ? SourceUnit.BoardId : 1;
		VfxWorldBox fromBox = BuildSimWorldBox(from, _skillshotDirection);
		VfxWorldBox toBox = BuildSimWorldBox(to, _skillshotDirection);
		var hits = VfxCollision.FindUnitsInSweptObb(fromBox, toBox, boardId, HitRequireEnemy, SourceUnit, _skillshotUnits);
		for (int i = 0; i < hits.Count; i++)
		{
			NotifyHit(hits[i]);
		}
	}

	private bool SegmentHitsTarget(Vector3 from, Vector3 to)
	{
		if (TargetNode == null || !GodotObject.IsInstanceValid(TargetNode) || TargetNode.IsQueuedForDeletion()) return false;

		Vector3 dir = to - from;
		VfxWorldBox fromBox = BuildSimWorldBox(from, dir);
		VfxWorldBox toBox = BuildSimWorldBox(to, dir);
		if (TargetNode is UnitBase unit)
		{
			return VfxCollision.CheckSweptObbHitsUnit(fromBox, toBox, unit);
		}
		return VfxCollision.DistancePointToSegment(TargetPos, from, to) <= Mathf.Max(0.01f, toBox.MaxRadius);
	}

	private void NotifyHit(Node3D target)
	{
		if (!IsValidAliveTarget(target)) return;

		if (TargetLocked)
		{
			if (_lockedHitNotified) return;
			_lockedHitNotified = true;
		}
		else if (target is UnitBase unit)
		{
			if (!_hitUnitIds.Add(unit.GetInstanceId())) return;
		}
		else
		{
			return;
		}

		EmitHitEvents(target);
		EmitSignal(SignalName.TargetHit, target);
	}

	protected void NotifyLockedHitOnEnd()
	{
		if (!TargetLocked || _lockedHitNotified) return;
		if (_elapsed + 0.0001f < Duration) return;
		if (!IsValidAliveTarget(TargetNode)) return;

		GlobalPosition = TargetPos;
		_lastPosition = GlobalPosition;
		NotifyHit(TargetNode);
	}

	public override void _Process(double delta)
	{
		if (VfxSimulationManager.IsSimulationActive)
		{
			// Sim steps run at 30 Hz; _Process only interpolates viewed visuals.
			if (CurrentPovTier == PovVisibilityTier.Culled)
			{
				SetProcess(false);
				return;
			}

			float dt = (float)delta;
			float alpha = VfxSimulationManager.InterpolationAlpha;
			GlobalPosition = _lastSimPos.Lerp(_currentSimPos, alpha);

			Vector3 projDir = HasExplicitFacingDirection ? FacingDirection : (_currentSimPos - _lastSimPos);
			if (projDir.LengthSquared() > 0.0001f)
			{
				ApplyFacingDirection(projDir);
			}

			UpdateVisualFrame(dt);

			if (!_isNoneTransition)
			{
				float factor = CalculateTransitionFactor();
				ApplyTransition(factor);
			}

			if (VfxCollision.DebugDrawHitboxes || _debugMeshVisible)
			{
				UpdateDebugHitboxVisual();
			}
			return;
		}

		base._Process(delta);
	}

	public override void EndEffect(bool immediate = false)
	{
		VfxSimulationManager.Unregister(this);
		if (!immediate && TargetLocked)
		{
			NotifyLockedHitOnEnd();
		}
		base.EndEffect(immediate);
	}

	private void CreateHeadless2DVisual()
	{
		_headless2DMesh ??= new QuadMesh { Size = new Vector2(0.24f, 0.24f) };
		_headless2DMat ??= new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
			AlbedoColor = new Color(0.95f, 0.85f, 1.0f, 1.0f)
		};

		var meshInst = new MeshInstance3D
		{
			Mesh = _headless2DMesh,
			MaterialOverride = _headless2DMat,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(meshInst);
	}

	private void CreateDefaultVisual()
	{
		_sharedDefaultSphere ??= new SphereMesh { Radius = 0.17f, Height = 0.34f, RadialSegments = 14, Rings = 8 };
		var orbInst = new MeshInstance3D
		{
			Name = "ContrastOrb",
			Mesh = _sharedDefaultSphere,
			MaterialOverride = CombatProjectile.CreateContrastOrbMaterial(VisualColor),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		var trailInst = new MeshInstance3D
		{
			Name = "MotionTrail",
			Mesh = CombatProjectile.GetSharedTrailRibbonMesh(),
			MaterialOverride = CombatProjectile.CreateContrastTrailMaterial(VisualColor),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(orbInst);
		AddChild(trailInst);
	}
}
