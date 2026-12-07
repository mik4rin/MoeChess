using System;
using System.Collections.Generic;
using Godot;

// A* hex pathfinding over the shared reservation table.
public class HexPathfinder
{
	private readonly HexReservationTable _table;

	public HexPathfinder(HexReservationTable table)
	{
		_table = table;
	}

	// A* pathfinding node
	public class AStarNode
	{
		public Vector2I Coord;
		public float G;
		public float H;
		public float F => G + H;
		public AStarNode Parent;
	}

	// Zero-alloc A* on 8x9 hex grid respecting occupancy and reservations.
	public bool FindPathToRangeInternal(Vector2I start, Vector2I targetCoord, int attackRange, UnitBase unit, List<Vector2I> outPath, Func<Vector2I, bool> customIsBlocked = null, bool ignoreMoveSurcharge = false)
	{
		if (outPath == null) return false;
		outPath.Clear();

		if (!HexMath.IsInBounds(start) || !HexMath.IsInBounds(targetCoord)) return false;

		int startIdx = start.X * HexMath.TotalCols + start.Y;
		int targetIdx = targetCoord.X * HexMath.TotalCols + targetCoord.Y;

		// Already within attack range: return path with start hex (no move needed)
		if (HexMath._distMatrix[startIdx, targetIdx] <= attackRange)
		{
			outPath.Add(start);
			return true;
		}

		int bid = unit != null && unit.BoardId > 0 ? unit.BoardId : 1;

		// 1. Check learned path cache (disabled in networked play)
		bool isNetworked = MoeChess.Network.NetworkManager.Instance?.IsConnectedToGame ?? false;
		if (!isNetworked && customIsBlocked == null && PathLearningDatabase.Instance.TryGetLearnedPath(start, targetCoord, attackRange, bid, _table, outPath))
		{
			return true;
		}

		var occ = _table.GetOccupancy(bid);
		var res = _table.GetReservations(bid);

		Span<float> gScore = stackalloc float[HexMath.TotalRows * HexMath.TotalCols];
		Span<float> fScore = stackalloc float[HexMath.TotalRows * HexMath.TotalCols];
		Span<int> parent = stackalloc int[HexMath.TotalRows * HexMath.TotalCols];
		Span<bool> closed = stackalloc bool[HexMath.TotalRows * HexMath.TotalCols];
		Span<int> openHeap = stackalloc int[HexMath.TotalRows * HexMath.TotalCols];
		Span<Vector2I> sortedNeighbors = stackalloc Vector2I[6];
		int heapSize = 0;

		gScore.Fill(float.MaxValue);
		fScore.Fill(float.MaxValue);
		parent.Fill(-1);
		closed.Fill(false);

		gScore[startIdx] = 0f;
		int initDist = HexMath._distMatrix[startIdx, targetIdx];
		float initialH = Math.Max(0, initDist - attackRange);
		fScore[startIdx] = initialH;

		openHeap[heapSize++] = startIdx;

		int goalIdx = -1;
		int behindGoalIdx = -1;
		int closestReachableIdx = startIdx;
		int closestDist = initDist;

		// Max detour cost: direct steps plus detour allowance.
		float maxAllowedG = Math.Max(initialH + CombatTuning.PathDetourFlatBonus, initialH * CombatTuning.PathDetourMultiplier);

		// F tie-break order: dist -> abs(col - startCol) -> cell index (ID)
		bool HeapLess(int a, int b, Span<float> f)
		{
			float fa = f[a];
			float fb = f[b];
			if (fa < fb) return true;
			if (fa > fb) return false;
			int da = HexMath._distMatrix[a, targetIdx];
			int db = HexMath._distMatrix[b, targetIdx];
			if (da != db) return da < db;
			int la = Math.Abs((a % HexMath.TotalCols) - start.Y);
			int lb = Math.Abs((b % HexMath.TotalCols) - start.Y);
			if (la != lb) return la < lb;
			return a < b;
		}

		while (heapSize > 0)
		{
			// Pop lowest F from min-heap
			int currentIdx = openHeap[0];
			openHeap[0] = openHeap[--heapSize];
			int cur = 0;
			while (true)
			{
				int left = (cur << 1) + 1;
				int right = left + 1;
				if (left >= heapSize) break;
				int bestChild = (right < heapSize && HeapLess(openHeap[right], openHeap[left], fScore)) ? right : left;
				if (!HeapLess(openHeap[bestChild], openHeap[cur], fScore)) break;
				int tmp = openHeap[cur]; openHeap[cur] = openHeap[bestChild]; openHeap[bestChild] = tmp;
				cur = bestChild;
			}

			if (closed[currentIdx]) continue;
			closed[currentIdx] = true;

			// Do not expand nodes that already exceed maximum allowed detour cost
			if (gScore[currentIdx] > maxAllowedG) continue;

			int curDist = HexMath._distMatrix[currentIdx, targetIdx];
			if (currentIdx != startIdx)
			{
				int curRow = currentIdx / HexMath.TotalCols;
				bool isBehindTarget = (unit == null || !unit.IsEnemyUnit)
					? curRow < targetCoord.X
					: curRow > targetCoord.X;

				if (curDist <= attackRange)
				{
					// Prefer front/side in-range hexes; keep behind-target hexes as fallback
					if (!isBehindTarget && gScore[currentIdx] <= maxAllowedG)
					{
						goalIdx = currentIdx;
						break;
					}
					if (isBehindTarget && behindGoalIdx < 0 && gScore[currentIdx] <= maxAllowedG)
					{
						behindGoalIdx = currentIdx;
					}
				}

				if (!isBehindTarget && curDist < closestDist && gScore[currentIdx] <= maxAllowedG)
				{
					closestDist = curDist;
					closestReachableIdx = currentIdx;
				}
			}

			var rawNeighbors = (unit == null || !unit.IsEnemyUnit) ? HexMath._cachedNeighborsNorth[currentIdx] : HexMath._cachedNeighborsSouth[currentIdx];
			int nCt = rawNeighbors.Count;
			for (int i = 0; i < nCt; i++) sortedNeighbors[i] = rawNeighbors[i];

			// Sort neighbors by distance to target, lateral offset, then cell index
			for (int i = 0; i < nCt - 1; i++)
			{
				for (int j = i + 1; j < nCt; j++)
				{
					int distI = HexMath._distMatrix[sortedNeighbors[i].X * HexMath.TotalCols + sortedNeighbors[i].Y, targetIdx];
					int distJ = HexMath._distMatrix[sortedNeighbors[j].X * HexMath.TotalCols + sortedNeighbors[j].Y, targetIdx];
					if (distJ < distI)
					{
						var tmp = sortedNeighbors[i];
						sortedNeighbors[i] = sortedNeighbors[j];
						sortedNeighbors[j] = tmp;
					}
					else if (distJ == distI)
					{
						int latI = Math.Abs(sortedNeighbors[i].Y - start.Y);
						int latJ = Math.Abs(sortedNeighbors[j].Y - start.Y);
						if (latJ < latI)
						{
							var tmp = sortedNeighbors[i];
							sortedNeighbors[i] = sortedNeighbors[j];
							sortedNeighbors[j] = tmp;
						}
						else if (latJ == latI)
						{
							int idI = sortedNeighbors[i].X * HexMath.TotalCols + sortedNeighbors[i].Y;
							int idJ = sortedNeighbors[j].X * HexMath.TotalCols + sortedNeighbors[j].Y;
							if (idJ < idI)
							{
								var tmp = sortedNeighbors[i];
								sortedNeighbors[i] = sortedNeighbors[j];
								sortedNeighbors[j] = tmp;
							}
						}
					}
				}
			}

			for (int i = 0; i < nCt; i++)
			{
				var nb = sortedNeighbors[i];
				int nIdx = nb.X * HexMath.TotalCols + nb.Y;

				if (closed[nIdx]) continue;
				if (customIsBlocked != null ? customIsBlocked(nb) : IsBlockedByDefault(nb, occ, res, bid, unit)) continue;

				int nextD = HexMath._distMatrix[nIdx, targetIdx];

				// Base step cost 1.0, plus surcharge for stepping onto a moving ally
				float stepCost = CombatTuning.PathStepCost;
				if (unit != null && !ignoreMoveSurcharge)
				{
					var nbUnit = occ[nb.X, nb.Y] ?? (bid == 1 ? _table.LegacyOccupancy[nb.X, nb.Y] : null);
					if (nbUnit != null && nbUnit != unit && GodotObject.IsInstanceValid(nbUnit) && !nbUnit.Stats.IsDead && nbUnit.CurrentState == UnitState.OnField
						&& nbUnit.CombatAI != null && nbUnit.CombatAI.IsMovingStep)
					{
						stepCost += CombatTuning.PathAllySurcharge;
					}
				}

				float tentativeG = gScore[currentIdx] + stepCost;
				if (tentativeG > maxAllowedG) continue;
				if (tentativeG < gScore[nIdx])
				{
					gScore[nIdx] = tentativeG;
					parent[nIdx] = currentIdx;
					int d = nextD;
					float h = Math.Max(0, d - attackRange);
					// Slight heuristic bias breaks ties toward forward progress
					float f = tentativeG + h * CombatTuning.PathHeuristicTieBreak;
					fScore[nIdx] = f;

					// Push to min-heap
					openHeap[heapSize] = nIdx;
					int ci = heapSize++;
					while (ci > 0)
					{
						int p = (ci - 1) >> 1;
						if (!HeapLess(openHeap[ci], openHeap[p], fScore)) break;
						int tmp = openHeap[ci]; openHeap[ci] = openHeap[p]; openHeap[p] = tmp;
						ci = p;
					}
				}
			}
		}

		int finalIdx = goalIdx >= 0 ? goalIdx : (behindGoalIdx >= 0 ? behindGoalIdx : (closestReachableIdx != startIdx ? closestReachableIdx : -1));
		if (finalIdx < 0) return false;

		// Retrace path from finalIdx back to startIdx (including start)
		Span<int> pathBuf = stackalloc int[HexMath.TotalRows * HexMath.TotalCols];
		int pathLen = 0;
		int walk = finalIdx;
		while (walk >= 0)
		{
			pathBuf[pathLen++] = walk;
			walk = parent[walk];
		}

		if (pathLen == 0) return false;

		for (int i = pathLen - 1; i >= 0; i--)
		{
			int idx = pathBuf[i];
			outPath.Add(new Vector2I(idx / HexMath.TotalCols, idx % HexMath.TotalCols));
		}

		if (!isNetworked && outPath.Count > 0 && (goalIdx >= 0 || behindGoalIdx >= 0) && customIsBlocked == null)
		{
			PathLearningDatabase.Instance.RecordLearnedPath(start, targetCoord, attackRange, bid, _table, outPath);
		}

		return true;
	}

