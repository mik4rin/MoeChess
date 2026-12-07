using Godot;

namespace MoeChess.Network
{
	public partial class NetworkManager
	{
		public bool CanEditUnitItems(UnitBase unit) =>
			ItemEquipment.CanEdit(PlayerManager.Instance?.LocalPlayerId ?? 1, unit);

		public void RequestEquipItemFromInventory(int playerId, int itemId, Vector2I hex, int benchSlot)
		{
			if (!IsConnectedToGame || IsHost) ItemEquipment.Equip(playerId, itemId, hex, benchSlot);
			else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerEquipInventoryItem), playerId, itemId, hex, benchSlot);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcServerEquipInventoryItem(int playerId, int itemId, Vector2I hex, int benchSlot)
		{
			if (TryResolveIntentSender(ActionUpdateBoard, 6, out int mappedId) && mappedId == playerId)
				ItemEquipment.Equip(playerId, itemId, hex, benchSlot);
		}

		public void RequestUnequipItem(int playerId, Vector2I hex, int benchSlot, int itemSlot)
		{
			if (!IsConnectedToGame || IsHost) ItemEquipment.Unequip(playerId, hex, benchSlot, itemSlot);
			else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerRequestUnequipItem), playerId, hex, benchSlot, itemSlot);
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
				if (peer.Key != 1 && peer.Value == playerId)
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
