using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

// Combat event broker with O(1) unit routing and dead-listener pruning.
public static class CombatEvents
{
	// Global events with cached invocation lists synced on subscribe/remove.
	private static Action<UnitBase, UnitBase, DamageType, float, bool, DamageSource> _onDamageDealt;
	public static event Action<UnitBase, UnitBase, DamageType, float, bool, DamageSource> OnDamageDealt
	{
		add { _onDamageDealt += value; RebuildDamageDealtSubscribers(); }
		remove { _onDamageDealt -= value; RebuildDamageDealtSubscribers(); }
	}

	private static Action<UnitBase, AbilityData, UnitBase, List<UnitBase>> _onAbilityCast;
	public static event Action<UnitBase, AbilityData, UnitBase, List<UnitBase>> OnAbilityCast
	{
		add { _onAbilityCast += value; RebuildAbilityCastSubscribers(); }
		remove { _onAbilityCast -= value; RebuildAbilityCastSubscribers(); }
	}

	private static Action<UnitBase, AbilityData, UnitBase, List<UnitBase>> _onAbilityCastFinished;
	public static event Action<UnitBase, AbilityData, UnitBase, List<UnitBase>> OnAbilityCastFinished
	{
		add { _onAbilityCastFinished += value; RebuildAbilityCastFinishedSubscribers(); }
		remove { _onAbilityCastFinished -= value; RebuildAbilityCastFinishedSubscribers(); }
	}

	private static Action<UnitBase> _onUnitDeath;
	public static event Action<UnitBase> OnUnitDied
	{
		add { _onUnitDeath += value; RebuildUnitDeathSubscribers(); }
		remove { _onUnitDeath -= value; RebuildUnitDeathSubscribers(); }
	}

	// Cached invocation lists rebuilt only on subscribe/unsubscribe
	private static Action<UnitBase, UnitBase, DamageType, float, bool, DamageSource>[] _damageDealtSubscribers = Array.Empty<Action<UnitBase, UnitBase, DamageType, float, bool, DamageSource>>();
	private static Action<UnitBase, AbilityData, UnitBase, List<UnitBase>>[] _abilityCastSubscribers = Array.Empty<Action<UnitBase, AbilityData, UnitBase, List<UnitBase>>>();
	private static Action<UnitBase, AbilityData, UnitBase, List<UnitBase>>[] _abilityCastFinishedSubscribers = Array.Empty<Action<UnitBase, AbilityData, UnitBase, List<UnitBase>>>();
	private static Action<UnitBase>[] _unitDeathSubscribers = Array.Empty<Action<UnitBase>>();

	private static Action<UnitBase, UnitBase, bool> _onTakedown;
	public static event Action<UnitBase, UnitBase, bool> OnTakedown
	{
		add { _onTakedown += value; RebuildTakedownSubscribers(); }
		remove { _onTakedown -= value; RebuildTakedownSubscribers(); }
	}
	private static Action<UnitBase, UnitBase, bool>[] _takedownSubscribers = Array.Empty<Action<UnitBase, UnitBase, bool>>();
	private static void RebuildTakedownSubscribers() => _takedownSubscribers = GetSubscribers(_onTakedown);

	private static T[] GetSubscribers<T>(T combined) where T : Delegate
	{
		if (combined == null) return Array.Empty<T>();
		var list = combined.GetInvocationList();
		var arr = new T[list.Length];
		for (int i = 0; i < list.Length; i++) arr[i] = (T)list[i];
		return arr;
	}

	private static void RebuildDamageDealtSubscribers() => _damageDealtSubscribers = GetSubscribers(_onDamageDealt);
	private static void RebuildAbilityCastSubscribers() => _abilityCastSubscribers = GetSubscribers(_onAbilityCast);
	private static void RebuildAbilityCastFinishedSubscribers() => _abilityCastFinishedSubscribers = GetSubscribers(_onAbilityCastFinished);
	private static void RebuildUnitDeathSubscribers() => _unitDeathSubscribers = GetSubscribers(_onUnitDeath);

