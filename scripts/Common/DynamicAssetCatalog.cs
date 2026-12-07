using System;
using System.Collections.Generic;
using Godot;

namespace MoeChess.Common
{
	// Discovers runtime scenes, VFX, shaders, and resources for preloading.
	public sealed class AssetPreloadManifest
	{
		public string[] CoreScenes { get; init; } = Array.Empty<string>();
		public string[] EffectScenes { get; init; } = Array.Empty<string>();
		public string[] Shaders { get; init; } = Array.Empty<string>();
		public string[] LooseResources { get; init; } = Array.Empty<string>();
	}

	public static class DynamicAssetCatalog
	{
		private static readonly string[] SceneScanRoots =
		{
			"res://scenes/"
		};

		private static readonly string[] EffectScanRoots =
		{
			"res://scenes/effects/",
			"res://assets/effects/"
		};

		private static readonly string[] ShaderScanRoots =
		{
			"res://shaders/",
			"res://assets/effects/",
			"res://addons/edgeflux_fx/shaders/",
			"res://addons/ember_vfx_3d_lite/shaders/",
			"res://addons/magic_circles/shaders/",
			"res://addons/reeboo_combat/shaders/",
			"res://addons/reeboo_projectiles/shaders/",
			"res://addons/reeboo_vfx/shaders/",
			"res://addons/storm_wind/shaders/"
		};

		private static readonly string[] ResourceScanRoots =
		{
			"res://materials/",
			"res://assets/ui/",
			"res://assets/icons/"
		};

		private static readonly HashSet<string> ExcludedScenes = new(StringComparer.OrdinalIgnoreCase)
		{
			"res://scenes/arena.tscn"
		};

		public static AssetPreloadManifest BuildManifest()
		{
			var coreScenes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var effectScenes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var shaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var looseResources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			// 1. Registered units and player avatars
			GameDatabase.Initialize();
			foreach (var u in UnitRegistry.GetAll())
			{
				if (!string.IsNullOrEmpty(u.ScenePath) && ResourceLoader.Exists(u.ScenePath))
				{
					coreScenes.Add(u.ScenePath);
				}
				if (!string.IsNullOrEmpty(u.IconPath) && ResourceLoader.Exists(u.IconPath))
				{
					looseResources.Add(u.IconPath);
				}
			}

			foreach (var avatar in PlayerAvatarRegistry.GetAll())
			{
				if (!string.IsNullOrEmpty(avatar.ScenePath) && ResourceLoader.Exists(avatar.ScenePath))
				{
					coreScenes.Add(avatar.ScenePath);
				}
			}

			// 2. Dynamically scan all effect scenes (including future VFX folders)
			foreach (string root in EffectScanRoots)
			{
				ScanDirectory(root, path =>
				{
					if (path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) && !ExcludedScenes.Contains(path))
					{
						effectScenes.Add(path);
					}
				});
			}

			// 3. Scan core scenes (units, avatars, props, UI, hexes, benches)
			foreach (string root in SceneScanRoots)
			{
				ScanDirectory(root, path =>
				{
					if (!path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase)) return;
					if (ExcludedScenes.Contains(path)) return;
					if (effectScenes.Contains(path)) return; // warmed in the dedicated VFX stage
					coreScenes.Add(path);
				});
			}

			// 4. Dynamically scan standalone shaders (.gdshader)
			foreach (string root in ShaderScanRoots)
			{
				ScanDirectory(root, path =>
				{
					if (path.EndsWith(".gdshader", StringComparison.OrdinalIgnoreCase))
					{
						shaders.Add(path);
					}
				});
			}

			// 5. Dynamically scan loose materials, themes, and UI icons
			foreach (string root in ResourceScanRoots)
			{
				ScanDirectory(root, path =>
				{
					if (path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase)
						|| path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
						|| path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
						|| path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
						|| path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
					{
						looseResources.Add(path);
					}
				});
			}

