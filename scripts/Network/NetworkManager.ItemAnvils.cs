using System.Text.Json;
using Godot;
using MoeChess.UI;

namespace MoeChess.Network;

public partial class NetworkManager
{
	public void RequestAnvilChoice(string token, int item)
	{
		if (!IsConnectedToGame || IsHost) ItemAnvilService.Instance?.Choose(PlayerManager.Instance?.LocalPlayerId ?? 1, token, item);
		else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerAnvilChoice), token, item);
	}
	[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void RpcServerAnvilChoice(string token, int item)
	{
		if (TryResolveIntentSender(ActionUpdateBoard, 6, out int owner)) ItemAnvilService.Instance?.Choose(owner, token, item);
	}
	internal void BroadcastAnvilOffer(int owner, ItemAnvilOffer offer)
	{
		if (!IsConnectedToGame || !IsHost || !Multiplayer.HasMultiplayerPeer()) return;
		foreach (var peer in _peerToPlayerMap)
			if (peer.Key != 1 && peer.Value == owner) RpcId(peer.Key, nameof(RpcAnvilOffer), JsonSerializer.Serialize(offer));
	}
	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void RpcAnvilOffer(string json)
	{
		if (Multiplayer.GetRemoteSenderId() != 1) return;
		var offer = JsonSerializer.Deserialize<ItemAnvilOffer>(json);
		if (offer == null || offer.Owner == PlayerManager.Instance?.LocalPlayerId) ShopUI.Instance?.ShowAnvilOffer(offer);
	}
}
