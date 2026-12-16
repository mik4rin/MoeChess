using System;
using System.Collections.Generic;
using Godot;

// Combines three same-owner, same-star units up to 3 stars.
public partial class UnitLevelManager : RefCounted
{
	public const int CopiesPerUpgrade = 3;

	public bool Combine(Node sceneRoot, int playerNumber) => CheckAndCombine(sceneRoot, playerNumber);

	public static void CheckAndCombineAllPlayers(Node sceneRoot)
	{
		if (sceneRoot == null || !GodotObject.IsInstanceValid(sceneRoot)) return;
		for (int p = 1; p <= 8; p++)
		{
			CheckAndCombine(sceneRoot, p);
		}
	}

	public static bool CheckAndCombine(Node sceneRoot, int playerNumber)
	{
		if (sceneRoot == null || !GodotObject.IsInstanceValid(sceneRoot)) return false;

		// During prep/combat/post-combat, only benched units may combine.
		bool prepWindow = IsCombatPrepWindow();
		bool combatActive = (PlayerManager.Instance != null && PlayerManager.Instance.IsCombatActive)
			|| (CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsCombatPhase);
		bool postCombat = (PlayerManager.Instance != null && PlayerManager.Instance.IsPostCombatPhase)
			|| (CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsPostCombatPhase);
		var sim = CombatSimulationController.Instance;
		bool lockedBoardWindow = sim?.IsStageLoopActive == true ? sim.AreStageFieldsLocked
			: prepWindow || combatActive || postCombat;

		// A visitor uses their opponent board's visitor bench until they return.
		var pm = PlayerManager.Instance;
		bool isolateDeployedVisitorCopies = lockedBoardWindow
			&& pm?.HasDeployedVisitorBench(playerNumber) == true;
		int boardId = isolateDeployedVisitorCopies ? pm.GetMatchForPlayer(playerNumber).HostPlayerId : playerNumber;
		var allUnits = UnitBase.GetUnitsForBoard(boardId);

		bool combinedAny = false;
		bool keepChecking = true;

		while (keepChecking)
		{
			keepChecking = false;

			// Group home units strictly by (UnitName, star_lv) for playerNumber
			var groups = new Dictionary<(string Name, int Star), List<UnitBase>>();

			foreach (var unit in allUnits)
			{
				if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) continue;
				if (unit.Stats.IsDead || unit.IsSummonedUnit || unit.Cost <= 0) continue;
				if (unit.CurrentState != UnitState.Benched && unit.CurrentState != UnitState.OnField) continue;
				// Filter by owner so visitor bench units remain combinable.
				if (unit.OwningPlayerNumber != playerNumber) continue;
				// During battle, combine only visitor copies deployed on host board.
				if (isolateDeployedVisitorCopies && !unit.IsEnemyUnit) continue;
				if (unit.Stats.star_lv >= 3) continue; // 3-star is max
				// Skip fielded units while the board is locked
				if (lockedBoardWindow && unit.CurrentState != UnitState.Benched) continue;

				string unitType = GameDatabase.GetUnit(unit.UnitName)?.Name ?? unit.UnitName;
				var key = (unitType.ToUpperInvariant(), unit.Stats.star_lv);
				if (!groups.ContainsKey(key))
				{
					groups[key] = new List<UnitBase>();
				}
				groups[key].Add(unit);
			}

			// Merge one eligible group, then check for a cascade.
			foreach (var kvp in groups)
			{
				if (kvp.Value.Count >= CopiesPerUpgrade)
				{
					if (!TryCombineTrio(sceneRoot, kvp.Value)) continue;
					combinedAny = true;
					keepChecking = true; // Loop again for cascading combines
					break;
				}
			}
		}

		if (combinedAny)
		{
			GameActions.NotifyBoardStateChanged(playerNumber);
		}


