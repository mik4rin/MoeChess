using System;
using System.Collections.Generic;
using Godot;

// 8x9 hex grid manager (rows 0..3 enemy, 4..7 player) with A* pathing.
[GlobalClass]
public partial class HexBattleGrid : Node
{
	public static HexBattleGrid Instance { get; private set; }

	// Grid dimensions (mirrors HexMath)
	public const int TotalRows = HexMath.TotalRows;
	public const int TotalCols = HexMath.TotalCols;

	private Node _playerHexField;
	private Node _enemyHexField;

	private readonly Dictionary<UnitBase, Vector2I> _unitGridCoords = new();
	private readonly List<UnitBase> _activeUnits = new();
	public IReadOnlyList<UnitBase> ActiveUnits => _activeUnits;

	// Cached spatial maps per board (zero GC, instant O(1) lookups)
	private readonly Dictionary<int, Vector3[]> _boardWorldGridCache = new();
	private readonly Dictionary<int, (Node pField, Node eField)> _boardHexFieldsCache = new();
	private readonly Dictionary<int, float> _boardMidZCache = new();

	private readonly HexReservationTable _table = new();
	private readonly HexPathfinder _pathfinder;

	public HexBattleGrid()
	{
		_pathfinder = new HexPathfinder(_table);
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		Instance = this;
	}

	public override void _Ready()
	{
		FindHexFields();
	}

	public void FindHexFields()
	{
		var root = GetTree().CurrentScene ?? GetParent();
		if (root != null)
		{
			_playerHexField = root.FindChild("PlayerHexField", true, false);
			_enemyHexField = root.FindChild("EnemyHexField", true, false);
		}
	}

	public UnitBase[,] GetOccupancy(int boardId) => _table.GetOccupancy(boardId);

	public UnitBase[,] GetReservations(int boardId) => _table.GetReservations(boardId);

	public bool TryReserveHex(int boardId, Vector2I hex, UnitBase unit) => _table.TryReserveHex(boardId, hex, unit);

	public void ReleaseHexReservation(int boardId, Vector2I hex, UnitBase unit) => _table.ReleaseHexReservation(boardId, hex, unit);

	public void ReleaseAllReservationsForUnit(UnitBase unit, int boardId = 0) => _table.ReleaseAllReservationsForUnit(unit, boardId);

	public bool IsHexBlockedOrReserved(int boardId, Vector2I hex, UnitBase askingUnit) => _table.IsHexBlockedOrReserved(boardId, hex, askingUnit);

	public UnitBase GetReserverAt(Vector2I hex, int boardId = 1) => _table.GetReserverAt(hex, boardId);

	public void ClearGrid(int boardId = 0)
	{
		if (boardId <= 0)
		{
			_table.ClearAll();
			_unitGridCoords.Clear();
			_activeUnits.Clear();
			_boardWorldGridCache.Clear();
			_boardHexFieldsCache.Clear();
			_boardMidZCache.Clear();
		}
		else
		{
			var occ = GetOccupancy(boardId);
			var res = GetReservations(boardId);
			for (int r = 0; r < TotalRows; r++)
			{
				for (int c = 0; c < TotalCols; c++)
				{
					var u = occ[r, c];
					if (u != null) _unitGridCoords.Remove(u);
					occ[r, c] = null;
					res[r, c] = null;
				}
			}
			if (boardId == 1)
			{
				for (int r = 0; r < TotalRows; r++)
				{
					for (int c = 0; c < TotalCols; c++)
					{
						_table.LegacyOccupancy[r, c] = null;
						_table.LegacyReservations[r, c] = null;
					}
				}
			}
			_boardWorldGridCache.Remove(boardId);
			_boardHexFieldsCache.Remove(boardId);
			_boardMidZCache.Remove(boardId);
		}
	}

	public bool IsInBounds(Vector2I coord) => HexMath.IsInBounds(coord);

	public UnitBase GetUnitAt(Vector2I coord, int boardId = 1)
	{
		if (!IsInBounds(coord)) return null;
		var occ = GetOccupancy(boardId);
		var u = occ[coord.X, coord.Y] ?? _table.LegacyOccupancy[coord.X, coord.Y];
		if (u != null && (!GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || u.Stats.IsDead))
		{
			occ[coord.X, coord.Y] = null;
			_table.LegacyOccupancy[coord.X, coord.Y] = null;
			_unitGridCoords.Remove(u);
			_activeUnits.Remove(u);
			return null;
		}
		return u;
	}

