using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Network;
using MoeChess.Players;

public static class ItemInventory
{
	public const float ReturnVisualDuration = 0.22f;
	private static readonly int[] StarterItems = { 1, 1, 5, 1108 };
	private static readonly int[] StarterTools = { 46, 47, 47, 47, 48, 48, 48 };
	private static readonly Dictionary<(int Player, int Item), int> PendingReturns = new();

	public static void SeedStarterItems(PlayerData player)
	{
		player.ItemInventory.Clear();
		#if DEBUG
		if (player.Id == 2)
		{
			player.NotifyChanged(nameof(player.ItemInventory));
			return;
		}
		#endif
		player.ItemInventory.AddRange(StarterItems);
		player.ItemInventory.AddRange(StarterTools);
		player.NotifyChanged(nameof(player.ItemInventory));
	}

	public static void ReturnItems(PlayerData player, IEnumerable<int> items, Vector3? sourcePosition = null)
	{
		if (player == null) return;
		var valid = items.Where(id => GameDatabase.GetItem(id) != null).ToArray();
		int before = player.ItemInventory.Count;
		player.ItemInventory.AddRange(valid);
		if (before != player.ItemInventory.Count) NotifyChanged(player);
		if (sourcePosition is { } source && source.IsFinite())
			QueueReturns(player, valid.Select(id => (id, source)).ToArray());
	}

	public static void ReturnItems(PlayerData player, IEnumerable<(int Item, Vector3 Position)> returns)
	{
		if (player == null) return;
		var valid = returns.Where(entry => GameDatabase.GetItem(entry.Item) != null && entry.Position.IsFinite()).ToArray();
		if (valid.Length == 0) return;
		player.ItemInventory.AddRange(valid.Select(entry => entry.Item));
		NotifyChanged(player);
		QueueReturns(player, valid);
	}

	private static void QueueReturns(PlayerData player, IReadOnlyList<(int Item, Vector3 Position)> returns)
	{
		for (int i = 0; i < returns.Count; i++)
		{
			var (item, position) = returns[i];
			ReserveReturn(player.Id, item);
			const float delay = 0f;
			if (NeutralItemLoot.Instance?.AddReturnVisual(player.Id, item, position, delay) != true)
				CompleteReturn(player.Id, item);
			NetworkManager.Instance?.BroadcastItemReturn(player.Id, item, position, delay);
		}
	}

	internal static void CompleteReturn(int playerId, int itemId)
	{
		var key = (playerId, itemId);
		int count = PendingReturns.GetValueOrDefault(key);
		if (count <= 1) PendingReturns.Remove(key);
		else PendingReturns[key] = count - 1;
	}

	internal static void ClearPendingReturns() => PendingReturns.Clear();

	public static bool TryConsume(PlayerData player, int itemId)
	{
		return HasAvailable(player, itemId) && player.ItemInventory.Remove(itemId);
	}

	public static bool HasAvailable(PlayerData player, int itemId) => player != null && GameDatabase.GetItem(itemId) != null
		&& player.ItemInventory.Count(id => id == itemId) - PendingReturns.GetValueOrDefault((player.Id, itemId)) > 0;

	public static int GetAvailableCount(PlayerData player, int itemId) => player == null ? 0
		: Math.Max(0, player.ItemInventory.Count(id => id == itemId) - PendingReturns.GetValueOrDefault((player.Id, itemId)));

	public static ItemData GetCombinationRecipe(int first, int second) =>
		GameDatabase.GetItem(first) is { Tier: 1, ToolKind: ItemToolKind.None }
		&& GameDatabase.GetItem(second) is { Tier: 1, ToolKind: ItemToolKind.None }
			? ItemCatalog.GetRecipe(first, second) : null;

	public static bool CanCombine(PlayerData player, int first, int second) => player != null
		&& PlayerManager.Instance?.IsSpectatingOnly(player.Id) == false
		&& GetCombinationRecipe(first, second) != null
		&& GetAvailableCount(player, first) >= (first == second ? 2 : 1)
		&& GetAvailableCount(player, second) > 0;

	public static bool TryCombine(int owner, int first, int second)
	{
		if (NetworkManager.Instance is { IsConnectedToGame: true, IsHost: false }) return false;
		var player = PlayerManager.Instance?.GetPlayer(owner);
		if (!CanCombine(player, first, second)) return false;
		var recipe = GetCombinationRecipe(first, second);
		player.ItemInventory.Remove(first);
		player.ItemInventory.Remove(second);
		player.ItemInventory.Add(recipe.Id);
		NotifyChanged(player);
		return true;
	}

	internal static void ReserveReturn(int playerId, int itemId)
	{
		var key = (playerId, itemId);
		PendingReturns[key] = PendingReturns.GetValueOrDefault(key) + 1;
	}