	// O(1) per-unit listeners for high-frequency combat events
	private static readonly Dictionary<UnitBase, Action<AbilityData, UnitBase, List<UnitBase>>> _unitCastFinishedListeners = new();
	private static readonly Dictionary<UnitBase, Action<AbilityData, UnitBase, List<UnitBase>>> _unitCastStartListeners = new();
	private static readonly Dictionary<UnitBase, Action<UnitBase, DamageType, float, bool, DamageSource>> _unitDamageDealtListeners = new();
	private static readonly Dictionary<UnitBase, Action<UnitBase, DamageType, float, bool, DamageSource>> _unitDamageTakenListeners = new();
	private static readonly Dictionary<UnitBase, Action> _unitDeathListeners = new();
	private static readonly Dictionary<UnitBase, Action> _unitCombatStartListeners = new();
	private static readonly Dictionary<UnitBase, Action> _unitCombatEndListeners = new();

	// Units that already have a TreeExiting cleanup hook attached
	private sealed class HookMarker { }
	private static readonly ConditionalWeakTable<UnitBase, HookMarker> _hookedUnits = new();

	private static void HookUnitTreeExit(UnitBase unit)
	{
		if (!_hookedUnits.TryGetValue(unit, out _))
		{
			_hookedUnits.Add(unit, new HookMarker());
			unit.TreeExiting += () =>
			{
				if (unit.IsChangingBoardParent) return;
				UnsubscribeUnit(unit);
			};
		}
	}

	// MEMORY-SAFE UNIT SUBSCRIPTIONS (Auto-unbinds on QueueFree / TreeExiting)

