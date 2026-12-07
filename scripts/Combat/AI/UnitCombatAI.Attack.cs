using System;
using System.Collections.Generic;
using Godot;

public partial class UnitCombatAI
{
	public void SpeedUpCurrentAttackForOvertime()
	{
		if (!_isAttackActive || !IsCombatActive) return;
		_attackTimerElapsed *= 0.5f;
		_attackTimerTotal *= 0.5f;
		_impactTime *= 0.5f;
		_animDuration *= 0.5f;
		if (!_isAnimFinished && Unit.AnimPlayer is { } animation)
			animation.SpeedScale *= 2f;
	}

	// Attack cycle: windup -> impact -> backswing -> cooldown -> next attack
	public void ProcessAttacking(float dt)
	{
		// 1. Attack animation running (windup or backswing)
		if (_isAttackActive && !_isAnimFinished)
		{
			_attackTimerElapsed += dt;

			// Face the active attack target until the current swing finishes.
			var activeTarget = (_currentActionTarget != null && GodotObject.IsInstanceValid(_currentActionTarget) && !_currentActionTarget.IsDead)
				? _currentActionTarget.GlobalPosition
				: _attackTargetPos;
			if (activeTarget != Vector3.Zero)
			{
				SmoothTurnTowards(activeTarget, dt);
			}

			// Impact: weapon strike or projectile launch
			if (!_hasImpactTriggered && _attackTimerElapsed >= _impactTime)
			{
				_hasImpactTriggered = true;
				_isInWindup = false;
				_isInBackswing = true;
				ExecuteAttackImpact((_currentActionTarget != null && GodotObject.IsInstanceValid(_currentActionTarget) && !_currentActionTarget.IsDead) ? _currentActionTarget : CurrentTarget);
				// Full mana after impact cancels backswing to cast immediately
				if (TryCastAbility()) return;
			}

			// Backswing complete
			if (_attackTimerElapsed >= _animDuration)
			{
				_isAnimFinished = true;
				_isInBackswing = false;
				_isInCooldown = true;
				_currentActionTarget = null;

				if (TryCastAbility()) return;
				if (HandleTargetLostOrOutOfRange(dt)) return;

				if (_attackTimerTotal > _attackTimerElapsed + 0.05f)
				{
					Unit.PlayStand();
				}
			}
			return;
		}

		// 2. Cooldown phase: animation done, waiting for attack timer
		if (_isAttackActive && _isAnimFinished)
		{
			_attackTimerElapsed += dt;

			if (TryCastAbility()) return;
			if (HandleTargetLostOrOutOfRange(dt)) return;

			SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);

			if (_attackTimerElapsed >= _attackTimerTotal)
			{
				ResetAttackTimer();
				TriggerNextAttackOrScout(dt);
			}
			return;
		}

		// 3. Idle / start new attack cycle
		if (TryCastAbility()) return;
		if (HandleTargetLostOrOutOfRange(dt)) return;