	public static void NotifyChanged(PlayerData player)
	{
		player.NotifyChanged(nameof(player.ItemInventory));
		NetworkManager.Instance?.BroadcastPlayerInventory(player.Id);
	}
}

public static class ItemEquipment
{
	internal const string EquipSuccessEffectScene = "res://scenes/effects/item_equip_spark.tscn";
	public static bool CanEquip(int owner, UnitBase unit) => GodotObject.IsInstanceValid(unit) && !unit.IsQueuedForDeletion()
		&& !unit.Stats.IsDead && unit.OwningPlayerNumber == owner && !unit.IsSummonedUnit && unit.Cost > 0
		&& PlayerManager.Instance?.GetPlayer(owner) != null && !PlayerManager.Instance.IsSpectatingOnly(owner)
		&& (unit.CurrentState == UnitState.Benched || unit.CurrentState == UnitState.OnField);

	public static bool CanEdit(int owner, UnitBase unit) =>
		CanEquip(owner, unit) && (unit.CurrentState == UnitState.Benched || !FieldsLocked(owner));

	public static bool CanDrop(int owner, PlayerData player, UnitBase unit, int itemId)
	{
		var item = GameDatabase.GetItem(itemId);
		if (player == null || player.Id != owner || !ItemInventory.HasAvailable(player, itemId)
			|| !CanEquip(owner, unit) || item == null) return false;
		if (item.ToolKind == ItemToolKind.None) return TryPlanAdd(unit, itemId, out _);
		if (unit.CurrentState != UnitState.Benched && FieldsLocked(owner)) return false;
		var equipped = unit.Stats.items;
		return item.ToolKind switch
		{
			ItemToolKind.Dismisser => equipped.Any(id => id > 0),
			ItemToolKind.Deconstructor => equipped.Any(id => GameDatabase.GetItem(id) is { Tier: 2, TeamSizeBonus: 0 }),
			ItemToolKind.Reconstructor => equipped.Any(id => id > 0),
			_ => false
		};
	}

	public static IReadOnlyList<int> GetItems(UnitBase unit) => unit?.Stats?.items ?? Array.Empty<int>();
	public static bool HasItem(UnitBase unit, int itemId) => GetItems(unit).Contains(itemId);
	public static bool HasRoomFor(UnitBase unit, int itemId) => TryPlanAdd(unit, itemId, out _);

	public static bool TryPlanAdd(UnitBase unit, int itemId, out int[] plannedItems)
	{
		plannedItems = null;
		var data = GameDatabase.GetItem(itemId);
		if (unit?.Stats == null || data == null || data.ToolKind != ItemToolKind.None || data.Tier <= 0) return false;
		var current = unit.Stats.items;
		var recipe = GetAddRecipe(current, itemId, out int mergeSlot);
		if (recipe != null)
		{
			plannedItems = current.ToArray();
			plannedItems[mergeSlot] = recipe.Id;
			return CanSetItems(plannedItems);
		}
		int slot = Array.IndexOf(current, 0);
		if (slot < 0) return false;
		plannedItems = current.ToArray();
		plannedItems[slot] = itemId;
		return CanSetItems(plannedItems);
	}

	public static ItemData GetAddRecipe(IReadOnlyList<int> current, int itemId, out int mergeSlot)
	{
		mergeSlot = -1;
		if (current == null || GameDatabase.GetItem(itemId) is not { Tier: 1, ToolKind: ItemToolKind.None }) return null;
		for (int i = 0; i < current.Count; i++)
		{
			if (GameDatabase.GetItem(current[i])?.Tier != 1) continue;
			mergeSlot = i;
			return ItemInventory.GetCombinationRecipe(current[i], itemId);
		}
		return null;
	}

	public static void MergeStarUpItems(
		List<int> targetItems,
		IEnumerable<(int Item, Vector3 Position)> incoming,
		List<(int Item, Vector3 Position)> overflow)
	{
		var working = new List<int>(3);
		for (int i = 0; i < targetItems.Count; i++)
		{
			int id = targetItems[i];
			if (id <= 0) continue;
			if (!TryMergeOrAppend(working, id)) overflow.Add((id, Vector3.Zero));
		}
		foreach (var entry in incoming)
		{
			if (entry.Item <= 0) continue;
			if (!TryMergeOrAppend(working, entry.Item)) overflow.Add(entry);
		}
		targetItems.Clear();
		targetItems.AddRange(working);
	}

	private static bool TryMergeOrAppend(List<int> current, int itemId)
	{
		var recipe = GetAddRecipe(current, itemId, out int mergeSlot);
		if (recipe != null)
		{
			current[mergeSlot] = recipe.Id;
			return true;
		}
		if (current.Count >= 3) return false;
		current.Add(itemId);
		return true;
	}

