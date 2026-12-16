using System;
using System.Collections.Generic;
using Godot;

public enum CombatAIState
{
	Idle,
	Scout,
	Attacking,
	Casting,
	Dead
}

// Hex combat AI: A* pathing, range upkeep, attack cycles, and casting.

[GlobalClass]
public partial class UnitCombatAI : Node
{
	public UnitBase Unit { get; private set; }
	public CombatAIState AIState { get; set; } = CombatAIState.Idle;
	public bool IsCombatActive { get; set; } = false;
	private bool _startedCombat;
	private bool _declaredVictory;

	public Vector2I CurrentGridCoord { get; set; } = new Vector2I(-1, -1);
	public UnitBase CurrentTarget { get; set; }

	// Attack timer (WC3 / LoL / Dota 2 model)
	private float _attackTimerElapsed = 0f; // Time elapsed since attack command started
	private float _attackTimerTotal = 0f;   // Full attack period (1/AS)
	private float _impactTime = 0f;         // Damage point / projectile launch point within animation
	private float _animDuration = 0f;       // Full duration of the attack animation at scaled speed
	private bool _isInWindup = false;       // True during frontswing/windup (0 to _impactTime)
	private bool _isInBackswing = false;    // True during backswing/recovery (_impactTime to _animDuration)
	private bool _isInCooldown = false;     // True during cooldown phase (post-animDuration)
	private bool _hasImpactTriggered = false;// Impact damage dealt or projectile launched
	private bool _isAnimFinished = false;   // Attack animation reached natural end
	public bool IsAnimFinished { get => _isAnimFinished; set => _isAnimFinished = value; }
	private bool _isAttackActive = false;   // Active attack cycle in progress
	private bool _isCastQueued = false;
	private Vector3 _attackTargetPos = Vector3.Zero;
	private Vector3 _castTargetPos = Vector3.Zero;
	private UnitBase _currentActionTarget = null;

	public bool IsInWindup => _isInWindup;
	public bool IsInBackswing => _isInBackswing;
	public bool IsInCooldown => _isInCooldown;
	public bool IsAttacking { get => _isInWindup || _isInBackswing; set => _isInWindup = value; }
	public bool IsCastQueued { get => _isCastQueued; set => _isCastQueued = value; }
	public float AttackAnimTimer
	{
		get => Mathf.Max(0f, _animDuration - _attackTimerElapsed);
		set
		{
			_attackTimerElapsed = 0f;
			_animDuration = value;
			_impactTime = value * 0.5f;
			_attackTimerTotal = value + 0.5f;
			_attackTargetPos = CurrentTarget != null ? CurrentTarget.GlobalPosition : Vector3.Zero;
			_isInWindup = true;
			_isInBackswing = false;
			_isInCooldown = false;
			_hasImpactTriggered = false;
			_isAnimFinished = false;
			_isAttackActive = true;
		}
	}

	// Cast timer
	private float _castDurationTimer = 0f;

	// Repath cooldown for blocked state
	private float _repathCooldown = 0f;
	public float RepathCooldown { get => _repathCooldown; set => _repathCooldown = value; }

	// Unreachable fallback: retarget after 3 retries (3 slow ticks each)
	private int _unreachableTargetChecks = 0;
	public int UnreachableTargetChecks => _unreachableTargetChecks;
	private UnitBase _unreachableTarget = null;
	public UnitBase UnreachableTarget => _unreachableTarget;
	// Consecutive blocked movement attempts toward the target
	private int _blockedMoveTries = 0;
	public int BlockedMoveTries => _blockedMoveTries;
	private bool _hasEncounterRetargetedAtStart = false;
	public bool HasEncounterRetargetedAtStart => _hasEncounterRetargetedAtStart;
	public AbilityInstance CurrentAbilityInstance { get; set; }
	// Idle retry tracking: consecutive slow ticks without a move/attack/cast action
	private int _idleSlowTicks = 0;
	private float _decisionTickTimer = 0f;
	private bool _didActionSinceSlowTick = false;
	private readonly List<Vector2I> _scratchPath = new();

