using System;
using System.Collections.Generic;
using Godot;

// Trigger events for units.
public enum UnitEvent
{
	AbilityCast,          // EVENT_PLAYER_UNIT_SPELL_CAST
	AbilityCastFinished,  // EVENT_PLAYER_UNIT_SPELL_FINISH
	DamageDealt,          // EVENT_UNIT_DAMAGING
	DamageTaken,          // EVENT_UNIT_DAMAGED
	Death,                // EVENT_PLAYER_UNIT_DEATH
	CombatStart,          // EVENT_GAME_ROUND_START
	CombatEnd,            // EVENT_GAME_ROUND_END
	BeforeDamageTaken,    // Intercept incoming damage before reduction
	FatalDamage           // EVENT_UNIT_LETHAL (damage is fatal/lethal)
}

// Trigger context passed to unit trigger conditions and actions.
public class TriggerContext
{
	public TriggerContext() { }
	public UnitBase TriggerUnit { get; set; }
	public UnitBase TargetUnit { get; set; }
	public UnitBase SourceUnit { get; set; }
	public AbilityData Ability { get; set; }
	public List<UnitBase> AffectedUnits { get; set; } = new();
	public DamageType DamageType { get; set; } = DamageType.Physical;
	public DamageSource DamageSource { get; set; } = DamageSource.Attack;
	public float Damage { get; set; }
	public bool IsCrit { get; set; }

	// Pooled scan buffer; nested trigger chains allocate a fresh list.
	private static readonly List<UnitBase> _scanBuffer = new();
	private static bool _scanBufferInUse;

	private static List<UnitBase> BeginScan(out bool pooled)
	{
		if (!_scanBufferInUse)
		{
			_scanBufferInUse = true;
			pooled = true;
			_scanBuffer.Clear();
			return _scanBuffer;
		}
		pooled = false;
		return new List<UnitBase>();
	}

	private static void EndScan(bool pooled)
	{
		if (pooled) _scanBufferInUse = false;
	}

	// DamageType Identifiers
	public bool IsPhysical => DamageType == DamageType.Physical;
	public bool IsMagical => DamageType == DamageType.Magical;
	public bool IsTrueDamage => DamageType == DamageType.TrueDamage;
	public DamageType damageType { get => DamageType; set => DamageType = value; }

	// DamageSource Identifiers (prevents proc recursion on attacks)
	public bool IsAttack => DamageSource == DamageSource.Attack;
	public bool IsAbility => DamageSource == DamageSource.Ability;
	public bool IsProc => DamageSource == DamageSource.Proc;
	public bool IsDot => DamageSource == DamageSource.Dot;
	public bool IsItem => DamageSource == DamageSource.Item;
	public ItemEffectIdentity? ItemEffect { get; } = ItemEffectEngine.CurrentDamageIdentity;
	public bool IsItemPassive => IsItem && ItemEffect is { Kind: ItemEffectKind.Passive };
	public bool IsItemActive => IsItem && ItemEffect is { Kind: ItemEffectKind.Active };
	public bool IsReflect => DamageSource == DamageSource.Reflect;
	public DamageSource damageSource { get => DamageSource; set => DamageSource = value; }

	// Deals bonus damage tagged as DamageSource.Proc.
	public float DealProcDamage(float amount, DamageType type = DamageType.Physical, bool isCrit = false) =>
		TriggerUnit != null && TargetUnit != null ? TriggerUnit.DealProcDamage(TargetUnit, amount, type, isCrit) : 0f;

	public bool IsDamageReplaced { get; set; }
	public bool IsPostDamage { get; set; } = false;

	// Intercepts and replaces incoming damage in place.
	public float ReplaceDamage(float amount, DamageType type = DamageType.Physical, bool isCrit = false)
	{
		float previous = Damage;
		Damage = amount;
		DamageType = type;
		IsCrit = isCrit;
		IsDamageReplaced = true;

		// If post-damage, refund original and apply replacement
		if (IsPostDamage && TriggerUnit != null && TargetUnit != null)
		{
			return TriggerUnit.ReplaceDamage(TargetUnit, amount, type, isCrit, previous);
		}

		return amount;
	}

	public float ReplaceIncomingDamage(float amount, DamageType type = DamageType.Physical, bool isCrit = false) =>
		ReplaceDamage(amount, type, isCrit);

	// Absorbs damage up to shieldAmount. Returns remaining shield value.
	public float AbsorbDamage(float shieldAmount)
	{
		if (shieldAmount <= 0f) return 0f;
		float absorbed = Math.Min(Damage, shieldAmount);
		ReplaceDamage(Math.Max(0f, Damage - absorbed), DamageType, IsCrit);
		return Math.Max(0f, shieldAmount - absorbed);
	}

	// Evades/dodges incoming attack or damage completely, setting damage to 0.
	public void Evade()
	{
		ReplaceDamage(0f, DamageType, false);
	}