	public static bool SetItems(UnitBase unit, IReadOnlyList<int> itemIds)
	{
		if (unit?.Stats == null || itemIds == null || itemIds.Count > 3) return false;
		var normalized = itemIds.Where(id => id > 0).ToArray();
		if (!CanSetItems(normalized)) return false;
		unit.Stats.SetEquippedItems(normalized);
		return true;
}

	private static bool CanSetItems(IReadOnlyList<int> itemIds)
	{
		return itemIds != null && itemIds.Count <= 3
			&& itemIds.All(id => id == 0 || id > 0 && GameDatabase.GetItem(id) is { ToolKind: ItemToolKind.None });
	}

	public static bool AddItem(UnitBase unit, int itemId)
	{
		if (unit?.Stats == null || GameDatabase.GetItem(itemId) is not { ToolKind: ItemToolKind.None }) return false;
		return TryPlanAdd(unit, itemId, out var planned) && SetItems(unit, planned);
	}

	public static bool RemoveItem(UnitBase unit, int slot)
	{
		if (unit?.Stats == null || slot < 0 || slot >= unit.Stats.items.Length || unit.Stats.items[slot] <= 0) return false;
		unit.Stats.SetEquippedItems(unit.Stats.items.Where((_, index) => index != slot).ToArray());
		return true;
	}

	public static bool Equip(int owner, int itemId, Vector2I hex, int benchSlot)
	{
		var player = PlayerManager.Instance?.GetPlayer(owner);
		if (player == null || GameDatabase.GetItem(itemId) == null) return false;
		var unit = FindTarget(owner, hex, benchSlot, allowLockedField: true);
		if (unit == null || !CanDrop(owner, player, unit, itemId) || !TryPlanAdd(unit, itemId, out var plannedItems)) return false;
		if (!ItemInventory.TryConsume(player, itemId)) return false;
		if (!SetItems(unit, plannedItems)) { player.ItemInventory.Add(itemId); return false; }
		Publish(player, unit, true);
		return true;
	}

	public static bool UseTool(int owner, int toolId, Vector2I hex, int benchSlot)
	{
		var player = PlayerManager.Instance?.GetPlayer(owner);
		var tool = GameDatabase.GetItem(toolId);
		var unit = FindTarget(owner, hex, benchSlot);
		if (player == null || unit == null || tool == null || tool.ToolKind == ItemToolKind.None
			|| !CanDrop(owner, player, unit, toolId)) return false;
		var equipped = unit.Stats.items;
		var returned = new List<int>();
		switch (tool.ToolKind)
		{
			case ItemToolKind.Dismisser:
				for (int i = 0; i < equipped.Length; i++) if (equipped[i] > 0) returned.Add(equipped[i]);
				if (returned.Count == 0) return false;
				break;
			case ItemToolKind.Deconstructor:
				foreach (int current in equipped)
				{
					var dismantled = GameDatabase.GetItem(current);
					if (dismantled?.Tier != 2 || dismantled.TeamSizeBonus > 0) continue;
					if (GameDatabase.GetItem(dismantled.IngredientA)?.Tier != 1
						|| GameDatabase.GetItem(dismantled.IngredientB)?.Tier != 1) return false;
					returned.Add(dismantled.IngredientA);
					returned.Add(dismantled.IngredientB);
				}
				if (returned.Count == 0) return false;
				break;
			case ItemToolKind.Reconstructor:
				foreach (int current in equipped.Where(id => id > 0))
				{
					int tier = GameDatabase.GetItem(current)?.Tier ?? 0;
					var pool = ItemCatalog.GetEquipmentIds(tier).Where(id => id != current).ToArray();
					if (pool.Length == 0) return false;
					returned.Add(pool[Random.Shared.Next(pool.Length)]);
				}
				if (returned.Count == 0) return false;
				break;
		}
		if (tool.ToolKind != ItemToolKind.Dismisser && !ItemInventory.TryConsume(player, toolId)) return false;
		switch (tool.ToolKind)
		{
			case ItemToolKind.Dismisser: SetItems(unit, Array.Empty<int>()); break;
			case ItemToolKind.Deconstructor: SetItems(unit, equipped.Where(id => GameDatabase.GetItem(id) is not { Tier: 2, TeamSizeBonus: 0 }).ToArray()); break;
			case ItemToolKind.Reconstructor: SetItems(unit, Array.Empty<int>()); break;
		}
		if (returned.Count > 0) ItemInventory.ReturnItems(player, returned.Select(id => (id, unit.GlobalPosition)));
		Publish(player, unit, true, notifyInventory: returned.Count == 0);
		GameActions.EnforceTeamSizeCap(owner);
		return true;
	}