	// Default cell predicate: no delegate allocation on the hot path
	private bool IsBlockedByDefault(Vector2I hex, UnitBase[,] occ, UnitBase[,] res, int bid, UnitBase unit)
	{
		if (!HexMath.IsInBounds(hex)) return true;
		var u = occ[hex.X, hex.Y] ?? (bid == 1 ? _table.LegacyOccupancy[hex.X, hex.Y] : null);
		if (u != null && u != unit && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && u.CurrentState == UnitState.OnField)
		{
			// Moving ally hex is passable at +1 cost; enemies/stationary stay blocked
			bool isFriendlyMoving = unit != null && u.CombatAI != null && u.CombatAI.IsMovingStep && u.IsEnemyUnit == unit.IsEnemyUnit;
			if (!isFriendlyMoving) return true;
		}
		var r = res[hex.X, hex.Y] ?? (bid == 1 ? _table.LegacyReservations[hex.X, hex.Y] : null);
		if (r != null && r != unit && GodotObject.IsInstanceValid(r) && !r.Stats.IsDead && r.CurrentState == UnitState.OnField)
			return true;
		return false;
	}
}


// Per-board hex occupancy and destination reservation table.
public class HexReservationTable
{
	// Grid occupancy per board: boardId -> [row, col]
	private readonly Dictionary<int, UnitBase[,]> _boardOccupancies = new();
	private readonly UnitBase[,] _occupancy = new UnitBase[HexMath.TotalRows, HexMath.TotalCols];

