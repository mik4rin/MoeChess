using System;
using System.Collections.Generic;
using Godot;

public partial class UnitCombatAI
{
	// Counts idle slow ticks and registers unreachable-target retries.
	private void UpdateIdleRetryTracking(float dt)
	{
		_slowRetargetTimer -= dt;
		if (_slowRetargetTimer > 0f) return;
		_slowRetargetTimer = GetJitteredSlowTickInterval();

		// Reset idle streak whenever the unit acts or moves
		if (_didActionSinceSlowTick || _isMovingStep)
		{
			_didActionSinceSlowTick = false;
			_idleSlowTicks = 0;
			return;
		}

		_idleSlowTicks++;
		// Fully blocked units register a retry every idle tick
		int ticksPerRetry = _cachedPath.Count == 0 && CurrentTarget != null && !IsEnemyInAttackRange(CurrentTarget)
			? 1
			: CombatTuning.IdleTicksPerRetry;
		if (_idleSlowTicks >= ticksPerRetry)
		{
			_idleSlowTicks = 0;
			_unreachableTargetChecks++;
		}
	}

	private void ProcessScouting(float dt)
	{
		if (Unit?.Stats != null && Unit.Stats.ms <= 0.001f)
		{
			if (Unit.Stats.atk_dmg <= 0)
			{
				AIState = CombatAIState.Idle;
				return;
			}
			if (IsTargetValid(CurrentTarget) && IsEnemyInAttackRange(CurrentTarget))
			{
				if (TryCastAbility()) return;
				AIState = CombatAIState.Attacking;
				SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
				StartAttack();
			}
			return;
		}

		CurrentGridCoord = GetGridCoord();
		UnitBase inRangeEnemy = null;
		bool inRangeChecked = false;

		UpdateIdleRetryTracking(dt);

		// Repath throttle while waiting or blocked
		if (_repathCooldown > 0f)
		{
			_repathCooldown -= dt;

			// Immediate attack reaction if target or any enemy enters attack range
			if (IsTargetValid(CurrentTarget) && CanUnitBeTargeted(CurrentTarget) && IsEnemyInAttackRange(CurrentTarget))
			{
				_repathCooldown = 0f;
				_blockedMoveTries = 0;
				ClearCachedPath();
				if (TryCastAbility()) return;
				AIState = CombatAIState.Attacking;
				SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
				StartAttack();
				return;
			}

			// Opportunistic in-range check: only if unit has NO valid target
			if (!IsTargetValid(CurrentTarget))
			{
				inRangeEnemy = FindEnemyInRange(Unit.Stats.range);
				inRangeChecked = true;
				if (inRangeEnemy != null)
				{
					CurrentTarget = inRangeEnemy;
					_repathCooldown = 0f;
					ClearCachedPath();
					if (TryCastAbility()) return;
					AIState = CombatAIState.Attacking;
					SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
					StartAttack();
					return;
				}
			}

			// Check if target has moved to a new position -> wake up immediately!
			if (IsTargetValid(CurrentTarget))
			{
				Vector2I liveTargetHex = GetLiveTargetHex(CurrentTarget);
				if (liveTargetHex.X >= 0 && _lastTargetHex.X >= 0 && liveTargetHex != _lastTargetHex)
				{
					_repathCooldown = 0f;
					inRangeChecked = false;
				}
			}

			if (_repathCooldown > 0f)
			{
				if (!_isMovingStep)
				{
					if (IsTargetValid(CurrentTarget))
					{
						SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
					}
					Unit.PlayStand();
				}
				return;
			}
			else
			{
				_repathCooldown = 0f;
			}
		}

		// 1. Target persistence & validation
		if (!IsTargetValid(CurrentTarget))
		{
			_unreachableTarget = null;
			CurrentTarget = FindTftTarget(CurrentGridCoord);
			_unreachableTargetChecks = 0;
			_idleSlowTicks = 0;
			_slowRetargetTimer = GetJitteredSlowTickInterval();
			ClearCachedPath();
			if (CurrentTarget == null)
			{
				HandleVictory();
				return;
			}
		}

		// 2. Units already in attack range do not move. Range check uses hex distance.
		if (IsEnemyInAttackRange(CurrentTarget))
		{
			_unreachableTarget = null;
			_unreachableTargetChecks = 0;
			ClearCachedPath();
			if (TryCastAbility()) return;
			AIState = CombatAIState.Attacking;
			SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
			StartAttack();
			return;
		}

		// Re-target once if a closer enemy is encountered while pathing
		if (CheckEncounterRetarget())
		{
			if (IsEnemyInAttackRange(CurrentTarget))
			{
				_unreachableTarget = null;
				_unreachableTargetChecks = 0;
				ClearCachedPath();
				if (TryCastAbility()) return;
				AIState = CombatAIState.Attacking;
				SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
				StartAttack();
				return;
			}
		}

		// 3. Opportunistic in-range check: only if unit has NO valid target
		if (!IsTargetValid(CurrentTarget))
		{
			if (!inRangeChecked)
			{
				inRangeEnemy = FindEnemyInRange(Unit.Stats.range);
			}
			if (inRangeEnemy != null)
			{
				CurrentTarget = inRangeEnemy;
				_unreachableTarget = null;
				_unreachableTargetChecks = 0;
				ClearCachedPath();
				if (TryCastAbility()) return;
				AIState = CombatAIState.Attacking;
				SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
				StartAttack();
				return;
			}
		}

		// Turn toward target while scouting
		if (!_isMovingStep && IsTargetValid(CurrentTarget))
		{
			SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
		}

		Vector2I goalHex = GetLiveTargetHex(CurrentTarget);
		if (goalHex.X < 0) goalHex = CurrentTarget.CombatAI != null ? CurrentTarget.CombatAI.GetGridCoord() : CurrentTarget.HexCoord;

		// Effective range (ability range if ready/queued, else attack)
		int effRange = GetEffectiveRange();

		// Guard: if already within effective range of goal hex, do NOT walk!
		if (HexBattleGrid.HexDistance(CurrentGridCoord, goalHex) <= effRange || (effRange == Unit.Stats.range && IsEnemyInAttackRange(CurrentTarget)))
		{
			if (CanCastAbility())
			{
				_unreachableTarget = null;
				_unreachableTargetChecks = 0;
				ClearCachedPath();
				_isCastQueued = false;
				StartCasting();
				return;
			}
			else if (IsEnemyInAttackRange(CurrentTarget))
			{
				_unreachableTarget = null;
				_unreachableTargetChecks = 0;
				ClearCachedPath();
				_isCastQueued = false;
				AIState = CombatAIState.Attacking;
				StartAttack();
				return;
			}
		}

		// 5. Recompute path only if blocked, target changed, or moved
		bool pathNeedsRecompute = _cachedPath.Count == 0 
			|| _pathIndex >= _cachedPath.Count 
			|| _lastPathTarget != CurrentTarget 
			|| _lastTargetHex != goalHex;

		if (!pathNeedsRecompute)
		{
			Vector2I nextH = _cachedPath[_pathIndex];
			if (HexBattleGrid.Instance != null && HexBattleGrid.Instance.IsHexBlockedOrReserved(Unit.BoardId, nextH, Unit))
			{
				pathNeedsRecompute = true;
			}
		}

		if (pathNeedsRecompute)
		{
			// Capture recompute reason before clearing cached path
			string pathReason = _cachedPath.Count == 0 || _pathIndex >= _cachedPath.Count ? "cache-miss"
				: _lastPathTarget != CurrentTarget ? "target-changed"
				: _lastTargetHex != goalHex ? "target-moved"
				: "next-blocked";
			ClearCachedPath();
			_lastPathTarget = CurrentTarget;
			_lastTargetHex = goalHex;
			HexBattleGrid.Instance?.FindPathToRangeInternal(CurrentGridCoord, goalHex, effRange, Unit, _cachedPath);
			// _cachedPath includes start at index 0, so next step is index 1
			_pathIndex = 1;
			CombatPathLogger.LogPath(Unit, CurrentGridCoord, goalHex, CurrentTarget, _cachedPath, effRange, pathReason);
		}

		// 5b. No path: retarget immediately for melee, else after 3 tries
		bool isMelee = Unit.Stats != null && !Unit.Stats.IsRanged;
		if (_cachedPath.Count == 0)
		{
			_blockedMoveTries++;
			if (_blockedMoveTries >= 3 || isMelee)
			{
				if (TriggerRetargetFallback(dt))
				{
					_blockedMoveTries = 0;
					Vector2I newGoal = GetLiveTargetHex(CurrentTarget);
					if (newGoal.X >= 0)
					{
						_lastPathTarget = CurrentTarget;
						_lastTargetHex = newGoal;
						HexBattleGrid.Instance?.FindPathToRangeInternal(CurrentGridCoord, newGoal, effRange, Unit, _cachedPath);
						_pathIndex = 1;
					}
				}
			}
		}

		// 6. Commit to next hex and RESERVE it:
		if (_cachedPath.Count > 1 && _pathIndex < _cachedPath.Count)
		{
			Vector2I nextHex = _cachedPath[_pathIndex];
			if (nextHex != CurrentGridCoord && HexBattleGrid.Instance != null)
			{
				if (HexBattleGrid.Instance.TryReserveHex(Unit.BoardId, nextHex, Unit))
				{
					_unreachableTargetChecks = 0;
					_blockedMoveTries = 0;
					_pathIndex++;
					StartMovingToHex(nextHex);
					return;
				}

				// If nextHex is occupied or reserved by a friendly ally:
				var occUnit = HexBattleGrid.Instance.GetUnitAt(nextHex, Unit.BoardId);
				bool isAllyAhead = occUnit != null && occUnit != Unit && !IsEnemyToUnit(occUnit);
				var reserver = HexBattleGrid.Instance.GetReserverAt(nextHex, Unit.BoardId);
				bool isReservedByAlly = reserver != null && reserver != Unit && !IsEnemyToUnit(reserver);
				if (isAllyAhead || isReservedByAlly)
				{
					_blockedMoveTries++;
					bool isAllyMoving = (occUnit != null && occUnit.CombatAI != null && occUnit.CombatAI._isMovingStep)
						|| (reserver != null && reserver.CombatAI != null && reserver.CombatAI._isMovingStep);

					if (!isAllyMoving || _blockedMoveTries >= 3)
					{
						// Retarget if blocked 3+ tries, melee, or target unreachable
						if (_blockedMoveTries >= 3 || isMelee || !IsTargetReachable(CurrentTarget) || _unreachableTargetChecks >= CombatTuning.UnreachableRetargetChecks)
						{
							if (TriggerRetargetFallback(dt))
							{
								_blockedMoveTries = 0;
								return;
							}
						}
						_repathCooldown = GetJitteredBlockedCooldown();
					}
					else
					{
						// Wait for blocking ally's remaining step duration
						float remainingStep = 0f;
						if (occUnit != null && occUnit.CombatAI != null && occUnit.CombatAI._isMovingStep)
						{
							remainingStep = Mathf.Max(remainingStep, occUnit.CombatAI._stepDuration * (1f - occUnit.CombatAI._stepProgress));
						}
						if (reserver != null && reserver.CombatAI != null && reserver.CombatAI._isMovingStep)
						{
							remainingStep = Mathf.Max(remainingStep, reserver.CombatAI._stepDuration * (1f - reserver.CombatAI._stepProgress));
						}
						_repathCooldown = Mathf.Max(remainingStep, CombatTuning.RepathCooldownAllyMoving);
					}

					// Pathing log: blocked by an ally ahead -> waiting
					CombatPathLogger.LogWait(Unit, CurrentGridCoord, CurrentTarget, isAllyMoving ? "ally-moving" : "ally-ahead", _repathCooldown);

					Unit.PlayStand();
					return;
				}
			}
		}

		// 7. If unit cannot advance or target is blocked:
		if (!_isMovingStep)
		{
			_blockedMoveTries++;
			// Fully blocked: retarget now if melee/empty path, else 3 tries
			int requiredChecks = (_cachedPath.Count == 0 || isMelee || !IsTargetReachable(CurrentTarget)) ? 1 : CombatTuning.UnreachableRetargetChecks;
			if (_blockedMoveTries >= 3 || _unreachableTargetChecks >= requiredChecks)
			{
				if (TriggerRetargetFallback(dt))
				{
					_blockedMoveTries = 0;
					return;
				}
			}

			_repathCooldown = GetJitteredBlockedCooldown();
			// Pathing log: cannot advance (no usable path / blocked endpoint) -> waiting
			CombatPathLogger.LogWait(Unit, CurrentGridCoord, CurrentTarget, "no-advance", _repathCooldown);
			AIState = CombatAIState.Scout;
			Unit.PlayStand();
		}
	}