	// Caps incoming damage so TriggerUnit keeps at least minHealthRemaining.
	public void PreventFatalDamage(float minHealthRemaining = 1f)
	{
		if (TriggerUnit != null && TriggerUnit.Stats != null)
		{
			float maxDamageAllowed = Math.Max(0f, TriggerUnit.Stats.health_current - minHealthRemaining);
			ReplaceDamage(Math.Min(Damage, maxDamageAllowed), DamageType, false);
		}
	}

	public List<UnitBase> GetUnitsInHexRange(int hexRange, Predicate<UnitBase> filter = null, bool includeSelf = false) =>
		TriggerUnit != null ? TriggerUnit.GetUnitsInHexRange(hexRange, filter, includeSelf) : new List<UnitBase>();

	public List<UnitBase> GetUnitsInRadius(float radius, Predicate<UnitBase> filter = null, bool includeSelf = false) =>
		TriggerUnit != null ? TriggerUnit.GetUnitsInRadius(radius, filter, includeSelf) : new List<UnitBase>();

	public List<UnitBase> GetUnitsInCone(float range, float angleDegrees, Predicate<UnitBase> filter = null) =>
		TriggerUnit != null ? TriggerUnit.GetUnitsInCone(range, angleDegrees, filter) : new List<UnitBase>();

	public List<UnitBase> GetUnitsInLine(Vector3 targetPoint, float width, Predicate<UnitBase> filter = null) =>
		TriggerUnit != null ? TriggerUnit.GetUnitsInLine(targetPoint, width, filter) : new List<UnitBase>();

	public TriggerContext(UnitBase triggerUnit, UnitBase targetUnit = null, UnitBase sourceUnit = null)
	{
		TriggerUnit = triggerUnit;
		TargetUnit = targetUnit;
		SourceUnit = sourceUnit;
	}

	// Returns unique list of TargetUnit and all AffectedUnits.
	public List<UnitBase> GetAllTargets()
	{
		var list = new List<UnitBase>();
		FillAllTargets(list);
		return list;
	}

	private void FillAllTargets(List<UnitBase> list)
	{
		if (TargetUnit != null && GodotObject.IsInstanceValid(TargetUnit))
			list.Add(TargetUnit);

		if (AffectedUnits != null)
		{
			for (int i = 0; i < AffectedUnits.Count; i++)
			{
				var u = AffectedUnits[i];
				if (u != null && GodotObject.IsInstanceValid(u) && !list.Contains(u))
					list.Add(u);
			}
		}
	}

	// Runs action on TargetUnit and every unit in AffectedUnits.
	public void ForEachTarget(Action<UnitBase> action)
	{
		if (action == null) return;
		var list = BeginScan(out bool pooled);
		try
		{
			FillAllTargets(list);
			for (int i = 0; i < list.Count; i++)
			{
				action(list[i]);
			}
		}
		finally
		{
			EndScan(pooled);
		}
	}

	// Applies a temporary status to all targeted/affected units.
	public void ApplyStatusToAll(string statusName, float duration)
	{
		ForEachTarget(u => u.AddTempStatus(statusName, duration));
	}

	// Applies temporary stat modification to all targeted/affected units.
	public void ApplyStatToAll(string statName, float amount, float duration)
	{
		ForEachTarget(u => u.AddTempStat(statName, amount, duration));
	}

	// Deals damage to all targeted and AoE units.
	public void DamageAll(float amount, DamageType damageType = DamageType.Magical, bool? isCrit = null)
	{
		ForEachTarget(u => u.TakeDamage(amount, damageType, unitSource: TriggerUnit, isCrit: isCrit, damageSource: DamageSource.Ability));
	}

	// Thorns / Counter-attack: Inflicts damage back onto the attacker (SourceUnit).
	public void Retaliate(float amount, DamageType damageType = DamageType.TrueDamage, bool? isCrit = null)
	{
		if (SourceUnit != null && GodotObject.IsInstanceValid(SourceUnit) && !SourceUnit.Stats.IsDead)
		{
			SourceUnit.TakeDamage(amount, damageType, unitSource: TriggerUnit, isCrit: isCrit, damageSource: DamageSource.Reflect);
		}
	}

	// Deals damage to all active enemy units currently on the battlefield.
	public void DamageEnemies(float amount, DamageType damageType = DamageType.Magical, bool? isCrit = null)
	{
		var enemies = GetEnemiesOnField();
		for (int i = 0; i < enemies.Count; i++)
		{
			enemies[i].TakeDamage(amount, damageType, unitSource: TriggerUnit, isCrit: isCrit, damageSource: DamageSource.Ability);
		}
	}

	// Schedules a non-blocking delayed action on TriggerUnit.
	public void Delay(float delaySeconds, Action<TriggerContext> action)
	{
		if (action == null) return;
		if (TriggerUnit != null && GodotObject.IsInstanceValid(TriggerUnit))
		{
			TriggerUnit.AddDelayedAction(delaySeconds, () => action(this));
		}
		else
		{
			action(this);
		}
	}