	// Step movement
	private bool _isMovingStep = false;
	private Vector2I _stepStartCoord;
	private Vector2I _stepTargetCoord;
	private Vector3 _stepStartPos;
	private Vector3 _stepTargetPos;
	private float _stepProgress = 0f;
	private float _stepDuration = CombatTuning.StepDuration;
	public bool IsMovingStep { get => _isMovingStep; set => _isMovingStep = value; }
	public float StepDuration => _stepDuration;
	public Vector2I StepTargetCoord => _stepTargetCoord;
	public Vector3 StepStartPos => _stepStartPos;
	public Vector3 StepTargetPos => _stepTargetPos;
	public IReadOnlyList<Vector2I> CachedPath => _cachedPath;
	public int PathIndex => _pathIndex;

	// TFT Path Caching
	private readonly List<Vector2I> _cachedPath = new();
	private int _pathIndex = 0;
	private UnitBase _lastPathTarget = null;
	private Vector2I _lastTargetHex = new(-1, -1);

	// TFT Retry Tracking & Slow Tick
	private float _slowRetargetTimer = 0f;
	public const float SlowTickInterval = CombatTuning.SlowTickInterval;
	public static float GetJitteredSlowTickInterval() => CombatTuning.SlowTickInterval;
	public static float GetJitteredBlockedCooldown() => CombatTuning.RepathCooldownBlocked;

	public void ClearCachedPath()
	{
		_cachedPath.Clear();
		_pathIndex = 0;
		_lastPathTarget = null;
		_lastTargetHex = new Vector2I(-1, -1);
	}

	// O(1) Bounded Zero-Allocation Pathfinding & Target Helpers
	private Func<Vector2I, bool> _cachedIsHexBlocked;
	private bool IsHexBlocked(Vector2I hex)
	{
		var grid = HexBattleGrid.Instance;
		if (grid == null) return false;
		return grid.IsHexBlockedOrReserved(Unit != null ? Unit.BoardId : 1, hex, Unit);
	}

	internal IReadOnlyList<UnitBase> GetCandidateUnits()
	{
		int bid = Unit?.BoardId > 0 ? Unit.BoardId : 1;
		var bUnits = UnitBase.GetUnitsForBoard(bid);
		if (bUnits != null && bUnits.Count > 0) return bUnits;
		return UnitBase.AllUnits;
	}

	private readonly TargetSelector _targetSelector;
	public TargetSelector TargetSelector => _targetSelector;

	public UnitCombatAI()
	{
		_targetSelector = new TargetSelector(this);
	}

	public override void _Ready()
	{
		Unit = GetParent() as UnitBase;
		SetProcess(false);
		Unit?.SetPhysicsProcess(false);
	}

	public override void _ExitTree()
	{
		UnitCombatUpdateScheduler.Unregister(this);
	}