	private bool TriggerRetargetFallback(float dt)
	{
		UnitBase oldTarget = CurrentTarget;
		_unreachableTarget = oldTarget;
		var altEnemy = FindReachableTftTarget(CurrentGridCoord, excludeUnit: oldTarget);
		if (altEnemy != null && altEnemy != oldTarget)
		{
			CurrentTarget = altEnemy;
			_unreachableTargetChecks = 0;
			_blockedMoveTries = 0;
			_idleSlowTicks = 0;
			_repathCooldown = 0.25f;
			ClearCachedPath();
			// Pathing log: old target unreachable -> switching to an alternative
			CombatPathLogger.LogStuck(Unit, CurrentGridCoord, oldTarget, altEnemy);
			return true;
		}

		_unreachableTarget = null;
		_unreachableTargetChecks = CombatTuning.UnreachableRetargetChecks;
		_blockedMoveTries = 0;
		_repathCooldown = GetJitteredBlockedCooldown();
		// Pathing log: old target unreachable and no alternative exists
		CombatPathLogger.LogStuck(Unit, CurrentGridCoord, oldTarget, null);
		return false;
	}

	public bool IsTargetReachable(UnitBase target, bool requireFreeFirstStep = false)
	{
		if (target == null || HexBattleGrid.Instance == null) return false;
		Vector2I goalHex = GetLiveTargetHex(target);
		if (goalHex.X < 0 && target.CombatAI != null)
		{
			goalHex = target.CombatAI.CurrentGridCoord.X >= 0 ? target.CombatAI.CurrentGridCoord : target.CombatAI.GetGridCoord();
		}
		if (goalHex.X < 0) return false;
		int effRange = GetEffectiveRange();
		if (!HexBattleGrid.Instance.FindPathToRangeInternal(CurrentGridCoord, goalHex, effRange, Unit, _scratchPath))
		{
			return false;
		}
		if (_scratchPath.Count == 0) return false;
		Vector2I endHex = _scratchPath[_scratchPath.Count - 1];
		if (HexBattleGrid.HexDistance(endHex, goalHex) > effRange) return false;

		if (requireFreeFirstStep && _scratchPath.Count > 1)
		{
			Vector2I firstStep = _scratchPath[1];
			if (HexBattleGrid.Instance.IsHexBlockedOrReserved(Unit.BoardId, firstStep, Unit))
			{
				return false;
			}
		}
		return true;
	}