	public void AddTempBuff(string buffName, float duration, UnitBase target = null)
	{
		var dest = target ?? TriggerUnit;
		dest?.AddTempBuff(buffName, duration, dest, TriggerUnit);
	}

	public void AddTempBuffToAll(string buffName, float duration)
	{
		ForEachTarget(u => u.AddTempBuff(buffName, duration, u, TriggerUnit));
	}

	public void AddTempStatus(string statusName, float duration, UnitBase target = null)
	{
		var dest = target ?? TriggerUnit;
		dest?.AddTempStatus(statusName, duration, dest, 0);
	}

	public void AddTempStatusToAll(string statusName, float duration)
	{
		ForEachTarget(u => u.AddTempStatus(statusName, duration, u, 0));
	}

	// True if TriggerUnit is sleeping for key (defaults to caller method).
	public bool IsSleeping([System.Runtime.CompilerServices.CallerMemberName] string key = "") =>
		TriggerUnit != null && TriggerUnit.IsTriggerSleeping(key);

	// Puts TriggerUnit to sleep for key without blocking the main loop.
	public void Sleep(float seconds, [System.Runtime.CompilerServices.CallerMemberName] string key = "") =>
		TriggerUnit?.TriggerSleep(seconds, key);

	// VFX Actions
	public SpecialEffect SpawnVfxOnTarget(string vfx, string attachment = "chest", float duration = 1.0f, Vector3 offset = default, Vector3 rotation = default, bool noDuration = false, string id = null, bool follow = true, bool loop = true, bool mui = false, float anim_spd = 1.0f, int layerOrder = 0) =>
		VFX.SpawnVfx(new VfxOptions
		{
			Route = VfxRoute.Unit,
			Vfx = vfx,
			Source = TargetUnit,
			Attachment = attachment,
			Duration = duration,
			Offset = offset,
			VfxRotation = rotation,
			NoDuration = noDuration,
			Id = id,
			Follow = follow,
			Loop = loop,
			Mui = mui,
			AnimationSpeed = anim_spd,
			LayerOrder = layerOrder
		});

	public SpecialEffect SpawnVfxOnSource(string vfx, string attachment = "chest", float duration = 1.0f, Vector3 offset = default, Vector3 rotation = default, bool noDuration = false, string id = null, bool follow = true, bool loop = true, bool mui = false, float anim_spd = 1.0f, int layerOrder = 0) =>
		VFX.SpawnVfx(new VfxOptions
		{
			Route = VfxRoute.Unit,
			Vfx = vfx,
			Source = SourceUnit,
			Attachment = attachment,
			Duration = duration,
			Offset = offset,
			VfxRotation = rotation,
			NoDuration = noDuration,
			Id = id,
			Follow = follow,
			Loop = loop,
			Mui = mui,
			AnimationSpeed = anim_spd,
			LayerOrder = layerOrder
		});

	public SpecialEffect SpawnVfxOnSelf(string vfx, string attachment = "chest", float duration = 1.0f, Vector3 offset = default, Vector3 rotation = default, bool noDuration = false, string id = null, bool follow = true, bool loop = true, bool mui = false, float anim_spd = 1.0f, int layerOrder = 0) =>
		VFX.SpawnVfx(new VfxOptions
		{
			Route = VfxRoute.Unit,
			Vfx = vfx,
			Source = TriggerUnit,
			Attachment = attachment,
			Duration = duration,
			Offset = offset,
			VfxRotation = rotation,
			NoDuration = noDuration,
			Id = id,
			Follow = follow,
			Loop = loop,
			Mui = mui,
			AnimationSpeed = anim_spd,
			LayerOrder = layerOrder
		});

	public SpecialEffect SpawnVfxOnHex(Variant hex, string vfx, float duration = 1.0f, Vector3 offset = default, Vector3 rotation = default, bool noDuration = false, string id = null, bool follow = false, bool loop = true, bool mui = false, float anim_spd = 1.0f, int layerOrder = 0) =>
		VFX.SpawnVfx(new VfxOptions
		{
			Route = VfxRoute.Hex,
			Vfx = vfx,
			Hex = hex,
			Duration = duration,
			Offset = offset,
			VfxRotation = rotation,
			NoDuration = noDuration,
			Id = id,
			Follow = follow,
			Loop = loop,
			Mui = mui,
			AnimationSpeed = anim_spd,
			LayerOrder = layerOrder
		});

	public bool RemoveVfx(string id, bool immediate = false) => VFX.RemoveVfx(id, immediate);

	public void AddAffectedUnit(UnitBase unit)
	{
		if (unit != null && GodotObject.IsInstanceValid(unit) && !AffectedUnits.Contains(unit))
			AffectedUnits.Add(unit);
	}

	public void RemoveAffectedUnit(UnitBase unit)
	{
		AffectedUnits.Remove(unit);
	}

