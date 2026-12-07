using System;
using System.Collections.Generic;
using Godot;

namespace MoeChess.Combat.Determinism
{
	// Deterministic 30 Hz clock for combat timers, lifetimes, and abilities.
	public static class CombatTickScheduler
	{
		private sealed class ScheduledTask
		{
			public int Handle;
			public long ExecuteTick;
			public int IntervalTicks;
			public Action Callback;
			public UnitBase Owner;
			public bool RequireOwnerAlive;
			public bool RequireOwnerValid;
			public bool Cancelled;
		}

		private static readonly List<ScheduledTask> _tasks = new(128);
		private static readonly List<ScheduledTask> _pendingTasks = new(32);
		private static readonly List<ScheduledTask> _dueBuffer = new(32);
		private static readonly List<AbilityInstance> _activeAbilities = new(32);
		private static readonly List<AbilityInstance> _abilityBuffer = new(32);
		private static int _nextHandle = 1;
		private static bool _isTicking;

		private static readonly Comparison<ScheduledTask> _dueOrderComparison = (a, b) =>
		{
			int c = a.ExecuteTick.CompareTo(b.ExecuteTick);
			return c != 0 ? c : a.Handle.CompareTo(b.Handle);
		};

		public static bool IsSimulationActive =>
			CombatSimulationController.Instance != null
			&& CombatSimulationController.Instance.IsSimulating
			&& CombatSimulationController.Instance.IsCombatPhase;

		public static long CurrentTick => CombatSimulationController.CurrentTick;

		public static int SecondsToTicks(float seconds)
		{
			if (seconds <= 0f) return 0;
			return Math.Max(1, Mathf.RoundToInt(seconds * CombatTuning.SimulationTickRate));
		}

		public static double GetDeterministicTimeSeconds()
		{
			if (IsSimulationActive)
			{
				return CurrentTick * (double)CombatTuning.SimulationTickInterval;
			}
			return Time.GetTicksMsec() / 1000.0;
		}

		public static int ScheduleDelay(
			float delaySeconds,
			Action callback,
			UnitBase owner = null,
			bool requireOwnerAlive = false,
			bool requireOwnerValid = true)
		{
			if (callback == null) return 0;
			int ticks = SecondsToTicks(delaySeconds);
			if (ticks <= 0)
			{
				if (IsOwnerEligible(owner, requireOwnerAlive, requireOwnerValid))
				{
					callback();
				}
				return 0;
			}
			return ScheduleDelayTicks(ticks, callback, owner, requireOwnerAlive, requireOwnerValid);
		}

		public static int ScheduleDelayTicks(
			int delayTicks,
			Action callback,
			UnitBase owner = null,
			bool requireOwnerAlive = false,
			bool requireOwnerValid = true)
		{
			if (callback == null) return 0;
			if (delayTicks <= 0)
			{
				if (IsOwnerEligible(owner, requireOwnerAlive, requireOwnerValid))
				{
					callback();
				}
				return 0;
			}

			var task = new ScheduledTask
			{
				Handle = _nextHandle++,
				ExecuteTick = CurrentTick + delayTicks,
				IntervalTicks = 0,
				Callback = callback,
				Owner = owner,
				RequireOwnerAlive = requireOwnerAlive,
				RequireOwnerValid = requireOwnerValid
			};
			EnqueueTask(task);
			return task.Handle;
		}

		public static int SchedulePeriodic(
			float intervalSeconds,
			Action callback,
			UnitBase owner = null,
			bool requireOwnerAlive = true,
			bool requireOwnerValid = true)
		{
			if (callback == null || intervalSeconds <= 0f) return 0;
			int intervalTicks = SecondsToTicks(intervalSeconds);
			var task = new ScheduledTask
			{
				Handle = _nextHandle++,
				ExecuteTick = CurrentTick + intervalTicks,
				IntervalTicks = intervalTicks,
				Callback = callback,
				Owner = owner,
				RequireOwnerAlive = requireOwnerAlive,
				RequireOwnerValid = requireOwnerValid
			};
			EnqueueTask(task);
			return task.Handle;
		}

		public static void Cancel(int handle)
		{
			if (handle <= 0) return;
			for (int i = 0; i < _tasks.Count; i++)
			{
				if (_tasks[i].Handle == handle)
				{
					_tasks[i].Cancelled = true;
					return;
				}
			}
			for (int i = 0; i < _pendingTasks.Count; i++)
			{
				if (_pendingTasks[i].Handle == handle)
				{
					_pendingTasks[i].Cancelled = true;
					return;
				}
			}
		}

