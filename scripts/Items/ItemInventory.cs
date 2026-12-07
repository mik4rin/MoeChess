using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Network;
using MoeChess.Players;

public static class ItemInventory
{
	private static readonly int[] StarterItems = { 1, 1, 5, 9 };

	public static void SeedStarterItems(PlayerData player)
	{
		player.ItemInventory.Clear();
		player.ItemInventory.AddRange(StarterItems);
		player.NotifyChanged(nameof(player.ItemInventory));
	}

	public static void ReturnItems(PlayerData player, IEnumerable<int> items)
	{
		if (player == null) return;
		int before = player.ItemInventory.Count;
		player.ItemInventory.AddRange(items.Where(id => GameDatabase.GetItem(id) != null));
		if (before != player.ItemInventory.Count) NotifyChanged(player);
	}

	public static void NotifyChanged(PlayerData player)
	{
		player.NotifyChanged(nameof(player.ItemInventory));
		NetworkManager.Instance?.BroadcastPlayerInventory(player.Id);
	}
}

public static class ItemEquipment
{
	public static bool CanEdit(int owner, UnitBase unit)
	{
		var players = PlayerManager.Instance;
		if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion() || unit.Stats.IsDead
			|| unit.OwningPlayerNumber != owner || unit.IsSummonedUnit || unit.Cost <= 0
			|| players?.GetPlayer(owner) == null || players.IsSpectatingOnly(owner)) return false;
		return unit.CurrentState == UnitState.Benched ||
			(unit.CurrentState == UnitState.OnField && !FieldsLocked(owner));
	}

	public static bool HasRoomFor(UnitBase unit, int itemId) => unit?.Stats != null
		&& Array.IndexOf(unit.Stats.items, 0) >= 0 && Array.IndexOf(unit.Stats.items, itemId) < 0;

	public static bool Equip(int owner, int itemId, Vector2I hex, int benchSlot)
	{
		var player = PlayerManager.Instance?.GetPlayer(owner);
		if (player == null || GameDatabase.GetItem(itemId) == null) return false;
		var unit = FindTarget(owner, hex, benchSlot);
		if (!HasRoomFor(unit, itemId) || !player.ItemInventory.Remove(itemId)) return false;

		unit.Stats.EquipItem(itemId, Array.IndexOf(unit.Stats.items, 0));
		Publish(player);
		return true;
	}

	public static bool Unequip(int owner, Vector2I hex, int benchSlot, int itemSlot)
	{
		var unit = FindTarget(owner, hex, benchSlot);
		if (unit == null || itemSlot < 0 || itemSlot >= unit.Stats.items.Length) return false;
		int itemId = unit.Stats.items[itemSlot];
		if (itemId <= 0) return false;

		var player = PlayerManager.Instance.GetPlayer(owner);
		var kept = unit.Stats.items.Where((id, index) => id > 0 && index != itemSlot).ToArray();
		unit.Stats.SetEquippedItems(kept);
		player.ItemInventory.Add(itemId);
		Publish(player);
		return true;
	}

	private static bool FieldsLocked(int playerId)
	{
		var sim = CombatSimulationController.Instance;
		return sim?.IsStageLoopActive == true ? sim.AreStageFieldsLocked : GameActions.IsCombatOngoing(playerId);
	}

	private static UnitBase FindTarget(int owner, Vector2I hex, int benchSlot)
	{
		var players = PlayerManager.Instance;
		var board = players?.GetBoard(owner);
		UnitBase unit;
		if (benchSlot >= 0)
		{
			bool visiting = players?.HasDeployedVisitorBench(owner) == true;
			var bench = visiting ? players.GetBoard(players.GetMatchForPlayer(owner).HostPlayerId)?.EnemyBench : board?.PlayerBench;
			unit = bench?.Call("get_unit_at_slot", benchSlot).AsGodotObject() as UnitBase;
		}
		else
		{
			if (hex.X < 0 || hex.Y < 0 || FieldsLocked(owner)) return null;
			unit = board?.PlayerHexField?.Call("get_unit_at_hex", hex.X, hex.Y).AsGodotObject() as UnitBase;
		}
		return CanEdit(owner, unit) ? unit : null;
	}

	private static void Publish(PlayerData player)
	{
		PlayerManager.Instance.TakeBoardSnapshot(player.Id);
		ItemInventory.NotifyChanged(player);
		NetworkManager.Instance?.BroadcastPlayerBoard(player.Id, force: true);
	}
}