	public void ClearAffectedUnits()
	{
		AffectedUnits.Clear();
	}

	// Returns all active, targetable enemy units currently on the battlefield.
	public List<UnitBase> GetEnemiesOnField()
	{
		var list = new List<UnitBase>();
		FillEnemiesOnField(list);
		return list;
	}

	private void FillEnemiesOnField(List<UnitBase> list)
	{
		if (TriggerUnit == null) return;
		var units = UnitBase.GetUnitsForBoard(TriggerUnit.BoardId);
		for (int i = 0; i < units.Count; i++)
		{
			var u = units[i];
			if (IsValidEnemy(u))
				list.Add(u);
		}
	}

	// Runs action on every targetable enemy on the field without allocating.
	public void ForEachEnemyOnField(Action<UnitBase> action)
	{
		if (action == null) return;
		var list = BeginScan(out bool pooled);
		try
		{
			FillEnemiesOnField(list);
			for (int i = 0; i < list.Count; i++)
			{
				action(list[i]);
			}
		}
		finally
		{
			EndScan(pooled);
		}
	}

	private bool IsValidEnemy(UnitBase u)
	{
		return u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion()
			&& u.IsEnemyUnit != TriggerUnit.IsEnemyUnit
			&& u.Stats != null && !u.Stats.IsDead && u.IsInteractable && u.Stats.CanBeTargeted
			&& u.CurrentState == UnitState.OnField;
	}

	// Sets TargetUnit to units[0] and AffectedUnits to the rest.
	public void SetTargets(IList<UnitBase> units)
	{
		if (units == null || units.Count == 0)
		{
			TargetUnit = null;
			AffectedUnits.Clear();
			return;
		}

		TargetUnit = units[0];
		AffectedUnits.Clear();
		for (int i = 1; i < units.Count; i++)
		{
			AddAffectedUnit(units[i]);
		}
	}

	// Filters and sets targets to the N enemy units with highest current HP.
	public void TargetHighestHealthEnemies(int count)
	{
		var enemies = GetEnemiesOnField();
		enemies.Sort((a, b) => b.Stats.health_current.CompareTo(a.Stats.health_current));
		SetTargets(enemies.GetRange(0, Math.Min(count, enemies.Count)));
	}

	// Filters and sets targets to the N enemy units with lowest current HP.
	public void TargetLowestHealthEnemies(int count)
	{
		var enemies = GetEnemiesOnField();
		enemies.Sort((a, b) => a.Stats.health_current.CompareTo(b.Stats.health_current));
		SetTargets(enemies.GetRange(0, Math.Min(count, enemies.Count)));
	}

	// Filters and sets targets to the N enemy units furthest from TriggerUnit.
	public void TargetFurthestEnemies(int count)
	{
		var enemies = GetEnemiesOnField();
		if (TriggerUnit == null) return;
		enemies.Sort((a, b) => TriggerUnit.GlobalPosition.DistanceTo(b.GlobalPosition).CompareTo(TriggerUnit.GlobalPosition.DistanceTo(a.GlobalPosition)));
		SetTargets(enemies.GetRange(0, Math.Min(count, enemies.Count)));
	}
}

// Unit trigger pairing an Event, Condition predicate, and Action effect.
public class UnitTrigger
{
	public UnitEvent Event { get; }
	public Predicate<TriggerContext> Condition { get; private set; }
	public Action<TriggerContext> Action { get; private set; }
	public float SleepDuration { get; private set; } = 0f;
	public bool IsEnabled { get; set; } = true;
	private long _lastExecutedTick = -999999;

	public UnitTrigger(UnitEvent ev)
	{
		Event = ev;
	}

	public UnitTrigger If(Predicate<TriggerContext> condition)
	{
		Condition = condition;
		return this;
	}

	public UnitTrigger Then(Action<TriggerContext> action)
	{
		Action = action;
		return this;
	}

	public UnitTrigger WithCooldown(float seconds)
	{
		SleepDuration = seconds;
		return this;
	}

	public UnitTrigger Sleep(float seconds) => WithCooldown(seconds);

	public void Disable() => IsEnabled = false;
	public void Enable() => IsEnabled = true;

	public bool EvaluateAndExecute(TriggerContext ctx)
	{
		if (!IsEnabled) return false;
		if (SleepDuration > 0f)
		{
			long currentTick = CombatSimulationController.CurrentTick;
			long sleepTicks = (long)(SleepDuration * CombatTuning.SimulationTickRate);
			if (currentTick - _lastExecutedTick < sleepTicks) return false;
			_lastExecutedTick = currentTick;
		}

		if (Condition == null || Condition(ctx))
		{
			Action?.Invoke(ctx);
			return true;
		}
		return false;
	}
}

// Scope indicating which unit(s) are evaluated or affected.
public enum TargetScope
{
	Self,        // TriggerUnit (executing unit)
	Target,      // TargetUnit (primary target)
	AllTargets,  // TargetUnit + AffectedUnits (all targets hit)
	Source,      // SourceUnit (attacker / damage inflicter)
	AllEnemies   // All active enemies on the battlefield
}