	public bool SetUnitAt(Vector2I coord, UnitBase unit, int boardId = 0)
	{
		if (!IsInBounds(coord)) return false;
		int bid = boardId > 0 ? boardId : (unit?.BoardId ?? 1);
		var occ = GetOccupancy(bid);

		var prevUnit = occ[coord.X, coord.Y];
		if (prevUnit != null && prevUnit != unit)
		{
			if (_unitGridCoords.TryGetValue(prevUnit, out var mapCoord) && mapCoord == coord)
			{
				_unitGridCoords.Remove(prevUnit);
			}
		}

		occ[coord.X, coord.Y] = unit;
		if (bid == 1) _table.LegacyOccupancy[coord.X, coord.Y] = unit;

		if (unit != null)
		{
			_unitGridCoords[unit] = coord;
			if (!_activeUnits.Contains(unit))
			{
				_activeUnits.Add(unit);
			}
		}
		return true;
	}

	public void RemoveUnit(UnitBase unit, int boardId = 0)
	{
		if (unit == null) return;
		int bid = boardId > 0 ? boardId : (unit.BoardId > 0 ? unit.BoardId : 1);
		ReleaseAllReservationsForUnit(unit, bid);
		var occ = GetOccupancy(bid);

		if (OptimizationConfig.Enabled && _unitGridCoords.TryGetValue(unit, out var coord) && IsInBounds(coord) && (occ[coord.X, coord.Y] == unit || _table.LegacyOccupancy[coord.X, coord.Y] == unit))
		{
			if (occ[coord.X, coord.Y] == unit) occ[coord.X, coord.Y] = null;
			if (_table.LegacyOccupancy[coord.X, coord.Y] == unit) _table.LegacyOccupancy[coord.X, coord.Y] = null;
			_unitGridCoords.Remove(unit);
		}
		else
		{
			for (int r = 0; r < TotalRows; r++)
			{
				for (int c = 0; c < TotalCols; c++)
				{
					if (occ[r, c] == unit) occ[r, c] = null;
					if (_table.LegacyOccupancy[r, c] == unit) _table.LegacyOccupancy[r, c] = null;
				}
			}
			_unitGridCoords.Remove(unit);
		}
		_activeUnits.Remove(unit);

		// Sweep stale entries here (death/board removal) instead of on every query
		for (int i = _activeUnits.Count - 1; i >= 0; i--)
		{
			var u = _activeUnits[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || u.Stats.IsDead)
			{
				_activeUnits.RemoveAt(i);
			}
		}
	}

	public IReadOnlyList<UnitBase> GetActiveUnits()
	{
		return _activeUnits;
	}

	private static readonly Godot.Collections.Array<Vector2I>[] _cachedNeighborsGodotNorth = new Godot.Collections.Array<Vector2I>[TotalRows * TotalCols];
	private static readonly Godot.Collections.Array<Vector2I>[] _cachedNeighborsGodotSouth = new Godot.Collections.Array<Vector2I>[TotalRows * TotalCols];

	static HexBattleGrid()
	{
		// Mirror the cached neighbor rings as Godot arrays (GDScript interop)
		for (int r = 0; r < TotalRows; r++)
		{
			for (int c = 0; c < TotalCols; c++)
			{
				int idx = r * TotalCols + c;

				var arrN = new Godot.Collections.Array<Vector2I>();
				foreach (var n in HexMath._cachedNeighborsNorth[idx]) arrN.Add(n);
				_cachedNeighborsGodotNorth[idx] = arrN;

				var arrS = new Godot.Collections.Array<Vector2I>();
				foreach (var n in HexMath._cachedNeighborsSouth[idx]) arrS.Add(n);
				_cachedNeighborsGodotSouth[idx] = arrS;
			}
		}
	}

	public static int HexDistance(Vector2I a, Vector2I b) => HexMath.HexDistance(a, b);

	// Returns adjacent hexes CCW starting from facing direction.
	public static List<Vector2I> GetNeighborsCounterClockwiseList(Vector2I hex, bool facingNorth) => HexMath.GetNeighborsCounterClockwiseList(hex, facingNorth);

	public Godot.Collections.Array<Vector2I> GetNeighborsCounterClockwise(Vector2I hex, bool facingNorth)
	{
		if (hex.X < 0 || hex.X >= TotalRows || hex.Y < 0 || hex.Y >= TotalCols)
		{
			return new Godot.Collections.Array<Vector2I>();
		}
		int idx = hex.X * TotalCols + hex.Y;
		return facingNorth ? _cachedNeighborsGodotNorth[idx] : _cachedNeighborsGodotSouth[idx];
	}

	public bool FindPathToRangeInternal(Vector2I start, Vector2I targetCoord, int attackRange, UnitBase unit, List<Vector2I> outPath, Func<Vector2I, bool> customIsBlocked = null, bool ignoreMoveSurcharge = false, bool ignoreAllies = false) => _pathfinder.FindPathToRangeInternal(start, targetCoord, attackRange, unit, outPath, customIsBlocked, ignoreMoveSurcharge, ignoreAllies);

