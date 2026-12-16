using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using MoeChess.Shards;

namespace MoeChess.Network;

public partial class NetworkManager
{
    public void RequestShardChoice(string token, string shardId)
    {
        if (!IsConnectedToGame || IsHost) ShardService.Instance?.Choose(PlayerManager.Instance?.LocalPlayerId ?? 1, token, shardId);
        else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerShardChoice), token, shardId);
    }
    public void RequestShardReroll(string token, int slotIndex)
    {
        if (!IsConnectedToGame || IsHost) ShardService.Instance?.RerollSlot(PlayerManager.Instance?.LocalPlayerId ?? 1, token, slotIndex);
        else if (Multiplayer.HasMultiplayerPeer()) RpcId(1, nameof(RpcServerShardReroll), token, slotIndex);
    }
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RpcServerShardChoice(string token, string shardId)
    {
        if (TryResolveIntentSender(ActionUpdateBoard, 6, out int owner)) ShardService.Instance?.Choose(owner, token, shardId);
    }
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RpcServerShardReroll(string token, int slotIndex)
    {
        if (TryResolveIntentSender(ActionUpdateBoard, 6, out int owner)) ShardService.Instance?.RerollSlot(owner, token, slotIndex);
    }
    internal void BroadcastShardOffer(int owner, ShardOffer offer)
    {
        if (!IsConnectedToGame || !IsHost || !Multiplayer.HasMultiplayerPeer()) return;
        foreach (var peer in _peerToPlayerMap)
            if (peer.Key != 1 && peer.Value == owner) RpcId(peer.Key, nameof(RpcShardOffer), JsonSerializer.Serialize(offer));
    }
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RpcShardOffer(string json)
    {
        if (Multiplayer.GetRemoteSenderId() != 1) return;
        var offer = JsonSerializer.Deserialize<ShardOffer>(json);
        if (offer == null || offer.Owner == PlayerManager.Instance?.LocalPlayerId) ShardService.Instance?.NotifyLocalOfferFromNetwork(offer);
    }
    internal void BroadcastPlayerShards(int playerId)
    {
        if (!IsConnectedToGame || !IsHost || !Multiplayer.HasMultiplayerPeer()) return;
        var player = PlayerManager.Instance?.GetPlayer(playerId);
        if (player == null) return;
        Rpc(nameof(RpcPlayerShards), playerId, JsonSerializer.Serialize(player.Shards.Select(ShardSyncData.FromInstance).ToList()));
    }
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RpcPlayerShards(int playerId, string json)
    {
        if (Multiplayer.GetRemoteSenderId() != 1) return;
        var player = PlayerManager.Instance?.GetPlayer(playerId);
        if (player == null) return;
        var shards = JsonSerializer.Deserialize<List<ShardSyncData>>(json);
        player.Shards = shards?.Select(s => s.ToInstance()).ToList() ?? new();
        ShardService.Instance?.MarkTelemetryChanged();
        PlayerManager.Instance?.NotifyPlayerShardsUpdated(playerId);
    }
}