// Trigger condition presets overloaded by TargetScope.
public static class UnitConditions
{
	public static Predicate<TriggerContext> HealthAtLeast(float amount) => HealthAtLeast(TargetScope.Self, amount);
	public static Predicate<TriggerContext> HealthAtLeast(TargetScope scope, float amount) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.Stats != null && u.Stats.health_current >= amount;
	};

	public static Predicate<TriggerContext> HealthBelow(float amount) => HealthBelow(TargetScope.Self, amount);
	public static Predicate<TriggerContext> HealthBelow(TargetScope scope, float amount) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.Stats != null && u.Stats.health_current < amount;
	};

	public static Predicate<TriggerContext> HealthPercentBelow(float percent) => HealthPercentBelow(TargetScope.Self, percent);
	public static Predicate<TriggerContext> HealthPercentBelow(TargetScope scope, float percent) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.Stats != null && u.Stats.health_max > 0 &&
		       ((float)u.Stats.health_current / u.Stats.health_max) < percent;
	};

	public static Predicate<TriggerContext> ManaAtLeast(float amount) => ManaAtLeast(TargetScope.Self, amount);
	public static Predicate<TriggerContext> ManaAtLeast(TargetScope scope, float amount) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.Stats != null && u.Stats.mana_current >= amount;
	};

	public static Predicate<TriggerContext> HasStatus(string status) => HasStatus(TargetScope.Self, status);
	public static Predicate<TriggerContext> HasStatus(TargetScope scope, string status) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.Stats != null && u.Stats.HasStatus(status);
	};

	public static Predicate<TriggerContext> HasUnit(TargetScope scope) =>
		ctx => ResolveScopeUnit(ctx, scope) != null && GodotObject.IsInstanceValid(ResolveScopeUnit(ctx, scope));

	public static Predicate<TriggerContext> DamageAtLeast(float amount) =>
		ctx => ctx.Damage >= amount;

	public static Predicate<TriggerContext> IsCrit() =>
		ctx => ctx.IsCrit;

	public static Predicate<TriggerContext> AbilityIs(int abilityId) =>
		ctx => ctx.Ability != null && ctx.Ability.Id == abilityId;

	public static Predicate<TriggerContext> AffectedCountAtLeast(int count) =>
		ctx => ctx.AffectedUnits != null && ctx.AffectedUnits.Count >= count;

	public static Predicate<TriggerContext> HasBuff(string buffName) => HasBuff(TargetScope.Self, buffName);
	public static Predicate<TriggerContext> HasBuff(TargetScope scope, string buffName) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.HasBuff(buffName);
	};

	public static Predicate<TriggerContext> AbilityActive() => AbilityActive(TargetScope.Self);
	public static Predicate<TriggerContext> AbilityActive(TargetScope scope) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.HasAbilityActive();
	};

	public static Predicate<TriggerContext> AbilityActive(int abilityId) => AbilityActive(TargetScope.Self, abilityId);
	public static Predicate<TriggerContext> AbilityActive(TargetScope scope, int abilityId) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.HasAbilityActive(abilityId);
	};

	public static Predicate<TriggerContext> AbilityActive(string abilityName) => AbilityActive(TargetScope.Self, abilityName);
	public static Predicate<TriggerContext> AbilityActive(TargetScope scope, string abilityName) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.HasAbilityActive(abilityName);
	};

	public static Predicate<TriggerContext> IsCasting() => IsCasting(TargetScope.Self);
	public static Predicate<TriggerContext> IsCasting(TargetScope scope) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		return u != null && u.IsCasting;
	};

	// Overload aliases for backward compatibility
	public static Predicate<TriggerContext> TargetHasStatus(string status) => HasStatus(TargetScope.Target, status);
	public static Predicate<TriggerContext> SourceHasStatus(string status) => HasStatus(TargetScope.Source, status);
	public static Predicate<TriggerContext> TargetHealthBelow(float amount) => HealthBelow(TargetScope.Target, amount);
	public static Predicate<TriggerContext> SourceHealthBelow(float amount) => HealthBelow(TargetScope.Source, amount);
	public static Predicate<TriggerContext> TargetHealthPercentBelow(float percent) => HealthPercentBelow(TargetScope.Target, percent);
	public static Predicate<TriggerContext> SourceHealthPercentBelow(float percent) => HealthPercentBelow(TargetScope.Source, percent);
	public static Predicate<TriggerContext> HasSourceUnit() => HasUnit(TargetScope.Source);
	public static Predicate<TriggerContext> NotSleeping(string key = "") => ctx =>
		ctx.TriggerUnit != null && !ctx.TriggerUnit.IsTriggerSleeping(key);

	public static Predicate<TriggerContext> And(Predicate<TriggerContext> a, Predicate<TriggerContext> b) =>
		ctx => (a == null || a(ctx)) && (b == null || b(ctx));

	public static Predicate<TriggerContext> Or(Predicate<TriggerContext> a, Predicate<TriggerContext> b) =>
		ctx => (a != null && a(ctx)) || (b != null && b(ctx));

	public static Predicate<TriggerContext> Not(Predicate<TriggerContext> a) =>
		ctx => a != null && !a(ctx);

	private static UnitBase ResolveScopeUnit(TriggerContext ctx, TargetScope scope) => scope switch
	{
		TargetScope.Self => ctx.TriggerUnit,
		TargetScope.Target => ctx.TargetUnit,
		TargetScope.Source => ctx.SourceUnit,
		_ => ctx.TriggerUnit
	};
}