	// Per-board cell reservations: boardId -> [row, col]
	private readonly Dictionary<int, UnitBase[,]> _boardReservations = new();
	private readonly UnitBase[,] _reservations = new UnitBase[HexMath.TotalRows, HexMath.TotalCols];

	public UnitBase[,] GetOccupancy(int boardId)
	{
		if (boardId <= 0) boardId = 1;
		if (!_boardOccupancies.TryGetValue(boardId, out var occ))
		{
			occ = new UnitBase[HexMath.TotalRows, HexMath.TotalCols];
			_boardOccupancies[boardId] = occ;
		}
		return occ;
	}

	public UnitBase[,] GetReservations(int boardId)
	{
		if (boardId <= 0) boardId = 1;
		if (!_boardReservations.TryGetValue(boardId, out var res))
		{
			res = new UnitBase[HexMath.TotalRows, HexMath.TotalCols];
			_boardReservations[boardId] = res;
		}
		return res;
	}

	public bool TryReserveHex(int boardId, Vector2I hex, UnitBase unit)
	{
		if (!HexMath.IsInBounds(hex) || unit == null) return false;
		int bid = boardId > 0 ? boardId : (unit.BoardId > 0 ? unit.BoardId : 1);
		var occ = GetOccupancy(bid);
		var res = GetReservations(bid);

		// Cell cannot be reserved if occupied by another living unit on field
		var occUnit = occ[hex.X, hex.Y] ?? (bid == 1 ? _occupancy[hex.X, hex.Y] : null);
		if (occUnit != null && occUnit != unit && GodotObject.IsInstanceValid(occUnit) && !occUnit.Stats.IsDead && occUnit.CurrentState == UnitState.OnField)
		{
			return false;
		}

		// Reject if already reserved by another living unit on field
		var resUnit = res[hex.X, hex.Y] ?? (bid == 1 ? _reservations[hex.X, hex.Y] : null);
		if (resUnit != null && resUnit != unit && GodotObject.IsInstanceValid(resUnit) && !resUnit.Stats.IsDead && resUnit.CurrentState == UnitState.OnField)
		{
			return false;
		}

		res[hex.X, hex.Y] = unit;
		if (bid == 1) _reservations[hex.X, hex.Y] = unit;
		return true;
	}

