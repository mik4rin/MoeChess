using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class AbilityInstance : Node
{
	public UnitBase Caster { get; private set; }
	public UnitBase SourceUnit => Caster;
	public AbilityData Ability { get; private set; }
	public UnitBase PrimaryTarget { get; private set; }
	public UnitBase TargetUnit => PrimaryTarget;
	public Vector3? TargetPoint { get; set; }
	public List<UnitBase> AffectedUnits { get; private set; } = new();

	public event Action CastFinished;
	public event Action<UnitBase, UnitBase> TargetRetargeted;

	public BeamEffect3D ActiveBeam { get; set; }
	public SpecialEffect ActiveSfx { get; set; }
	public List<SpecialEffect> ActiveEffects { get; } = new();

	private float _elapsed = 0f;
	private float _castDuration = CombatTuning.DefaultCastDuration;
	private float _impactDelay = 0.3f;
	private string _impactTrigger = "delay";
	private float _tickTimer = 0f;

	public void RegisterActiveEffect(SpecialEffect effect)
	{
		if (effect == null || !GodotObject.IsInstanceValid(effect)) return;
		if (effect is BeamEffect3D beam)
		{
			ActiveBeam = beam;
		}
		ActiveSfx = effect;
		if (!ActiveEffects.Contains(effect))
		{
			ActiveEffects.Add(effect);
		}
	}

	public void RetargetActiveEffects(Node3D newTarget)
	{
		if (newTarget == null || !GodotObject.IsInstanceValid(newTarget)) return;

		if (ActiveBeam != null && GodotObject.IsInstanceValid(ActiveBeam) && !ActiveBeam.IsFinished)
		{
			ActiveBeam.Retarget(newTarget);
		}
		if (ActiveSfx != null && GodotObject.IsInstanceValid(ActiveSfx) && !ActiveSfx.IsFinished)
		{
			ActiveSfx.Retarget(newTarget);
		}
		for (int i = ActiveEffects.Count - 1; i >= 0; i--)
		{
			var fx = ActiveEffects[i];
			if (fx != null && GodotObject.IsInstanceValid(fx) && !fx.IsFinished)
			{
				fx.Retarget(newTarget);
			}
			else
			{
				ActiveEffects.RemoveAt(i);
			}
		}
	}

	private bool _impactDamageApplied = false;
	private bool _castFinishedFired = false;
	private bool _targetsResolved = false;
	private readonly HashSet<UnitBase> _damagedUnits = new();
	private readonly List<UnitBase> _rangeUnits = new();
	private readonly List<(UnitBase Unit, float Dist)> _rangeCandidates = new();

	public bool HasImpactApplied => _impactDamageApplied;
	public IReadOnlyCollection<UnitBase> DamagedUnits => _damagedUnits;

	public AbilityInstance() { }

	public AbilityInstance(UnitBase caster, AbilityData ability, UnitBase primaryTarget)
	{
		Caster = caster;
		Ability = ability;
		PrimaryTarget = primaryTarget;

		if (ability != null)
		{
			_castDuration = Mathf.Max(0.1f, ability.CastTime);
			_impactDelay = Mathf.Clamp(ability.ImpactDelay, 0.05f, _castDuration);
			_impactTrigger = NormalizeImpactTrigger(ability.ImpactTrigger);
		}
	}

	public AbilityInstance(UnitBase caster, AbilityData ability, Vector3 targetPoint)
	{
		Caster = caster;
		Ability = ability;
		TargetPoint = targetPoint;

		if (ability != null)
		{
			_castDuration = Mathf.Max(0.1f, ability.CastTime);
			_impactDelay = Mathf.Clamp(ability.ImpactDelay, 0.05f, _castDuration);
			_impactTrigger = NormalizeImpactTrigger(ability.ImpactTrigger);
		}
	}

	private static string NormalizeImpactTrigger(string trigger)
	{
		if (string.IsNullOrWhiteSpace(trigger)) return "delay";
		return trigger.Trim().ToLowerInvariant();
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			MoeChess.Combat.Determinism.CombatTickScheduler.RegisterAbility(this);
			SetProcess(false);
		}
	}

	public override void _ExitTree()
	{
		MoeChess.Combat.Determinism.CombatTickScheduler.UnregisterAbility(this);
		base._ExitTree();
	}

	public override void _Ready()
	{
		if (Caster == null || Ability == null)
		{
			QueueFree();
			return;
		}

		EnsureTargetsResolved();
		CombatEvents.EmitAbilityCast(Caster, Ability, PrimaryTarget, AffectedUnits);
		CheckImpactTrigger();
	}

	public override void _Process(double delta)
	{
		if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			MoeChess.Combat.Determinism.CombatTickScheduler.RegisterAbility(this);
			SetProcess(false);
			return;
		}
		StepDeterministicTick((float)delta);
	}

	internal void StepDeterministicTick(float dt)
	{
		if (Caster == null || !GodotObject.IsInstanceValid(Caster) || Caster.Stats.IsDead)
		{
			QueueFree();
			return;
		}

		_elapsed += dt;

		ValidateOrRetarget();
		CheckImpactTrigger();

		if (Ability != null && Ability.IsPeriodicOrChanneling && Ability.IsTargetedAbility && _impactDamageApplied)
		{
			ProcessPeriodicTicks(dt);
		}

		if (!_castFinishedFired && _elapsed >= _castDuration)
		{
			_castFinishedFired = true;
			CastFinished?.Invoke();
			CombatEvents.EmitAbilityCastFinished(Caster, Ability, PrimaryTarget, AffectedUnits);
		}

		if ((_castFinishedFired && _impactDamageApplied) || _elapsed >= _castDuration + 1.0f)
		{
			QueueFree();
		}
	}

	private float GetDistanceToUnit(UnitBase fromUnit, UnitBase targetUnit)
	{
		if (fromUnit == null || targetUnit == null) return float.MaxValue;
		Vector2I fromHex = fromUnit.CombatAI?.GetGridCoord() ?? new Vector2I(-1, -1);
		Vector2I toHex = targetUnit.CombatAI?.GetGridCoord() ?? new Vector2I(-1, -1);
		if (fromHex.X >= 0 && toHex.X >= 0)
		{
			return HexBattleGrid.HexDistance(fromHex, toHex);
		}
		Vector3 pFrom = fromUnit.IsInsideTree() ? fromUnit.GlobalPosition : fromUnit.Position;
		Vector3 pTo = targetUnit.IsInsideTree() ? targetUnit.GlobalPosition : targetUnit.Position;
		return pFrom.DistanceTo(pTo) / 2.85f;
	}

	public bool IsValidAbilityTarget(UnitBase target)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.IsQueuedForDeletion()) return false;
		if (target == Caster) return false;
		if (target.Stats == null || target.Stats.IsDead || !target.IsInteractable || !target.Stats.CanBeTargeted) return false;
		if (target.CurrentState != UnitState.OnField) return false;
		if (Caster != null)
		{
			bool isEnemy = (target.IsEnemyUnit != Caster.IsEnemyUnit)
				|| (target.OwningPlayerNumber != Caster.OwningPlayerNumber && target.OwningPlayerNumber > 0 && Caster.OwningPlayerNumber > 0);
			if (!isEnemy) return false;
		}
		return true;
	}

	private List<UnitBase> FindEnemiesInAbilityRange()
	{
		_rangeUnits.Clear();
		_rangeCandidates.Clear();
		if (Caster == null || !GodotObject.IsInstanceValid(Caster)) return _rangeUnits;
		var parent = Caster.GetParent();
		if (parent == null) return _rangeUnits;

		float aoeRange = Ability.Range > 0.05f ? Ability.Range : 3.0f;

		foreach (Node child in parent.GetChildren())
		{
			if (child is UnitBase unit && IsValidAbilityTarget(unit))
			{
				float dist = GetDistanceToUnit(Caster, unit);
				if (dist <= aoeRange)
				{
					_rangeCandidates.Add((unit, dist));
				}
			}
		}

		_rangeCandidates.Sort((a, b) =>
		{
			int c = a.Dist.CompareTo(b.Dist);
			if (c != 0) return c;
			c = a.Unit.NetworkInstanceId.CompareTo(b.Unit.NetworkInstanceId);
			if (c != 0) return c;
			c = a.Unit.HexCoord.X.CompareTo(b.Unit.HexCoord.X);
			if (c != 0) return c;
			c = a.Unit.HexCoord.Y.CompareTo(b.Unit.HexCoord.Y);
			if (c != 0) return c;
			return string.CompareOrdinal(a.Unit.UnitName, b.Unit.UnitName);
		});
		for (int i = 0; i < _rangeCandidates.Count; i++)
		{
			_rangeUnits.Add(_rangeCandidates[i].Unit);
		}
		return _rangeUnits;
	}

	public void ValidateOrRetarget()
	{
		if (Caster == null || !GodotObject.IsInstanceValid(Caster) || Caster.Stats.IsDead) return;

		string type = Ability.TargetType?.ToLowerInvariant() ?? "targeted_unit";
		if (type == "non_targeted" || GetEffectiveTargetLimit() <= 0) return;

		bool primaryDeadOrInvalid = !IsValidAbilityTarget(PrimaryTarget);
		bool isPeriodicChannel = Ability.IsPeriodicOrChanneling && Ability.IsTargetedAbility;

		// Single-hit abilities never retarget after applying damage
		if (Ability.DealsOncePerCast && (_impactDamageApplied || _damagedUnits.Count > 0))
		{
			return;
		}

		if (primaryDeadOrInvalid && (_damagedUnits.Count == 0 || isPeriodicChannel))
		{
			var enemiesInRange = FindEnemiesInAbilityRange();
			UnitBase nextTarget = null;
			foreach (var enemy in enemiesInRange)
			{
				if (isPeriodicChannel || !_damagedUnits.Contains(enemy))
				{
					nextTarget = enemy;
					break;
				}
			}
			if (nextTarget == null)
			{
				var aiTarget = Caster.CombatAI?.FindNearestEnemy();
				if (IsValidAbilityTarget(aiTarget))
				{
					nextTarget = aiTarget;
				}
			}

			if (nextTarget != null)
			{
				var oldTarget = PrimaryTarget;
				PrimaryTarget = nextTarget;
				if (Caster.CombatAI != null && (!GodotObject.IsInstanceValid(Caster.CombatAI.CurrentTarget) || Caster.CombatAI.CurrentTarget.Stats.IsDead || isPeriodicChannel))
				{
					Caster.CombatAI.CurrentTarget = nextTarget;
				}

				if (isPeriodicChannel)
				{
					RetargetActiveEffects(nextTarget);
				}

				TargetRetargeted?.Invoke(oldTarget, nextTarget);
			}
		}

		// Clean dead/invalid units from AffectedUnits
		bool anyAffectedRemoved = false;
		for (int i = AffectedUnits.Count - 1; i >= 0; i--)
		{
			var u = AffectedUnits[i];
			if (!IsValidAbilityTarget(u))
			{
				AffectedUnits.RemoveAt(i);
				anyAffectedRemoved = true;
			}
		}

		int targetLimit = Mathf.Max(1, GetEffectiveTargetLimit());
		if (targetLimit > 1 && (_damagedUnits.Count == 0 || isPeriodicChannel) && (primaryDeadOrInvalid || anyAffectedRemoved))
		{
			int currentCount = (IsValidAbilityTarget(PrimaryTarget) ? 1 : 0) + AffectedUnits.Count;
			if (currentCount < targetLimit)
			{
				var candidates = FindEnemiesInAbilityRange();
				foreach (var enemy in candidates)
				{
					if (enemy.GetInstanceId() != PrimaryTarget?.GetInstanceId() && !AffectedUnits.Any(u => u.GetInstanceId() == enemy.GetInstanceId()) && (isPeriodicChannel || !_damagedUnits.Any(u => u.GetInstanceId() == enemy.GetInstanceId())))
					{
						AffectedUnits.Add(enemy);
						currentCount++;
						if (currentCount >= targetLimit)
							break;
					}
				}
			}
		}
	}

	public void EnsureTargetsResolved()
	{
		if (_targetsResolved) return;
		_targetsResolved = true;

		string type = Ability.TargetType?.ToLowerInvariant() ?? "targeted_unit";
		int targetLimit = GetEffectiveTargetLimit();

		if (type == "non_targeted" || targetLimit <= 0)
		{
			PrimaryTarget = null;
			AffectedUnits.Clear();
			return;
		}

		var enemiesInRange = FindEnemiesInAbilityRange();

		bool primaryValid = IsValidAbilityTarget(PrimaryTarget);

		if (!primaryValid)
		{
			if (enemiesInRange.Count > 0)
			{
				PrimaryTarget = enemiesInRange[0];
			}
			else
			{
				var aiTarget = Caster.CombatAI?.FindNearestEnemy();
				PrimaryTarget = IsValidAbilityTarget(aiTarget) ? aiTarget : null;
			}
		}

		AffectedUnits.Clear();
		if (targetLimit > 1)
		{
			foreach (var enemy in enemiesInRange)
			{
				if (enemy.GetInstanceId() != PrimaryTarget?.GetInstanceId() && !AffectedUnits.Any(u => u.GetInstanceId() == enemy.GetInstanceId()))
				{
					AffectedUnits.Add(enemy);
					if (AffectedUnits.Count + (IsValidAbilityTarget(PrimaryTarget) ? 1 : 0) >= targetLimit)
						break;
				}
			}
		}
	}

	private void CheckImpactTrigger()
	{
		if (_impactDamageApplied) return;

		switch (_impactTrigger)
		{
			case "start" or "cast_start" or "instant":
				ApplyCombatImpact();
				break;

			case "finish" or "cast_finish" or "end":
				if (_elapsed >= _castDuration)
				{
					ApplyCombatImpact();
				}
				break;

			case "delay" or "impact_delay" or "time":
			default:
				if (_elapsed >= _impactDelay)
				{
					ApplyCombatImpact();
				}
				break;
		}
	}

	public void ApplyDamageToTarget(UnitBase target)
	{
		if (!IsValidAbilityTarget(target)) return;
		if (_damagedUnits.Contains(target)) return;

		int targetLimit = Mathf.Max(1, GetEffectiveTargetLimit());
		if (_damagedUnits.Count >= targetLimit) return;

		if (!Ability.IsDamagingAbility || Ability.DamageType == DamageType.None) return;

		var def = UnitAbilities.GetDefinition(Ability.Id);
		float rawDamage = def != null ? def.CalculateDamage(Caster) : Ability.BaseDamage;
		if (rawDamage <= 0.001f) return;

		target.TakeDamage(rawDamage, Ability.DamageType, unitSource: Caster, damageSource: DamageSource.Ability);
		target.HealthBar3D?.UpdateBars();
		_damagedUnits.Add(target);
	}

	private void ApplyCombatImpact()
	{
		if (_impactDamageApplied) return;

		EnsureTargetsResolved();
		ValidateOrRetarget();

		_impactDamageApplied = true;

		// Execute custom unit ability behavior (e.g. self-buffs, shields, heals)
		UnitAbilities.Execute(Ability.Id, this, Caster, PrimaryTarget, AffectedUnits);

		if (!Ability.IsPeriodicOrChanneling && Ability.IsDamagingAbility && Ability.DamageType != DamageType.None)
		{
			var targets = GetTargets();
			foreach (var target in targets)
			{
				ApplyDamageToTarget(target);
			}
		}
	}

	private void ProcessPeriodicTicks(float dt)
	{
		if (_elapsed > _castDuration) return;

		float interval = Ability.TickInterval > 0.001f
			? Ability.TickInterval
			: (Ability.TicksPerSecond > 0 ? 1f / Ability.TicksPerSecond : 0.25f);

		_tickTimer += dt;
		while (_tickTimer >= interval && _elapsed <= _castDuration)
		{
			_tickTimer -= interval;

			if (!IsValidAbilityTarget(PrimaryTarget))
			{
				ValidateOrRetarget();
			}

			if (!IsValidAbilityTarget(PrimaryTarget))
			{
				break;
			}

			ApplyPeriodicTick(interval);
		}
	}

	private void ApplyPeriodicTick(float interval)
	{
		if (PrimaryTarget == null || !IsValidAbilityTarget(PrimaryTarget)) return;

		var def = UnitAbilities.GetDefinition(Ability.Id);
		float tickDamage = 0f;

		if (Ability.DamagePerSecond > 0f)
		{
			tickDamage = Ability.DamagePerSecond * interval;
		}
		else if (def != null && def.DamagePerSecond > 0f)
		{
			tickDamage = def.DamagePerSecond * interval;
		}
		else
		{
			float totalDamage = def != null ? def.CalculateDamage(Caster) : Ability.BaseDamage;
			float durationBasis = _castDuration > 0.05f ? _castDuration : 1.0f;
			tickDamage = totalDamage * (interval / durationBasis);
		}

		if (tickDamage > 0f && Ability.IsDamagingAbility && Ability.DamageType != DamageType.None)
		{
			bool canCrit = Caster != null && Caster.CanAbilityCrit;
			ulong critStream = (ulong)(Caster != null && Caster.NetworkInstanceId > 0 ? Caster.NetworkInstanceId : (int)((Caster?.GetInstanceId() ?? 0) & 0x7FFFFFFF));
			bool isCrit = canCrit && (MoeChess.Combat.Determinism.CombatRng.Randf(critStream, 5, (ulong)CombatSimulationController.CurrentTick) < (Caster?.Stats?.crit_ch ?? 0f));
			if (isCrit)
			{
				float critMult = Caster?.Stats?.crit_dmg ?? 1.5f;
				tickDamage *= critMult;
			}

			PrimaryTarget.TakeDamage(tickDamage, Ability.DamageType, unitSource: Caster, isCrit: isCrit, damageSource: DamageSource.Dot);
			PrimaryTarget.HealthBar3D?.UpdateBars();
		}

		def?.OnTick?.Invoke(this, Caster, PrimaryTarget);
	}

	public List<UnitBase> GetTargets()
	{
		var list = new List<UnitBase>();
		int limit = GetEffectiveTargetLimit();
		if (limit <= 0) return list;

		if (IsValidAbilityTarget(PrimaryTarget))
		{
			list.Add(PrimaryTarget);
		}
		foreach (var u in AffectedUnits)
		{
			if (list.Count >= limit) break;
			if (IsValidAbilityTarget(u) && !list.Contains(u))
			{
				list.Add(u);
			}
		}
		return list;
	}

	private int GetEffectiveTargetLimit()
	{
		var def = UnitAbilities.GetDefinition(Ability.Id);
		int star = Caster?.Stats?.star_lv ?? 1;
		int baseLimit = def != null ? def.GetTargetLimit(star) : Ability.TargetLimit;
		int bonus = Caster?.Stats?.bonus_target_limit ?? 0;
		return baseLimit + bonus;
	}
}