	public void ComputeReachableCosts(Vector2I start, UnitBase unit, Span<float> minCostAny, Span<float> minCostFreeFirst) => _pathfinder.ComputeReachableCosts(start, unit, minCostAny, minCostFreeFirst);

	public List<Vector2I> FindPath(Vector2I start, Vector2I goal, Func<Vector2I, bool> isBlocked)
	{
		var list = new List<Vector2I>();
		if (FindPathToRangeInternal(start, goal, 0, null, list, isBlocked))
		{
			return list;
		}
		return null;
	}

	public List<Vector2I> FindPathToRange(Vector2I start, Vector2I targetCoord, int attackRange, Func<Vector2I, bool> isBlocked)
	{
		var list = new List<Vector2I>();
		if (FindPathToRangeInternal(start, targetCoord, attackRange, null, list, isBlocked))
		{
			return list;
		}
		return null;
	}

	public Vector2I GetNextStepToTargetRange(Vector2I start, Vector2I targetCoord, int attackRange, Func<Vector2I, bool> isBlocked)
	{
		if (!IsInBounds(start) || !IsInBounds(targetCoord)) return start;
		int startIdx = start.X * HexMath.TotalCols + start.Y;
		int targetIdx = targetCoord.X * HexMath.TotalCols + targetCoord.Y;
		int currentDist = HexMath._distMatrix[startIdx, targetIdx];
		if (currentDist <= attackRange) return start;

		var path = new List<Vector2I>();
		if (FindPathToRangeInternal(start, targetCoord, attackRange, null, path, isBlocked) && path.Count > 1)
		{
			return path[1];
		}

		// Fallback: check adjacent unblocked neighbors for closest step toward target
		var neighbors = HexMath._cachedNeighborsNorth[startIdx];
		Vector2I bestHex = start;
		int bestDist = currentDist;
		for (int i = 0; i < neighbors.Count; i++)
		{
			var n = neighbors[i];
			if (isBlocked != null && isBlocked(n)) continue;
			int d = HexMath._distMatrix[n.X * HexMath.TotalCols + n.Y, targetIdx];
			if (d < bestDist)
			{
				bestDist = d;
				bestHex = n;
			}
		}

		return bestHex;
	}

	public Godot.Collections.Array<Vector2I> FindPathTo(Vector2I start, Vector2I goal)
	{
		var path = FindPath(start, goal, (hex) =>
		{
			var u = GetUnitAt(hex);
			return u != null && !u.Stats.IsDead;
		});
		if (path == null) return new Godot.Collections.Array<Vector2I>();
		var arr = new Godot.Collections.Array<Vector2I>();
		foreach (var p in path) arr.Add(p);
		return arr;
	}

	public Godot.Collections.Array<Vector2I> FindPath(Vector2I start, Vector2I goal, Callable isBlockedCallable)
	{
		Func<Vector2I, bool> isBlocked = (coord) =>
		{
			if (isBlockedCallable.Target == null && isBlockedCallable.Delegate == null) return false;
			try
			{
				return (bool)isBlockedCallable.Call(coord);
			}
			catch
			{
				return false;
			}
		};
		var path = FindPath(start, goal, isBlocked);
		if (path == null) return null;
		var arr = new Godot.Collections.Array<Vector2I>();
		foreach (var p in path) arr.Add(p);
		return arr;
	}

	public Godot.Collections.Array<Vector2I> FindPathToRange(Vector2I start, Vector2I targetCoord, int attackRange)
	{
		var path = FindPathToRange(start, targetCoord, attackRange, (hex) =>
		{
			var u = GetUnitAt(hex);
			return u != null && !u.Stats.IsDead;
		});
		if (path == null) return new Godot.Collections.Array<Vector2I>();
		var arr = new Godot.Collections.Array<Vector2I>();
		foreach (var p in path) arr.Add(p);
		return arr;
	}

	public Godot.Collections.Array<Vector2I> FindPathToRange(Vector2I start, Vector2I targetCoord, int attackRange, Callable isBlockedCallable)
	{
		Func<Vector2I, bool> isBlocked = (coord) =>
		{
			if (isBlockedCallable.Target == null && isBlockedCallable.Delegate == null) return false;
			try
			{
				return (bool)isBlockedCallable.Call(coord);
			}
			catch
			{
				return false;
			}
		};
		var path = FindPathToRange(start, targetCoord, attackRange, isBlocked);
		if (path == null) return null;
		var arr = new Godot.Collections.Array<Vector2I>();
		foreach (var p in path) arr.Add(p);
		return arr;
	}
}

