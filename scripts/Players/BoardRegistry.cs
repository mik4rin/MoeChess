using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace MoeChess.Players
{
	public sealed class BoardDefinition
	{
		public string Id { get; init; } = "";
		public string DisplayName { get; init; } = "";
		public string Description { get; init; } = "";
		public string ScenePath { get; init; } = "";
	}

	// Registry of built-in and auto-discovered arena boards.
	public static class BoardRegistry
	{
		private const string BoardsRootPath = "res://scenes/boards";
		private static readonly List<BoardDefinition> _boards = new();
		private static bool _initialized;

		public static IReadOnlyList<BoardDefinition> GetAll(bool refresh = false)
		{
			if (!_initialized || refresh)
				RebuildCatalog();
			return _boards;
		}

		public static BoardDefinition GetById(string id)
		{
			if (string.IsNullOrWhiteSpace(id)) return null;
			var all = GetAll();
			for (int i = 0; i < all.Count; i++)
			{
				if (string.Equals(all[i].Id, id, StringComparison.OrdinalIgnoreCase))
					return all[i];
			}
			return null;
		}

		public static BoardDefinition GetByScenePath(string scenePath)
		{
			string normalized = (scenePath ?? "").Trim();
			var all = GetAll();
			for (int i = 0; i < all.Count; i++)
			{
				if (string.Equals(all[i].ScenePath, normalized, StringComparison.OrdinalIgnoreCase))
					return all[i];
			}
			return all.Count > 0 ? all[0] : null;
		}

		private static void RebuildCatalog()
		{
			_boards.Clear();
			var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			void AddIfAvailable(BoardDefinition def)
			{
				if (!string.IsNullOrEmpty(def.ScenePath) && !MoeChess.Common.ResourceCache.Exists(def.ScenePath))
					return;
				if (seenPaths.Add(def.ScenePath))
					_boards.Add(def);
			}

			// Canonical built-in boards
			AddIfAvailable(new BoardDefinition
			{
				Id = "default",
				DisplayName = "Default Arena",
				Description = "Classic sunlit stone arena with golden interest pedestals (Max Zoom: 27.5m).",
				ScenePath = BoardScenes.Default
			});
			AddIfAvailable(new BoardDefinition
			{
				Id = "matrix_void",
				DisplayName = "Matrix Void",
				Description = "Digital black-and-green void with checkered typewriter code, falling Matrix rain, and rotating 3D binary 1/0 indicators (Max Zoom: 37.5m).",
				ScenePath = BoardScenes.MatrixVoid
			});
			AddIfAvailable(new BoardDefinition
			{
				Id = "ronova_domain",
				DisplayName = "Ronova Domain",
				Description = "Fractured pale sanctuary above a crimson abyss with pulsing ground fissures, orbiting Blood Moon, and blood-drip interest orbs (Max Zoom: 37.5m).",
				ScenePath = BoardScenes.RonovaDomain
			});

			// Auto-discover approved boards under res://scenes/boards/<name>/
			using var dir = DirAccess.Open(BoardsRootPath);
			if (dir != null)
			{
				var discovered = new List<string>();
				dir.ListDirBegin();
				string entry = dir.GetNext();
				while (!string.IsNullOrEmpty(entry))
				{
					if (!entry.StartsWith('.') && dir.CurrentIsDir())
						discovered.Add(entry);
					entry = dir.GetNext();
				}
				dir.ListDirEnd();

				discovered.Sort(StringComparer.OrdinalIgnoreCase);
				foreach (string folder in discovered)
				{
					string primaryPath = $"{BoardsRootPath}/{folder}/{folder}.tscn";
					if (!ResourceLoader.Exists(primaryPath))
					{
						primaryPath = FindFirstSceneInFolder($"{BoardsRootPath}/{folder}");
					}
					if (string.IsNullOrEmpty(primaryPath) || seenPaths.Contains(primaryPath))
						continue;

					AddIfAvailable(new BoardDefinition
					{
						Id = folder.ToLowerInvariant(),
						DisplayName = FormatBoardDisplayName(folder),
						Description = $"Custom 3D arena board ({primaryPath}).",
						ScenePath = primaryPath
					});
				}
			}

			_initialized = true;
		}

		private static string FindFirstSceneInFolder(string folderPath)
		{
			using var sub = DirAccess.Open(folderPath);
			if (sub == null) return "";
			sub.ListDirBegin();
			string file = sub.GetNext();
			while (!string.IsNullOrEmpty(file))
			{
				if (!sub.CurrentIsDir() && file.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
				{
					sub.ListDirEnd();
					return $"{folderPath}/{file}";
				}
				file = sub.GetNext();
			}
			sub.ListDirEnd();
			return "";
		}

		private static string FormatBoardDisplayName(string folderName)
		{
			string spaced = folderName.Replace('_', ' ').Replace('-', ' ');
			return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(spaced.ToLowerInvariant());
		}
	}
}