	public static bool Unequip(int owner, Vector2I hex, int benchSlot, int itemSlot)
	{
		var unit = FindTarget(owner, hex, benchSlot);
		if (unit == null || (unit.CurrentState != UnitState.Benched && FieldsLocked(owner))
			|| itemSlot < 0 || itemSlot >= unit.Stats.items.Length) return false;
		int itemId = unit.Stats.items[itemSlot];
		if (itemId <= 0) return false;

		var player = PlayerManager.Instance.GetPlayer(owner);
		RemoveItem(unit, itemSlot);
		ItemInventory.ReturnItems(player, new[] { (itemId, unit.GlobalPosition) });
		Publish(player, unit, notifyInventory: false);
		return true;
	}

	internal static bool ApplyReplicatedItems(int owner, Vector2I hex, int benchSlot, IEnumerable<int> itemIds, bool showSuccessEffect = false)
	{
		var unit = FindTarget(owner, hex, benchSlot, allowLockedField: true, bypassEdit: true);
		if (unit == null || !SetItems(unit, itemIds.ToArray())) return false;
		if (showSuccessEffect) PlaySuccessEffect(unit);
		return true;
	}

	private static bool FieldsLocked(int playerId)
	{
		var sim = CombatSimulationController.Instance;
		return sim?.IsStageLoopActive == true ? sim.AreStageFieldsLocked : GameActions.IsCombatOngoing(playerId);
	}

	private static UnitBase FindTarget(int owner, Vector2I hex, int benchSlot, bool allowLockedField = false, bool bypassEdit = false)
	{
		var players = PlayerManager.Instance;
		var stagedUnit = players?.ResolveUnitItemAddress(owner, hex, benchSlot);
		if (stagedUnit != null) return bypassEdit || (allowLockedField ? CanEquip(owner, stagedUnit) : CanEdit(owner, stagedUnit)) ? stagedUnit : null;
		var board = players?.GetBoard(owner);
		UnitBase unit;
		if (benchSlot >= 0)
		{
			var match = players?.GetMatchForPlayer(owner);
			var hostBoard = match != null ? players.GetBoard(match.HostPlayerId) : null;
			bool visiting = players?.HasDeployedVisitorBench(owner) == true;
			var primary = visiting ? hostBoard?.EnemyBench : board?.PlayerBench;
			var fallback = visiting ? board?.PlayerBench : hostBoard?.EnemyBench;
			unit = primary?.Call("get_unit_at_slot", benchSlot).AsGodotObject() as UnitBase;
			if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.OwningPlayerNumber != owner)
			{
				var alt = fallback?.Call("get_unit_at_slot", benchSlot).AsGodotObject() as UnitBase;
				unit = alt != null && GodotObject.IsInstanceValid(alt) && alt.OwningPlayerNumber == owner ? alt : null;
			}
			if (unit == null)
			{
				unit = UnitBase.FindBenchedUnit(owner, benchSlot, visiting);
			}
		}
		else
		{
			if (hex.X < 0 || hex.Y < 0 || (!allowLockedField && FieldsLocked(owner))) return null;
			unit = board?.PlayerHexField?.Call("get_unit_at_hex", hex.X, hex.Y).AsGodotObject() as UnitBase;
		}
		return bypassEdit || (allowLockedField ? CanEquip(owner, unit) : CanEdit(owner, unit)) ? unit : null;
	}

	private static void Publish(PlayerData player, UnitBase unit, bool showSuccessEffect = false, bool notifyInventory = true)
	{
		var manager = PlayerManager.Instance;
		bool snapshotCommitted = manager?.CommitUnitItems(unit) == true;
		bool addressBroadcast = false;
		if (manager?.TryGetUnitItemAddress(unit, out var hex, out int benchSlot) == true)
		{
			var network = NetworkManager.Instance;
			network?.MarkPlayerBoardDirty(player.Id);
			network?.BroadcastEquippedItems(player.Id, hex, benchSlot, unit.Stats.items, showSuccessEffect);
			addressBroadcast = true;
		}
		if (showSuccessEffect) PlaySuccessEffect(unit);
		if (!snapshotCommitted && !GameActions.IsCombatOngoing(player.Id)) manager?.TakeBoardSnapshot(player.Id);
		if (notifyInventory) ItemInventory.NotifyChanged(player);
		if (!addressBroadcast) NetworkManager.Instance?.BroadcastPlayerBoard(player.Id, force: true);
	}

	private static void PlaySuccessEffect(UnitBase unit)
	{
		VFX.PlayOnUnit(unit, EquipSuccessEffectScene, new VfxOptions
		{
			Attachment = "chest",
			Follow = true,
			Scale = Vector3.One * 0.7f,
			AnimationSpeed = 0.5f,
			Loop = false,
			Duration = 1.6f
		});
	}
}