			// Collect standalone .tres materials under effects and characters
			ScanDirectory("res://assets/effects/", path =>
			{
				if (path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase))
				{
					looseResources.Add(path);
				}
			});
			ScanDirectory("res://assets/characters/", path =>
			{
				if (path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase))
				{
					looseResources.Add(path);
				}
			});

			return new AssetPreloadManifest
			{
				CoreScenes = ToSortedArray(coreScenes),
				EffectScenes = ToSortedArray(effectScenes),
				Shaders = ToSortedArray(shaders),
				LooseResources = ToSortedArray(looseResources)
			};
		}

		public static string[] DiscoverSubfolders(string rootDir)
		{
			var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			CollectFoldersRecursive(NormalizeDir(rootDir), folders);
			return ToSortedArray(folders);
		}

		private static void CollectFoldersRecursive(string dirPath, HashSet<string> outFolders)
		{
			var dir = DirAccess.Open(dirPath);
			if (dir == null) return;
			outFolders.Add(dirPath);

			dir.ListDirBegin();
			string entry = dir.GetNext();
			while (!string.IsNullOrEmpty(entry))
			{
				if (entry != "." && entry != ".." && !entry.StartsWith("."))
				{
					if (dir.CurrentIsDir())
					{
						CollectFoldersRecursive($"{dirPath}{entry}/", outFolders);
					}
				}
				entry = dir.GetNext();
			}
			dir.ListDirEnd();
		}

		public static void ScanDirectory(string rootDir, Action<string> onResourcePath)
		{
			string normalized = NormalizeDir(rootDir);
			var dir = DirAccess.Open(normalized);
			if (dir == null) return;

			dir.ListDirBegin();
			string entry = dir.GetNext();
			while (!string.IsNullOrEmpty(entry))
			{
				if (entry != "." && entry != ".." && !entry.StartsWith("."))
				{
					string fullPath = $"{normalized}{entry}";
					if (dir.CurrentIsDir())
					{
						ScanDirectory($"{fullPath}/", onResourcePath);
					}
					else
					{
						string cleanPath = StripExportSuffix(fullPath);
						if (!string.IsNullOrEmpty(cleanPath)
							&& !cleanPath.EndsWith(".uid", StringComparison.OrdinalIgnoreCase)
							&& !cleanPath.EndsWith(".gd", StringComparison.OrdinalIgnoreCase)
							&& !cleanPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
							&& !cleanPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
							&& ResourceLoader.Exists(cleanPath)
							&& HasValidDependencies(cleanPath))
						{
							onResourcePath(cleanPath);
						}
					}
				}
				entry = dir.GetNext();
			}
			dir.ListDirEnd();
		}

		private static bool HasValidDependencies(string path)
		{
			if (!path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase)
				&& !path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}

			string[] deps = ResourceLoader.GetDependencies(path);
			for (int i = 0; i < deps.Length; i++)
			{
				string dep = deps[i];
				int resIdx = dep.IndexOf("res://", StringComparison.OrdinalIgnoreCase);
				if (resIdx >= 0)
				{
					string depPath = dep.Substring(resIdx);
					if (!ResourceLoader.Exists(depPath))
					{
						return false;
					}
				}
			}
			return true;
		}

		private static string StripExportSuffix(string path)
		{
			if (path.EndsWith(".remap", StringComparison.OrdinalIgnoreCase))
			{
				return path.Substring(0, path.Length - ".remap".Length);
			}
			if (path.EndsWith(".import", StringComparison.OrdinalIgnoreCase))
			{
				return path.Substring(0, path.Length - ".import".Length);
			}
			return path;
		}

		private static string NormalizeDir(string dir) =>
			string.IsNullOrEmpty(dir) ? "" : (dir.EndsWith("/") ? dir : dir + "/");

		private static string[] ToSortedArray(HashSet<string> set)
		{
			var arr = new string[set.Count];
			set.CopyTo(arr);
			Array.Sort(arr, StringComparer.OrdinalIgnoreCase);
			return arr;
		}
	}
}
