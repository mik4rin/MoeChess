using System;
using System.Collections.Generic;
using Godot;

// Caches learned hex-grid paths in user://path_learning_db.json.
public class PathLearningDatabase
{
	private static PathLearningDatabase _instance;
	public static PathLearningDatabase Instance => _instance ??= new PathLearningDatabase();

	private const string DatabasePath = "user://path_learning_db.json";
	private readonly Dictionary<ulong, List<Vector2I>> _learnedPaths = new();
	private bool _isDirty = false;
	private bool _isLoaded = false;

	public PathLearningDatabase()
	{
		LoadDatabase();
	}

	public static ulong ComputeSituationKey(Vector2I start, Vector2I goal, int range, int neighborMask)
	{
		uint startIdx = (uint)(start.X * HexMath.TotalCols + start.Y);
		uint goalIdx = (uint)(goal.X * HexMath.TotalCols + goal.Y);
		ulong kStart = (ulong)(startIdx & 0x7FU) << 20;
		ulong kGoal = (ulong)(goalIdx & 0x7FU) << 10;
		ulong kRange = (ulong)((uint)range & 0xFU) << 6;
		ulong kMask = (ulong)((uint)neighborMask & 0x3FU);
		return kStart | kGoal | kRange | kMask;
	}

	public static int ComputeNeighborMask(Vector2I start, int boardId, HexReservationTable table)
	{
		int startIdx = start.X * HexMath.TotalCols + start.Y;
		if (startIdx < 0 || startIdx >= HexMath.TotalRows * HexMath.TotalCols) return 0;
		var neighbors = HexMath._cachedNeighborsNorth[startIdx];
		int mask = 0;
		for (int i = 0; i < neighbors.Count; i++)
		{
			if (table != null && table.IsHexBlockedOrReserved(boardId, neighbors[i], null))
			{
				mask |= (1 << i);
			}
		}
		return mask;
	}

	public bool TryGetLearnedPath(Vector2I start, Vector2I goal, int range, int boardId, HexReservationTable table, List<Vector2I> outPath)
	{
		if (!_isLoaded) LoadDatabase();
		if (outPath == null) return false;

		int neighborMask = ComputeNeighborMask(start, boardId, table);
		ulong key = ComputeSituationKey(start, goal, range, neighborMask);

		if (_learnedPaths.TryGetValue(key, out var cached))
		{
			// Verify that every waypoint along the learned path is free
			for (int i = 1; i < cached.Count; i++)
			{
				if (table != null && table.IsHexBlockedOrReserved(boardId, cached[i], null))
				{
					return false;
				}
			}

			outPath.Clear();
			outPath.AddRange(cached);
			return true;
		}

		return false;
	}

	public void RecordLearnedPath(Vector2I start, Vector2I goal, int range, int boardId, HexReservationTable table, List<Vector2I> path)
	{
		if (path == null || path.Count < 2) return;
		// Cache only direct optimal paths, not dynamic detours
		if (path.Count - 1 > HexMath.HexDistance(start, goal)) return;
		int neighborMask = ComputeNeighborMask(start, boardId, table);
		ulong key = ComputeSituationKey(start, goal, range, neighborMask);

		if (!_learnedPaths.ContainsKey(key))
		{
			if (_learnedPaths.Count >= 5000) return;
			_learnedPaths[key] = new List<Vector2I>(path);
			_isDirty = true;
		}
	}

	public void LoadDatabase()
	{
		if (_isLoaded) return;
		_isLoaded = true;

		string path = DatabasePath;
		if (!FileAccess.FileExists(path))
		{
			path = "res://data/path_learning_db.json";
			if (!FileAccess.FileExists(path)) return;
		}

		try
		{
			using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
			if (file == null) return;
			string json = file.GetAsText();
			if (string.IsNullOrWhiteSpace(json)) return;

			var dict = Json.ParseString(json).AsGodotDictionary();
			if (dict == null) return;

			foreach (var kvp in dict)
			{
				if (ulong.TryParse(kvp.Key.ToString(), out ulong key) && kvp.Value.VariantType == Variant.Type.Array)
				{
					var arr = kvp.Value.AsGodotArray();
					var list = new List<Vector2I>(arr.Count);
					foreach (var item in arr)
					{
						if (item.VariantType == Variant.Type.PackedInt32Array || item.VariantType == Variant.Type.Array)
						{
							var subArr = item.AsGodotArray();
							if (subArr.Count >= 2)
							{
								list.Add(new Vector2I(subArr[0].AsInt32(), subArr[1].AsInt32()));
							}
						}
					}
					if (list.Count > 0)
					{
						_learnedPaths[key] = list;
					}
				}
			}
		}
		catch (Exception ex)
		{
			GD.PrintErr($"[PathLearningDatabase] Failed to load path DB: {ex.Message}");
		}
	}

	public void SaveDatabase()
	{
		if (!_isDirty) return;

		try
		{
			var godotDict = new Godot.Collections.Dictionary();
			foreach (var (key, path) in _learnedPaths)
			{
				var arr = new Godot.Collections.Array();
				foreach (var pt in path)
				{
					arr.Add(new Godot.Collections.Array { pt.X, pt.Y });
				}
				godotDict[key.ToString()] = arr;
			}

			string json = Json.Stringify(godotDict, indent: "");
			using var file = FileAccess.Open(DatabasePath, FileAccess.ModeFlags.Write);
			if (file != null)
			{
				file.StoreString(json);
				_isDirty = false;
			}
		}
		catch (Exception ex)
		{
			GD.PrintErr($"[PathLearningDatabase] Failed to save path DB: {ex.Message}");
		}
	}

	public void Clear()
	{
		_learnedPaths.Clear();
		_isDirty = true;
	}
}