		public static void CancelForOwner(UnitBase owner)
		{
			if (owner == null) return;
			for (int i = 0; i < _tasks.Count; i++)
			{
				if (ReferenceEquals(_tasks[i].Owner, owner))
				{
					_tasks[i].Cancelled = true;
				}
			}
			for (int i = 0; i < _pendingTasks.Count; i++)
			{
				if (ReferenceEquals(_pendingTasks[i].Owner, owner))
				{
					_pendingTasks[i].Cancelled = true;
				}
			}
		}

		public static void RegisterAbility(AbilityInstance ability)
		{
			if (ability != null && GodotObject.IsInstanceValid(ability) && !_activeAbilities.Contains(ability))
			{
				_activeAbilities.Add(ability);
			}
		}

		public static void UnregisterAbility(AbilityInstance ability)
		{
			if (ability != null)
			{
				_activeAbilities.Remove(ability);
			}
		}

		public static void Tick(long currentTick, float dt)
		{
			FlushPending();

			_isTicking = true;
			try
			{
				_dueBuffer.Clear();
				for (int i = _tasks.Count - 1; i >= 0; i--)
				{
					var t = _tasks[i];
					if (t.Cancelled || !IsOwnerEligible(t.Owner, t.RequireOwnerAlive, t.RequireOwnerValid))
					{
						_tasks.RemoveAt(i);
						continue;
					}
					if (t.ExecuteTick <= currentTick)
					{
						_dueBuffer.Add(t);
						if (t.IntervalTicks > 0)
						{
							t.ExecuteTick = currentTick + t.IntervalTicks;
						}
						else
						{
							_tasks.RemoveAt(i);
						}
					}
				}

				if (_dueBuffer.Count > 1)
				{
					_dueBuffer.Sort(_dueOrderComparison);
				}

				for (int i = 0; i < _dueBuffer.Count; i++)
				{
					var t = _dueBuffer[i];
					if (t.Cancelled || !IsOwnerEligible(t.Owner, t.RequireOwnerAlive, t.RequireOwnerValid))
					{
						t.Cancelled = true;
						continue;
					}
					t.Callback?.Invoke();
				}
				_dueBuffer.Clear();

				_abilityBuffer.Clear();
				_abilityBuffer.AddRange(_activeAbilities);
				for (int i = 0; i < _abilityBuffer.Count; i++)
				{
					var ability = _abilityBuffer[i];
					if (ability == null || !GodotObject.IsInstanceValid(ability) || ability.IsQueuedForDeletion())
					{
						_activeAbilities.Remove(ability);
						continue;
					}
					if (!_activeAbilities.Contains(ability)) continue;
					ability.StepDeterministicTick(dt);
				}
				_abilityBuffer.Clear();
			}
			finally
			{
				_dueBuffer.Clear();
				_abilityBuffer.Clear();
				_isTicking = false;
				FlushPending();
			}
		}

		public static void ResetForNewCombat()
		{
			Clear();
			_nextHandle = 1;
		}

		public static void Clear()
		{
			_tasks.Clear();
			_pendingTasks.Clear();
			_dueBuffer.Clear();
			for (int i = _activeAbilities.Count - 1; i >= 0; i--)
			{
				var ability = _activeAbilities[i];
				if (ability != null && GodotObject.IsInstanceValid(ability) && !ability.IsQueuedForDeletion())
				{
					ability.QueueFree();
				}
			}
			_activeAbilities.Clear();
		}

		public static int ActiveTaskCount => _tasks.Count + _pendingTasks.Count;
		public static int ActiveAbilityCount => _activeAbilities.Count;

		private static void EnqueueTask(ScheduledTask task)
		{
			if (_isTicking) _pendingTasks.Add(task);
			else _tasks.Add(task);
		}

		private static void FlushPending()
		{
			if (_pendingTasks.Count == 0) return;
			for (int i = 0; i < _pendingTasks.Count; i++)
			{
				if (!_pendingTasks[i].Cancelled)
				{
					_tasks.Add(_pendingTasks[i]);
				}
			}
			_pendingTasks.Clear();
		}

		private static bool IsOwnerEligible(UnitBase owner, bool requireAlive, bool requireValid)
		{
			if (owner == null) return true;
			if (requireValid && (!GodotObject.IsInstanceValid(owner) || owner.IsQueuedForDeletion()))
			{
				return false;
			}
			if (requireAlive)
			{
				if (!GodotObject.IsInstanceValid(owner) || owner.IsQueuedForDeletion()) return false;
				if (owner.Stats == null || owner.Stats.IsDead || owner.CurrentState != UnitState.OnField) return false;
			}
			return true;
		}
	}
}