		SmoothTurnTowards(CurrentTarget.GlobalPosition, dt);
		StartAttack();
	}

	private bool TryCastAbility()
	{
		_isCastQueued = false;
		if (!CanCastAbility()) return false;
		StartCasting();
		return true;
	}

	private bool HandleTargetLostOrOutOfRange(float dt)
	{
		if (!IsTargetValid(CurrentTarget))
		{
			CurrentTarget = FindOptimalEnemy();
			if (CurrentTarget == null)
			{
				ResetAttackTimer();
				HandleVictory();
				return true;
			}
		}

		if (!IsEnemyInAttackRange(CurrentTarget))
		{
			ResetAttackTimer();
			AIState = CombatAIState.Scout;
			ProcessScouting(dt);
			return true;
		}

		return false;
	}

	private void TriggerNextAttackOrScout(float dt)
	{
		if (TryCastAbility()) return;

		if (IsTargetValid(CurrentTarget) && IsEnemyInAttackRange(CurrentTarget))
		{
			StartAttack();
		}
		else
		{
			AIState = CombatAIState.Scout;
			ProcessScouting(dt);
		}
	}



	// Starts an attack, setting timer and playing animation
	public void StartAttack()
	{
		if (Unit == null || Unit.Stats.IsDead) return;
		if (Unit.Stats != null && Unit.Stats.atk_dmg <= 0 && Unit.Stats.atk_spd <= 0.001f) return;
		_unreachableTargetChecks = 0;
		_unreachableTarget = null;
		_idleSlowTicks = 0;
		_didActionSinceSlowTick = true;
		_hasEncounterRetargetedAtStart = true;

		int variantIdx = -1;
		string animName = Unit.AttackAnimName;
		if (Unit.AttackAnimNames != null && Unit.AttackAnimNames.Count > 0)
		{
			ulong stream = (ulong)(Unit.NetworkInstanceId > 0 ? Unit.NetworkInstanceId : (int)(GetInstanceId() & 0x7FFFFFFF));
			variantIdx = MoeChess.Combat.Determinism.CombatRng.RandRange(stream, 1, (ulong)CombatSimulationController.CurrentTick, 0, Unit.AttackAnimNames.Count);
			animName = Unit.AttackAnimNames[variantIdx];
		}

		float animLength = Unit != null ? Unit.GetAnimationLength(animName) : 1.0f;
		var timing = AttackTiming.Compute(Unit.Stats, animLength);

		_animDuration = timing.AnimDuration;
		_impactTime = timing.ImpactTime;
		_attackTimerTotal = timing.Period;
		_attackTimerElapsed = 0f;
		_attackTargetPos = CurrentTarget != null ? CurrentTarget.GlobalPosition : (Unit.GlobalPosition + (-Unit.GlobalTransform.Basis.Z));
		_currentActionTarget = CurrentTarget;
		_isInWindup = true;
		_isInBackswing = false;
		_isInCooldown = false;
		_hasImpactTriggered = false;
		_isAnimFinished = false;
		_isAttackActive = true;

		Unit.PlayAttack(variantIdx, false, timing.AnimSpeed);
	}

	private void ExecuteAttackImpact(UnitBase target)
	{
		if (Unit == null || !IsTargetValid(target)) return;

		// Guard melee attack impact range
		if (!Unit.Stats.IsRanged)
		{
			Vector2I myCoord = GetGridCoord();
			Vector2I targetCoord = GetLiveTargetHex(target);
			if (myCoord.X >= 0 && targetCoord.X >= 0)
			{
				int maxRange = Unit.Stats.range + 1; // 1-hex tolerance for target stepping during windup
				if (HexBattleGrid.HexDistance(myCoord, targetCoord) > maxRange)
				{
					return;
				}
			}
		}

		ulong critStream = (ulong)(Unit.NetworkInstanceId > 0 ? Unit.NetworkInstanceId : (int)(GetInstanceId() & 0x7FFFFFFF));
		bool isCrit = MoeChess.Combat.Determinism.CombatRng.Randf(critStream, 2, (ulong)CombatSimulationController.CurrentTick) < Unit.Stats.crit_ch;
		float dmg = Unit.Stats.CalculateAttackDamage(isCrit);

		// Fire projectile for ranged attacks, otherwise apply melee hit.
		bool isRanged = Unit.Stats.IsRanged;
		if (isRanged)
		{
			float projSpeed = Unit.Stats.projectile_speed > 1.0f ? Unit.Stats.projectile_speed : CombatTuning.DefaultProjectileSpeed;
			CombatProjectile.Create(Unit, target, dmg, isCrit, DamageType.Physical, projSpeed);
		}
		else
		{
			float dealt = GameActions.ExecuteAttackDamage(Unit, target, isCrit);
			Vector3 sfxScale = (Unit.Stats.scale_sfx > 0.001f) ? Vector3.One * Unit.Stats.scale_sfx : Vector3.One;
			if (!string.IsNullOrEmpty(Unit.Stats.sfx_attack))
				SFX.SpawnSfx(new SfxOptions
				{
					Route = SfxRoute.Unit,
					Sfx = Unit.Stats.sfx_attack,
					Source = Unit,
					Target = target,
					Attachment = Unit.Stats.attach_source,
					TargetAttachment = Unit.Stats.attach_target,
					Duration = 0.4f,
					Parent = Unit.GetParent(),
					Scale = sfxScale
				});

			if (!string.IsNullOrEmpty(Unit.Stats.sfx_hit))
				SFX.SpawnSfx(new SfxOptions
				{
					Route = SfxRoute.Impact,
					Sfx = Unit.Stats.sfx_hit,
					Source = Unit,
					Target = target,
					TargetAttachment = Unit.Stats.attach_target,
					Duration = 0.4f,
					Parent = Unit.GetParent(),
					Scale = sfxScale
				});

			// Melee unit gains mana ONLY after damaging target
			if (dealt > 0f)
			{
				Unit.Stats.GainMana(Unit.Stats.mana_gain_per_atk);
				Unit.HealthBar3D?.UpdateBars();
			}
		}
	}

	private void ExecuteAttackLaunch(UnitBase target) => ExecuteAttackImpact(target);
	private void DealAttackDamage(UnitBase target) => ExecuteAttackImpact(target);
}

