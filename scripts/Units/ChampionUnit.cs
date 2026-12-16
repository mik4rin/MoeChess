using System;
using System.Collections.Generic;
using Godot;

public partial class ChampionUnit : UnitBase
{
	[Export] public string IdleAnimName { get => StandAnimName; set => StandAnimName = value; }

	public virtual int AbilityId => UnitDefinition?.AbilityId ?? Ability?.Id ?? Stats?.ability ?? 0;
	public virtual UnitAbilityDefinition AbilityDefinition => UnitAbilities.GetDefinition(AbilityId);
	public virtual UnitDefinition UnitDefinition => UnitRegistry.Get(UnitName) as UnitDefinition;

	private readonly List<UnitTrigger> _triggers = new();
	private bool _triggersWired = false;
	private int _damageTakenRecursionDepth = 0;
	private int _damageDealtRecursionDepth = 0;
	private bool _isHandlingCastFinished = false;

	public ChampionUnit()
	{
		WireTriggerEvents();
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		WireTriggerEvents();
	}

	public override void _ExitTree()
	{
		CombatEvents.UnsubscribeUnit(this);
		_triggersWired = false;
		StopRegisteredCombatTimers();
		base._ExitTree();
	}

	protected override void InitializeUnit()
	{
		if (string.IsNullOrEmpty(UnitName))
		{
			string typeName = GetType().Name;
			UnitName = typeName.EndsWith("Unit") ? typeName[..^4] : typeName;
		}
		ApplyDatabaseStats(Stats.star_lv);
		PlayStand();
		WireTriggerEvents();
	}

	// Register a unit trigger (Event + Condition + Action).

	public UnitTrigger RegisterTrigger(UnitEvent ev, Predicate<TriggerContext> condition = null, Action<TriggerContext> action = null)
	{
		var trigger = new UnitTrigger(ev);
		if (condition != null) trigger.If(condition);
		if (action != null) trigger.Then(action);
		_triggers.Add(trigger);
		return trigger;
	}

	public void ExecuteTriggers(UnitEvent ev, TriggerContext ctx)
	{
		for (int i = 0; i < _triggers.Count; i++)
		{
			if (_triggers[i].Event == ev)
				_triggers[i].EvaluateAndExecute(ctx);
		}
	}

	private void WireTriggerEvents()
	{
		if (_triggersWired) return;
		_triggersWired = true;
		CombatEvents.SubscribeUnitCastStart(this, (ability, target, affected) =>
		{
			var ctx = new TriggerContext(this, target, this) { Ability = ability, AffectedUnits = affected };
			OnAbilityCast(ctx);
			ExecuteTriggers(UnitEvent.AbilityCast, ctx);
		});

		CombatEvents.SubscribeUnitCastFinished(this, (ability, target, affected) =>
		{
			if (_isHandlingCastFinished) return;
			_isHandlingCastFinished = true;
			try
			{
				var ctx = new TriggerContext(this, target, this) { Ability = ability, AffectedUnits = affected };
				OnAbilityCastFinished(ctx);
				ExecuteTriggers(UnitEvent.AbilityCastFinished, ctx);
			}
			finally
			{
				_isHandlingCastFinished = false;
			}
		});

		CombatEvents.SubscribeUnitDamageDealt(this, (target, type, amount, isCrit, sourceKind) =>
		{
			if (_damageDealtRecursionDepth >= 3) return;
			_damageDealtRecursionDepth++;
			try
			{
				var ctx = new TriggerContext(this, target, this)
				{
					DamageType = type,
					DamageSource = sourceKind,
					Damage = amount,
					IsCrit = isCrit
				};
				OnDamageDealt(ctx, type);
				ExecuteTriggers(UnitEvent.DamageDealt, ctx);
			}
			finally
			{
				_damageDealtRecursionDepth--;
			}
		});

		CombatEvents.SubscribeUnitDamageTaken(this, (source, type, amount, isCrit, sourceKind) =>
		{
			if (_damageTakenRecursionDepth >= 3) return;
			_damageTakenRecursionDepth++;
			try
			{
				var ctx = new TriggerContext(this, this, source)
				{
					DamageType = type,
					DamageSource = sourceKind,
					Damage = amount,
					IsCrit = isCrit
				};
				OnDamageTaken(ctx, type);
				ExecuteTriggers(UnitEvent.DamageTaken, ctx);
			}
			finally
			{
				_damageTakenRecursionDepth--;
			}
		});

		CombatEvents.SubscribeUnitDeath(this, () =>
		{
			var ctx = new TriggerContext(this);
			OnDeath(ctx);
			ExecuteTriggers(UnitEvent.Death, ctx);
		});

		CombatEvents.SubscribeUnitCombatStart(this, () =>
		{
			var ctx = new TriggerContext(this);
			OnCombatStart(ctx);
			ExecuteTriggers(UnitEvent.CombatStart, ctx);
		});

		CombatEvents.SubscribeUnitCombatEnd(this, () =>
		{
			var ctx = new TriggerContext(this);
			OnCombatEnd(ctx);
			ExecuteTriggers(UnitEvent.CombatEnd, ctx);
		});
	}

	// Applies to all units when taking damage
	public override void OnDamageTaken(TriggerContext ctx)
	{
		base.OnDamageTaken(ctx);

		// Apply once per attack only
		if (!ctx.IsAttack) return;

		if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			MoeChess.Combat.Determinism.CombatTickScheduler.ScheduleDelayTicks(
				1,
				ApplyDamageTakenManaGain,
				owner: this,
				requireOwnerAlive: true);
			return;
		}

