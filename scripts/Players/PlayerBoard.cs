using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Common;

namespace MoeChess.Players
{
	// Physical player board in the 3x3 overworld (hex fields, bench, units).
	public partial class PlayerBoard : Node3D
	{
		[Export] public int BoardId { get; set; } = 1;
		[Export] public int OwnerPlayerId { get; set; } = 1;
		[Export] public string BoardScenePath { get; set; } = "";
		public Vector3 BoardCenter => IsInsideTree() ? GlobalPosition : Position;

		public StaticBody3D BoardFloor { get; private set; }
		public Node3D BoundaryWalls { get; private set; }
		public Node3D BoardThemeRoot { get; private set; }
		private BoardViewOptimizer _boardViewOptimizer;
		public BoardGoldInterestTrack DefaultInterestTrack { get; private set; }
		public int CurrentHostInterestTier { get; private set; }
		public int CurrentEnemyInterestTier { get; private set; }
		public Godot.Environment BoardAtmosphereEnvironment { get; private set; }
		public bool HasCustomSunLighting { get; private set; }
		public Color BoardSunColor { get; private set; } = new Color(1f, 0.96f, 0.88f, 1f);
		public float BoardSunEnergy { get; private set; } = 1.0f;
		public float BoardSunSpecular { get; private set; } = 0.08f;
		public float BoardSunShadowOpacity { get; private set; } = 0.52f;
		public const float DefaultCameraZoomDistance = 27.5f;

		public Vector2 WalkBoundsMin { get; private set; } = new Vector2(-15.2f, -13.2f);
		public Vector2 WalkBoundsMax { get; private set; } = new Vector2(15.2f, 13.2f);
		public float DefaultZoomDistance { get; private set; } = DefaultCameraZoomDistance;
		public float MaxZoomDistance { get; private set; } = DefaultCameraZoomDistance;

		public Node PlayerHexField { get; private set; }
		public Node EnemyHexField { get; private set; }
		public Node PlayerBench { get; private set; }
		public Node EnemyBench { get; private set; }

		public Node3D UnitsContainer { get; private set; }
		public Node3D VfxContainer { get; private set; }
		public Node3D HostModelNode { get; private set; }
		public Node3D VisitorModelNode { get; private set; }

		public Label3D BoardLabel { get; private set; }

		// Local offsets on the board
		public static readonly Vector3 HostModelLocalOffset = new Vector3(-12.0f, 0f, 8.5f);
		public static readonly Vector3 VisitorModelLocalOffset = new Vector3(12.0f, 0f, -8.5f);

		public static PlayerBoard Create(int boardId, int ownerPlayerId, Vector3 worldPosition, string boardScenePath = "")
		{
			var board = new PlayerBoard
			{
				Name = $"PlayerBoard_{boardId}",
				BoardId = boardId,
				OwnerPlayerId = ownerPlayerId,
				BoardScenePath = boardScenePath ?? "",
				Position = worldPosition
			};
			board.BuildBoardStructure();
			return board;
		}

		public void BuildBoardStructure()
		{
			// 1 & 2. Board visuals, collisions, atmosphere, and interest track
			BuildBoardVisuals();

			// 3. Player Hex Field (Bottom hexes, facing North)
			var hexScene = ResourceCache.GetScene("res://scenes/hex_field.tscn");
			if (hexScene != null)
			{
				PlayerHexField = hexScene.Instantiate();
				PlayerHexField.Name = "PlayerHexField";
				(PlayerHexField as Node3D).Position = new Vector3(0f, 0f, 5.2f);
				AddChild(PlayerHexField);

				// 4. Enemy Hex Field (Top hexes, facing South)
				EnemyHexField = hexScene.Instantiate();
				EnemyHexField.Name = "EnemyHexField";
				(EnemyHexField as Node3D).Position = new Vector3(0f, 0f, -5.2f);
				EnemyHexField.Set("is_enemy_field", true);
				AddChild(EnemyHexField);
			}

			// 5. Benches
			var benchScene = ResourceCache.GetScene("res://scenes/bench.tscn");
			if (benchScene != null)
			{
				PlayerBench = benchScene.Instantiate();
				PlayerBench.Name = "PlayerBench";
				(PlayerBench as Node3D).Position = new Vector3(0f, 0f, 11.5f);
				AddChild(PlayerBench);

				EnemyBench = benchScene.Instantiate();
				EnemyBench.Name = "EnemyBench";
				var eb3d = EnemyBench as Node3D;
				eb3d.Position = new Vector3(0f, 0f, -11.5f);
				eb3d.RotationDegrees = new Vector3(0f, 180f, 0f);
				EnemyBench.Set("is_player_bench", false);
				eb3d.Visible = false;
				AddChild(EnemyBench);
			}

			// 6. Containers
			UnitsContainer = new Node3D { Name = "UnitsContainer" };
			AddChild(UnitsContainer);

			VfxContainer = new Node3D { Name = "VfxContainer" };
			AddChild(VfxContainer);

			// 7. Board Label (hidden to remove floating msg in game)
			BoardLabel = new Label3D
			{
				Name = "BoardLabel",
				Visible = false,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
			};
			AddChild(BoardLabel);
		}

		private void BuildBoardVisuals()
		{
			if (!TryBuildThemedBoard())
			{
				BoardFloor = new StaticBody3D { Name = "BoardFloor" };
				var floorShape = new CollisionShape3D
				{
					Name = "FloorCollision",
					Position = new Vector3(0f, -0.2f, 0f),
					Shape = new BoxShape3D { Size = new Vector3(31.894f, 0.4f, 28.0f) }
				};
				BoardFloor.AddChild(floorShape);

				var floorMesh = new MeshInstance3D
				{
					Name = "FloorMesh",
					Position = new Vector3(0f, -0.2f, 0f),
					Mesh = new BoxMesh { Size = new Vector3(31.894f, 0.4f, 28.0f) },
					CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
				};
				if (ResourceLoader.Exists("res://materials/arena_floor.tres"))
				{
					floorMesh.MaterialOverride = GD.Load<Material>("res://materials/arena_floor.tres");
				}
				BoardFloor.AddChild(floorMesh);
				AddChild(BoardFloor);
				MoveChild(BoardFloor, 0);

				BoundaryWalls = new Node3D { Name = "BoundaryWalls" };
				AddWall(BoundaryWalls, "NorthWall", new Vector3(0f, 1.5f, -14.5f), new Vector3(33.894f, 3f, 1f));
				AddWall(BoundaryWalls, "SouthWall", new Vector3(0f, 1.5f, 14.5f), new Vector3(33.894f, 3f, 1f));
				AddWall(BoundaryWalls, "EastWall", new Vector3(16.447f, 1.5f, 0f), new Vector3(1f, 3f, 30f));
				AddWall(BoundaryWalls, "WestWall", new Vector3(-16.447f, 1.5f, 0f), new Vector3(1f, 3f, 30f));
				AddChild(BoundaryWalls);
			}

			// Add default 5+5 gold interest track if theme has no custom handler
			if (BoardThemeRoot == null || !BoardThemeRoot.HasMethod("set_gold_interest"))
			{
				DefaultInterestTrack = new BoardGoldInterestTrack();
				AddChild(DefaultInterestTrack);
			}
		}