public partial class UnitCombatAI
{
	private void ProcessCasting(float dt)
	{
		// Reacquire target reference without turning mid-cast.
		if (!IsTargetValid(CurrentTarget))
		{
			var nextEnemy = FindNearestEnemy();
			if (nextEnemy != null)
			{
				CurrentTarget = nextEnemy;
			}
		}

		// Face the cast target until the current cast animation finishes.
		var activeTarget = (_currentActionTarget != null && GodotObject.IsInstanceValid(_currentActionTarget) && !_currentActionTarget.IsDead)
			? _currentActionTarget.GlobalPosition
			: _castTargetPos;
		if (activeTarget != Vector3.Zero)
		{
			SmoothTurnTowards(activeTarget, dt);
		}

		_castDurationTimer -= dt;
		if (_castDurationTimer <= 0f)
		{
			CurrentAbilityInstance = null;
			_isCastQueued = false;
			_currentActionTarget = null;
			AIState = CombatAIState.Scout;
			Unit.PlayStand();
			if (Unit.AnimPlayer != null)
			{
				Unit.AnimPlayer.SpeedScale = 1.0f;
			}
			if (IsTargetValid(CurrentTarget))
			{
				SmoothTurnTowards(CurrentTarget.GlobalPosition, CombatTuning.SimulationTickInterval);
			}
		}
	}

	public void StartCasting()
	{
		_isCastQueued = false;
		if (Unit == null || Unit.Stats == null || Unit.Stats.IsDead) return;
		if (Unit.Stats.mana_total > 0 && Unit.Stats.mana_current < Unit.Stats.mana_total) return;

		var ability = Unit.Ability ?? GameDatabase.GetAbility(Unit.Stats.ability);
		bool needsTarget = ability == null || (ability.TargetType != "non_targeted" && ability.TargetType != "targeted_point");

		if (needsTarget && !IsTargetValid(CurrentTarget))
		{
			CurrentTarget = FindNearestEnemy();
			if (CurrentTarget == null && !Unit.Stats.can_cast_without_target)
			{
				ResetAttackTimer();
				HandleVictory();
				return;
			}
		}

		AIState = CombatAIState.Casting;
		_unreachableTargetChecks = 0;
		_unreachableTarget = null;
		_idleSlowTicks = 0;
		_didActionSinceSlowTick = true;
		_hasEncounterRetargetedAtStart = true;
		Unit.Stats.mana_current = 0;
		Unit.HealthBar3D?.UpdateBars();
		ResetAttackTimer();

		_currentActionTarget = CurrentTarget;
		_castTargetPos = CurrentTarget != null ? CurrentTarget.GlobalPosition : (Unit.GlobalPosition + (-Unit.GlobalTransform.Basis.Z));

		if (IsTargetValid(CurrentTarget))
		{
			SmoothTurnTowards(CurrentTarget.GlobalPosition, CombatTuning.SimulationTickInterval);
		}

		_castDurationTimer = ability != null && ability.CastTime > 0.05f ? ability.CastTime : (Unit.Stats.cast_time > 0.1f ? Unit.Stats.cast_time : 0.8f);
		Unit.PlayCast();

		if (ability != null)
		{
			var castInstance = new AbilityInstance(Unit, ability, CurrentTarget);
			CurrentAbilityInstance = castInstance;
			castInstance.TreeExited += () =>
			{
				if (CurrentAbilityInstance == castInstance)
				{
					CurrentAbilityInstance = null;
				}
			};
			AddChild(castInstance);
		}
	}