// Trigger action presets overloaded by TargetScope.
public static class UnitActions
{
	// 1. AddTempStat (overloaded: Self by default, or explicit TargetScope)
	public static Action<TriggerContext> AddTempStat(string statName, float amount, float duration) =>
		AddTempStat(TargetScope.Self, statName, amount, duration);

	public static Action<TriggerContext> AddTempStat(TargetScope scope, string statName, float amount, float duration) => ctx =>
	{
		if (scope == TargetScope.AllTargets)
			ctx.ApplyStatToAll(statName, amount, duration);
		else if (scope == TargetScope.AllEnemies)
			ctx.ForEachEnemyOnField(u => u.AddTempStat(statName, amount, duration));
		else
			ResolveScopeUnit(ctx, scope)?.AddTempStat(statName, amount, duration);
	};

	// 2. AddTempStatus (overloaded: Self by default, or explicit TargetScope)
	public static Action<TriggerContext> AddTempStatus(string statusName, float duration) =>
		AddTempStatus(TargetScope.Self, statusName, duration);

	public static Action<TriggerContext> AddTempStatus(TargetScope scope, string statusName, float duration) => ctx =>
	{
		if (scope == TargetScope.AllTargets)
			ctx.ApplyStatusToAll(statusName, duration);
		else if (scope == TargetScope.AllEnemies)
			ctx.ForEachEnemyOnField(u => u.AddTempStatus(statusName, duration));
		else
			ResolveScopeUnit(ctx, scope)?.AddTempStatus(statusName, duration);
	};

	// 3. Heal (overloaded: Self by default, or explicit TargetScope)
	public static Action<TriggerContext> Heal(int amount) => Heal(TargetScope.Self, amount);
	public static Action<TriggerContext> Heal(TargetScope scope, int amount) => ctx =>
	{
		if (scope == TargetScope.AllTargets)
			ctx.ForEachTarget(u => u.Heal(amount));
		else if (scope == TargetScope.AllEnemies)
			ctx.ForEachEnemyOnField(u => u.Heal(amount));
		else
			ResolveScopeUnit(ctx, scope)?.Heal(amount);
	};

	// 4. RestoreMana (overloaded: Self by default, or explicit TargetScope)
	public static Action<TriggerContext> RestoreMana(int amount) => RestoreMana(TargetScope.Self, amount);
	public static Action<TriggerContext> RestoreMana(TargetScope scope, int amount) => ctx =>
	{
		if (scope == TargetScope.AllTargets)
			ctx.ForEachTarget(u => u.RestoreMana(amount));
		else if (scope == TargetScope.AllEnemies)
			ctx.ForEachEnemyOnField(u => u.RestoreMana(amount));
		else
			ResolveScopeUnit(ctx, scope)?.RestoreMana(amount);
	};

	// 5. DealDamage (overloaded: Target by default, or explicit TargetScope)
	public static Action<TriggerContext> DealDamage(float amount, DamageType damageType = DamageType.Magical, bool? isCrit = null) =>
		DealDamage(TargetScope.Target, amount, damageType, isCrit);

	public static Action<TriggerContext> DealDamage(TargetScope scope, float amount, DamageType damageType = DamageType.Magical, bool? isCrit = null) => ctx =>
	{
		if (scope == TargetScope.AllTargets)
			ctx.DamageAll(amount, damageType, isCrit);
		else if (scope == TargetScope.AllEnemies)
			ctx.DamageEnemies(amount, damageType, isCrit);
		else if (scope == TargetScope.Source)
			ctx.Retaliate(amount, damageType, isCrit);
		else
			ctx.TargetUnit?.TakeDamage(amount, damageType, unitSource: ctx.TriggerUnit, isCrit: isCrit, damageSource: DamageSource.Proc);
	};

	public static Action<TriggerContext> Retaliate(float amount, DamageType damageType = DamageType.TrueDamage, bool? isCrit = null) =>
		DealDamage(TargetScope.Source, amount, damageType, isCrit);

	public static Action<TriggerContext> ReplaceDamage(float amount, DamageType type = DamageType.Physical, bool isCrit = false) =>
		ctx => ctx.ReplaceDamage(amount, type, isCrit);

