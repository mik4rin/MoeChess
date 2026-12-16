using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace MoeChess.Network
{
	public partial class NetworkManager
	{
		public bool CanEditUnitItems(UnitBase unit) =>
			ItemEquipment.CanEdit(PlayerManager.Instance?.LocalPlayerId ?? 1, unit);

		public bool CanEquipUnitItems(UnitBase unit) =>
			ItemEquipment.CanEquip(PlayerManager.Instance?.LocalPlayerId ?? 1, unit);

		public void RequestCombineInventoryItems(int first, int second, int requestId)
		{
			if (!IsConnectedToGame || IsHost)
				ItemInventoryUI.Instance?.ResolveItemDrop(requestId, ItemInventory.TryCombine(PlayerManager.Instance?.LocalPlayerId ?? 1, first, second));
			else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerCombineInventoryItems), first, second, requestId);
			else ItemInventoryUI.Instance?.ResolveItemDrop(requestId, false);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcServerCombineInventoryItems(int first, int second, int requestId)
		{
			int sender = Multiplayer.GetRemoteSenderId();
			bool accepted = TryResolveIntentSender(ActionUpdateBoard, 6, out int owner) && ItemInventory.TryCombine(owner, first, second);
			RpcId(sender, nameof(RpcResolveItemDrop), requestId, accepted);
		}

		public void RequestEquipItemFromInventory(int playerId, int itemId, Vector2I hex, int benchSlot, int requestId)
		{
			if (!IsConnectedToGame || IsHost)
			{
				bool accepted = ItemEquipment.Equip(playerId, itemId, hex, benchSlot);
				ItemInventoryUI.Instance?.ResolveItemDrop(requestId, accepted);
			}
			else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerEquipInventoryItem), playerId, itemId, hex, benchSlot, requestId);
			else ItemInventoryUI.Instance?.ResolveItemDrop(requestId, false);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcServerEquipInventoryItem(int playerId, int itemId, Vector2I hex, int benchSlot, int requestId)
		{
			int sender = Multiplayer.GetRemoteSenderId();
			bool accepted = TryResolveIntentSender(ActionUpdateBoard, 6, out int mappedId) && mappedId == playerId
				&& ItemEquipment.Equip(playerId, itemId, hex, benchSlot);
			RpcId(sender, nameof(RpcResolveItemDrop), requestId, accepted);
		}

		public void RequestUnequipItem(int playerId, Vector2I hex, int benchSlot, int itemSlot)
		{
			if (!IsConnectedToGame || IsHost) ItemEquipment.Unequip(playerId, hex, benchSlot, itemSlot);
			else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerRequestUnequipItem), playerId, hex, benchSlot, itemSlot);
		}

		public void RequestUseItemTool(int playerId, int itemId, Vector2I hex, int benchSlot, int requestId)
		{
			if (!IsConnectedToGame || IsHost)
			{
				bool accepted = ItemEquipment.UseTool(playerId, itemId, hex, benchSlot);
				ItemInventoryUI.Instance?.ResolveItemDrop(requestId, accepted);
			}
			else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerUseItemTool), playerId, itemId, hex, benchSlot, requestId);
			else ItemInventoryUI.Instance?.ResolveItemDrop(requestId, false);
		}

		public void BroadcastEquippedItems(int playerId, Vector2I hex, int benchSlot, IEnumerable<int> items, bool showSuccessEffect = false)
		{
			if (!IsConnectedToGame || !IsHost || !Multiplayer.HasMultiplayerPeer()) return;
			string csv = string.Join(",", items.Where(id => id > 0));
			Rpc(nameof(RpcUpdateEquippedItems), playerId, hex, benchSlot, csv, showSuccessEffect);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcResolveItemDrop(int requestId, bool accepted)
		{
			if (Multiplayer.GetRemoteSenderId() == 1) ItemInventoryUI.Instance?.ResolveItemDrop(requestId, accepted);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcUpdateEquippedItems(int playerId, Vector2I hex, int benchSlot, string csvItems, bool showSuccessEffect)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			var items = csvItems.Split(',', StringSplitOptions.RemoveEmptyEntries)
				.Select(field => int.TryParse(field, out int id) ? id : 0).Where(id => id > 0).ToArray();
			ItemEquipment.ApplyReplicatedItems(playerId, hex, benchSlot, items, showSuccessEffect);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcServerUseItemTool(int playerId, int itemId, Vector2I hex, int benchSlot, int requestId)
		{
			int sender = Multiplayer.GetRemoteSenderId();
			bool accepted = TryResolveIntentSender(ActionUpdateBoard, 6, out int mappedId) && mappedId == playerId
				&& ItemEquipment.UseTool(playerId, itemId, hex, benchSlot);
			RpcId(sender, nameof(RpcResolveItemDrop), requestId, accepted);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcServerRequestUnequipItem(int playerId, Vector2I hex, int benchSlot, int itemSlot)
		{
			if (TryResolveIntentSender(ActionUpdateBoard, 6, out int mappedId) && mappedId == playerId)
				ItemEquipment.Unequip(playerId, hex, benchSlot, itemSlot);
		}

		public void BroadcastPlayerInventory(int playerId)
		{
			if (!IsConnectedToGame || !IsHost || !Multiplayer.HasMultiplayerPeer()) return;
			var player = PlayerManager.Instance?.GetPlayer(playerId);
			if (player == null) return;
			foreach (var peer in _peerToPlayerMap)
			{
				if (peer.Key != 1)
					RpcId(peer.Key, nameof(RpcUpdatePlayerInventory), playerId, string.Join(",", player.ItemInventory));
			}
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcUpdatePlayerInventory(int playerId, string csvItems)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			var player = PlayerManager.Instance?.GetPlayer(playerId);
			if (player == null) return;
			player.ItemInventory.Clear();
			foreach (var field in csvItems.Split(','))
			{
				if (int.TryParse(field, out int id) && GameDatabase.GetItem(id) != null)
					player.ItemInventory.Add(id);
			}
			player.NotifyChanged(nameof(player.ItemInventory));
		}

		internal void BroadcastItemDrop(ItemDropData drop, bool removed)
		{
			if (!IsConnectedToGame || !IsHost || !Multiplayer.HasMultiplayerPeer()) return;
			Rpc(nameof(RpcItemDropChanged), drop.Id, drop.Owner, drop.Item, drop.Position, removed);
		}

		internal void BroadcastItemReturn(int owner, int item, Vector3 position, float delay)
		{
			if (!IsConnectedToGame || !IsHost || !Multiplayer.HasMultiplayerPeer()) return;
			Rpc(nameof(RpcItemReturnVisual), owner, item, position, delay);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcItemReturnVisual(int owner, int item, Vector3 position, float delay)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			ItemInventory.ReserveReturn(owner, item);
			if (NeutralItemLoot.Instance?.AddReturnVisual(owner, item, position, delay) != true)
				ItemInventory.CompleteReturn(owner, item);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcItemDropChanged(int id, int owner, int item, Vector3 position, bool removed)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			var loot = NeutralItemLoot.Instance;
			if (removed) loot?.Remove(id);
			else loot?.Add(new ItemDropData(id, owner, item, position.X, position.Y, position.Z));
		}
	}
}