	public void StartCombat()
	{
		if (Unit == null || Unit.Stats.IsDead) return;
		if (Unit.CurrentState != UnitState.OnField) return;

		// Cancel placement tween; combat moves visuals via VisualRoot.
		Unit.CancelSnapTween();

		// Driven by UnitCombatUpdateScheduler and CombatSimulationController.
		SetProcess(false);
		Unit?.SetPhysicsProcess(false);

		// Re-resolve fresh grid position from physical location and HexCoord
		Vector2I resolvedCoord = new Vector2I(-1, -1);
		if (HexBattleGrid.Instance != null && Unit.IsInsideTree() && Unit.GlobalPosition != Vector3.Zero)
		{
			resolvedCoord = HexBattleGrid.Instance.WorldToGrid(Unit.GlobalPosition, Unit.BoardId);
		}
		if (resolvedCoord.X < 0 && Unit.HexCoord.X >= 0)
		{
			if (Unit.HexCoord.X >= 4)
			{
				resolvedCoord = Unit.HexCoord;
			}
			else
			{
				resolvedCoord = Unit.IsEnemyUnit
					? new Vector2I(3 - Unit.HexCoord.X, Unit.HexCoord.Y)
					: new Vector2I(Unit.HexCoord.X + 4, Unit.HexCoord.Y);
			}
		}

		if (resolvedCoord.X < 0 && CurrentGridCoord.X >= 0)
		{
			resolvedCoord = CurrentGridCoord;
		}

		CurrentGridCoord = resolvedCoord;

		if (CurrentGridCoord.X >= 0)
		{
			Unit.HexCoord = Unit.IsEnemyUnit
				? new Vector2I(3 - CurrentGridCoord.X, CurrentGridCoord.Y)
				: (CurrentGridCoord.X >= 4 ? new Vector2I(CurrentGridCoord.X - 4, CurrentGridCoord.Y) : CurrentGridCoord);

			if (Unit.IsInsideTree() && Unit.GlobalPosition == Vector3.Zero && HexBattleGrid.Instance != null)
			{
				Unit.GlobalPosition = HexBattleGrid.Instance.GridToWorld(CurrentGridCoord, Unit.BoardId);
			}
			Unit.RestingPosition = Unit.GlobalPosition;

			if (HexBattleGrid.Instance != null)
			{
				HexBattleGrid.Instance.SetUnitAt(CurrentGridCoord, Unit, Unit.BoardId);
			}
		}

		IsCombatActive = true;
		_startedCombat = true;
		_declaredVictory = false;
		AIState = CombatAIState.Scout;
		bool isStationaryNonAttacker = Unit.Stats != null && Unit.Stats.ms <= 0.001f && Unit.Stats.atk_dmg <= 0 && Unit.Stats.mana_max <= 0;
		bool simDriven = CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsSimulating;
		if (!isStationaryNonAttacker && !simDriven)
		{
			UnitCombatUpdateScheduler.Register(this);
		}
		ResetVisualInterpolation();
		CurrentTarget = null;
		ResetAttackTimer();
		_isMovingStep = false;
		_isCastQueued = false;
		ClearCachedPath();
		_slowRetargetTimer = CombatTuning.SlowTickInterval;
		_decisionTickTimer = (float)((Unit != null && Unit.NetworkInstanceId > 0 ? Unit.NetworkInstanceId : (int)(GetInstanceId() & 0x7FFFFFFF)) % 5) * 0.01f;
		_unreachableTargetChecks = 0;
		_unreachableTarget = null;
		_idleSlowTicks = 0;
		_hasEncounterRetargetedAtStart = false;
		_didActionSinceSlowTick = false;
		Unit.PlayStand();
		if (Unit.AnimPlayer != null)
		{
			Unit.AnimPlayer.SpeedScale = 1.0f;
		}

		CombatEvents.EmitCombatStart(Unit);
	}

	private bool HasAbilityInstanceChildren()
	{
		int count = GetChildCount();
		for (int i = 0; i < count; i++)
		{
			if (GetChild(i) is AbilityInstance) return true;
		}
		return false;
	}

