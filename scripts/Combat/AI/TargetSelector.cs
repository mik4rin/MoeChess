using System;
using System.Collections.Generic;
using Godot;

// Deterministic nearest-enemy targeting with taunt and load balancing.
public class TargetSelector
{
	private readonly UnitCombatAI _ai;

	// Pooled per-query buffers: candidates resolved once per FindTftTarget call
	private readonly List<UnitBase> _candidateBuffer = new();
	private readonly List<int> _candidateDistBuffer = new();
	private readonly List<Vector2I> _candidateCoordBuffer = new();

	// Scratch path reused by congestion comparisons (no per-call allocation)
	private readonly List<Vector2I> _pathScratch = new();
	private static readonly Comparison<(UnitBase u, Vector2I goalHex, int dist)> _candidateDistComparison = (a, b) => a.dist.CompareTo(b.dist);
	private readonly List<(UnitBase u, Vector2I goalHex, int dist)> _candidateScratch = new(16);

	public TargetSelector(UnitCombatAI ai)
	{
		_ai = ai;
	}

	// Pick taunter or nearest valid enemy (ties: distance, HP, instance ID).
	public UnitBase FindTftTarget(Vector2I fromCoord, UnitBase excludeUnit = null, bool requireReachable = false, int maxDist = int.MaxValue,
		IReadOnlyDictionary<UnitBase, int> targeterCounts = null, int slack = 0, int softCap = int.MaxValue, bool requireFreeFirstStep = false)
	{
		var unit = _ai.Unit;
		if (unit == null || unit.CurrentState != UnitState.OnField) return null;
		if (fromCoord.X < 0) fromCoord = _ai.GetGridCoord();
		if (fromCoord.X < 0) return null;

		// Prioritize living targetable taunter first
		if (unit.Taunter != null)
		{
			if (_ai.CanUnitBeTargeted(unit.Taunter) && _ai.IsEnemyToUnit(unit.Taunter) && (excludeUnit == null || unit.Taunter != excludeUnit))
			{
				Vector2I taunterHex = UnitCombatAI.GetLiveTargetHex(unit.Taunter);
				bool withinDistLimit = maxDist == int.MaxValue || (taunterHex.X >= 0 && HexBattleGrid.HexDistance(fromCoord, taunterHex) <= maxDist);
				if (withinDistLimit)
				{
					if (!requireReachable || _ai.IsEnemyInAttackRange(unit.Taunter) || _ai.IsTargetReachable(unit.Taunter, requireFreeFirstStep))
					{
						return unit.Taunter;
					}
					unit.Taunter = null;
				}
			}
			else
			{
				unit.Taunter = null;
			}
		}

		var allUnits = _ai.GetCandidateUnits();
		int count = allUnits.Count;
		if (count == 0)
		{
			allUnits = UnitBase.AllUnits;
			count = allUnits.Count;
		}
		if (count == 0) return null;

		// Collect valid enemy candidates and compute hex distance once
		var candidates = _candidateBuffer;
		var dists = _candidateDistBuffer;
		var coords = _candidateCoordBuffer;
		candidates.Clear();
		dists.Clear();
		coords.Clear();
		int minDist = int.MaxValue;
		for (int i = 0; i < count; i++)
		{
			var u = allUnits[i];
			if (u == null || u == unit) continue;
			if (excludeUnit != null && u == excludeUnit) continue;
			if (!_ai.CanUnitBeTargeted(u)) continue;
			if (!_ai.IsEnemyToUnit(u)) continue;

			Vector2I enemyCoord = u.CombatAI != null ? UnitCombatAI.GetLiveTargetHex(u) : new Vector2I(-1, -1);
			if (enemyCoord.X < 0 && u.CombatAI != null) enemyCoord = u.CombatAI.CurrentGridCoord;
			if (enemyCoord.X < 0) continue;

			int d = HexBattleGrid.HexDistance(fromCoord, enemyCoord);
			if (maxDist != int.MaxValue && d > maxDist) continue;

			candidates.Add(u);
			dists.Add(d);
			coords.Add(enemyCoord);
			if (d < minDist) minDist = d;
		}
		if (minDist == int.MaxValue) return null;

		if (requireReachable && targeterCounts == null && candidates.Count > 1 && HexBattleGrid.Instance != null)
		{
			// Insertion-sort (candidates, dists, coords) in-place by (dist, hp, id) ascending
			for (int i = 1; i < candidates.Count; i++)
			{
				var keyUnit = candidates[i];
				int keyDist = dists[i];
				var keyCoord = coords[i];
				int keyHp = keyUnit.Stats.health_current;
				ulong keyId = (ulong)(keyUnit.NetworkInstanceId > 0 ? keyUnit.NetworkInstanceId : (int)(keyUnit.GetInstanceId() & 0x7FFFFFFF));

				int j = i - 1;
				while (j >= 0)
				{
					var curUnit = candidates[j];
					int curDist = dists[j];
					bool moveRight = false;
					if (keyDist < curDist) moveRight = true;
					else if (keyDist == curDist)
					{
						int curHp = curUnit.Stats.health_current;
						if (keyHp < curHp) moveRight = true;
						else if (keyHp == curHp)
						{
							ulong curId = (ulong)(curUnit.NetworkInstanceId > 0 ? curUnit.NetworkInstanceId : (int)(curUnit.GetInstanceId() & 0x7FFFFFFF));
							if (keyId < curId) moveRight = true;
						}
					}
					if (!moveRight) break;
					candidates[j + 1] = curUnit;
					dists[j + 1] = curDist;
					coords[j + 1] = coords[j];
					j--;
				}
				candidates[j + 1] = keyUnit;
				dists[j + 1] = keyDist;
				coords[j + 1] = keyCoord;
			}

			const int totalCells = HexMath.TotalRows * HexMath.TotalCols;
			Span<float> minCostAny = stackalloc float[totalCells];
			Span<float> minCostFreeFirst = stackalloc float[totalCells];
			HexBattleGrid.Instance.ComputeReachableCosts(fromCoord, unit, minCostAny, minCostFreeFirst);
			Span<float> costMap = requireFreeFirstStep ? minCostFreeFirst : minCostAny;

			int effRange = _ai.GetEffectiveRange();
			for (int i = 0; i < candidates.Count; i++)
			{
				var u = candidates[i];
				if (_ai.IsEnemyInAttackRange(u)) return u;

				var enemyCoord = coords[i];
				if (!HexMath.IsInBounds(enemyCoord)) continue;
				int targetIdx = enemyCoord.X * HexMath.TotalCols + enemyCoord.Y;
				int dist = dists[i];
				float initialH = Math.Max(0, dist - effRange);
				float maxAllowedG = Math.Max(initialH + CombatTuning.PathDetourFlatBonus, initialH * CombatTuning.PathDetourMultiplier);

				bool hasReachableHex = false;
				for (int cellIdx = 0; cellIdx < totalCells; cellIdx++)
				{
					if (HexMath._distMatrix[cellIdx, targetIdx] <= effRange && costMap[cellIdx] <= maxAllowedG)
					{
						hasReachableHex = true;
						break;
					}
				}
				if (!hasReachableHex) continue;

				if (!requireFreeFirstStep) return u;
				if (_ai.IsTargetReachable(u, requireFreeFirstStep: true)) return u;
			}
			return null;
		}

		// Rank by cap, load within slack window, hex distance, HP, then ID
		int windowLimit = minDist + (targeterCounts != null ? Math.Max(0, slack) : 0);
		UnitBase bestEnemy = null;
		int bestDist = int.MaxValue;
		int bestHp = int.MaxValue;
		ulong bestId = ulong.MaxValue;
		int bestTargeters = int.MaxValue;
		bool bestOverCap = false;

		for (int i = 0; i < candidates.Count; i++)
		{
			var u = candidates[i];
			int dist = dists[i];
			if (!requireReachable && dist > windowLimit) continue;
			if (requireReachable && !_ai.IsEnemyInAttackRange(u) && !_ai.IsTargetReachable(u, requireFreeFirstStep)) continue;

			int targeters = 0;
			if (targeterCounts != null && targeterCounts.TryGetValue(u, out int c)) targeters = c;
			bool overCap = targeterCounts != null && targeters >= softCap;

			int hp = u.Stats.health_current;
			ulong id = (ulong)(u.NetworkInstanceId > 0 ? u.NetworkInstanceId : (int)(u.GetInstanceId() & 0x7FFFFFFF));

			bool isBetter = false;
			if (bestEnemy == null) isBetter = true;
			else if (overCap != bestOverCap) isBetter = !overCap;
			else if (targeterCounts != null && targeters != bestTargeters) isBetter = targeters < bestTargeters;
			else if (dist < bestDist) isBetter = true;
			else if (dist == bestDist)
			{
				if (hp < bestHp) isBetter = true;
				else if (hp == bestHp && id < bestId) isBetter = true;
			}

			if (isBetter)
			{
				bestTargeters = targeters;
				bestOverCap = overCap;
				bestDist = dist;
				bestHp = hp;
				bestId = id;
				bestEnemy = u;
			}
		}

		return bestEnemy;
	}