	public void ReleaseHexReservation(int boardId, Vector2I hex, UnitBase unit)
	{
		if (!HexMath.IsInBounds(hex)) return;
		int bid = boardId > 0 ? boardId : (unit != null && unit.BoardId > 0 ? unit.BoardId : 1);
		var res = GetReservations(bid);
		if (res[hex.X, hex.Y] == unit)
		{
			res[hex.X, hex.Y] = null;
		}
		if (bid == 1 && _reservations[hex.X, hex.Y] == unit)
		{
			_reservations[hex.X, hex.Y] = null;
		}
	}

	public void ReleaseAllReservationsForUnit(UnitBase unit, int boardId = 0)
	{
		if (unit == null) return;
		int bid = boardId > 0 ? boardId : (unit.BoardId > 0 ? unit.BoardId : 1);
		var res = GetReservations(bid);
		for (int r = 0; r < HexMath.TotalRows; r++)
		{
			for (int c = 0; c < HexMath.TotalCols; c++)
			{
				if (res[r, c] == unit)
				{
					res[r, c] = null;
				}
				if (bid == 1 && _reservations[r, c] == unit)
				{
					_reservations[r, c] = null;
				}
			}
		}
	}

	public bool IsHexBlockedOrReserved(int boardId, Vector2I hex, UnitBase askingUnit)
	{
		if (!HexMath.IsInBounds(hex)) return true;
		int bid = boardId > 0 ? boardId : (askingUnit != null && askingUnit.BoardId > 0 ? askingUnit.BoardId : 1);
		var occ = GetOccupancy(bid);
		var res = GetReservations(bid);

		var u = occ[hex.X, hex.Y] ?? (bid == 1 ? _occupancy[hex.X, hex.Y] : null);
		if (u != null && u != askingUnit && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && u.CurrentState == UnitState.OnField)
		{
			return true;
		}

		var r = res[hex.X, hex.Y] ?? (bid == 1 ? _reservations[hex.X, hex.Y] : null);
		if (r != null && r != askingUnit && GodotObject.IsInstanceValid(r) && !r.Stats.IsDead && r.CurrentState == UnitState.OnField)
		{
			return true;
		}

		return false;
	}

	public UnitBase GetReserverAt(Vector2I hex, int boardId = 1)
	{
		if (!HexMath.IsInBounds(hex)) return null;
		int bid = boardId > 0 ? boardId : 1;
		var res = GetReservations(bid);
		var r = res[hex.X, hex.Y] ?? _reservations[hex.X, hex.Y];
		if (r != null && (!GodotObject.IsInstanceValid(r) || r.IsQueuedForDeletion() || r.Stats.IsDead || r.CurrentState != UnitState.OnField))
		{
			res[hex.X, hex.Y] = null;
			_reservations[hex.X, hex.Y] = null;
			return null;
		}
		return r;
	}

	// Flat first-board mirror arrays, kept in sync for board 1 lookups.
	public UnitBase[,] LegacyOccupancy => _occupancy;
	public UnitBase[,] LegacyReservations => _reservations;

	// Nulls every occupancy and reservation cell across all boards.
	public void ClearAll()
	{
		Array.Clear(_occupancy);
		Array.Clear(_reservations);
		foreach (var occ in _boardOccupancies.Values) Array.Clear(occ);
		foreach (var res in _boardReservations.Values) Array.Clear(res);
	}
}