		// Hot-swaps board theme visuals without disturbing units or combat state.
		public bool ApplyBoardScene(string newBoardScenePath)
		{
			string normalized = (newBoardScenePath ?? "").Trim();
			bool hasVisuals = (BoardThemeRoot != null && GodotObject.IsInstanceValid(BoardThemeRoot))
				|| (BoardFloor != null && GodotObject.IsInstanceValid(BoardFloor));
			if (hasVisuals && string.Equals(BoardScenePath ?? "", normalized, StringComparison.OrdinalIgnoreCase))
				return false;

			_boardViewOptimizer?.Release();
			// Tear down old visual floor, walls, and default interest track
			if (BoardThemeRoot != null && GodotObject.IsInstanceValid(BoardThemeRoot))
			{
				BoardThemeRoot.GetParent()?.RemoveChild(BoardThemeRoot);
				BoardThemeRoot.QueueFree();
				BoardThemeRoot = null;
				BoardFloor = null;
			}
			else if (BoardFloor != null && GodotObject.IsInstanceValid(BoardFloor))
			{
				BoardFloor.GetParent()?.RemoveChild(BoardFloor);
				BoardFloor.QueueFree();
				BoardFloor = null;
			}

			if (BoundaryWalls != null && GodotObject.IsInstanceValid(BoundaryWalls))
			{
				BoundaryWalls.GetParent()?.RemoveChild(BoundaryWalls);
				BoundaryWalls.QueueFree();
				BoundaryWalls = null;
			}

			if (DefaultInterestTrack != null && GodotObject.IsInstanceValid(DefaultInterestTrack))
			{
				DefaultInterestTrack.GetParent()?.RemoveChild(DefaultInterestTrack);
				DefaultInterestTrack.QueueFree();
				DefaultInterestTrack = null;
			}

			// Reset per-board metadata before loading the replacement theme
			BoardAtmosphereEnvironment = null;
			HasCustomSunLighting = false;
			BoardSunColor = new Color(1f, 0.96f, 0.88f, 1f);
			BoardSunEnergy = 1.0f;
			BoardSunSpecular = 0.08f;
			BoardSunShadowOpacity = 0.52f;
			WalkBoundsMin = new Vector2(-15.2f, -13.2f);
			WalkBoundsMax = new Vector2(15.2f, 13.2f);
			DefaultZoomDistance = DefaultCameraZoomDistance;
			MaxZoomDistance = DefaultCameraZoomDistance;

			BoardScenePath = normalized;
			BuildBoardVisuals();
			if (BoardThemeRoot != null && GodotObject.IsInstanceValid(BoardThemeRoot))
				MoveChild(BoardThemeRoot, 0);

			UpdateGoldInterest(CurrentHostInterestTier, CurrentEnemyInterestTier);
			_lastFloorCombatCalm = -1f;
			SetFloorCombatCalm(CombatFloorCalmController.Instance?.CurrentCalm ?? 0f);
			ApplyPovVisibility(PovRenderOptimizer.IsBoardViewed(BoardId), force: true);
			return true;
		}

		private bool TryBuildThemedBoard()
		{
			var packed = ResourceCache.GetScene(BoardScenePath);
			if (packed == null) return false;

			var theme = packed.Instantiate<Node3D>();
			if (theme == null) return false;

			theme.Name = "BoardTheme";
			BoardThemeRoot = theme;

			// Extract board lighting metadata, then strip preview lights/environment.
			var embeddedEnv = theme.FindChild("WorldEnvironment", true, false) as WorldEnvironment;
			if (embeddedEnv != null)
			{
				if (embeddedEnv.Environment != null)
					BoardAtmosphereEnvironment = embeddedEnv.Environment.Duplicate() as Godot.Environment ?? embeddedEnv.Environment;
				embeddedEnv.GetParent()?.RemoveChild(embeddedEnv);
				embeddedEnv.QueueFree();
			}
			else if (theme.HasMeta("atmosphere_profile"))
			{
				string envPath = theme.GetMeta("atmosphere_profile").AsString();
				if (ResourceCache.Exists(envPath))
				{
					var loadedEnv = GD.Load<Godot.Environment>(envPath);
					if (loadedEnv != null)
						BoardAtmosphereEnvironment = loadedEnv.Duplicate() as Godot.Environment ?? loadedEnv;
				}
			}

			foreach (Node dlNode in theme.FindChildren("*", "DirectionalLight3D", true, false))
			{
				if (dlNode is DirectionalLight3D dl)
				{
					HasCustomSunLighting = true;
					BoardSunColor = dl.LightColor;
					BoardSunEnergy = dl.LightEnergy;
					BoardSunSpecular = dl.LightSpecular;
					BoardSunShadowOpacity = dl.ShadowOpacity;
					dl.GetParent()?.RemoveChild(dl);
					dl.QueueFree();
				}
			}

			if (theme.HasMeta("walk_bounds_min"))
				WalkBoundsMin = theme.GetMeta("walk_bounds_min").AsVector2();
			if (theme.HasMeta("walk_bounds_max"))
				WalkBoundsMax = theme.GetMeta("walk_bounds_max").AsVector2();
			if (theme.HasMeta("default_zoom_distance"))
				DefaultZoomDistance = Mathf.Max(3.5f, theme.GetMeta("default_zoom_distance").AsSingle());
			if (theme.HasMeta("max_zoom_distance"))
				MaxZoomDistance = Mathf.Max(DefaultZoomDistance, theme.GetMeta("max_zoom_distance").AsSingle());

			AddChild(theme);
			BoardFloor = theme.FindChild("BoardFloor", true, false) as StaticBody3D;
			if (_boardViewOptimizer == null)
			{
				_boardViewOptimizer = new BoardViewOptimizer { Name = "BoardViewOptimizer" };
				AddChild(_boardViewOptimizer);
			}
			_boardViewOptimizer.Initialize(this, theme);
			return BoardFloor != null;
		}

		public void RegisterBoardVisual(MeshInstance3D mesh) => _boardViewOptimizer?.RegisterVisual(mesh);
		public void RefreshBoardViewQuality() => _boardViewOptimizer?.RefreshNow();
		public override void _ExitTree() => _boardViewOptimizer?.Release();

		public void UpdateGoldInterest(PlayerData host, PlayerData visitor)
		{
			int hostTier = (host != null && host.IsAlive) ? host.GoldInterest : 0;
			int visitorTier = (visitor != null && visitor.IsAlive) ? visitor.GoldInterest : 0;
			UpdateGoldInterest(hostTier, visitorTier);
		}

		public void UpdateGoldInterest(int hostTier, int enemyTier)
		{
			hostTier = Mathf.Clamp(hostTier, 0, 5);
			enemyTier = Mathf.Clamp(enemyTier, 0, 5);
			CurrentHostInterestTier = hostTier;
			CurrentEnemyInterestTier = enemyTier;

			if (BoardThemeRoot != null && GodotObject.IsInstanceValid(BoardThemeRoot) && BoardThemeRoot.HasMethod("set_gold_interest"))
			{
				BoardThemeRoot.Call("set_gold_interest", hostTier, enemyTier);
				return;
			}

			if (DefaultInterestTrack != null && GodotObject.IsInstanceValid(DefaultInterestTrack))
			{
				DefaultInterestTrack.SetGoldInterest(hostTier, enemyTier);
			}
		}

		private float _lastFloorCombatCalm = -1f;

		public void SetFloorCombatCalm(float calm)
		{
			calm = Mathf.Clamp(calm, 0f, 1f);
			if (Mathf.Abs(calm - _lastFloorCombatCalm) < 0.002f) return;
			_lastFloorCombatCalm = calm;

			if (BoardFloor == null || !GodotObject.IsInstanceValid(BoardFloor)) return;
			int count = BoardFloor.GetChildCount();
			for (int i = 0; i < count; i++)
			{
				if (BoardFloor.GetChild(i) is MeshInstance3D floorMesh && GodotObject.IsInstanceValid(floorMesh))
				{
					floorMesh.SetInstanceShaderParameter("combat_calm", calm);
				}
			}
		}

		private static void AddWall(Node parent, string name, Vector3 pos, Vector3 size)
		{
			var wall = new StaticBody3D { Name = name, Position = pos };
			var col = new CollisionShape3D
			{
				Shape = new BoxShape3D { Size = size }
			};
			wall.AddChild(col);
			parent.AddChild(wall);
		}