		return combinedAny;
	}

	public static bool IsCombatPrepWindow()
	{
		if (CombatSimulationController.Instance is { IsStageLoopActive: true } stage)
			return stage.StagePhase == MoeChess.Combat.MatchRoundPhase.Transition;
		// PlayerManager: combat round started, prep countdown running
		if (PlayerManager.Instance != null && PlayerManager.Instance.IsInCombatRound
			&& !PlayerManager.Instance.IsCombatActive && !PlayerManager.Instance.IsPostCombatPhase)
			return true;

		// Simulation modes: simulating before battle phase starts
		return CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsSimulating
			&& !CombatSimulationController.Instance.IsCombatPhase && !CombatSimulationController.Instance.IsPostCombatPhase;
	}

	private static bool TryCombineTrio(Node sceneRoot, List<UnitBase> candidates)
	{
		// Keep a field hex when possible, then prefer the leftmost occupied bench slot.
		candidates.Sort((a, b) => PlacementPriority(a).CompareTo(PlacementPriority(b)));
		var anchor = candidates[0];
		if (PlacementPriority(anchor) == int.MaxValue) return false;

		var definition = GameDatabase.GetUnit(anchor.UnitName);
		if (string.IsNullOrEmpty(definition?.ScenePath)) return false;
		var scene = MoeChess.Common.ResourceCache.GetScene(definition.ScenePath);
		var board = PlayerManager.Instance?.GetBoard(anchor.BoardId);
		var parent = board?.UnitsContainer ?? anchor.GetParent();
		bool fielded = anchor.CurrentState == UnitState.OnField;
		var field = (anchor.IsEnemyUnit ? board?.EnemyHexField : board?.PlayerHexField)
			?? sceneRoot.FindChild(anchor.IsEnemyUnit ? "EnemyHexField" : "PlayerHexField", true, false);
		var bench = (anchor.IsEnemyUnit ? board?.EnemyBench : board?.PlayerBench)
			?? sceneRoot.FindChild(anchor.IsEnemyUnit ? "EnemyBench" : "PlayerBench", true, false);
		if (scene == null || parent == null || (fielded ? field == null : bench == null)) return false;

		var upgraded = scene.Instantiate<UnitBase>();
		var data = GameActions.ExtractPlacementDataFromUnit(anchor);
		data.StarLevel++;
		var owner = PlayerManager.Instance?.GetPlayer(anchor.OwningPlayerNumber);
		var overflowItems = new List<(int Item, Vector3 Position)>();
		var incomingItems = new List<(int Item, Vector3 Position)>();
		for (int i = 1; i < CopiesPerUpgrade; i++)
		{
			var consumed = GameActions.ExtractPlacementDataFromUnit(candidates[i]);
			foreach (int item in consumed.Items)
				incomingItems.Add((item, candidates[i].GlobalPosition));
			foreach (var bonus in consumed.PermanentBonuses)
				data.PermanentBonuses[bonus.Key] = data.PermanentBonuses.GetValueOrDefault(bonus.Key) + bonus.Value;
			foreach (var source in consumed.KeyedPermanentBonuses)
			{
				if (!data.KeyedPermanentBonuses.TryGetValue(source.Key, out var bonuses))
					data.KeyedPermanentBonuses[source.Key] = bonuses = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
				foreach (var bonus in source.Value)
					bonuses[bonus.Key] = bonuses.GetValueOrDefault(bonus.Key) + bonus.Value;
			}
			foreach (string status in consumed.PermanentStatuses)
				if (!data.PermanentStatuses.Contains(status)) data.PermanentStatuses.Add(status);
			foreach (var stack in consumed.PersistentStacks)
				data.PersistentStacks[stack.Key] = data.PersistentStacks.GetValueOrDefault(stack.Key) + stack.Value;
		}

		ItemEquipment.MergeStarUpItems(data.Items, incomingItems, overflowItems);

		var inspect = sceneRoot.FindChild("UnitInspectUI", true, false) as UnitInspectCard;
		bool wasInspected = false;
		upgraded.UnitName = anchor.UnitName;
		upgraded.Cost = anchor.Cost;
		upgraded.OwningPlayerNumber = anchor.OwningPlayerNumber;
		upgraded.OwningPlayerName = anchor.OwningPlayerName;
		upgraded.BoardId = anchor.BoardId;
		upgraded.IsEnemyUnit = anchor.IsEnemyUnit;
		for (int i = 0; i < CopiesPerUpgrade; i++)
		{
			var consumed = candidates[i];
			wasInspected |= inspect?.InspectedUnit == consumed;
			if (consumed.CurrentState == UnitState.OnField)
				field?.Call("unplace_unit", consumed.HexCoord.X, consumed.HexCoord.Y);
			else if (consumed.BenchSlotIndex >= 0)
				bench?.Call("unbench_unit", consumed.BenchSlotIndex);
			GameActions.StopAndDeregisterUnit(consumed);
			consumed.QueueFree();
			consumed.Hide();
		}

		upgraded.CurrentState = fielded ? UnitState.OnField : UnitState.Benched;
		parent.AddChild(upgraded);
		GameActions.ApplyPlacementDataToUnit(upgraded, data);
		if (fielded)
			field.Call("place_unit", data.HexRow, data.HexCol, upgraded);
		else
			bench.Call("bench_unit", data.BenchSlot, upgraded);
		upgraded.RestingPosition = upgraded.GlobalPosition;
		if (fielded != upgraded.IsEnemyUnit) upgraded.SetFacingNorth();
		else upgraded.SetFacingSouth();

		if (overflowItems.Count > 0) ItemInventory.ReturnItems(owner, overflowItems);
		if (wasInspected) inspect.DisplayUnit(upgraded);
		GameplayEvents.EmitUnitCombined(upgraded, data.StarLevel);
		return true;
	}

	private static int PlacementPriority(UnitBase unit)
	{
		if (unit.CurrentState == UnitState.OnField && unit.HexCoord.X >= 0 && unit.HexCoord.Y >= 0)
			return unit.HexCoord.X * 9 + unit.HexCoord.Y;
		return unit.BenchSlotIndex >= 0 ? 36 + unit.BenchSlotIndex : int.MaxValue;
	}
}
