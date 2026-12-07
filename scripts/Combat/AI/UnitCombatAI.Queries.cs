using System;
using System.Collections.Generic;
using Godot;

public partial class UnitCombatAI
{
	public int GetEffectiveRange()
	{
		bool hasFullMana = Unit != null && Unit.Stats != null && Unit.Stats.mana_total > 0 && Unit.Stats.mana_current >= Unit.Stats.mana_total;
		bool wantsCast = _isCastQueued || hasFullMana;
		if (wantsCast && Unit?.Ability != null && Unit.Ability.Range > 0.05f)
		{
			return Math.Max(1, (int)Math.Round(Unit.Ability.Range));
		}
		return Unit?.Stats != null ? Math.Max(1, Unit.Stats.range) : 1;
	}

	public static Vector2I GetLiveTargetHex(UnitBase target)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.Stats == null || target.Stats.IsDead)
			return new Vector2I(-1, -1);

		var ai = target.CombatAI;
		if (ai == null) return new Vector2I(-1, -1);

		// Use StepTargetCoord when the target is actively moving
		if (ai.IsMovingStep && ai.StepTargetCoord.X >= 0)
		{
			return ai.StepTargetCoord;
		}

		if (ai.CurrentGridCoord.X >= 0)
		{
			return ai.CurrentGridCoord;
		}

		if (HexBattleGrid.Instance != null && target.IsInsideTree())
		{
			return HexBattleGrid.Instance.WorldToGrid(target.GlobalPosition, target.BoardId);
		}

		return ai.GetGridCoord();
	}

	public Vector2I GetGridCoord()
	{
		if (Unit == null || Unit.CurrentState != UnitState.OnField) return new Vector2I(-1, -1);
		if (IsCombatActive && CurrentGridCoord.X >= 0) return CurrentGridCoord;

		Vector2I coord = new Vector2I(-1, -1);
		if (HexBattleGrid.Instance != null && Unit.IsInsideTree() && Unit.GlobalPosition != Vector3.Zero)
		{
			coord = HexBattleGrid.Instance.WorldToGrid(Unit.GlobalPosition, Unit.BoardId);
		}
		if (coord.X < 0 && Unit.HexCoord.X >= 0)
		{
			if (Unit.HexCoord.X >= 4)
			{
				coord = Unit.HexCoord;
			}
			else
			{
				coord = Unit.IsEnemyUnit
					? new Vector2I(3 - Unit.HexCoord.X, Unit.HexCoord.Y)
					: new Vector2I(Unit.HexCoord.X + 4, Unit.HexCoord.Y);
			}
		}
		if (coord.X < 0 && CurrentGridCoord.X >= 0)
		{
			coord = CurrentGridCoord;
		}

		if (IsCombatActive)
		{
			CurrentGridCoord = coord;
		}
		return coord;
	}

	// Sorts units by row (0..7), col (0..8), then InstanceId.
	public static int CompareUnitsByGridReadingOrder(UnitCombatAI a, UnitCombatAI b)
	{
		if (a == null && b == null) return 0;
		if (a == null) return 1;
		if (b == null) return -1;
		var coordA = a.GetGridCoord();
		var coordB = b.GetGridCoord();
		int rowA = coordA.X >= 0 ? coordA.X : int.MaxValue;
		int rowB = coordB.X >= 0 ? coordB.X : int.MaxValue;
		int cmpRow = rowA.CompareTo(rowB);
		if (cmpRow != 0) return cmpRow;

		int colA = coordA.Y >= 0 ? coordA.Y : int.MaxValue;
		int colB = coordB.Y >= 0 ? coordB.Y : int.MaxValue;
		int cmpCol = colA.CompareTo(colB);
		if (cmpCol != 0) return cmpCol;

		int idA = a.Unit != null ? (a.Unit.NetworkInstanceId > 0 ? a.Unit.NetworkInstanceId : (int)(a.Unit.GetInstanceId() & 0x7FFFFFFF)) : 0;
		int idB = b.Unit != null ? (b.Unit.NetworkInstanceId > 0 ? b.Unit.NetworkInstanceId : (int)(b.Unit.GetInstanceId() & 0x7FFFFFFF)) : 0;
		return idA.CompareTo(idB);
	}

	public static int CompareUnitsByGridReadingOrder(UnitBase a, UnitBase b)
	{
		if (a == null && b == null) return 0;
		if (a == null) return 1;
		if (b == null) return -1;
		var coordA = a.CombatAI != null ? a.CombatAI.GetGridCoord() : (a.HexCoord.X >= 0 ? new Vector2I(a.IsEnemyUnit ? (3 - a.HexCoord.X) : (a.HexCoord.X + 4), a.HexCoord.Y) : new Vector2I(-1, -1));
		var coordB = b.CombatAI != null ? b.CombatAI.GetGridCoord() : (b.HexCoord.X >= 0 ? new Vector2I(b.IsEnemyUnit ? (3 - b.HexCoord.X) : (b.HexCoord.X + 4), b.HexCoord.Y) : new Vector2I(-1, -1));
		int rowA = coordA.X >= 0 ? coordA.X : int.MaxValue;
		int rowB = coordB.X >= 0 ? coordB.X : int.MaxValue;
		int cmpRow = rowA.CompareTo(rowB);
		if (cmpRow != 0) return cmpRow;

		int colA = coordA.Y >= 0 ? coordA.Y : int.MaxValue;
		int colB = coordB.Y >= 0 ? coordB.Y : int.MaxValue;
		int cmpCol = colA.CompareTo(colB);
		if (cmpCol != 0) return cmpCol;

		int idA = a.NetworkInstanceId > 0 ? a.NetworkInstanceId : (int)(a.GetInstanceId() & 0x7FFFFFFF);
		int idB = b.NetworkInstanceId > 0 ? b.NetworkInstanceId : (int)(b.GetInstanceId() & 0x7FFFFFFF);
		return idA.CompareTo(idB);
	}

	public bool IsEnemyInAttackRange(UnitBase enemy)
	{
		if (!IsTargetValid(enemy) || enemy.CombatAI == null) return false;
		if (Unit == null || Unit.CurrentState != UnitState.OnField) return false;

		Vector2I myCoord = GetGridCoord();
		if (myCoord.X < 0) return false;
		int range = Unit.Stats.range;

		Vector2I enemyCoord = enemy.CombatAI.CurrentGridCoord;
		if (enemyCoord.X < 0)
		{
			enemyCoord = enemy.CombatAI.GetGridCoord();
		}

		if (enemyCoord.X >= 0)
		{
			if (HexBattleGrid.HexDistance(myCoord, enemyCoord) > range) return false;

			// If enemy is actively stepping away, verify destination is also within range
			if (enemy.CombatAI.IsMovingStep && enemy.CombatAI.StepTargetCoord.X >= 0)
			{
				if (HexBattleGrid.HexDistance(myCoord, enemy.CombatAI.StepTargetCoord) > range)
				{
					return false;
				}
			}

			return true;
		}

		return false;
	}

	public bool CanUnitBeTargeted(UnitBase u)
	{
		if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) return false;
		if (u.Stats == null || u.Stats.IsDead || u.Stats.health_current <= 0) return false;
		if (u.CurrentState != UnitState.OnField || u.CombatAI == null) return false;
		if (!u.IsInteractable || !u.Stats.CanBeTargeted) return false;
		if (u.Stats.HasStatus("untargetable") || u.Stats.HasStatus("invisible") || u.Stats.HasStatus("reviving")) return false;
		return true;
	}

	public bool IsEnemyToUnit(UnitBase other)
	{
		if (other == null || other == Unit) return false;
		if (Unit == null) return false;
		// Board isolation check
		if (other.BoardId != Unit.BoardId && other.BoardId != 0 && Unit.BoardId != 0) return false;

		// Base enemy relationship
		bool baseEnemy = (other.IsEnemyUnit != Unit.IsEnemyUnit) 
			|| (other.OwningPlayerNumber != Unit.OwningPlayerNumber && other.OwningPlayerNumber > 0 && Unit.OwningPlayerNumber > 0);

		// Charm check: Charmed status inverts team allegiance
		bool meCharmed = Unit.Stats != null && (Unit.Stats.HasStatus("charmed") || Unit.Stats.HasStatus("charm"));
		bool otherCharmed = other.Stats != null && (other.Stats.HasStatus("charmed") || other.Stats.HasStatus("charm"));

		return baseEnemy ^ meCharmed ^ otherCharmed;
	}

	public bool IsTargetValid(UnitBase target)
	{
		return GameActions.IsValidCombatTarget(Unit, target);
	}

	// TargetSelector delegates preserving the public targeting API
	public UnitBase FindTftTarget(Vector2I fromCoord) => FindTftTarget(fromCoord, null, false, int.MaxValue, null, 0, int.MaxValue, false);

	public UnitBase FindTftTarget(Vector2I fromCoord, UnitBase excludeUnit = null, bool requireReachable = false, int maxDist = int.MaxValue,
		IReadOnlyDictionary<UnitBase, int> targeterCounts = null, int slack = 0, int softCap = int.MaxValue, bool requireFreeFirstStep = false)
		=> _targetSelector.FindTftTarget(fromCoord, excludeUnit, requireReachable, maxDist, targeterCounts, slack, softCap, requireFreeFirstStep);

	public UnitBase FindLeastCongestedTarget(Vector2I fromCoord, int effRange)
		=> _targetSelector.FindLeastCongestedTarget(fromCoord, effRange);

	public UnitBase FindReachableTftTarget(Vector2I fromCoord, UnitBase excludeUnit = null)
		=> _targetSelector.FindReachableTftTarget(fromCoord, excludeUnit);

	public UnitBase FindCloserEncounterTarget(Vector2I fromCoord, UnitBase currentTarget, int effRange)
		=> _targetSelector.FindCloserEncounterTarget(fromCoord, currentTarget, effRange);

	public UnitBase FindEnemyInRange(int range) => _targetSelector.FindEnemyInRange(range);

	public UnitBase FindEnemyInRangeFromCoord(Vector2I fromCoord, int range) => _targetSelector.FindEnemyInRangeFromCoord(fromCoord, range);

	public UnitBase FindOptimalEnemy() => _targetSelector.FindOptimalEnemy();

	public UnitBase FindOptimalEnemyFromCoord(Vector2I fromCoord) => _targetSelector.FindOptimalEnemyFromCoord(fromCoord);

	public UnitBase FindNearestEnemy() => _targetSelector.FindNearestEnemy();

	public UnitBase FindNearestEnemyFromCoord(Vector2I fromCoord) => _targetSelector.FindNearestEnemyFromCoord(fromCoord);

	private void FindUnitsRecursive(Node node, List<UnitBase> list)
	{
		if (OptimizationConfig.Enabled)
		{
			for (int i = 0; i < UnitBase.AllUnits.Count; i++)
			{
				var u = UnitBase.AllUnits[i];
				if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion())
				{
					list.Add(u);
				}
			}
			return;
		}

		if (node is UnitBase unit && GodotObject.IsInstanceValid(unit) && !unit.IsQueuedForDeletion())
		{
			list.Add(unit);
		}
		foreach (var child in node.GetChildren())
		{
			FindUnitsRecursive(child, list);
		}
	}
}