		private void RepositionHomeFieldUnitsForSnapshot(PlayerData player)
		{
			if (player == null || PlayerHexField == null) return;

			var boardUnits = UnitBase.GetUnitsForBoard(BoardId);
			if (boardUnits.Count == 0) return;

			var existing = new List<UnitBase>();
			for (int i = 0; i < boardUnits.Count; i++)
			{
				var u = boardUnits[i];
				if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
				if (u.IsEnemyUnit || u.OwningPlayerNumber != player.Id) continue;
				if (u.HexCoord.X < 0 || u.HexCoord.Y < 0) continue;
				existing.Add(u);
			}
			if (existing.Count == 0) return;
			if (HomePlacementMatchesSnapshot(player, existing)) return;

			for (int i = 0; i < existing.Count; i++)
			{
				var u = existing[i];
				PlayerHexField.Call("unplace_unit", u.HexCoord.X, u.HexCoord.Y);
				u.HexCoord = new Vector2I(-1, -1);
			}

			var used = new HashSet<UnitBase>();
			foreach (var d in player.DeployedUnits)
			{
				UnitBase match = null;
				for (int i = 0; i < existing.Count; i++)
				{
					var u = existing[i];
					if (used.Contains(u)) continue;
					if (d.StarLevel > 0 && u.Stats.star_lv != d.StarLevel) continue;
					if (d.UnitName == u.UnitName || d.UnitId == (GameDatabase.GetUnit(u.UnitName)?.Id ?? 1))
					{
						match = u;
						break;
					}
				}
				if (match == null) continue;

				bool placed = (bool)PlayerHexField.Call("place_unit", d.HexRow, d.HexCol, match);
				if (placed)
				{
					match.HexCoord = new Vector2I(d.HexRow, d.HexCol);
					used.Add(match);
				}
			}
		}

		private bool HomePlacementMatchesSnapshot(PlayerData player, List<UnitBase> existing)
		{
			if (existing.Count != player.DeployedUnits.Count) return false;
			var coords = new HashSet<Vector2I>();
			foreach (var data in player.DeployedUnits)
			{
				var coord = new Vector2I(data.HexRow, data.HexCol);
				if (coord.X < 0 || coord.X >= 4 || coord.Y < 0 || coord.Y >= 9 || !coords.Add(coord)) return false;
				var match = PlayerHexField.Call("get_unit_at_hex", coord.X, coord.Y).AsGodotObject() as UnitBase;
				if (match == null || !existing.Contains(match) || !GodotObject.IsInstanceValid(match) || match.IsQueuedForDeletion()
					|| match.IsEnemyUnit || match.OwningPlayerNumber != player.Id || match.GetParent() != UnitsContainer
					|| match.CurrentState == UnitState.Benched || match.BenchSlotIndex >= 0 || match.Stats == null
					|| match.Stats.star_lv != data.StarLevel || match.HexCoord != coord
					|| (data.UnitName != match.UnitName && data.UnitId != (GameDatabase.GetUnit(match.UnitName)?.Id ?? -1))) return false;
			}
			return true;
		}

		private static bool ItemsMatch(int[] equipped, List<int> expected)
		{
			if (equipped == null || equipped.Length < 3) return false;
			for (int i = 0; i < 3; i++)
			{
				int exp = (expected != null && i < expected.Count) ? expected[i] : 0;
				if (equipped[i] != exp) return false;
			}
			return true;
		}

		private static bool DictFloatMatch(Dictionary<string, float> a, Dictionary<string, float> b)
		{
			int countA = a?.Count ?? 0;
			int countB = b?.Count ?? 0;
			if (countA != countB) return false;
			if (countA == 0) return true;
			foreach (var kvp in a)
			{
				if (!b.TryGetValue(kvp.Key, out float val) || Math.Abs(val - kvp.Value) > 0.0001f)
					return false;
			}
			return true;
		}

		private static bool PermanentBonusesMatch(UnitBase u, UnitPlacementData match)
		{
			if (!DictFloatMatch(u.PermanentStatBonuses, match.PermanentBonuses)) return false;
			if (!DictFloatMatch(u.PersistentStacks, match.PersistentStacks)) return false;

			int statusA = u.PermanentStatuses?.Count ?? 0;
			int statusB = match.PermanentStatuses?.Count ?? 0;
			if (statusA != statusB) return false;
			for (int i = 0; i < statusA; i++)
			{
				if (!string.Equals(u.PermanentStatuses[i], match.PermanentStatuses[i], StringComparison.OrdinalIgnoreCase))
					return false;
			}

			int keyedA = u.KeyedPermanentStatBonuses?.Count ?? 0;
			int keyedB = match.KeyedPermanentBonuses?.Count ?? 0;
			if (keyedA != keyedB) return false;
			if (keyedA > 0)
			{
				foreach (var kvp in u.KeyedPermanentStatBonuses)
				{
					if (!match.KeyedPermanentBonuses.TryGetValue(kvp.Key, out var bDict) || !DictFloatMatch(kvp.Value, bDict))
						return false;
				}
			}
			return true;
		}

		private static bool IsCleanBenchUnit(UnitBase u, UnitPlacementData match)
		{
			if (u == null || match == null || u.Stats == null) return false;
			int expectedStar = match.StarLevel > 0 ? match.StarLevel : u.Stats.star_lv;
			return u.CurrentState == UnitState.Benched
				&& !u.Stats.IsDead
				&& u.Stats.star_lv == expectedStar
				&& u.Stats.health_current == u.Stats.health_total
				&& u.Stats.mana_current == u.Stats.mana_starting
				&& u.Stats.shield_current == 0
				&& u.DissolveProgress == 0f
				&& u.ActiveStatuses.Count == (u.PermanentStatuses?.Count ?? 0)
				&& u.RoundStacks.Count == 0
				&& ItemsMatch(u.Stats.items, match.Items)
				&& PermanentBonusesMatch(u, match);
		}

		private static void RestoreRetainedUnit(UnitBase unit, UnitPlacementData placement)
		{
			var bars = unit.HealthBar3D;
			bars?.BeginRefreshDeferral();
			try
			{
				GameActions.ApplyPlacementDataToUnit(unit, placement);
				unit.ResetToOriginalStats();
				unit.ClearTriggerSleeps();
			}
			finally
			{
				if (GodotObject.IsInstanceValid(bars)) bars.EndRefreshDeferral();
			}
		}