	// Pick reachable enemy with minimal path detour (ties: dist, HP, ID).
	public UnitBase FindLeastCongestedTarget(Vector2I fromCoord, int effRange)
	{
		var unit = _ai.Unit;
		if (unit == null || unit.CurrentState != UnitState.OnField || HexBattleGrid.Instance == null) return null;
		if (fromCoord.X < 0) fromCoord = _ai.GetGridCoord();
		if (fromCoord.X < 0) return null;

		var allUnits = _ai.GetCandidateUnits();
		int count = allUnits.Count;
		if (count == 0)
		{
			allUnits = UnitBase.AllUnits;
			count = allUnits.Count;
		}
		if (count == 0) return null;

		UnitBase bestEnemy = null;
		bool bestReachesRange = false;
		int bestDetour = int.MaxValue;
		int bestDist = int.MaxValue;
		int bestHp = int.MaxValue;
		ulong bestId = ulong.MaxValue;
		int bestPathSteps = int.MaxValue;

		_candidateScratch.Clear();
		for (int i = 0; i < count; i++)
		{
			var u = allUnits[i];
			if (u == null || u == unit) continue;
			if (!_ai.CanUnitBeTargeted(u)) continue;
			if (!_ai.IsEnemyToUnit(u)) continue;
			if (u.CombatAI == null) continue;

			Vector2I goalHex = UnitCombatAI.GetLiveTargetHex(u);
			if (goalHex.X < 0) continue;

			int d = HexBattleGrid.HexDistance(fromCoord, goalHex);
			_candidateScratch.Add((u, goalHex, d));
		}

		if (_candidateScratch.Count == 0) return null;

		// Sort candidates by HexDistance ascending so we test closest enemies first
		_candidateScratch.Sort(_candidateDistComparison);

		for (int i = 0; i < _candidateScratch.Count; i++)
		{
			var (u, goalHex, dist) = _candidateScratch[i];

			// Stop once a zero-detour target beats all remaining straight-line dists
			if (bestEnemy != null && bestReachesRange && bestDetour == 0)
			{
				int minStepsForNext = Math.Max(0, dist - effRange);
				if (bestPathSteps <= minStepsForNext && dist > bestDist)
				{
					break;
				}
			}

			var path = _pathScratch;
			path.Clear();
			if (!HexBattleGrid.Instance.FindPathToRangeInternal(fromCoord, goalHex, effRange, unit, path)) continue;
			if (path.Count == 0) continue;

			int directSteps = Math.Max(0, dist - effRange);
			int detour = Math.Max(0, path.Count - 1 - directSteps);
			bool reachesRange = HexBattleGrid.HexDistance(path[path.Count - 1], goalHex) <= effRange;
			int pathSteps = path.Count - 1;

			int hp = u.Stats.health_current;
			ulong id = (ulong)(u.NetworkInstanceId > 0 ? u.NetworkInstanceId : (int)(u.GetInstanceId() & 0x7FFFFFFF));

			bool isBetter = false;
			if (bestEnemy == null) isBetter = true;
			else if (reachesRange != bestReachesRange) isBetter = reachesRange;
			else if (detour != bestDetour) isBetter = detour < bestDetour;
			else if (dist != bestDist) isBetter = dist < bestDist;
			else if (hp < bestHp) isBetter = true;
			else if (hp == bestHp && id < bestId) isBetter = true;

			if (isBetter)
			{
				bestReachesRange = reachesRange;
				bestDetour = detour;
				bestDist = dist;
				bestHp = hp;
				bestId = id;
				bestEnemy = u;
				bestPathSteps = pathSteps;
			}
		}

		return bestEnemy;
	}

