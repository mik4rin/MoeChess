using System.Collections.Generic;
using Godot;

// Centralizes per-frame UnitCombatAI updates into one scene callback.
public partial class UnitCombatUpdateScheduler : Node
{
	private static readonly List<UnitCombatAI> ActiveUnits = new();
	private static readonly List<UnitCombatAI> TickBuffer = new(32);
	private static UnitCombatUpdateScheduler _instance;
	private static bool _creationQueued;

	public static void Register(UnitCombatAI unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;

		if (!ActiveUnits.Contains(unit))
		{
			ActiveUnits.Add(unit);
		}

		if (_instance != null && GodotObject.IsInstanceValid(_instance))
		{
			_instance.SetProcess(true);
			return;
		}

		if (_creationQueued) return;
		_creationQueued = true;
		_instance = new UnitCombatUpdateScheduler { Name = "UnitCombatUpdateScheduler" };
		unit.GetTree()?.Root?.CallDeferred(Node.MethodName.AddChild, _instance);
	}

	public override void _Ready()
	{
		SetProcess(ActiveUnits.Count > 0);
	}

	public override void _ExitTree()
	{
		if (ReferenceEquals(_instance, this))
		{
			_instance = null;
			_creationQueued = false;
		}
		ActiveUnits.Clear();
		base._ExitTree();
	}

	public static void Unregister(UnitCombatAI unit)
	{
		if (unit != null)
		{
			ActiveUnits.Remove(unit);
			if (ActiveUnits.Count == 0 && _instance != null && GodotObject.IsInstanceValid(_instance))
			{
				_instance.SetProcess(false);
			}
		}
	}

	public override void _Process(double delta)
	{
		if (ActiveUnits.Count == 0)
		{
			SetProcess(false);
			return;
		}

		// Skip fallback polling while 30 Hz combat simulation is active.
		if (CombatSimulationController.Instance != null
			&& CombatSimulationController.Instance.IsSimulating
			&& CombatSimulationController.Instance.IsCombatPhase)
		{
			return;
		}

		float dt = (float)delta;
		TickBuffer.Clear();
		TickBuffer.AddRange(ActiveUnits);
		try
		{
			for (int i = 0; i < TickBuffer.Count; i++)
			{
				UnitCombatAI unit = TickBuffer[i];
				if (unit == null || !GodotObject.IsInstanceValid(unit) || !unit.IsCombatActive)
				{
					ActiveUnits.Remove(unit);
					continue;
				}
				if (!ActiveUnits.Contains(unit)) continue;

				unit.ProcessScheduledFrame(dt);
			}
		}
		finally
		{
			TickBuffer.Clear();
		}

		if (ActiveUnits.Count == 0)
		{
			SetProcess(false);
		}
	}
}