	public void StartMovingToHex(Vector2I targetHex)
	{
		if (Unit?.Stats != null && Unit.Stats.ms <= 0.001f) return;

		// Cancel any lingering drag snap tween before moving
		Unit?.CancelSnapTween();

		_unreachableTargetChecks = 0;
		_idleSlowTicks = 0;
		_didActionSinceSlowTick = true;
		_isMovingStep = true;
		_stepStartCoord = CurrentGridCoord;
		_stepTargetCoord = targetHex;

		// Log hex step start
		CombatPathLogger.LogStep(Unit, _stepStartCoord, _stepTargetCoord, CurrentTarget, _pathIndex - 1, _cachedPath.Count - 1);

		Vector3 gridStartPos = HexBattleGrid.Instance != null && _stepStartCoord.X >= 0
			? HexBattleGrid.Instance.GridToWorld(_stepStartCoord, Unit != null ? Unit.BoardId : 1)
			: Vector3.Zero;

		_stepStartPos = (Unit != null && Unit.GlobalPosition != Vector3.Zero)
			? Unit.GlobalPosition
			: (gridStartPos != Vector3.Zero ? gridStartPos : Vector3.Zero);

		Vector3 targetWorld = HexBattleGrid.Instance != null && HexBattleGrid.Instance.IsInBounds(targetHex)
			? HexBattleGrid.Instance.GridToWorld(targetHex, Unit != null ? Unit.BoardId : 1)
			: Vector3.Zero;
		_stepTargetPos = targetWorld != Vector3.Zero ? targetWorld : (Unit != null ? Unit.GlobalPosition : Vector3.Zero);

		_stepProgress = 0f;

		float dist = (_stepTargetPos - _stepStartPos).Length();
		if (dist < 0.1f) dist = CombatTuning.HexWidth;

		float ms = Mathf.Max(CombatTuning.MinMoveSpeed, Unit?.Stats != null ? Unit.Stats.ms : 5.0f);
		_stepDuration = dist / ms;

		SmoothTurnTowards(_stepTargetPos, CombatTuning.SimulationTickInterval);
		Unit?.PlayWalk();
	}

