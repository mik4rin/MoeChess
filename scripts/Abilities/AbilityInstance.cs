using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class AbilityInstance : Node
{
	public UnitBase Caster { get; private set; }
	public UnitBase SourceUnit => Caster;
	public bool CanCrit => Caster?.CanAbilityCrit ?? false;
	public AbilityData Ability { get; private set; }
	public UnitBase PrimaryTarget { get; private set; }
	public UnitBase TargetUnit => PrimaryTarget;
	public Vector3? TargetPoint { get; set; }
	public List<UnitBase> AffectedUnits { get; private set; } = new();

	public event Action CastFinished;
	public event Action<UnitBase, UnitBase> TargetRetargeted;

	public BeamEffect3D ActiveBeam { get; set; }
	public SpecialEffect ActiveVfx { get; set; }
	public List<SpecialEffect> ActiveEffects { get; } = new();

	private float _elapsed = 0f;
	private float _castDuration = CombatTuning.DefaultCastDuration;

	public void RegisterActiveEffect(SpecialEffect effect)
	{
		if (effect == null || !GodotObject.IsInstanceValid(effect)) return;
		if (effect is BeamEffect3D beam)
		{
			ActiveBeam = beam;
		}
		ActiveVfx = effect;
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
		if (ActiveVfx != null && GodotObject.IsInstanceValid(ActiveVfx) && !ActiveVfx.IsFinished)
		{
			ActiveVfx.Retarget(newTarget);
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

	private bool _castFinishedFired = false;
	private bool _targetsResolved = false;
	private readonly List<UnitBase> _rangeUnits = new();
	private readonly List<(UnitBase Unit, float Dist)> _rangeCandidates = new();

	public AbilityInstance() { }

	public AbilityInstance(UnitBase caster, AbilityData ability, UnitBase primaryTarget)
	{
		Caster = caster;
		Ability = ability;
		PrimaryTarget = primaryTarget;

		if (ability != null)
		{
			_castDuration = Mathf.Max(0.1f, ability.CastTime);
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
		}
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

		if (!_castFinishedFired && _elapsed >= _castDuration)
		{
			_castFinishedFired = true;
			CastFinished?.Invoke();
			CombatEvents.EmitAbilityCastFinished(Caster, Ability, PrimaryTarget, AffectedUnits);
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

		float aoeRange = Ability.Range > 0.05f ? Ability.Range : 3.0f;
		var boardUnits = UnitBase.GetUnitsForBoard(Caster.BoardId);
		if (boardUnits.Count > 0)
		{
			for (int i = 0; i < boardUnits.Count; i++)
			{
				var unit = boardUnits[i];
				if (IsValidAbilityTarget(unit))
				{
					float dist = GetDistanceToUnit(Caster, unit);
					if (dist <= aoeRange)
					{
						_rangeCandidates.Add((unit, dist));
					}
				}
			}
		}
		else
		{
			var parent = Caster.GetParent();
			if (parent == null) return _rangeUnits;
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
		if (Ability == null || !Ability.RequiresTarget || !Ability.IsChanneling) return;
		if (IsValidAbilityTarget(PrimaryTarget)) return;

		var nextTarget = FindEnemiesInAbilityRange().FirstOrDefault() ?? Caster.CombatAI?.FindNearestEnemy();
		if (!IsValidAbilityTarget(nextTarget)) return;

		var oldTarget = PrimaryTarget;
		PrimaryTarget = nextTarget;
		if (Caster.CombatAI != null)
		{
			Caster.CombatAI.CurrentTarget = nextTarget;
		}
		RetargetActiveEffects(nextTarget);
		TargetRetargeted?.Invoke(oldTarget, nextTarget);
	}

	public void EnsureTargetsResolved()
	{
		if (_targetsResolved) return;
		_targetsResolved = true;
		AffectedUnits.Clear();

		if (!Ability.RequiresTarget)
		{
			PrimaryTarget = null;
			return;
		}

		if (!IsValidAbilityTarget(PrimaryTarget))
		{
			var target = FindEnemiesInAbilityRange().FirstOrDefault() ?? Caster.CombatAI?.FindNearestEnemy();
			PrimaryTarget = IsValidAbilityTarget(target) ? target : null;
		}
	}
}