		AddDelayedAction(0.03f, ApplyDamageTakenManaGain);
	}

	private void ApplyDamageTakenManaGain()
	{
		if (Stats == null || Stats.IsDead) return;
		// Role-based mana gain on damage taken
		Stats.mana_current += RoleStatTable.ManaGainOnDamageTaken(Stats.unit_role);
	}

	// Reset temporary buffs for all units upon combat end 
	public override void OnCombatEnd(TriggerContext ctx)
	{
		base.OnCombatEnd(ctx);
		StopRegisteredCombatTimers();
		ClearTempBuffs(true);
	}

    // Synergy Effects
    public override void OnCombatStart(TriggerContext ctx)
    {
        base.OnCombatStart(ctx);
        if (CurrentState == UnitState.OnField && !IsDead)
        {
            StartRegisteredCombatTimers();
        }
	}

	public override void OnUnitDied()
	{
		StopRegisteredCombatTimers();
		base.OnUnitDied();
	}

	private readonly List<Timer> _combatTimers = new();
	private readonly List<(float Interval, Action Callback)> _combatTimerDefs = new();
	private readonly List<int> _combatTimerHandles = new();

	private void StartRegisteredCombatTimers()
	{
		StopRegisteredCombatTimers();
		if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			for (int i = 0; i < _combatTimerDefs.Count; i++)
			{
				var def = _combatTimerDefs[i];
				int handle = MoeChess.Combat.Determinism.CombatTickScheduler.SchedulePeriodic(
					def.Interval,
					def.Callback,
					owner: this,
					requireOwnerAlive: true);
				if (handle > 0) _combatTimerHandles.Add(handle);
			}
			return;
		}

		for (int i = 0; i < _combatTimerDefs.Count; i++)
		{
			var def = _combatTimerDefs[i];
			var timer = new Timer
			{
				WaitTime = def.Interval,
				OneShot = false,
				Autostart = false
			};
			timer.Timeout += () =>
			{
				if (CurrentState == UnitState.OnField && Stats != null && !Stats.IsDead &&
					(CombatSimulationController.Instance?.IsCombatPhase ?? true))
				{
					def.Callback?.Invoke();
				}
			};
			AddChild(timer);
			_combatTimers.Add(timer);
			timer.Start();
		}
	}

	private void StopRegisteredCombatTimers()
	{
		for (int i = 0; i < _combatTimerHandles.Count; i++)
		{
			MoeChess.Combat.Determinism.CombatTickScheduler.Cancel(_combatTimerHandles[i]);
		}
		_combatTimerHandles.Clear();

		for (int i = _combatTimers.Count - 1; i >= 0; i--)
		{
			var timer = _combatTimers[i];
			if (GodotObject.IsInstanceValid(timer))
			{
				timer.Stop();
				timer.QueueFree();
			}
		}
		_combatTimers.Clear();
	}

	// Registers a deterministic recurring combat timer cleaned up on end.
	public Timer RegisterCombatTimer(float intervalSeconds, Action callback)
	{
		if (intervalSeconds <= 0f || callback == null) return null;
		_combatTimerDefs.Add((intervalSeconds, callback));
		if (CurrentState == UnitState.OnField && Stats != null && !Stats.IsDead &&
			MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			int handle = MoeChess.Combat.Determinism.CombatTickScheduler.SchedulePeriodic(
				intervalSeconds,
				callback,
				owner: this,
				requireOwnerAlive: true);
			if (handle > 0) _combatTimerHandles.Add(handle);
		}
		return null;
	}

	// Fires a beam VFX at target with optional delay and hit callback.
	public void FireBeamStrike(
		UnitBase target,
		string vfx,
		float delay = 0f,
		Action<UnitBase> onHit = null,
		string sourceAttachment = "chest",
		string targetAttachment = "chest",
		float projectileSpeed = 200f,
		float duration = 0.5f,
		Action<Node3D> configureScene = null)
	{

		void Fire()
		{
			if (!GodotObject.IsInstanceValid(this) || IsDead) return;
			var resolvedTarget = target;
			if (resolvedTarget == null || !GodotObject.IsInstanceValid(resolvedTarget) || resolvedTarget.IsDead
				|| resolvedTarget.CurrentState != UnitState.OnField || resolvedTarget.BoardId != BoardId)
			{
				var targets = FindTargets(1, enemiesOnly: true);
				resolvedTarget = targets.Count > 0 ? targets[0] : null;
				if (resolvedTarget == null)
				{
					var nearest = CombatAI?.FindNearestEnemy();
					if (nearest != null && GodotObject.IsInstanceValid(nearest) && !nearest.IsDead
						&& nearest.CurrentState == UnitState.OnField && nearest.BoardId == BoardId)
						resolvedTarget = nearest;
				}
			}
			if (resolvedTarget == null) return;

			var beam = VFX.FireBeam(this, resolvedTarget, vfx, duration, new VfxOptions
			{
				SourceAttachment = sourceAttachment,
				TargetAttachment = targetAttachment,
				ProjectileSpeed = projectileSpeed,
				ConfigureScene = configureScene
			});

			if (beam != null && onHit != null)
			{
				beam.HitUnit += (hitUnit, _) => onHit(hitUnit);
			}
			else if (beam == null && onHit != null && GodotObject.IsInstanceValid(resolvedTarget) && !resolvedTarget.IsDead)
			{
				onHit(resolvedTarget);
			}
		}

		if (delay > 0.001f)
		{
			AddDelayedAction(delay, Fire);
			return;
		}

		Fire();
	}

	// Deals ability damage safely with self as source.
	public void DealAbilityDamage(UnitBase target, float rawDamage, DamageType damageType = DamageType.Magical, bool? isCrit = null)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.IsDead) return;
		var unitSource = GodotObject.IsInstanceValid(this) && !IsDead ? this : null;
		target.TakeDamage(rawDamage, damageType, unitSource: unitSource, isCrit: isCrit, damageSource: DamageSource.Ability);
	}
}