	private void ProcessStepMovement(float dt)
	{
		_stepProgress += dt / _stepDuration;

		if (_stepProgress >= 1.0f)
		{
			_stepProgress = 1.0f;
			Unit.GlobalPosition = _stepTargetPos;
			Unit.RestingPosition = _stepTargetPos;

			// Commit to new cell: update occupancy and release reservation
			if (HexBattleGrid.Instance != null)
			{
				if (_stepStartCoord != _stepTargetCoord)
				{
					HexBattleGrid.Instance.SetUnitAt(_stepStartCoord, null, Unit.BoardId);
				}
				HexBattleGrid.Instance.SetUnitAt(_stepTargetCoord, Unit, Unit.BoardId);
				HexBattleGrid.Instance.ReleaseHexReservation(Unit.BoardId, _stepTargetCoord, Unit);
			}

			CurrentGridCoord = _stepTargetCoord;
			_isMovingStep = false;

			if (_cachedPath.Count > 1 && _pathIndex >= _cachedPath.Count)
			{
				CombatPathLogger.LogArrive(Unit, _stepTargetCoord, CurrentTarget);
			}

			// Check queued cast
			if (CanCastAbility())
			{
				_isCastQueued = false;
				Unit.PlayWalkStop();
				StartCasting();
				return;
			}
			else
			{
				_isCastQueued = false;
			}

			// Re-target once if a closer enemy is encountered while moving
			if (CheckEncounterRetarget())
			{
				if (IsEnemyInAttackRange(CurrentTarget))
				{
					ClearCachedPath();
					if (TryCastAbility()) return;
					AIState = CombatAIState.Attacking;
					SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
					StartAttack();
					return;
				}
			}

			// In attack range? Stop moving and attack immediately!
			if (IsTargetValid(CurrentTarget) && CanUnitBeTargeted(CurrentTarget) && IsEnemyInAttackRange(CurrentTarget))
			{
				ClearCachedPath();
				if (TryCastAbility()) return;
				AIState = CombatAIState.Attacking;
				SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
				StartAttack();
				return;
			}

			// 5. Refresh path if shorter route opened, target moved, or blocked
			if (IsTargetValid(CurrentTarget))
			{
				Vector2I liveTargetHex = GetLiveTargetHex(CurrentTarget);
				int effRange = GetEffectiveRange();
				int directDist = HexBattleGrid.HexDistance(CurrentGridCoord, liveTargetHex);
				int remainingSteps = _cachedPath.Count > _pathIndex ? _cachedPath.Count - _pathIndex : 0;
				bool nextBlocked = _cachedPath.Count > _pathIndex && HexBattleGrid.Instance != null && HexBattleGrid.Instance.IsHexBlockedOrReserved(Unit.BoardId, _cachedPath[_pathIndex], Unit);

				if (remainingSteps > Math.Max(1, directDist - effRange) || nextBlocked || (liveTargetHex.X >= 0 && liveTargetHex != _lastTargetHex))
				{
					ClearCachedPath();
					_lastPathTarget = CurrentTarget;
					_lastTargetHex = liveTargetHex;
					HexBattleGrid.Instance?.FindPathToRangeInternal(CurrentGridCoord, liveTargetHex, effRange, Unit, _cachedPath);
					_pathIndex = 1;
				}
			}

			// Continue scouting/moving
			ProcessScouting(dt);
		}
		else
		{
			// Update logical GlobalPosition on all boards for sync
			Unit.GlobalPosition = _stepStartPos.Lerp(_stepTargetPos, _stepProgress);
			if (Unit.CurrentPovTier == PovVisibilityTier.Culled)
			{
				Unit.ResetVisualRootOffset();
			}
		}
	}