	public void StopCombat(bool preserveVictory = false, bool finishRound = true)
	{
		if (!IsCombatActive && !_startedCombat && AIState == CombatAIState.Idle
			&& CurrentGridCoord.X < 0 && !_isMovingStep && CurrentTarget == null
			&& CurrentAbilityInstance == null && !HasAbilityInstanceChildren())
		{
			return;
		}

		// Log halt if combat ended while this unit was still active
		if (IsCombatActive && AIState != CombatAIState.Idle && AIState != CombatAIState.Dead)
		{
			CombatPathLogger.LogHalt(Unit, CurrentGridCoord, CurrentTarget, "combat-end");
		}
		SetProcess(false);
		Unit?.SetPhysicsProcess(false);
		IsCombatActive = false;
		UnitCombatUpdateScheduler.Unregister(this);
		AIState = CombatAIState.Idle;
		CurrentGridCoord = new Vector2I(-1, -1);
		CurrentTarget = null;
		_isMovingStep = false;
		ResetVisualInterpolation();
		Unit?.ResetVisualRootOffset();
		_repathCooldown = 0f;
		ResetAttackTimer();
		_isCastQueued = false;
		ClearCachedPath();
		_slowRetargetTimer = 0f;
		_decisionTickTimer = 0f;
		_unreachableTargetChecks = 0;
		_unreachableTarget = null;
		_idleSlowTicks = 0;
		_hasEncounterRetargetedAtStart = false;
		_didActionSinceSlowTick = false;
		HexBattleGrid.Instance?.ReleaseAllReservationsForUnit(Unit, Unit?.BoardId ?? 1);
		CurrentAbilityInstance = null;
		foreach (var child in GetChildren())
		{
			if (child is AbilityInstance inst) inst.QueueFree();
		}
		if (_startedCombat && finishRound)
		{
			_startedCombat = false;
			if (Unit != null)
			{
				if (Unit is not ChampionUnit) Unit.OnCombatEnd();
				CombatEvents.EmitCombatEnd(Unit);
			}
			if (Unit?.RemoveSpawnedUnitAfterCombat == true) Unit.RemoveSpawnedUnit();
		}
		
		if (Unit != null && !Unit.Stats.IsDead && !(preserveVictory && _declaredVictory))
		{
			Unit.PlayStand();
			if (Unit.AnimPlayer != null)
			{
				Unit.AnimPlayer.SpeedScale = 1.0f;
			}
		}
	}

	public void ResetAttackTimer()
	{
		_attackTimerElapsed = 0f;
		_attackTimerTotal = 0f;
		_impactTime = 0f;
		_animDuration = 0f;
		_attackTargetPos = Vector3.Zero;
		_castTargetPos = Vector3.Zero;
		_currentActionTarget = null;
		_isInWindup = false;
		_isInBackswing = false;
		_isInCooldown = false;
		_hasImpactTriggered = false;
		_isAnimFinished = false;
		_isAttackActive = false;
	}

private void UpdateVisualPresentation(float dt)
	{
		if (Unit == null || Unit.Stats == null || _isMovingStep) return;

		// Keep facing render-rate smooth instead of 20 Hz decision steps.
		if ((AIState == CombatAIState.Attacking || AIState == CombatAIState.Casting)
			&& IsTargetValid(CurrentTarget))
		{
			SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
		}
	}

	public override void _Process(double delta)
	{
		ProcessScheduledFrame((float)delta);
	}

	internal void ProcessScheduledFrame(float dt)
	{
		if (!IsCombatActive || Unit == null) return;
		if (Unit.CurrentState != UnitState.OnField) return;

		// Check death first so stationary dead units (e.g. dummies) handle death
		if (Unit.Stats != null && Unit.Stats.IsDead)
		{
			if (AIState != CombatAIState.Dead)
			{
				HandleDeath();
			}
			return;
		}

		if (Unit.Stats != null && Unit.Stats.ms <= 0.001f && Unit.Stats.atk_dmg <= 0) return;

		// CombatSimulationController drives deterministic ticks during combat.
		if (CombatSimulationController.Instance != null
			&& CombatSimulationController.Instance.IsSimulating
			&& CombatSimulationController.Instance.IsCombatPhase)
		{
			return;
		}

		_decisionTickTimer = Mathf.Min(_decisionTickTimer + dt, 0.2f);
		while (IsCombatActive && _decisionTickTimer >= CombatTuning.DecisionTickInterval)
		{
			RunCombatTick(CombatTuning.DecisionTickInterval);
			_decisionTickTimer -= CombatTuning.DecisionTickInterval;
		}
		ProcessMovementFrame(dt, Mathf.Clamp(_decisionTickTimer / CombatTuning.DecisionTickInterval, 0f, 1f));
	}