		public void DeployHomeUnits(PlayerData player)
		{
			if (player == null) return;

			{
				RepositionHomeFieldUnitsForSnapshot(player);
			}

			var keptUnits = new HashSet<UnitBase>();

			// 1. Deployed units on PlayerHexField
			if (PlayerHexField != null)
			{
				var satisfiedHexes = new HashSet<Vector2I>();
				var deployedGrid = new UnitPlacementData[4, 9];
				foreach (var d in player.DeployedUnits)
				{
					if (d != null && d.HexRow >= 0 && d.HexRow < 4 && d.HexCol >= 0 && d.HexCol < 9 && deployedGrid[d.HexRow, d.HexCol] == null)
					{
						deployedGrid[d.HexRow, d.HexCol] = d;
					}
				}

				// Reconcile existing valid units already placed on hex field
				for (int r = 0; r < 4; r++)
				{
					for (int c = 0; c < 9; c++)
					{
						var u = PlayerHexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
						if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.IsEnemyUnit && u.OwningPlayerNumber == player.Id)
						{
							var candidate = deployedGrid[r, c];
							var match = (candidate != null && (candidate.UnitName == u.UnitName || candidate.UnitId == (GameDatabase.GetUnit(u.UnitName)?.Id ?? -1)))
								? candidate
								: null;
							if (match != null && match.StarLevel == u.Stats.star_lv)
							{
								// Match found: keep unit in-place, snap to resting hex, and restore stats
								keptUnits.Add(u);
								satisfiedHexes.Add(new Vector2I(r, c));
								u.CurrentState = UnitState.OnField;
								if (u.LastDeployedOrder == 0) u.MarkFieldDeployed();
								u.HexCoord = new Vector2I(r, c);
								u.SetFacingNorth();
								var hexWorldPos = (Vector3)PlayerHexField.Call("get_hex_global_position", r, c);
								u.GlobalPosition = hexWorldPos;
								u.RestingPosition = hexWorldPos;
								u.Velocity = Vector3.Zero;
								u.CombatAI?.StopCombat();
								if (u.Collider != null) u.Collider.Disabled = false;
								RestoreRetainedUnit(u, match);
								u.ResetDeathFade();
							}
							else
							{
								PlayerHexField.Call("unplace_unit", r, c);
							}
						}
					}
				}

				// Spawn any deployed units not yet satisfied
				foreach (var uData in player.DeployedUnits)
				{
					var targetCoord = new Vector2I(uData.HexRow, uData.HexCol);
					if (satisfiedHexes.Contains(targetCoord)) continue;

					var unitData = GameDatabase.GetUnitById(uData.UnitId) ?? GameDatabase.GetUnit(uData.UnitName);
					if (unitData == null || string.IsNullOrEmpty(unitData.ScenePath)) continue;

					var scene = ResourceCache.GetScene(unitData.ScenePath);
					if (scene == null) continue;

					var unit = scene.Instantiate<UnitBase>();
					if (unit == null) continue;

					unit.UnitName = unitData.Name;
					unit.Cost = unitData.Cost;
					unit.OwningPlayerNumber = player.Id;
					unit.OwningPlayerName = player.Name;
					unit.IsEnemyUnit = false;
					unit.BoardId = BoardId;

					UnitsContainer.AddChild(unit);
					unit.SetStarLevel(uData.StarLevel);

					if (uData.Items != null)
					{
						for (int i = 0; i < uData.Items.Count && i < 3; i++)
						{
							if (uData.Items[i] > 0) unit.Stats.EquipItem(uData.Items[i], i);
						}
					}

					if (uData.PermanentBonuses != null)
					{
						foreach (var kvp in uData.PermanentBonuses)
							unit.PermanentStatBonuses[kvp.Key] = kvp.Value;
					}
					if (uData.PermanentStatuses != null)
					{
						foreach (var st in uData.PermanentStatuses)
							unit.PermanentStatuses.Add(st);
					}
					if (uData.PersistentStacks != null)
					{
						foreach (var kvp in uData.PersistentStacks)
							unit.PersistentStacks[kvp.Key] = kvp.Value;
					}
					if (uData.KeyedPermanentBonuses != null)
					{
						foreach (var source in uData.KeyedPermanentBonuses)
							unit.KeyedPermanentStatBonuses[source.Key] = new Dictionary<string, float>(source.Value, StringComparer.OrdinalIgnoreCase);
					}
					unit.ApplyPermanentBonuses();

					var hexWorldPos = (Vector3)PlayerHexField.Call("get_hex_global_position", uData.HexRow, uData.HexCol);
					unit.GlobalPosition = hexWorldPos;
					unit.RestingPosition = hexWorldPos;
					unit.Velocity = Vector3.Zero;
					unit.SetFacingNorth();
					unit.PlayStand();
					if (unit.Collider != null) unit.Collider.Disabled = false;
					if (unit.Stats != null)
					{
						unit.Stats.health_current = unit.Stats.health_total;
						unit.Stats.mana_current = unit.Stats.mana_starting;
					}

					bool placed = (bool)PlayerHexField.Call("place_unit", uData.HexRow, uData.HexCol, unit);
					if (!placed)
					{
						Vector2I freeHex = FindFirstFreeHex(PlayerHexField);
						if (freeHex.X >= 0)
						{
							PlayerHexField.Call("place_unit", freeHex.X, freeHex.Y, unit);
							unit.HexCoord = freeHex;
							unit.GlobalPosition = (Vector3)PlayerHexField.Call("get_hex_global_position", freeHex.X, freeHex.Y);
							unit.RestingPosition = unit.GlobalPosition;
						}
					}
					else
					{
						unit.HexCoord = targetCoord;
					}
					unit.CurrentState = UnitState.OnField;
					if (unit.LastDeployedOrder == 0) unit.MarkFieldDeployed();
					unit.SetFacingNorth();
					unit.RestingPosition = unit.GlobalPosition;
					if (unit.CombatAI != null)
					{
						unit.CombatAI.CurrentGridCoord = new Vector2I(-1, -1);
						unit.CombatAI.ClearCachedPath();
					}
					if (unit.HealthBar3D != null) unit.HealthBar3D.UpdateBars();

					keptUnits.Add(unit);
					satisfiedHexes.Add(unit.HexCoord);
				}
			}

			// 2. Bench units on PlayerBench
			if (PlayerBench != null)
			{
				// Sanitize player.BenchUnits: drop invalid slots and deduplicate
				if (player.BenchUnits != null)
				{
					player.BenchUnits.RemoveAll(b => b == null || b.BenchSlot < 0 || b.BenchSlot >= 10);
					var seenSlots = new HashSet<int>();
					var deduped = new List<UnitPlacementData>();
					foreach (var b in player.BenchUnits)
					{
						if (seenSlots.Add(b.BenchSlot))
						{
							deduped.Add(b);
						}
					}
					player.BenchUnits = deduped;
				}

				var satisfiedSlots = new HashSet<int>();

				// Solo safety net: restore player.BenchUnits from PlayerBench if empty.
				if (player.BenchUnits.Count == 0 &&
					!(MoeChess.Network.NetworkManager.Instance?.IsConnectedToGame ?? false))
				{
					for (int s = 0; s < 10; s++)
					{
						var u = PlayerBench.Call("get_unit_at_slot", s).AsGodotObject() as UnitBase;
						if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.IsEnemyUnit && u.OwningPlayerNumber == player.Id)
						{
							player.BenchUnits.Add(new UnitPlacementData
							{
								UnitId = GameDatabase.GetUnit(u.UnitName)?.Id ?? 1,
								UnitName = u.UnitName,
								StarLevel = u.Stats.star_lv,
								BenchSlot = s
							});
						}
					}
				}

				var unmatchedBenchUnits = new List<UnitPlacementData>(player.BenchUnits);

				// Reconcile existing valid units already placed on bench
				for (int s = 0; s < 10; s++)
				{
					var u = PlayerBench.Call("get_unit_at_slot", s).AsGodotObject() as UnitBase;
					if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion())
					{
						if (!u.IsEnemyUnit && u.OwningPlayerNumber == player.Id)
						{
							int uUnitId = GameDatabase.GetUnit(u.UnitName)?.Id ?? -1;

							// 1. Exact slot match first
							var match = unmatchedBenchUnits.FirstOrDefault(b => b.BenchSlot == s && (b.UnitName == u.UnitName || b.UnitId == uUnitId) && b.StarLevel == u.Stats.star_lv);

							// 2. Fallback match if no exact slot match (slot shifted or desynced)
							if (match == null)
							{
								match = unmatchedBenchUnits.FirstOrDefault(b => (b.UnitName == u.UnitName || b.UnitId == uUnitId) && b.StarLevel == u.Stats.star_lv);
								if (match != null)
								{
									match.BenchSlot = s;
								}
							}

							if (match != null)
							{
								unmatchedBenchUnits.Remove(match);
								keptUnits.Add(u);
								satisfiedSlots.Add(s);
								bool isClean = IsCleanBenchUnit(u, match);
								u.CurrentState = UnitState.Benched;
								u.BenchSlotIndex = s;
								u.HexCoord = new Vector2I(match.HexRow, match.HexCol);
								u.SetFacingSouth();
								u.RestingPosition = u.GlobalPosition;
								if (!isClean)
								{
									RestoreRetainedUnit(u, match);
								}
								continue;
							}
						}
					}

					// Unmatched or dirty slot: unbench and free the stale unit
					var unbenched = PlayerBench.Call("unbench_unit", s).AsGodotObject() as Node;
					if (unbenched != null && GodotObject.IsInstanceValid(unbenched) && !unbenched.IsQueuedForDeletion())
					{
						unbenched.GetParent()?.RemoveChild(unbenched);
						{
							unbenched.QueueFree();
						}
					}
				}