	private Vector3 _prevSimPos;
	private Vector3 _currSimPos;
	private bool _hasSimPosHistory;
	private float _visualYaw;
	private bool _hasVisualYaw;
	private Vector3 _lastTargetWorldPos = Vector3.Zero;
	private bool _hasTargetWorldPos = false;
	private ulong _lastTargetInstanceId = 0;
	internal void ResetVisualInterpolation()
	{
		_hasSimPosHistory = false;
		_hasVisualYaw = false;
	}

	private void BeginSimInterpolationTick()
	{
		if (Unit == null || !Unit.IsInsideTree()) return;
		_prevSimPos = Unit.GlobalPosition;
		if (!_hasSimPosHistory)
		{
			_currSimPos = _prevSimPos;
			_hasSimPosHistory = true;
		}
		if (!_hasVisualYaw)
		{
			_visualYaw = Unit.Rotation.Y;
			_hasVisualYaw = true;
		}
	}

	private void EndSimInterpolationTick()
	{
		if (Unit == null || !Unit.IsInsideTree()) return;
		_currSimPos = Unit.GlobalPosition;
	}

	public bool IsTargetMoving(UnitBase target)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.IsQueuedForDeletion())
		{
			_hasTargetWorldPos = false;
			return false;
		}

		if (target.CombatAI != null && target.CombatAI.IsMovingStep)
		{
			return true;
		}

		ulong id = target.GetInstanceId();
		Vector3 currentPos = target.IsInsideTree() ? target.GlobalPosition : target.Position;

		if (_hasTargetWorldPos && _lastTargetInstanceId == id)
		{
			float distSq = (currentPos - _lastTargetWorldPos).LengthSquared();
			if (distSq > 0.0025f)
			{
				return true;
			}
		}

		return false;
	}

	internal void ProcessMovementFrame(float dt, float interpAlpha = 0f)
	{
		if (!IsCombatActive || Unit == null || Unit.Stats == null || Unit.Stats.IsDead) return;
		if (Unit.CurrentState != UnitState.OnField) return;
		if (AIState == CombatAIState.Idle || AIState == CombatAIState.Dead) return;

		int viewedBoardId = PovRenderOptimizer.ViewedBoardId;
		int unitBoard = Unit.BoardId > 0 ? Unit.BoardId : 1;
		if (unitBoard != viewedBoardId || Unit.CurrentPovTier == PovVisibilityTier.Culled) return;

		bool targetValid = IsTargetValid(CurrentTarget);

		// 1. Interpolate VisualRoot position between sim ticks
		if (Unit.VisualRoot != null && Unit.VisualRoot.IsInsideTree())
		{
			Vector3 interpWorldPos = _hasSimPosHistory
				? _prevSimPos.Lerp(_currSimPos, interpAlpha)
				: Unit.GlobalPosition;
			Unit.VisualRoot.GlobalPosition = interpWorldPos + (Unit.GlobalBasis * Unit.VisualRootRestPosition);

			// 2. Smoothly rotate VisualRoot yaw at render FPS
			Vector3 desiredLookPos = Vector3.Zero;
			if (_isMovingStep)
			{
				desiredLookPos = _stepTargetPos;
			}
			else if (CanTurnToTarget())
			{
				if (AIState == CombatAIState.Attacking && !_isAnimFinished)
				{
					desiredLookPos = (_currentActionTarget != null && GodotObject.IsInstanceValid(_currentActionTarget) && !_currentActionTarget.IsDead)
						? _currentActionTarget.GetVisualWorldPosition()
						: _attackTargetPos;
				}
				else if (AIState == CombatAIState.Casting && _castDurationTimer > 0f)
				{
					desiredLookPos = (_currentActionTarget != null && GodotObject.IsInstanceValid(_currentActionTarget) && !_currentActionTarget.IsDead)
						? _currentActionTarget.GetVisualWorldPosition()
						: _castTargetPos;
				}
				else if (targetValid)
				{
					desiredLookPos = CurrentTarget.GetVisualWorldPosition();
				}
			}

			if (!_hasVisualYaw)
			{
				_visualYaw = Unit.Rotation.Y;
				_hasVisualYaw = true;
			}

			float desiredYaw = Unit.Rotation.Y;
			if (desiredLookPos != Vector3.Zero)
			{
				Vector3 dir = desiredLookPos - interpWorldPos;
				dir.Y = 0f;
				if (dir.LengthSquared() > 0.02f)
				{
					desiredYaw = Mathf.Atan2(-dir.Z, dir.X);
				}
			}

			float turnRate = Unit.Stats != null && Unit.Stats.turn_speed > 0.1f ? Unit.Stats.turn_speed : 12.0f;
			_visualYaw = Mathf.RotateToward(_visualYaw, desiredYaw, turnRate * dt);
			float relYaw = Mathf.AngleDifference(Unit.Rotation.Y, _visualYaw);
			Unit.VisualRoot.Rotation = new Vector3(
				Unit.VisualRootRestRotation.X,
				Unit.VisualRootRestRotation.Y + relYaw,
				Unit.VisualRootRestRotation.Z);
		}

		if (targetValid)
		{
			_lastTargetWorldPos = CurrentTarget.GlobalPosition;
			_lastTargetInstanceId = CurrentTarget.GetInstanceId();
			_hasTargetWorldPos = true;
		}
		else
		{
			_hasTargetWorldPos = false;
		}
	}

	public bool CanTurnToTarget()
	{
		// Walking/travelling: turns ONLY along pathing direction
		if (_isMovingStep) return false;
		return true;
	}

	public void SmoothTurnTowards(Vector3 targetPos, float dt)
	{
		if (Unit == null) return;
		var dir = targetPos - Unit.GlobalPosition;
		dir.Y = 0;
		if (dir.LengthSquared() > 0.02f)
		{
			float targetAngle = Mathf.Atan2(-dir.Z, dir.X);
			float currentAngle = Unit.Rotation.Y;
			if (Mathf.Abs(Mathf.AngleDifference(currentAngle, targetAngle)) < 0.015f) return;
			float turnRate = Unit.Stats != null && Unit.Stats.turn_speed > 0.1f ? Unit.Stats.turn_speed : 12.0f;
			float newAngle = Mathf.RotateToward(currentAngle, targetAngle, turnRate * dt);
			Unit.Rotation = new Vector3(0, newAngle, 0);
		}
	}

	private void LookAtTarget(Vector3 targetPos)
	{
		SmoothTurnTowards(targetPos, 0.05f);
	}

	private UnitBase FindAlternateReachableEnemy()
	{
		var allUnits = GetCandidateUnits();
		int count = allUnits.Count;
		if (count == 0)
		{
			allUnits = UnitBase.AllUnits;
			count = allUnits.Count;
			if (count == 0) return null;
		}

		Vector2I myCoord = GetGridCoord();
		for (int i = 0; i < count; i++)
		{
			var u = allUnits[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
			if (u == Unit || u == CurrentTarget || !IsTargetValid(u)) continue;
			if (u.CombatAI == null) continue;

			Vector2I enemyCoord = GetLiveTargetHex(u);
			if (enemyCoord.X < 0) continue;

			// Quick O(1) step check to see if an unblocked step toward this enemy exists
			Vector2I step = HexBattleGrid.Instance != null
				? HexBattleGrid.Instance.GetNextStepToTargetRange(myCoord, enemyCoord, Unit.Stats.range, _cachedIsHexBlocked ??= IsHexBlocked)
				: myCoord;

			if (step != myCoord && HexBattleGrid.Instance?.GetUnitAt(step, Unit.BoardId) == null)
			{
				return u;
			}
		}
		return null;
	}

	private bool CheckEncounterRetarget()
	{
		if (_hasEncounterRetargetedAtStart || !IsCombatActive || !IsTargetValid(CurrentTarget))
			return false;

		UnitBase closer = _targetSelector.FindCloserEncounterTarget(CurrentGridCoord, CurrentTarget, GetEffectiveRange());
		if (closer != null && closer != CurrentTarget)
		{
			_hasEncounterRetargetedAtStart = true;
			CurrentTarget = closer;
			ClearCachedPath();
			_repathCooldown = 0f;
			_blockedMoveTries = 0;
			_unreachableTargetChecks = 0;
			return true;
		}
		return false;
	}
}