	public void RunCombatTick(float dt)
	{
		if (!IsCombatActive || Unit == null) return;
		if (Unit.CurrentState != UnitState.OnField) return;

		// 1. Check Death
		if (Unit.Stats != null && Unit.Stats.IsDead)
		{
			if (AIState != CombatAIState.Dead)
			{
				HandleDeath();
			}
			return;
		}

		// Stationary non-attacker units skip action ticks
		if (Unit.Stats != null && Unit.Stats.ms <= 0.001f && Unit.Stats.atk_dmg <= 0) return;

		// Snapshot previous logical position for glitch-free monitor-FPS interpolation
		BeginSimInterpolationTick();

		try
		{
			// 2. Step movement driven by the fixed global combat timer
			if (_isMovingStep)
			{
				ProcessStepMovement(dt);
				return;
			}

			// 3. Check Mana 100% -> Cast Ability (queued if action is currently active)
			if (CanCastAbility())
			{
				if ((_isAttackActive && !_isAnimFinished) || _isMovingStep)
				{
					_isCastQueued = true;
				}
				else if (AIState != CombatAIState.Casting)
				{
					_isCastQueued = false;
					StartCasting();
					return;
				}
			}
			else
			{
				_isCastQueued = false;
			}

			// 4. State Machine execution
			switch (AIState)
			{
				case CombatAIState.Idle:
				case CombatAIState.Dead:
					return;

				case CombatAIState.Casting:
					ProcessCasting(dt);
					break;

				case CombatAIState.Attacking:
					ProcessAttacking(dt);
					break;

				case CombatAIState.Scout:
				default:
					ProcessScouting(dt);
					break;
			}
		}
		finally
		{
			EndSimInterpolationTick();
		}
	}

	public void HandleDeath()
	{
		if (AIState == CombatAIState.Dead) return;

		CombatPathLogger.LogHalt(Unit, CurrentGridCoord, CurrentTarget, "death");
		AIState = CombatAIState.Dead;
		IsCombatActive = false;
		UnitCombatUpdateScheduler.Unregister(this);
		_isMovingStep = false;
		ResetVisualInterpolation();
		Unit?.ResetVisualRootOffset();
		_repathCooldown = 0f;
		_unreachableTargetChecks = 0;
		_unreachableTarget = null;
		_idleSlowTicks = 0;
		_didActionSinceSlowTick = false;
		CurrentTarget = null;
		ResetAttackTimer();
		_isCastQueued = false;
		ClearCachedPath();
		foreach (var child in GetChildren())
		{
			if (child is AbilityInstance inst) inst.QueueFree();
		}

		if (HexBattleGrid.Instance != null && Unit != null)
		{
			HexBattleGrid.Instance.ReleaseAllReservationsForUnit(Unit, Unit.BoardId);
			HexBattleGrid.Instance.RemoveUnit(Unit);
		}

		if (Unit != null)
		{
			Unit.PlayDeath(false);
			if (Unit.Collider != null) Unit.Collider.Disabled = true;
			CombatEvents.EmitUnitDeath(Unit);
			Unit.StartDeathSequence();
		}
	}

	public void DeclareVictory()
	{
		if (_startedCombat && Unit != null && !Unit.Stats.IsDead) HandleVictory();
	}

	private void HandleVictory()
	{
		if (_declaredVictory) return;
		_declaredVictory = true;
		CombatPathLogger.LogHalt(Unit, CurrentGridCoord, CurrentTarget, "victory");
		AIState = CombatAIState.Idle;
		IsCombatActive = false;
		UnitCombatUpdateScheduler.Unregister(this);
		_isMovingStep = false;
		ResetVisualInterpolation();
		Unit?.ResetVisualRootOffset();
		_repathCooldown = 0f;
		_unreachableTargetChecks = 0;
		_unreachableTarget = null;
		_idleSlowTicks = 0;
		_didActionSinceSlowTick = false;
		ResetAttackTimer();
		_isCastQueued = false;
		CurrentTarget = null;
		Unit.PlayWin();
	}
}