	// Subscribes a unit to its own cast completion; unbinds on tree exit.
	public static void SubscribeUnitCastFinished(UnitBase unit, Action<AbilityData, UnitBase, List<UnitBase>> handler)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || handler == null) return;
		_unitCastFinishedListeners[unit] = handler;
		HookUnitTreeExit(unit);
	}

	// Subscribes a unit to its own cast start with O(1) dispatch.
	public static void SubscribeUnitCastStart(UnitBase unit, Action<AbilityData, UnitBase, List<UnitBase>> handler)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || handler == null) return;
		_unitCastStartListeners[unit] = handler;
		HookUnitTreeExit(unit);
	}

	public static void SubscribeUnitDamageDealt(UnitBase unit, Action<UnitBase, DamageType, float, bool, DamageSource> handler)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || handler == null) return;
		_unitDamageDealtListeners[unit] = handler;
		HookUnitTreeExit(unit);
	}

	public static void SubscribeUnitDamageDealt(UnitBase unit, Action<UnitBase, DamageType, float, bool> handler)
	{
		if (handler == null) return;
		SubscribeUnitDamageDealt(unit, (target, type, amount, isCrit, sourceKind) => handler(target, type, amount, isCrit));
	}

	public static void SubscribeUnitDamageTaken(UnitBase unit, Action<UnitBase, DamageType, float, bool, DamageSource> handler)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || handler == null) return;
		_unitDamageTakenListeners[unit] = handler;
		HookUnitTreeExit(unit);
	}

	public static void SubscribeUnitDamageTaken(UnitBase unit, Action<UnitBase, DamageType, float, bool> handler)
	{
		if (handler == null) return;
		SubscribeUnitDamageTaken(unit, (source, type, amount, isCrit, sourceKind) => handler(source, type, amount, isCrit));
	}

	public static void SubscribeUnitDeath(UnitBase unit, Action handler)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || handler == null) return;
		_unitDeathListeners[unit] = handler;
		HookUnitTreeExit(unit);
	}

	public static void SubscribeUnitCombatStart(UnitBase unit, Action handler)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || handler == null) return;
		_unitCombatStartListeners[unit] = handler;
		HookUnitTreeExit(unit);
	}

	public static void SubscribeUnitCombatEnd(UnitBase unit, Action handler)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || handler == null) return;
		_unitCombatEndListeners[unit] = handler;
		HookUnitTreeExit(unit);
	}

	// Unsubscribes all per-unit listeners for the specified unit.
	public static void UnsubscribeUnit(UnitBase unit)
	{
		if (unit == null) return;
		_unitCastFinishedListeners.Remove(unit);
		_unitCastStartListeners.Remove(unit);
		_unitDamageDealtListeners.Remove(unit);
		_unitDamageTakenListeners.Remove(unit);
		_unitDeathListeners.Remove(unit);
		_unitCombatStartListeners.Remove(unit);
		_unitCombatEndListeners.Remove(unit);
	}

	// Subscribes to OnAbilityCastFinished; unbinds on tree exit.
	public static void SubscribeGlobalAbilityCastFinished(Node subscriber, Action<UnitBase, AbilityData, UnitBase, List<UnitBase>> handler)
	{
		if (subscriber == null || !GodotObject.IsInstanceValid(subscriber) || handler == null) return;
		OnAbilityCastFinished += handler;
		subscriber.TreeExiting += () =>
		{
			if (subscriber is not UnitBase { IsChangingBoardParent: true }) OnAbilityCastFinished -= handler;
		};
	}

	// Subscribes to OnDamageDealt; unbinds on tree exit.
	public static void SubscribeGlobalDamageDealt(Node subscriber, Action<UnitBase, UnitBase, DamageType, float, bool, DamageSource> handler)
	{
		if (subscriber == null || !GodotObject.IsInstanceValid(subscriber) || handler == null) return;
		OnDamageDealt += handler;
		subscriber.TreeExiting += () =>
		{
			if (subscriber is not UnitBase { IsChangingBoardParent: true }) OnDamageDealt -= handler;
		};
	}

	public static void SubscribeGlobalDamageDealt(Node subscriber, Action<UnitBase, UnitBase, DamageType, float, bool> handler)
	{
		if (subscriber == null || !GodotObject.IsInstanceValid(subscriber) || handler == null) return;
		Action<UnitBase, UnitBase, DamageType, float, bool, DamageSource> adapted = (src, tgt, type, amt, crit, _) => handler(src, tgt, type, amt, crit);
		OnDamageDealt += adapted;
		subscriber.TreeExiting += () =>
		{
			if (subscriber is not UnitBase { IsChangingBoardParent: true }) OnDamageDealt -= adapted;
		};
	}

	// Subscribes to OnAbilityCast; unbinds on tree exit.
	public static void SubscribeGlobalAbilityCast(Node subscriber, Action<UnitBase, AbilityData, UnitBase, List<UnitBase>> handler)
	{
		if (subscriber == null || !GodotObject.IsInstanceValid(subscriber) || handler == null) return;
		OnAbilityCast += handler;
		subscriber.TreeExiting += () =>
		{
			if (subscriber is not UnitBase { IsChangingBoardParent: true }) OnAbilityCast -= handler;
		};
	}

	// Subscribes to OnUnitDied; unbinds on tree exit.
	public static void SubscribeGlobalUnitDeath(Node subscriber, Action<UnitBase> handler)
	{
		if (subscriber == null || !GodotObject.IsInstanceValid(subscriber) || handler == null) return;
		OnUnitDied += handler;
		subscriber.TreeExiting += () =>
		{
			if (subscriber is not UnitBase { IsChangingBoardParent: true }) OnUnitDied -= handler;
		};
	}

	// Event emitters with dead-subscriber pruning

	public static void EmitAbilityCastFinished(UnitBase source, AbilityData ability, UnitBase primaryTarget, List<UnitBase> affected)
	{
		if (GodotObject.IsInstanceValid(source)) source.ItemEffects?.OnCastFinished(ability, primaryTarget, affected);
		// 1. Direct O(1) Unit dispatch (zero CPU wasted on unrelated units)
		if (source != null && GodotObject.IsInstanceValid(source))
		{
			if (_unitCastFinishedListeners.TryGetValue(source, out var unitHandler))
			{
				unitHandler?.Invoke(ability, primaryTarget, affected);
			}
		}

		// 2. Global event dispatch with dead subscriber auto-pruning
		if (_abilityCastFinishedSubscribers.Length > 0)
		{
			SafeInvokeAbilityCastFinished(source, ability, primaryTarget, affected);
		}
	}

	public static void EmitDamageDealt(UnitBase source, UnitBase target, DamageType type, float amount, bool isCrit, DamageSource sourceKind = DamageSource.Attack)
	{
		if (GodotObject.IsInstanceValid(source)) source.ItemEffects?.OnDamageDealt(target, type, amount, isCrit, sourceKind);
		if (GodotObject.IsInstanceValid(target)) target.ItemEffects?.OnDamageTaken(source, type, amount, isCrit, sourceKind);
		// 1. Direct O(1) Unit dispatch
		if (source != null && GodotObject.IsInstanceValid(source) && _unitDamageDealtListeners.TryGetValue(source, out var srcHandler))
		{
			srcHandler?.Invoke(target, type, amount, isCrit, sourceKind);
		}
		if (target != null && GodotObject.IsInstanceValid(target) && _unitDamageTakenListeners.TryGetValue(target, out var tgtHandler))
		{
			tgtHandler?.Invoke(source, type, amount, isCrit, sourceKind);
		}

		// 2. Global event dispatch with dead subscriber auto-pruning
		if (_damageDealtSubscribers.Length > 0)
		{
			SafeInvokeDamageDealt(source, target, type, amount, isCrit, sourceKind);
		}
	}

	public static void EmitAbilityCast(UnitBase source, AbilityData ability, UnitBase primaryTarget, List<UnitBase> affected)
	{
		if (GodotObject.IsInstanceValid(source)) source.ItemEffects?.OnAbilityCast(ability, primaryTarget, affected);
		// 1. Direct O(1) Unit dispatch
		if (source != null && GodotObject.IsInstanceValid(source) && _unitCastStartListeners.TryGetValue(source, out var unitHandler))
		{
			unitHandler?.Invoke(ability, primaryTarget, affected);
		}

		// 2. Global event dispatch with dead subscriber auto-pruning
		if (_abilityCastSubscribers.Length > 0)
		{
			SafeInvokeAbilityCast(source, ability, primaryTarget, affected);
		}
	}

	// SAFE INVOCATION & DEAD SUBSCRIBER PURGING (Eliminates zombie references)

	private static void SafeInvokeAbilityCastFinished(UnitBase source, AbilityData ability, UnitBase primaryTarget, List<UnitBase> affected)
	{
		var list = _abilityCastFinishedSubscribers;

		for (int i = 0; i < list.Length; i++)
		{
			var d = list[i];
			if (d.Target is GodotObject go && (!GodotObject.IsInstanceValid(go) || go.IsQueuedForDeletion()))
			{
				// Auto-prune freed Godot subscriber
				OnAbilityCastFinished -= d;
				continue;
			}
			try
			{
				d(source, ability, primaryTarget, affected);
			}
			catch (Exception ex)
			{
				GD.PrintErr($"[CombatEvents] Exception in OnAbilityCastFinished subscriber: {ex.Message}");
			}
		}
	}

	private static void SafeInvokeDamageDealt(UnitBase source, UnitBase target, DamageType type, float amount, bool isCrit, DamageSource sourceKind)
	{
		var list = _damageDealtSubscribers;

		for (int i = 0; i < list.Length; i++)
		{
			var d = list[i];
			if (d.Target is GodotObject go && (!GodotObject.IsInstanceValid(go) || go.IsQueuedForDeletion()))
			{
				OnDamageDealt -= d;
				continue;
			}
			try
			{
				d(source, target, type, amount, isCrit, sourceKind);
			}
			catch (Exception ex)
			{
				GD.PrintErr($"[CombatEvents] Exception in OnDamageDealt subscriber: {ex.Message}");
			}
		}
	}

	private static void SafeInvokeAbilityCast(UnitBase source, AbilityData ability, UnitBase primaryTarget, List<UnitBase> affected)
	{
		var list = _abilityCastSubscribers;

		for (int i = 0; i < list.Length; i++)
		{
			var d = list[i];
			if (d.Target is GodotObject go && (!GodotObject.IsInstanceValid(go) || go.IsQueuedForDeletion()))
			{
				OnAbilityCast -= d;
				continue;
			}
			try
			{
				d(source, ability, primaryTarget, affected);
			}
			catch (Exception ex)
			{
				GD.PrintErr($"[CombatEvents] Exception in OnAbilityCast subscriber: {ex.Message}");
			}
		}
	}

	private static void SafeInvokeUnitDeath(UnitBase unit)
	{
		var list = _unitDeathSubscribers;
		for (int i = 0; i < list.Length; i++)
		{
			var d = list[i];
			if (d.Target is GodotObject go && (!GodotObject.IsInstanceValid(go) || go.IsQueuedForDeletion()))
			{
				OnUnitDied -= d;
				continue;
			}
			try
			{
				d(unit);
			}
			catch (Exception ex)
			{
				GD.PrintErr($"[CombatEvents] Exception in OnUnitDied subscriber: {ex.Message}");
			}
		}
	}

	public static void EmitUnitDeath(UnitBase unit)
	{
		if (unit != null && GodotObject.IsInstanceValid(unit) && _unitDeathListeners.TryGetValue(unit, out var handler))
		{
			handler?.Invoke();
		}

		if (unit != null && _unitDeathSubscribers.Length > 0)
		{
			SafeInvokeUnitDeath(unit);
		}
	}

	public static void EmitCombatStart(UnitBase unit)
	{
		if (GodotObject.IsInstanceValid(unit)) unit.ItemEffects?.OnCombatStart();
		if (unit != null && GodotObject.IsInstanceValid(unit) && _unitCombatStartListeners.TryGetValue(unit, out var handler))
		{
			handler?.Invoke();
		}
	}

	public static void EmitCombatEnd(UnitBase unit)
	{
		if (GodotObject.IsInstanceValid(unit)) unit.ItemEffects?.OnCombatEnd();
		if (unit != null && GodotObject.IsInstanceValid(unit) && _unitCombatEndListeners.TryGetValue(unit, out var handler))
		{
			handler?.Invoke();
		}
	}

	public static void EmitTakedown(UnitBase source, UnitBase victim, bool isKiller)
	{
		if (source == null || victim == null) return;
		if (GodotObject.IsInstanceValid(source)) source.ItemEffects?.OnTakedown(victim, isKiller);
		var list = _takedownSubscribers;
		for (int i = 0; i < list.Length; i++)
		{
			var d = list[i];
			if (d.Target is GodotObject go && (!GodotObject.IsInstanceValid(go) || go.IsQueuedForDeletion()))
			{
				OnTakedown -= d;
				continue;
			}
			try
			{
				d(source, victim, isKiller);
			}
			catch (Exception ex)
			{
				GD.PrintErr($"[CombatEvents] Exception in OnTakedown subscriber: {ex.Message}");
			}
		}
	}

	// Cleans all listeners (e.g. on scene unload or full match reset).
	public static void ClearAll()
	{
		_onDamageDealt = null;
		_onAbilityCast = null;
		_onAbilityCastFinished = null;
		_onUnitDeath = null;
		_onTakedown = null;
		RebuildDamageDealtSubscribers();
		RebuildAbilityCastSubscribers();
		RebuildAbilityCastFinishedSubscribers();
		RebuildUnitDeathSubscribers();
		RebuildTakedownSubscribers();
		_unitCastFinishedListeners.Clear();
		_unitCastStartListeners.Clear();
		_unitDamageDealtListeners.Clear();
		_unitDamageTakenListeners.Clear();
		_unitDeathListeners.Clear();
		_unitCombatStartListeners.Clear();
		_unitCombatEndListeners.Clear();
	}
}