				// Spawn any bench units not yet satisfied
				foreach (var bData in player.BenchUnits)
				{
					if (bData.BenchSlot < 0 || bData.BenchSlot >= 10 || satisfiedSlots.Contains(bData.BenchSlot)) continue;

					// Check if slot already has a valid matching unit on PlayerBench
					var existing = PlayerBench.Call("get_unit_at_slot", bData.BenchSlot).AsGodotObject() as UnitBase;
					if (existing != null && GodotObject.IsInstanceValid(existing) && !existing.IsQueuedForDeletion()
						&& !existing.IsEnemyUnit && existing.OwningPlayerNumber == player.Id)
					{
						int existingId = GameDatabase.GetUnit(existing.UnitName)?.Id ?? -1;
						if ((existing.UnitName == bData.UnitName || existingId == bData.UnitId) && existing.Stats.star_lv == bData.StarLevel)
						{
							keptUnits.Add(existing);
							satisfiedSlots.Add(bData.BenchSlot);
							existing.CurrentState = UnitState.Benched;
							existing.BenchSlotIndex = bData.BenchSlot;
							existing.SetFacingSouth();
							existing.RestingPosition = existing.GlobalPosition;
							if (existing.HealthBar3D != null) existing.HealthBar3D.UpdateBars();
							continue;
						}
					}

					var unitData = GameDatabase.GetUnitById(bData.UnitId) ?? GameDatabase.GetUnit(bData.UnitName);
					if (unitData == null || string.IsNullOrEmpty(unitData.ScenePath)) continue;

					var scene = ResourceCache.GetScene(unitData.ScenePath);
					if (scene == null) continue;

					var unit = scene.Instantiate<UnitBase>();
					if (unit == null) continue;

					unit.UnitName = unitData.Name;
					unit.Cost = unitData.Cost;
					unit.OwningPlayerNumber = player.Id;
					unit.OwningPlayerName = player.Name;
					unit.IsEnemyUnit = false;
					unit.BoardId = BoardId;

					UnitsContainer.AddChild(unit);
					unit.SetStarLevel(bData.StarLevel);

					if (bData.Items != null)
					{
						for (int i = 0; i < bData.Items.Count && i < 3; i++)
						{
							if (bData.Items[i] > 0) unit.Stats.EquipItem(bData.Items[i], i);
						}
					}

					if (bData.PermanentBonuses != null)
					{
						foreach (var kvp in bData.PermanentBonuses)
							unit.PermanentStatBonuses[kvp.Key] = kvp.Value;
					}
					if (bData.PermanentStatuses != null)
					{
						foreach (var st in bData.PermanentStatuses)
							unit.PermanentStatuses.Add(st);
					}
					if (bData.PersistentStacks != null)
					{
						foreach (var kvp in bData.PersistentStacks)
							unit.PersistentStacks[kvp.Key] = kvp.Value;
					}
					if (bData.KeyedPermanentBonuses != null)
					{
						foreach (var source in bData.KeyedPermanentBonuses)
							unit.KeyedPermanentStatBonuses[source.Key] = new Dictionary<string, float>(source.Value, StringComparer.OrdinalIgnoreCase);
					}
					unit.ApplyPermanentBonuses();

					int targetSlot = bData.BenchSlot;
					bool benched = (bool)PlayerBench.Call("bench_unit", targetSlot, unit);
					if (!benched)
					{
						int freeSlot = FindFirstFreeBenchSlot(PlayerBench);
						if (freeSlot >= 0 && !satisfiedSlots.Contains(freeSlot))
						{
							benched = (bool)PlayerBench.Call("bench_unit", freeSlot, unit);
							if (benched)
							{
								targetSlot = freeSlot;
								bData.BenchSlot = freeSlot;
							}
						}
					}

					if (!benched)
					{
						// Could not bench unit; discard to prevent orphan duplicates
						UnitsContainer.RemoveChild(unit);
						{
							unit.QueueFree();
						}
						continue;
					}

					unit.BenchSlotIndex = targetSlot;
					unit.CurrentState = UnitState.Benched;
					unit.SetFacingSouth();
					unit.RestingPosition = unit.GlobalPosition;
					if (unit.HealthBar3D != null) unit.HealthBar3D.UpdateBars();

					keptUnits.Add(unit);
					satisfiedSlots.Add(targetSlot);
				}
			}

			// 3. Cleanly remove any other home units on this board that were not kept
			if (UnitsContainer != null)
			{
				var toRemove = new List<UnitBase>();
				var boardUnits = UnitBase.GetUnitsForBoard(BoardId);
				for (int i = 0; i < boardUnits.Count; i++)
				{
					var u = boardUnits[i];
					if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
					if (u.GetParent() != UnitsContainer) continue;
					if (!u.IsEnemyUnit && !keptUnits.Contains(u))
					{
						toRemove.Add(u);
					}
				}
				for (int i = 0; i < toRemove.Count; i++)
				{
					var u = toRemove[i];
					u.CombatAI?.StopCombat();
					HexBattleGrid.Instance?.RemoveUnit(u, BoardId);
					UnitsContainer.RemoveChild(u);
					{
						u.QueueFree();
					}
				}
			}

			UpdateBoardLabel(player);
		}


		public void DeployVisitingUnits(PlayerData visitor, bool reuseHomeUnits = false, PlayerBoard visitorBoard = null)
		{
			if (visitor == null || EnemyHexField == null) return;
			var reusableHomeUnits = new List<UnitBase>();
			if (reuseHomeUnits && visitorBoard != null && visitorBoard != this && visitorBoard.PlayerHexField != null)
			{
				var homeUnits = UnitBase.GetUnitsForBoard(visitorBoard.BoardId);
				for (int i = 0; i < homeUnits.Count; i++)
				{
					var u = homeUnits[i];
					if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
					if (u.IsEnemyUnit || u.OwningPlayerNumber != visitor.Id) continue;
					if (u.CurrentState == UnitState.Benched || u.BenchSlotIndex >= 0) continue;
					if (u.HexCoord.X < 0 || u.HexCoord.Y < 0) continue;
					reusableHomeUnits.Add(u);
				}
			}
			ClearVisitingUnits();

			if (EnemyHexField is Node3D eh3d)
			{
				eh3d.Visible = true;
			}
			if (EnemyBench is Node3D eb3d)
			{
				eb3d.Visible = true;
			}

			foreach (var oppUData in visitor.DeployedUnits)
			{
				{
					if (TryReuseVisitorFieldUnit(visitorBoard, visitor, oppUData, reusableHomeUnits))
					{
						continue;
					}
				}
				var unitData = GameDatabase.GetUnitById(oppUData.UnitId) ?? GameDatabase.GetUnit(oppUData.UnitName);
				if (unitData == null || string.IsNullOrEmpty(unitData.ScenePath)) continue;

				var scene = ResourceCache.GetScene(unitData.ScenePath);
				if (scene == null) continue;

				var unit = scene.Instantiate<UnitBase>();
				if (unit == null) continue;

				unit.UnitName = unitData.Name;
				unit.Cost = unitData.Cost;
				unit.OwningPlayerNumber = visitor.Id;
				unit.OwningPlayerName = visitor.Name;
				unit.IsEnemyUnit = true;
				unit.BoardId = BoardId;

				UnitsContainer.AddChild(unit);
				GameActions.ApplyPlacementDataToUnit(unit, oppUData);

				// Mirrored placement: row matches, col mirrored (8 - col)
				int mirroredRow = oppUData.HexRow;
				int mirroredCol = 8 - oppUData.HexCol;

				bool placed = (bool)EnemyHexField.Call("place_unit", mirroredRow, mirroredCol, unit);
				if (!placed)
				{
					Vector2I freeHex = FindFirstFreeHex(EnemyHexField);
					if (freeHex.X >= 0)
					{
						EnemyHexField.Call("place_unit", freeHex.X, freeHex.Y, unit);
						unit.HexCoord = freeHex;
					}
				}
				else
				{
					unit.HexCoord = new Vector2I(mirroredRow, mirroredCol);
				}
				unit.CurrentState = UnitState.OnField;
				unit.SetFacingSouth();
				unit.RestingPosition = unit.GlobalPosition;
				if (unit.CombatAI != null)
				{
					unit.CombatAI.CurrentGridCoord = new Vector2I(-1, -1);
					unit.CombatAI.ClearCachedPath();
				}

				if (unit.HealthBar3D != null) unit.HealthBar3D.UpdateBars();
			}

			if (CombatSimulationController.Instance?.IsStageLoopActive == true)
			{
				if (!reuseHomeUnits || visitorBoard?.PlayerBench == null) return;
				MoveStageBench(visitorBoard.PlayerBench, EnemyBench, visitor.Id, visiting: true);
				ApplyStageBenchState(visitor, visiting: true);
				return;
			}

			// Debug simulation only needs to display the currently viewed bench.
			int viewedBoard = PlayerManager.Instance != null
				? PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId)
				: 1;
			if (BoardId == viewedBoard && EnemyBench != null && visitor.BenchUnits != null)
			{
				var satisfiedVisitorSlots = new HashSet<int>();
				var dedupedVisitorBench = new List<UnitPlacementData>();
				foreach (var b in visitor.BenchUnits)
				{
					if (b != null && b.BenchSlot >= 0 && b.BenchSlot < 10 && satisfiedVisitorSlots.Add(b.BenchSlot))
					{
						dedupedVisitorBench.Add(b);
					}
				}
				satisfiedVisitorSlots.Clear();

				foreach (var bData in dedupedVisitorBench)
				{
					if (bData.BenchSlot < 0 || bData.BenchSlot >= 10 || satisfiedVisitorSlots.Contains(bData.BenchSlot)) continue;

					var unitData = GameDatabase.GetUnitById(bData.UnitId) ?? GameDatabase.GetUnit(bData.UnitName);
					if (unitData == null || string.IsNullOrEmpty(unitData.ScenePath)) continue;

					var scene = ResourceCache.GetScene(unitData.ScenePath);
					if (scene == null) continue;

					var unit = scene.Instantiate<UnitBase>();
					if (unit == null) continue;

					unit.UnitName = unitData.Name;
					unit.Cost = unitData.Cost;
					unit.OwningPlayerNumber = visitor.Id;
					unit.OwningPlayerName = visitor.Name;
					unit.IsEnemyUnit = true;
					unit.BoardId = BoardId;

					UnitsContainer.AddChild(unit);
					unit.SetStarLevel(bData.StarLevel);

					if (bData.Items != null)
					{
						for (int i = 0; i < bData.Items.Count && i < 3; i++)
						{
							if (bData.Items[i] > 0) unit.Stats.EquipItem(bData.Items[i], i);
						}
					}

					if (bData.PermanentBonuses != null)
					{
						foreach (var kvp in bData.PermanentBonuses)
							unit.PermanentStatBonuses[kvp.Key] = kvp.Value;
					}
					if (bData.PermanentStatuses != null)
					{
						foreach (var st in bData.PermanentStatuses)
							unit.PermanentStatuses.Add(st);
					}
					if (bData.PersistentStacks != null)
					{
						foreach (var kvp in bData.PersistentStacks)
							unit.PersistentStacks[kvp.Key] = kvp.Value;
					}
					if (bData.KeyedPermanentBonuses != null)
					{
						foreach (var source in bData.KeyedPermanentBonuses)
							unit.KeyedPermanentStatBonuses[source.Key] = new Dictionary<string, float>(source.Value, StringComparer.OrdinalIgnoreCase);
					}
					unit.ApplyPermanentBonuses();

					int targetSlot = bData.BenchSlot;
					bool benched = (bool)EnemyBench.Call("bench_unit", targetSlot, unit);
					if (!benched)
					{
						int freeSlot = FindFirstFreeBenchSlot(EnemyBench);
						if (freeSlot >= 0 && !satisfiedVisitorSlots.Contains(freeSlot))
						{
							benched = (bool)EnemyBench.Call("bench_unit", freeSlot, unit);
							if (benched)
							{
								targetSlot = freeSlot;
								bData.BenchSlot = freeSlot;
							}
						}
					}

					if (!benched)
					{
						UnitsContainer.RemoveChild(unit);
						unit.QueueFree();
						continue;
					}

					unit.BenchSlotIndex = targetSlot;
					unit.CurrentState = UnitState.Benched;
					unit.SetFacingNorth();
					unit.RestingPosition = unit.GlobalPosition;
					if (unit.HealthBar3D != null) unit.HealthBar3D.UpdateBars();

					satisfiedVisitorSlots.Add(targetSlot);
				}
			}
		}

		public void MoveStageBench(Node sourceBench, Node targetBench, int playerId, bool visiting)
		{
			if (sourceBench == null || targetBench == null) return;
			for (int slot = 0; slot < 10; slot++)
			{
				var unit = sourceBench.Call("get_unit_at_slot", slot).AsGodotObject() as UnitBase;
				if (unit == null || unit.OwningPlayerNumber != playerId) continue;
				if (!(bool)targetBench.Call("bench_unit", slot, unit)) continue;
				sourceBench.Call("unbench_unit", slot);
				unit.ReparentForStage(UnitsContainer);
				unit.BoardId = BoardId;
				unit.IsEnemyUnit = visiting;
				unit.CurrentState = UnitState.Benched;
				unit.BenchSlotIndex = slot;
				unit.RestingPosition = unit.GlobalPosition;
			}
		}

		public void ApplyStageBenchState(PlayerData player, bool visiting)
		{
			var bench = visiting ? EnemyBench : PlayerBench;
			if (player == null || bench == null) return;
			var drag = UnitDragController.Instance;
			if (drag?.DraggedUnit?.OwningPlayerNumber == player.Id)
				drag.CancelDrag();

			for (int slot = 0; slot < 10; slot++)
			{
				var incoming = player.BenchUnits.Find(data => data?.BenchSlot == slot);
				var unit = bench.Call("get_unit_at_slot", slot).AsGodotObject() as UnitBase;
				if (unit != null && (incoming == null || unit.OwningPlayerNumber != player.Id
					|| unit.UnitName != incoming.UnitName || unit.Stats.star_lv != incoming.StarLevel))
				{
					bench.Call("unbench_unit", slot);
					GameActions.StopAndDeregisterUnit(unit);
					unit.QueueFree();
					unit = null;
				}

				if (incoming == null) continue;
				if (unit == null)
				{
					var definition = GameDatabase.GetUnit(incoming.UnitName);
					if (definition == null || string.IsNullOrEmpty(definition.ScenePath)) continue;
					var scene = ResourceCache.GetScene(definition.ScenePath);
					if (scene == null) continue;
					unit = scene.Instantiate<UnitBase>();
					unit.UnitName = definition.Name;
					unit.Cost = definition.Cost;
					unit.OwningPlayerNumber = player.Id;
					unit.OwningPlayerName = player.Name;
					unit.IsEnemyUnit = visiting;
					unit.BoardId = BoardId;
					UnitsContainer.AddChild(unit);
				}

				GameActions.ApplyPlacementDataToUnit(unit, incoming);
				bench.Call("bench_unit", slot, unit);
				unit.CurrentState = UnitState.Benched;
				unit.SetFacingNorth();
				unit.RestingPosition = unit.GlobalPosition;
			}
		}

		public DummyUnit SpawnDummyUnit(Vector2I hex, int hp = 100000, bool clearVisitingUnits = true)
		{
			if (EnemyHexField == null) return null;
			if (clearVisitingUnits) ClearVisitingUnits();

			if (EnemyHexField is Node3D eh3d)
			{
				eh3d.Visible = true;
			}

			DummyUnit dummy = null;
			var scene = ResourceCache.GetScene("res://scenes/units/unit_dummy.tscn");
			if (scene != null) dummy = scene.Instantiate<DummyUnit>();
			if (dummy == null)
			{
				dummy = new DummyUnit();
			}

			dummy.UnitName = "Target Dummy";
			dummy.Cost = 0;
			dummy.OwningPlayerNumber = 0;
			dummy.OwningPlayerName = "Enemy";
			dummy.IsEnemyUnit = true;
			dummy.BoardId = BoardId;

			UnitsContainer.AddChild(dummy);

			EnemyHexField.Call("place_unit", hex.X, hex.Y, dummy);
			dummy.HexCoord = hex;
			dummy.CurrentState = UnitState.OnField;
			dummy.SetFacingSouth();
			dummy.ConfigureDummyStats(hp);
			dummy.RestingPosition = dummy.GlobalPosition;

			return dummy;
		}

		private void ClearUnitsMatching(bool isEnemy, Node hexField, Node bench = null)
		{
			ClearHexField(hexField);
			if (bench != null) ClearBench(bench);
			if (UnitsContainer != null)
			{
				var toRemove = new List<UnitBase>();
				var boardUnits = UnitBase.GetUnitsForBoard(BoardId);
				for (int i = 0; i < boardUnits.Count; i++)
				{
					var u = boardUnits[i];
					if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
					if (u.GetParent() != UnitsContainer) continue;
					if (u.IsEnemyUnit != isEnemy) continue;
					// Field-only clear when bench is null; never remove benched units
					if (bench == null && (u.CurrentState == UnitState.Benched || u.BenchSlotIndex >= 0))
					{
						continue;
					}
					toRemove.Add(u);
				}
				for (int i = 0; i < toRemove.Count; i++)
				{
					var u = toRemove[i];
					u.CombatAI?.StopCombat();
					HexBattleGrid.Instance?.RemoveUnit(u, BoardId);
					UnitsContainer.RemoveChild(u);
					u.QueueFree();
				}
			}
		}

		public void ClearHomeUnits() => ClearUnitsMatching(false, PlayerHexField, PlayerBench);
		public void ClearHomeFieldUnits() => ClearUnitsMatching(false, PlayerHexField, null);
		public void ClearVisitingUnits()
		{
			ClearUnitsMatching(true, EnemyHexField, EnemyBench);
			if (EnemyBench is Node3D eb3d)
			{
				eb3d.Visible = false;
			}
		}

		public void ClearAllUnits()
		{
			ClearHomeUnits();
			ClearVisitingUnits();
		}

		private bool TryReuseVisitorFieldUnit(PlayerBoard visitorBoard, PlayerData visitor, UnitPlacementData oppUData, List<UnitBase> reusableHomeUnits)
		{
			if (visitorBoard == null || visitor == null || oppUData == null || reusableHomeUnits == null || reusableHomeUnits.Count == 0) return false;

			UnitBase match = null;
			int matchIndex = -1;
			for (int i = 0; i < reusableHomeUnits.Count; i++)
			{
				var u = reusableHomeUnits[i];
				if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
				if (oppUData.StarLevel > 0 && u.Stats.star_lv != oppUData.StarLevel) continue;
				if (CombatSimulationController.Instance?.IsStageLoopActive == true
					&& (u.HexCoord.X != oppUData.HexRow || u.HexCoord.Y != oppUData.HexCol)) continue;
				if (oppUData.UnitName == u.UnitName || oppUData.UnitId == (GameDatabase.GetUnit(u.UnitName)?.Id ?? 1))
				{
					match = u;
					matchIndex = i;
					break;
				}
			}
			if (match == null) return false;
			reusableHomeUnits.RemoveAt(matchIndex);

			var bars = match.HealthBar3D;
			if (GodotObject.IsInstanceValid(bars)) bars.BeginRefreshDeferral();
			try
			{
				var oldCoord = match.HexCoord;
				PlayerManager.Instance?.RecordVisitorTransfer(match, visitorBoard, this, visitor.Id, oldCoord);
				if (oldCoord.X >= 0 && oldCoord.Y >= 0)
				{
					visitorBoard.PlayerHexField.Call("unplace_unit", oldCoord.X, oldCoord.Y);
				}
				match.HexCoord = new Vector2I(-1, -1);
				bool staged = CombatSimulationController.Instance?.IsStageLoopActive == true;
				if (!staged && match.GetParent() == visitorBoard.UnitsContainer)
				{
					visitorBoard.UnitsContainer.RemoveChild(match);
				}
				match.IsEnemyUnit = true;
				match.BoardId = BoardId;
				match.OwningPlayerNumber = visitor.Id;
				match.OwningPlayerName = visitor.Name;
				if (staged)
				{
					match.ReparentForStage(UnitsContainer);
				}
				else
				{
					UnitsContainer.AddChild(match);
				}
				if (oppUData.StarLevel > 0) match.SetStarLevel(oppUData.StarLevel);
				if (match.Stats != null)
				{
					match.Stats.health_current = match.Stats.health_max;
					match.Stats.mana_current = match.Stats.mana_starting;
				}
				match.BenchSlotIndex = -1;
				match.CombatAI?.StopCombat();
				match.ClearTriggerSleeps();
				match.ClearAbilityBuffs();
				match.ResetDeathFade();
				if (match.Collider != null) match.Collider.Disabled = false;

				int mirroredRow = oppUData.HexRow;
				int mirroredCol = 8 - oppUData.HexCol;
				bool placed = (bool)EnemyHexField.Call("place_unit", mirroredRow, mirroredCol, match);
				if (!placed)
				{
					Vector2I freeHex = FindFirstFreeHex(EnemyHexField);
					if (freeHex.X >= 0)
					{
						EnemyHexField.Call("place_unit", freeHex.X, freeHex.Y, match);
						match.HexCoord = freeHex;
					}
				}
				else
				{
					match.HexCoord = new Vector2I(mirroredRow, mirroredCol);
				}
				match.CurrentState = UnitState.OnField;
				match.SetFacingSouth();
				match.RestingPosition = match.GlobalPosition;
				if (match.CombatAI != null)
				{
					match.CombatAI.CurrentGridCoord = new Vector2I(-1, -1);
					match.CombatAI.ClearCachedPath();
				}
				if (match.HealthBar3D != null) match.HealthBar3D.UpdateBars();
			}
			finally
			{
				if (GodotObject.IsInstanceValid(bars)) bars.EndRefreshDeferral();
			}
			return true;
		}

		private static Vector2I FindFirstFreeHex(Node hexField)
		{
			if (hexField == null) return new Vector2I(-1, -1);
			for (int r = 0; r < 4; r++)
			{
				for (int c = 0; c < 9; c++)
				{
					var occ = hexField.Call("get_unit_at_hex", r, c).AsGodotObject();
					if (occ == null) return new Vector2I(r, c);
				}
			}
			return new Vector2I(-1, -1);
		}

		private static int FindFirstFreeBenchSlot(Node bench)
		{
			if (bench == null) return -1;
			for (int s = 0; s < 10; s++)
			{
				var occ = bench.Call("get_unit_at_slot", s).AsGodotObject();
				if (occ == null) return s;
			}
			return -1;
		}

		private static void ClearHexField(Node hexField)
		{
			if (hexField == null) return;
			for (int r = 0; r < 4; r++)
			{
				for (int c = 0; c < 9; c++)
				{
					var u = hexField.Call("unplace_unit", r, c).AsGodotObject() as Node;
					if (u != null && GodotObject.IsInstanceValid(u))
					{
						if (u is UnitBase ub)
						{
							ub.CombatAI?.StopCombat();
							HexBattleGrid.Instance?.RemoveUnit(ub, ub.BoardId);
						}
						u.GetParent()?.RemoveChild(u);
						u.QueueFree();
					}
				}
			}
		}

		private static void ClearBench(Node bench)
		{
			if (bench == null) return;
			for (int s = 0; s < 10; s++)
			{
				var u = bench.Call("unbench_unit", s).AsGodotObject() as Node;
				if (u != null && GodotObject.IsInstanceValid(u))
				{
					if (u is UnitBase ub)
					{
						ub.CombatAI?.StopCombat();
					}
					u.GetParent()?.RemoveChild(u);
					u.QueueFree();
				}
			}
		}

		private bool _povViewedApplied;
		private bool _lastPovViewed = true;

		public void ApplyPovVisibility(bool isViewed, bool force = false)
		{
			Visible = isViewed;
			_boardViewOptimizer?.SetBoardViewed(isViewed);
			if (!force && _povViewedApplied && _lastPovViewed == isViewed) return;
			_povViewedApplied = true;
			_lastPovViewed = isViewed;

			ApplyAvatarModelPov(HostModelNode, isViewed);
			ApplyAvatarModelPov(VisitorModelNode, isViewed);
			ShadowLightingManager.ApplyToAvatar(HostModelNode, isViewed);
			ShadowLightingManager.ApplyToAvatar(VisitorModelNode, isViewed);

			if (BoardThemeRoot != null && GodotObject.IsInstanceValid(BoardThemeRoot))
			{
				ApplyBoardThemePovRecursive(BoardThemeRoot, isViewed);
			}
		}

		private static void ApplyBoardThemePovRecursive(Node node, bool isViewed)
		{
			if (node is AnimationPlayer ap)
			{
				ap.ProcessMode = isViewed ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
			}
			else if (node is GpuParticles3D gpu)
			{
				gpu.ProcessMode = isViewed ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
			}
			else if (node is Light3D light)
			{
				light.Visible = isViewed;
			}
			else if (node is MeshInstance3D mesh && mesh.IsInGroup("shadow_casters"))
			{
				mesh.CastShadow = (isViewed && ShadowLightingManager.IsDynamic)
					? GeometryInstance3D.ShadowCastingSetting.On
					: GeometryInstance3D.ShadowCastingSetting.Off;
			}

			int count = node.GetChildCount();
			for (int i = 0; i < count; i++)
			{
				ApplyBoardThemePovRecursive(node.GetChild(i), isViewed);
			}
		}

		private static void ApplyAvatarModelPov(Node3D avatarContainer, bool isViewed)
		{
			if (avatarContainer == null || !GodotObject.IsInstanceValid(avatarContainer)) return;
			ApplyAvatarModelPovRecursive(avatarContainer, isViewed);
		}

		private static void ApplyAvatarModelPovRecursive(Node node, bool isViewed)
		{
			if (node is AnimationPlayer ap)
			{
				ap.ProcessMode = isViewed ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
			}
			else if (node is GeometryInstance3D geom)
			{
				geom.LodBias = isViewed
					? MaterialQualityManager.GetProfile(MaterialQualityManager.GetCurrentQuality()).LodBias
					: PovRenderOptimizer.CulledLodBias;
			}
			else if (node is Light3D light)
			{
				light.Visible = isViewed;
			}

			int count = node.GetChildCount();
			for (int i = 0; i < count; i++)
			{
				ApplyAvatarModelPovRecursive(node.GetChild(i), isViewed);
			}
		}

		public void UpdateModels(bool isCombatRound, PlayerData host, PlayerData visitor, Node3D localPlayerAvatar)
		{
			int localId = PlayerManager.Instance?.LocalPlayerId ?? 1;
			bool createdHost = false;
			bool createdVisitor = false;

			// Host model at bottom-left (non-local player only)
			if (OwnerPlayerId != localId)
			{
				if (HostModelNode == null || !GodotObject.IsInstanceValid(HostModelNode))
				{
					HostModelNode = SpawnPlayerModel(host, HostModelLocalOffset, new Vector3(0f, 35f, 0f), "Host");
					createdHost = true;
				}
			}
			else
			{
				ClearHostModel();
			}

			// Visitor model at top-right (AI visitors only)
			if (isCombatRound && visitor != null && visitor.Id != localId)
			{
				if (VisitorModelNode == null || !GodotObject.IsInstanceValid(VisitorModelNode))
				{
					VisitorModelNode = SpawnPlayerModel(visitor, VisitorModelLocalOffset, new Vector3(0f, -145f, 0f), "Visitor");
					createdVisitor = true;
				}
			}
			else
			{
				ClearVisitorModel();
			}

			bool viewed = PovRenderOptimizer.IsBoardViewed(BoardId);
			if (_povViewedApplied && _lastPovViewed == viewed)
			{
				if (createdHost) ApplyNewAvatarPov(HostModelNode, viewed);
				if (createdVisitor) ApplyNewAvatarPov(VisitorModelNode, viewed);
			}
			ApplyPovVisibility(viewed);
		}

		private static void ApplyNewAvatarPov(Node3D model, bool viewed)
		{
			ApplyAvatarModelPov(model, viewed);
			ShadowLightingManager.ApplyToAvatar(model, viewed);
		}

		public void ClearVisitorModel()
		{
			if (VisitorModelNode != null && GodotObject.IsInstanceValid(VisitorModelNode))
			{
				VisitorModelNode.GetParent()?.RemoveChild(VisitorModelNode);
				VisitorModelNode.QueueFree();
				VisitorModelNode = null;
			}
		}

		public void ClearHostModel()
		{
			if (HostModelNode != null && GodotObject.IsInstanceValid(HostModelNode))
			{
				HostModelNode.GetParent()?.RemoveChild(HostModelNode);
				HostModelNode.QueueFree();
				HostModelNode = null;
			}
		}

		internal void ApplyModelRotation(Vector3 rotation, bool isVisitor)
		{
			var container = isVisitor ? VisitorModelNode : HostModelNode;
			if (!GodotObject.IsInstanceValid(container) || container.GetChildCount() == 0) return;

			var avatar = container.GetChild(0);
			if (avatar.HasMethod("_apply_model_rotation"))
				avatar.Set("model_rotation_degrees", rotation);
		}

		private Node3D SpawnPlayerModel(PlayerData player, Vector3 localPos, Vector3 rotationDeg, string roleTitle)
		{
			var container = new Node3D
			{
				Name = $"PlayerModel_{player.Name}_{roleTitle}",
				Position = localPos,
				RotationDegrees = rotationDeg
			};

			string scenePath = ResourceCache.IsResourcePath(player.AvatarScenePath)
				? player.AvatarScenePath
				: "res://scenes/player_paimon.tscn";

			// Units should never be used as player avatars
			if (scenePath.Contains("units/") || scenePath.Contains("unit_"))
			{
				scenePath = "res://scenes/player_paimon.tscn";
			}

			var packed = ResourceCache.GetScene(scenePath);
			if (packed != null)
			{
				var inst = packed.Instantiate<Node3D>();
				if (inst != null)
				{
					if (inst is CollisionObject3D co)
					{
						co.CollisionLayer = 0;
						co.CollisionMask = 0;
					}
					foreach (var child in inst.GetChildren())
					{
						if (child is CollisionShape3D cs) cs.Disabled = true;
					}

					inst.Set("controllable", false);
					inst.Set("player_number", player.Id);
					var avatarDef = PlayerAvatarRegistry.GetByScene(scenePath);
					if (avatarDef != null)
					{
						PlayerAvatarRegistry.ApplyToAvatar(inst, avatarDef);
					}
					if (player != null && player.ModelScale > 0.001f) inst.Set("model_scale", player.ModelScale);
					inst.Set("model_rotation_degrees", player.AvatarRotation);
					inst.Scale = Vector3.One;
					inst.Position = Vector3.Zero;
					container.AddChild(inst);
					ShadowLightingManager.ApplyToAvatar(inst, PovRenderOptimizer.IsBoardViewed(BoardId));

					if (inst is UnitBase ub)
					{
						UnitBase.UnregisterUnit(ub);
						ub.SetProcess(false);
						ub.SetPhysicsProcess(false);
					}
					foreach (var child in inst.FindChildren("*", "UnitBase", true, false))
					{
						if (child is UnitBase ubChild)
						{
							UnitBase.UnregisterUnit(ubChild);
							ubChild.SetProcess(false);
							ubChild.SetPhysicsProcess(false);
						}
					}

					var animPlayer = inst.FindChild("AnimationPlayer", true, false) as AnimationPlayer;
					if (animPlayer != null)
					{
						if (animPlayer.HasAnimation("Stand")) animPlayer.Play("Stand");
						else if (animPlayer.HasAnimation("stand")) animPlayer.Play("stand");
						else if (animPlayer.HasAnimation("idle")) animPlayer.Play("idle");
					}
				}
			}

			// Keep hidden nameplate node for compatibility
			var nameplate = new Label3D
			{
				Name = "Label3D",
				Text = $"{player.Name}\n[{roleTitle}]",
				FontSize = 22,
				PixelSize = 0.005f,
				Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
				Position = new Vector3(0f, 2.3f, 0f),
				Modulate = player.ColorTheme,
				OutlineRenderPriority = 1,
				Visible = false, // Remove black text visible on board
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
			};
			container.AddChild(nameplate);

			AddChild(container);
			return container;
		}

		public void UpdateBoardLabel(PlayerData player)
		{
			if (BoardLabel == null || player == null) return;
			string tag = player.IsHuman ? " (You)" : "";
			if (!player.IsAlive)
			{
				BoardLabel.Text = $"Board {BoardId}: [ELIMINATED] {player.Name}{tag}\nLv {player.Level} • 0 HP";
				BoardLabel.Modulate = new Color(0.6f, 0.2f, 0.2f, 0.7f);
			}
			else
			{
				BoardLabel.Text = $"Board {BoardId}: {player.Name}{tag}\nLv {player.Level} • {player.Health} HP";
				BoardLabel.Modulate = player.ColorTheme;
			}
		}
	}
}