	public bool CanCastAbility()
	{
		if (Unit == null || Unit.Stats == null || Unit.Stats.IsDead) return false;
		if (Unit.Stats.mana_total <= 0 || Unit.Stats.mana_current < Unit.Stats.mana_total) return false;

		var ability = Unit.Ability ?? GameDatabase.GetAbility(Unit.Stats.ability);
		bool isNonTargeted = Unit.Stats.can_cast_without_target
			|| (ability != null && (ability.TargetType == "non_targeted" || ability.TargetType == "self"));
		if (isNonTargeted) return true;

		if (!IsTargetValid(CurrentTarget))
		{
			CurrentTarget = FindOptimalEnemy() ?? FindNearestEnemy();
			if (!IsTargetValid(CurrentTarget)) return false;
		}

		// Ability range check
		if (ability != null && ability.Range > 0.05f)
		{
			Vector2I myCoord = GetGridCoord();
			Vector2I targetCoord = CurrentTarget.CombatAI != null ? GetLiveTargetHex(CurrentTarget) : new Vector2I(-1, -1);
			if (myCoord.X >= 0 && targetCoord.X >= 0)
			{
				int hexDist = HexBattleGrid.HexDistance(myCoord, targetCoord);
				int abiRange = Math.Max(1, (int)Math.Round(ability.Range));
				if (hexDist > abiRange) return false;
			}
		}

		return true;
	}
}

// Pure attack timing math
public readonly struct AttackTiming
{
	public readonly float EffectiveAttackSpeed;
	public readonly float Period;
	public readonly float AnimSpeed;
	public readonly float AnimDuration;
	public readonly float ImpactTime;
	public readonly float WindupTime;
	public readonly float Downtime;

	public AttackTiming(float effectiveAttackSpeed, float period, float animSpeed, float animDuration, float impactTime, float windupTime, float downtime)
	{
		EffectiveAttackSpeed = effectiveAttackSpeed;
		Period = period;
		AnimSpeed = animSpeed;
		AnimDuration = animDuration;
		ImpactTime = impactTime;
		WindupTime = windupTime;
		Downtime = downtime;
	}

	// Weapon strike or projectile launch delay
	public static float ComputeImpactTime(float animDuration, float animSpeed, float damagePoint, float damagePointRatio, float period = 0f)
	{
		float latestImpactTime = animDuration * 0.95f;
		float earliestImpactTime = MathF.Min(0.01f, latestImpactTime);
		if (damagePoint > 0.001f)
		{
			float speed = animSpeed > 0.01f ? animSpeed : 1.0f;
			return Math.Clamp(damagePoint / speed, earliestImpactTime, latestImpactTime);
		}
		float ratio = Math.Clamp(
			damagePointRatio > 0.001f ? damagePointRatio : CombatTuning.DefaultDamagePointRatio,
			CombatTuning.MinDamagePointRatio,
			CombatTuning.MaxDamagePointRatio
		);
		return Math.Clamp(animDuration * ratio, earliestImpactTime, latestImpactTime);
	}

	public static AttackTiming Compute(UnitStats stats, float animLength)
	{
		float baseAs = MathF.Max(CombatTuning.AttackSpeedFloor, stats.atk_spd);
		float effectiveAs = stats.GetEffectiveAttackSpeed();
		float period = stats.GetAttackPeriod();

		float safeAnimLength = animLength > 0.05f ? animLength : 1.0f;
		float speedScale = MathF.Max(0.1f, stats.attack_anim_speed_scale);
		float baseAnimDuration = safeAnimLength / speedScale;

		// Keep natural swing speed unless period < base duration, then speed up.
		float animSpeed;
		float animDuration;
		if (period < baseAnimDuration)
		{
			animDuration = period;
			animSpeed = safeAnimLength / animDuration;
		}
		else
		{
			animSpeed = speedScale;
			animDuration = baseAnimDuration;
		}

		float impactTime = ComputeImpactTime(animDuration, animSpeed, stats.damage_point, stats.damage_point_ratio, period);
		float latestImpactTime = animDuration * 0.95f;
		impactTime = Math.Clamp(impactTime, MathF.Min(0.02f, latestImpactTime), latestImpactTime);
		float downtime = MathF.Max(0f, period - animDuration);
		float windupTime = impactTime;

		return new AttackTiming(effectiveAs, period, animSpeed, animDuration, impactTime, windupTime, downtime);
	}
}