public partial class UnitCombatAI
{
	// Runs once at combat start to assign initial targets and direct paths.
	public static void DispatchInitialCombatPlanning(int boardId)
	{
		var boardUnits = new List<UnitCombatAI>();
		var allUnits = UnitBase.AllUnits;
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.Stats.IsDead 
				&& u.CurrentState == UnitState.OnField && (OptimizationConfig.Enabled ? u.BoardId == boardId : true) && u.CombatAI != null && u.CombatAI.IsCombatActive)
			{
				if (!OptimizationConfig.Enabled && u.BoardId != boardId) continue;
				boardUnits.Add(u.CombatAI);
			}
		}

		if (boardUnits.Count == 0) return;

		// 1. Register all board units on HexBattleGrid
		for (int i = 0; i < boardUnits.Count; i++)
		{
			var ai = boardUnits[i];
			var coord = ai.GetGridCoord();
			ai.CurrentGridCoord = coord;
			if (coord.X >= 0 && HexBattleGrid.Instance != null)
			{
				HexBattleGrid.Instance.SetUnitAt(coord, ai.Unit, boardId);
			}
		}

		// 2. Sort frontline-first, left-to-right within each row
		boardUnits.Sort(static (a, b) =>
		{
			int rowA = a.CurrentGridCoord.X;
			int rowB = b.CurrentGridCoord.X;
			bool aEnemy = a.Unit.IsEnemyUnit;
			bool bEnemy = b.Unit.IsEnemyUnit;
			if (aEnemy != bEnemy) return aEnemy ? -1 : 1;
			// For enemy units (rows 0..3), row 3 is front, row 0 is back (descending order)
			if (aEnemy)
			{
				if (rowA != rowB) return rowB.CompareTo(rowA);
			}
			else
			{
				// For player units (rows 4..7), row 4 is front, row 7 is back (ascending order)
				if (rowA != rowB) return rowA.CompareTo(rowB);
			}
			int colA = a.CurrentGridCoord.Y;
			int colB = b.CurrentGridCoord.Y;
			if (colA != colB) return colA.CompareTo(colB);
			int idA = a.Unit != null ? (a.Unit.NetworkInstanceId > 0 ? a.Unit.NetworkInstanceId : (int)(a.Unit.GetInstanceId() & 0x7FFFFFFF)) : 0;
			int idB = b.Unit != null ? (b.Unit.NetworkInstanceId > 0 ? b.Unit.NetworkInstanceId : (int)(b.Unit.GetInstanceId() & 0x7FFFFFFF)) : 0;
			return idA.CompareTo(idB);
		});

		// 3. Assign nearest enemy by distance, HP, then instance id
		for (int i = 0; i < boardUnits.Count; i++)
		{
			var ai = boardUnits[i];
			// Stationary non-attackers (e.g. Target Dummy) never path
			if (ai.Unit?.Stats != null && ai.Unit.Stats.ms <= 0.001f && ai.Unit.Stats.atk_dmg <= 0)
			{
				ai.AIState = CombatAIState.Idle;
				ai.CurrentTarget = null;
				ai.ClearCachedPath();
				continue;
			}

			var target = ai.FindTftTarget(ai.CurrentGridCoord);
			ai.CurrentTarget = target;
			ai._unreachableTargetChecks = 0;
			ai._unreachableTarget = null;
			ai.ClearCachedPath();

			if (target != null)
			{
				// Already in range: attack immediately without moving
				if (ai.IsEnemyInAttackRange(target))
				{
					ai.AIState = CombatAIState.Attacking;
					ai.SmoothTurnTowards(target.GlobalPosition, 1.0f);
				}
				else if (ai.Unit?.Stats != null && ai.Unit.Stats.ms <= 0.001f)
				{
					ai.AIState = CombatAIState.Idle;
					ai.SmoothTurnTowards(target.GlobalPosition, 1.0f);
				}
				else
				{
					ai.AIState = CombatAIState.Scout;
					ai.SmoothTurnTowards(target.GlobalPosition, 1.0f);
				}
			}
		}

		// 4. Initial paths: frontline reserves first, then backline
		var movingUnits = new List<UnitCombatAI>();
		for (int i = 0; i < boardUnits.Count; i++)
		{
			var ai = boardUnits[i];
			if (ai.AIState == CombatAIState.Scout && ai.CurrentTarget != null && (ai.Unit?.Stats == null || ai.Unit.Stats.ms > 0.001f))
			{
				movingUnits.Add(ai);
			}
		}

		// movingUnits preserves the frontline-first board order from step 2
		for (int i = 0; i < movingUnits.Count; i++)
		{
			var ai = movingUnits[i];
			Vector2I goalHex = GetLiveTargetHex(ai.CurrentTarget);
			if (goalHex.X < 0) goalHex = ai.CurrentTarget.CombatAI != null ? ai.CurrentTarget.CombatAI.GetGridCoord() : ai.CurrentTarget.HexCoord;
			int effRange = ai.GetEffectiveRange();

			// Ignore allies on initial dispatch; only enemies/reservations block.
			var grid = HexBattleGrid.Instance;
			if (grid != null)
			{
				var moverIsEnemy = ai.Unit.IsEnemyUnit;
				Func<Vector2I, bool> dispatchBlocked = (nb) =>
				{
					var blocker = grid.GetUnitAt(nb, boardId);
					if (blocker != null && blocker != ai.Unit && blocker.IsEnemyUnit != moverIsEnemy) return true;
					var reserver = grid.GetReserverAt(nb, boardId);
					return reserver != null && reserver != ai.Unit;
				};
				grid.FindPathToRangeInternal(ai.CurrentGridCoord, goalHex, effRange, ai.Unit, ai._cachedPath, dispatchBlocked, ignoreMoveSurcharge: true);
			}
			ai._pathIndex = 1;
			ai._lastPathTarget = ai.CurrentTarget;
			ai._lastTargetHex = goalHex;
			CombatPathLogger.LogPath(ai.Unit, ai.CurrentGridCoord, goalHex, ai.CurrentTarget, ai._cachedPath, effRange, "initial-dispatch");

			if (ai._cachedPath.Count > 1)
			{
				Vector2I nextHex = ai._cachedPath[1];
				if (nextHex != ai.CurrentGridCoord && HexBattleGrid.Instance != null)
				{
					if (HexBattleGrid.Instance.TryReserveHex(boardId, nextHex, ai.Unit))
					{
						ai._pathIndex = 2;
						ai.StartMovingToHex(nextHex);
					}
					// Keep cached path if blocked and wait for cell to clear
				}
			}
		}
	}
}