	public UnitBase FindReachableTftTarget(Vector2I fromCoord, UnitBase excludeUnit = null)
	{
		var freeTarget = FindTftTarget(fromCoord, excludeUnit, requireReachable: true, requireFreeFirstStep: true);
		if (freeTarget != null) return freeTarget;
		return FindTftTarget(fromCoord, excludeUnit, requireReachable: true, requireFreeFirstStep: false);
	}

	public UnitBase FindEnemyInRange(int range)
	{
		return FindEnemyInRangeFromCoord(_ai.GetGridCoord(), range);
	}

	public UnitBase FindEnemyInRangeFromCoord(Vector2I fromCoord, int range)
	{
		// Reuse TFT targeting capped to hex distance <= range
		return FindTftTarget(fromCoord, maxDist: range);
	}

	// Retarget to a closer reachable enemy encountered while approaching.
	public UnitBase FindCloserEncounterTarget(Vector2I fromCoord, UnitBase currentTarget, int effRange)
	{
		var unit = _ai.Unit;
		if (unit == null || unit.CurrentState != UnitState.OnField) return null;
		if (unit.Taunter != null) return null;
		if (currentTarget == null || !_ai.CanUnitBeTargeted(currentTarget) || !_ai.IsEnemyToUnit(currentTarget)) return null;
		if (fromCoord.X < 0) fromCoord = _ai.GetGridCoord();
		if (fromCoord.X < 0) return null;

		Vector2I currentTargetHex = UnitCombatAI.GetLiveTargetHex(currentTarget);
		if (currentTargetHex.X < 0 && currentTarget.CombatAI != null) currentTargetHex = currentTarget.CombatAI.CurrentGridCoord;
		if (currentTargetHex.X < 0) return null;

		int currentDist = HexBattleGrid.HexDistance(fromCoord, currentTargetHex);
		// Must be targeting someone far (strictly beyond attack/effective range)
		if (currentDist <= effRange) return null;

		// 1. Prioritize any valid enemy already in attack range
		UnitBase inRangeEnemy = FindEnemyInRangeFromCoord(fromCoord, effRange);
		if (inRangeEnemy != null && inRangeEnemy != currentTarget && _ai.CanUnitBeTargeted(inRangeEnemy) && _ai.IsEnemyToUnit(inRangeEnemy))
		{
			return inRangeEnemy;
		}

		// 2. Otherwise search for any reachable enemy strictly closer than currentDist
		int maxDist = currentDist - 1;
		if (maxDist < 1) return null;

		UnitBase closer = FindTftTarget(fromCoord, excludeUnit: currentTarget, requireReachable: true, maxDist: maxDist, requireFreeFirstStep: true);
		if (closer == null)
		{
			closer = FindTftTarget(fromCoord, excludeUnit: currentTarget, requireReachable: true, maxDist: maxDist, requireFreeFirstStep: false);
		}

		if (closer != null && closer != currentTarget)
		{
			Vector2I closerHex = UnitCombatAI.GetLiveTargetHex(closer);
			if (closerHex.X < 0 && closer.CombatAI != null) closerHex = closer.CombatAI.CurrentGridCoord;
			if (closerHex.X >= 0)
			{
				int closerDist = HexBattleGrid.HexDistance(fromCoord, closerHex);
				if (closerDist < currentDist)
				{
					return closer;
				}
			}
		}

		return null;
	}

	public UnitBase FindOptimalEnemy() => FindTftTarget(_ai.GetGridCoord());
	public UnitBase FindOptimalEnemyFromCoord(Vector2I fromCoord) => FindTftTarget(fromCoord);
	public UnitBase FindNearestEnemy() => FindTftTarget(_ai.GetGridCoord());
	public UnitBase FindNearestEnemyFromCoord(Vector2I fromCoord) => FindTftTarget(fromCoord);
}