	public static Action<TriggerContext> ReplaceIncomingDamage(float amount, DamageType type = DamageType.Physical, bool isCrit = false) =>
		ctx => ctx.ReplaceDamage(amount, type, isCrit);

	// Overload aliases for backward compatibility
	public static Action<TriggerContext> ApplyStatusToTarget(string statusName, float duration) => AddTempStatus(TargetScope.Target, statusName, duration);
	public static Action<TriggerContext> ApplyStatusToAllTargets(string statusName, float duration) => AddTempStatus(TargetScope.AllTargets, statusName, duration);
	public static Action<TriggerContext> ApplyStatusToSource(string statusName, float duration) => AddTempStatus(TargetScope.Source, statusName, duration);
	public static Action<TriggerContext> ApplyStatToTarget(string statName, float amount, float duration) => AddTempStat(TargetScope.Target, statName, amount, duration);
	public static Action<TriggerContext> ApplyStatToAllTargets(string statName, float amount, float duration) => AddTempStat(TargetScope.AllTargets, statName, amount, duration);
	public static Action<TriggerContext> ApplyStatToSource(string statName, float amount, float duration) => AddTempStat(TargetScope.Source, statName, amount, duration);
	public static Action<TriggerContext> DamageAllTargets(float amount, DamageType type = DamageType.Magical) => DealDamage(TargetScope.AllTargets, amount, type);

	// 6. Combine
	public static Action<TriggerContext> Combine(params Action<TriggerContext>[] actions) => ctx =>
	{
		if (actions == null) return;
		for (int i = 0; i < actions.Length; i++) actions[i]?.Invoke(ctx);
	};

	// 7. Delay (non-blocking delayed action)
	public static Action<TriggerContext> Delay(float seconds, Action<TriggerContext> nextAction) => ctx =>
	{
		ctx.Delay(seconds, nextAction);
	};

	// 8. AddAbilityBuff / AddTempBuff
	public static Action<TriggerContext> AddTempBuff(string buffName, float duration) =>
		AddTempBuff(TargetScope.Self, buffName, duration);

	public static Action<TriggerContext> AddTempBuff(TargetScope scope, string buffName, float duration, int abilityId = 0) => ctx =>
	{
		if (scope == TargetScope.AllTargets)
			ctx.AddTempBuffToAll(buffName, duration);
		else if (scope == TargetScope.AllEnemies)
			ctx.ForEachEnemyOnField(u => u.AddTempBuff(buffName, duration, u, ctx.TriggerUnit, abilityId));
		else
		{
			var u = ResolveScopeUnit(ctx, scope);
			u?.AddTempBuff(buffName, duration, u, ctx.TriggerUnit, abilityId);
		}
	};

	public static Action<TriggerContext> AddAbilityBuff(string buffName, float duration, int abilityId = 0) =>
		AddTempBuff(buffName, duration);

	public static Action<TriggerContext> AddAbilityBuff(TargetScope scope, string buffName, float duration, int abilityId = 0) =>
		AddTempBuff(scope, buffName, duration, abilityId);

	// 9. Trigger Sleep / Cooldown
	public static Action<TriggerContext> Sleep(float seconds, string key = "") => ctx =>
	{
		ctx.TriggerUnit?.TriggerSleep(seconds, string.IsNullOrEmpty(key) ? "ActionSleep" : key);
	};

	public static Action<TriggerContext> TriggerSleep(float seconds, string key = "") => Sleep(seconds, key);

	// 10. VFX Actions
	public static Action<TriggerContext> SpawnVfxOnUnit(
		TargetScope scope,
		string vfx,
		string attachment = "chest",
		float duration = 1.0f,
		Vector3 offset = default,
		Vector3 rotation = default,
		bool noDuration = false,
		string id = null,
		bool follow = true,
		bool loop = true,
		bool mui = false,
		float anim_spd = 1.0f,
		int layerOrder = 0) => ctx =>
	{
		var u = ResolveScopeUnit(ctx, scope);
		if (u != null)
		{
			VFX.SpawnVfx(new VfxOptions
			{
				Route = VfxRoute.Unit,
				Vfx = vfx,
				Source = u,
				Attachment = attachment,
				Duration = duration,
				Offset = offset,
				VfxRotation = rotation,
				NoDuration = noDuration,
				Id = id,
				Follow = follow,
				Loop = loop,
				Mui = mui,
				AnimationSpeed = anim_spd,
				LayerOrder = layerOrder
			});
		}
	};

	public static Action<TriggerContext> SpawnVfxOnHex(
		Variant hex,
		string vfx,
		float duration = 1.0f,
		Vector3 offset = default,
		Vector3 rotation = default,
		bool noDuration = false,
		string id = null,
		bool follow = false,
		bool loop = true,
		bool mui = false,
		float anim_spd = 1.0f,
		int layerOrder = 0) => _ =>
	{
		VFX.SpawnVfx(new VfxOptions
		{
			Route = VfxRoute.Hex,
			Vfx = vfx,
			Hex = hex,
			Duration = duration,
			Offset = offset,
			VfxRotation = rotation,
			NoDuration = noDuration,
			Id = id,
			Follow = follow,
			Loop = loop,
			Mui = mui,
			AnimationSpeed = anim_spd,
			LayerOrder = layerOrder
		});
	};

	public static Action<TriggerContext> RemoveVfx(string id, bool immediate = false) => _ =>
	{
		VFX.RemoveVfx(id, immediate);
	};

	// 11. Visual actions (scale, animation speed, vertex color)
	public static Action<TriggerContext> SetUnitScale(float scaleMultiplier, float duration = 0f) =>
		SetUnitScale(TargetScope.Self, scaleMultiplier, duration);

	public static Action<TriggerContext> SetUnitScale(TargetScope scope, float scaleMultiplier, float duration = 0f) => ctx =>
	{
		if (scope == TargetScope.AllTargets) ctx.ForEachTarget(u => u.SetVisualScaleMultiplier(scaleMultiplier, duration));
		else if (scope == TargetScope.AllEnemies) ctx.ForEachEnemyOnField(u => u.SetVisualScaleMultiplier(scaleMultiplier, duration));
		else ResolveScopeUnit(ctx, scope)?.SetVisualScaleMultiplier(scaleMultiplier, duration);
	};

	public static Action<TriggerContext> SetAnimationSpeed(float speed, float duration = 0f) =>
		SetAnimationSpeed(TargetScope.Self, speed, duration);

	public static Action<TriggerContext> SetAnimationSpeed(TargetScope scope, float speed, float duration = 0f) => ctx =>
	{
		if (scope == TargetScope.AllTargets) ctx.ForEachTarget(u => u.SetAnimationSpeed(speed, duration));
		else if (scope == TargetScope.AllEnemies) ctx.ForEachEnemyOnField(u => u.SetAnimationSpeed(speed, duration));
		else ResolveScopeUnit(ctx, scope)?.SetAnimationSpeed(speed, duration);
	};

	public static Action<TriggerContext> SetUnitColor(Color color, float duration = 0f) =>
		SetUnitColor(TargetScope.Self, color, duration);

	public static Action<TriggerContext> SetUnitColor(TargetScope scope, Color color, float duration = 0f) => ctx =>
	{
		if (scope == TargetScope.AllTargets) ctx.ForEachTarget(u => u.SetUnitVertexColor(color, duration));
		else if (scope == TargetScope.AllEnemies) ctx.ForEachEnemyOnField(u => u.SetUnitVertexColor(color, duration));
		else ResolveScopeUnit(ctx, scope)?.SetUnitVertexColor(color, duration);
	};

	public static Action<TriggerContext> ResetUnitColor(TargetScope scope = TargetScope.Self) => ctx =>
	{
		if (scope == TargetScope.AllTargets) ctx.ForEachTarget(u => u.ResetUnitVertexColor());
		else if (scope == TargetScope.AllEnemies) ctx.ForEachEnemyOnField(u => u.ResetUnitVertexColor());
		else ResolveScopeUnit(ctx, scope)?.ResetUnitVertexColor();
	};

	// 12. Unit summon action (timed life)
	public static Action<TriggerContext> SpawnSummon(string unitName = "DummyUnit", float duration = 0f, bool untargetable = false) => ctx =>
	{
		if (ctx.TriggerUnit != null)
		{
			ctx.TriggerUnit.SpawnUnit(
				unitName: unitName,
				playerOwner: ctx.TriggerUnit.OwningPlayerNumber,
				lifeDuration: duration,
				removeAfterCombat: true,
				untargetable: untargetable);
		}
	};

	// 13. Unit displacement action (knockback / pull / slide)
	public static Action<TriggerContext> DisplaceToHex(TargetScope scope, Vector2I targetHex, float duration = 0.25f, float arcHeight = 0f) => ctx =>
	{
		ResolveScopeUnit(ctx, scope)?.DisplaceToHex(targetHex, duration, arcHeight);
	};

	public static Action<TriggerContext> DisplaceToHex(Vector2I targetHex, float duration = 0.25f, float arcHeight = 0f) =>
		DisplaceToHex(TargetScope.Self, targetHex, duration, arcHeight);

	// 14. Periodic interval action
	public static Action<TriggerContext> AddPeriodicAction(float interval, Action<TriggerContext> action) => ctx =>
	{
		ctx.TriggerUnit?.AddPeriodicAction(interval, () => action(ctx));
	};

	private static UnitBase ResolveScopeUnit(TriggerContext ctx, TargetScope scope) => scope switch
	{
		TargetScope.Self => ctx.TriggerUnit,
		TargetScope.Target => ctx.TargetUnit,
		TargetScope.Source => ctx.SourceUnit,
		_ => ctx.TriggerUnit
	};
}
