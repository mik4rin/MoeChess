using System;
using MoeChess.Shards;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using MoeChess.Players;

namespace MoeChess.Network
{
	// Manages ENet multiplayer networking and local multi-instance PvP.
	public partial class NetworkManager : Node
	{
		public static NetworkManager Instance { get; private set; }

		public const int DefaultPort = 7777;
		public const string DefaultAddress = "127.0.0.1";
		public const int ProtocolVersion = 4;

		[Signal] public delegate void NetworkStatusChangedEventHandler(string statusText, bool isConnected, bool isHost);

		private bool _isHosting = false;
		private bool _isConnected = false;

		public bool IsHost => _isHosting && _isConnected;
		public bool IsConnectedToGame => _isConnected;

		public string ConnectionStatusText { get; private set; } = "Solo (Local)";

		// Mapping from ENet peer ID to game Player ID (1..8)
		private readonly Dictionary<int, int> _peerToPlayerMap = new();

		// Maps persistent client session token to Player ID (1..8)
		private readonly Dictionary<string, int> _tokenToPlayerMap = new();

		// Rate limiting: action IDs and sliding window tracking
		public const int ActionRegisterSession = 1;
		public const int ActionShopBuy = 2;
		public const int ActionShopReroll = 3;
		public const int ActionShopBuyXp = 4;
		public const int ActionShopLock = 5;
		public const int ActionSellUnit = 6;
		public const int ActionUpdateBoard = 7;
		public const int ActionAvatarMove = 8;
		public const int ActionStartCombat = 9;
		public const int ActionCancelCombat = 10;
		public const int ActionReportHash = 11;
		public const int ActionResyncBoard = 12;
		public const int ActionPing = 13;

		private readonly Dictionary<(int peerId, int actionId), (long lastTickMsec, int count)> _rateLimitBuckets = new();

		public bool CheckRateLimit(int peerId, int actionId, int maxPerSecond, int windowMsec = 1000)
		{
			long now = (long)Time.GetTicksMsec();
			var key = (peerId, actionId);
			if (!_rateLimitBuckets.TryGetValue(key, out var bucket) || now - bucket.lastTickMsec > windowMsec)
			{
				_rateLimitBuckets[key] = (now, 1);
				return true;
			}

			if (bucket.count >= maxPerSecond)
			{
				return false;
			}

			_rateLimitBuckets[key] = (bucket.lastTickMsec, bucket.count + 1);
			return true;
		}

		private static string _clientSessionToken;
		public static string ClientSessionToken
		{
			get
			{
				if (string.IsNullOrEmpty(_clientSessionToken))
				{
					_clientSessionToken = LoadOrCreateSessionToken();
				}
				return _clientSessionToken;
			}
		}

		private static string LoadOrCreateSessionToken()
		{
			string profile = "";
			var cmdArgs = OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs());
			foreach (var arg in cmdArgs)
			{
				if (arg.StartsWith("--player=", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("-player=", StringComparison.OrdinalIgnoreCase))
				{
					profile = "_" + arg.Split('=')[1].Trim();
				}
				else if (arg.StartsWith("--session=", StringComparison.OrdinalIgnoreCase))
				{
					profile = "_" + arg.Split('=')[1].Trim();
				}
				else if (arg.Equals("--client", StringComparison.OrdinalIgnoreCase) || arg.Equals("-client", StringComparison.OrdinalIgnoreCase))
				{
					if (string.IsNullOrEmpty(profile)) profile = "_client";
				}
			}

			string path = $"user://session{profile}.token";
			if (FileAccess.FileExists(path))
			{
				using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
				if (f != null)
				{
					string saved = f.GetAsText()?.Trim();
					if (!string.IsNullOrEmpty(saved)) return saved;
				}
			}

			string generated = Guid.NewGuid().ToString("N");
			using (var f = FileAccess.Open(path, FileAccess.ModeFlags.Write))
			{
				f?.StoreString(generated);
			}
			return generated;
		}

		// Local avatar replication state (synchronized with 30 Hz simulation tick rate)
		public const float NetworkTickRate = CombatTuning.SimulationTickRate;
		public const double NetworkSyncInterval = CombatTuning.SimulationTickInterval;
		private double _avatarSyncTimer = 0.0;
		private const double AvatarSyncInterval = CombatTuning.SimulationTickInterval;
		private Vector3 _lastSentAvatarPos = new Vector3(-999f, -999f, -999f);
		private float _lastSentAvatarRot = -999f;
		private string _lastSentAvatarAnim = "";
		private bool _lastSentAvatarMoving = false;
		private double _avatarKeepaliveTimer = 0.0;

		// Bandwidth & Assert Monitoring
		public static int BoardJsonDesyncCount { get; set; } = 0;
		public static long TotalBytesSent { get; set; } = 0;
		public static double NetworkMonitoringTime { get; set; } = 0.0;
		public static double BytesPerSecond => NetworkMonitoringTime > 0.0 ? (double)TotalBytesSent / NetworkMonitoringTime : 0.0;

		public static int RpcCountBoardUpdates { get; set; } = 0;
		public static int RpcCountPlayerStats { get; set; } = 0;
		public static int RpcCountAvatar { get; set; } = 0;
		public static int RpcCountCombat { get; set; } = 0;
		public static int RpcCountFullSync { get; set; } = 0;

		public static float SimulatedPacketLossRate { get; set; } = 0.0f;
		private static readonly Random _simulatedLossRng = new Random(1337);

		// TODO: Consolidate ClientPlayerMirror with PlayerBoard/PlayerData.
		public class ClientPlayerMirror
		{
			public int PlayerId { get; set; }
			public List<UnitPlacementData> DeployedUnits { get; set; } = new();
			public List<UnitPlacementData> BenchUnits { get; set; } = new();
			public int Health { get; set; } = 100;
			public int Gold { get; set; } = 0;
			public int Level { get; set; } = 1;
			public int CurrentXp { get; set; } = 0;
			public int Streak { get; set; } = 0;
		}

		public static Dictionary<int, ClientPlayerMirror> ClientMirroredPlayers { get; } = new();

		public static void ResetClientMirror()
		{
			ClientMirroredPlayers.Clear();
			for (int p = 1; p <= 8; p++)
			{
				ClientMirroredPlayers[p] = new ClientPlayerMirror { PlayerId = p };
			}
		}

		public static void RecordSentBytes(long bytes)
		{
			TotalBytesSent += bytes;
		}

		public static void ResetNetworkMetrics()
		{
			BoardJsonDesyncCount = 0;
			TotalBytesSent = 0;
			NetworkMonitoringTime = 0.0;
			RpcCountBoardUpdates = 0;
			RpcCountPlayerStats = 0;
			RpcCountAvatar = 0;
			RpcCountCombat = 0;
			RpcCountFullSync = 0;
			ResetClientMirror();
			Instance?.InvalidateAllBoardCaches();
			Instance?.InvalidatePlayerStatsCache(0);
		}

		public void InvalidateAllBoardCaches()
		{
			for (int p = 1; p <= 8; p++)
			{
				_cachedDeployedJson[p] = null;
				_cachedBenchJson[p] = null;
				_lastSentDeployedJson[p] = null;
				_lastSentBenchJson[p] = null;
				_isBoardJsonDirty[p] = true;
			}
		}

		// Stats RPC Delta Suppression Cache
		private readonly (int health, int gold, int level, int xp, int streak, int state)[] _lastSentStats = new (int, int, int, int, int, int)[9];
		private readonly bool[] _hasSentStats = new bool[9];

		// Memoized Board JSON Cache
		private readonly string[] _cachedDeployedJson = new string[9];
		private readonly string[] _cachedBenchJson = new string[9];
		private readonly bool[] _isBoardJsonDirty = new bool[9];
		private readonly string[] _lastSentDeployedJson = new string[9];
		private readonly string[] _lastSentBenchJson = new string[9];

		public void InvalidatePlayerStatsCache(int playerId = 0)
		{
			if (playerId >= 1 && playerId <= 8)
			{
				_hasSentStats[playerId] = false;
			}
			else
			{
				Array.Clear(_hasSentStats, 0, _hasSentStats.Length);
			}
		}

		public void MarkPlayerBoardDirty(int playerId)
		{
			if (playerId >= 1 && playerId <= 8)
			{
				_isBoardJsonDirty[playerId] = true;
			}
		}

		public void MarkAllPlayerBoardsDirty()
		{
			for (int p = 1; p <= 8; p++)
			{
				_isBoardJsonDirty[p] = true;
			}
		}

		public int AssertBoardJsonConsistency(int playerId)
		{
			if (playerId < 1 || playerId > 8) return 0;
			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null) return 0;

			int mismatches = 0;
			if (!_isBoardJsonDirty[playerId] && _cachedDeployedJson[playerId] != null)
			{
				string freshDeployed = JsonSerializer.Serialize(p.DeployedUnits);
				if (_cachedDeployedJson[playerId] != freshDeployed)
				{
					mismatches++;
					BoardJsonDesyncCount++;
					GD.PrintErr($"[NetworkManager ASSERT] Deployed units JSON desync for Player {playerId}! Cached: {_cachedDeployedJson[playerId]}, Fresh: {freshDeployed}");
				}
			}
			if (!_isBoardJsonDirty[playerId] && _cachedBenchJson[playerId] != null)
			{
				string freshBench = JsonSerializer.Serialize(p.BenchUnits);
				if (_cachedBenchJson[playerId] != freshBench)
				{
					mismatches++;
					BoardJsonDesyncCount++;
					GD.PrintErr($"[NetworkManager ASSERT] Bench units JSON desync for Player {playerId}! Cached: {_cachedBenchJson[playerId]}, Fresh: {freshBench}");
				}
			}
			return mismatches;
		}

		public int AssertAllBoardsJsonConsistency()
		{
			int totalMismatches = 0;
			for (int p = 1; p <= 8; p++)
			{
				totalMismatches += AssertBoardJsonConsistency(p);
			}
			return totalMismatches;
		}

		public override void _EnterTree()
		{
			base._EnterTree();
			Instance = this;
		}

		public override void _PhysicsProcess(double delta)
		{
			base._PhysicsProcess(delta);
			NetworkMonitoringTime += delta;
			if (!IsConnectedToGame) return;

			_avatarSyncTimer += delta;
			_avatarKeepaliveTimer += delta;
			if (_avatarSyncTimer >= AvatarSyncInterval)
			{
				_avatarSyncTimer = 0.0;
				SyncLocalAvatarState();
			}
		}

		private void SyncLocalAvatarState()
		{
			if (PlayerManager.Instance == null) return;
			var avatar = PlayerManager.Instance.LocalPlayerAvatar;
			if (avatar == null || !GodotObject.IsInstanceValid(avatar)) return;

			int localId = PlayerManager.Instance.LocalPlayerId;
			Vector3 pos = avatar.GlobalPosition;
			float rotY = avatar.GlobalRotation.Y;

			bool isMoving = false;
			var isMovingVariant = avatar.Get("is_moving");
			if (isMovingVariant.VariantType == Variant.Type.Bool)
			{
				isMoving = isMovingVariant.AsBool();
			}

			string animName = "";
			var animPlayer = PlayerManager.Instance.LocalPlayerAnimPlayer;
			if (animPlayer == null || !GodotObject.IsInstanceValid(animPlayer))
			{
				animPlayer = avatar.FindChild("AnimationPlayer", true, false) as AnimationPlayer;
			}
			if (animPlayer != null && animPlayer.IsPlaying())
			{
				animName = animPlayer.CurrentAnimation;
			}

			bool movementStopped = (_lastSentAvatarMoving && !isMoving);
			bool changed = !OptimizationConfig.Enabled
				|| (pos - _lastSentAvatarPos).LengthSquared() > 0.0004f // 0.02m deadband
				|| Mathf.Abs(rotY - _lastSentAvatarRot) > 0.02f             // 0.02 rad deadband
				|| animName != _lastSentAvatarAnim
				|| isMoving != _lastSentAvatarMoving
				|| movementStopped
				|| _avatarKeepaliveTimer >= 1.0;                             // 1.0s slow keepalive

			if (!changed) return;

			RecordSentBytes(32 + animName.Length);
			RpcCountAvatar++;
			_lastSentAvatarPos = pos;
			_lastSentAvatarRot = rotY;
			_lastSentAvatarAnim = animName;
			_lastSentAvatarMoving = isMoving;
			_avatarKeepaliveTimer = 0.0;

			if (IsHost)
			{
				Rpc(nameof(RpcSyncAvatar), localId, pos, rotY, animName, isMoving);
			}
			else
			{
				RpcId(1, nameof(RpcServerReceiveAvatar), localId, pos, rotY, animName, isMoving);
			}
		}

		public override void _Ready()
		{
			base._Ready();
			ResetClientMirror();

			Multiplayer.PeerConnected += OnPeerConnected;
			Multiplayer.PeerDisconnected += OnPeerDisconnected;
			Multiplayer.ConnectedToServer += OnConnectedToServer;
			Multiplayer.ConnectionFailed += OnConnectionFailed;
			Multiplayer.ServerDisconnected += OnServerDisconnected;

			// Check command-line arguments after scene tree is initialized
			SetProcess(_isConnected);
			SetPhysicsProcess(_isConnected);
			CallDeferred(nameof(CheckAutoStartArguments));
		}

		public override void _ExitTree()
		{
			Multiplayer.PeerConnected -= OnPeerConnected;
			Multiplayer.PeerDisconnected -= OnPeerDisconnected;
			Multiplayer.ConnectedToServer -= OnConnectedToServer;
			Multiplayer.ConnectionFailed -= OnConnectionFailed;
			Multiplayer.ServerDisconnected -= OnServerDisconnected;

			DisconnectNetwork();
			if (Instance == this) Instance = null;
			base._ExitTree();
		}

		public int CurrentPingMs { get; private set; } = 0;
		private float _pingTimer = 0f;
		private float _watchdogTimer = 0f;
		private readonly Dictionary<int, long> _peerLastActivityMsec = new();
		private readonly long[] _lastBoardBroadcastMsec = new long[9];
		private readonly bool[] _pendingBoardBroadcast = new bool[9];

		public override void _Process(double delta)
		{
			base._Process(delta);
			if (!IsConnectedToGame) return;

			long now = (long)Time.GetTicksMsec();
			for (int pId = 1; pId <= 8; pId++)
			{
				if (_pendingBoardBroadcast[pId] && (now - _lastBoardBroadcastMsec[pId] >= 150))
				{
					BroadcastPlayerBoard(pId, force: true);
				}
			}

			// Heartbeat Ping (Client only, every 2 seconds)
			if (!IsHost && Multiplayer.HasMultiplayerPeer())
			{
				_pingTimer += (float)delta;
				if (_pingTimer >= 2.0f)
				{
					_pingTimer = 0f;
					RpcId(1, nameof(RpcServerPing), now);
				}
			}
			else if (IsHost && Multiplayer.HasMultiplayerPeer())
			{
				_watchdogTimer += (float)delta;
				if (_watchdogTimer >= 2.0f)
				{
					_watchdogTimer = 0f;
					List<int> silentPeers = null;
					foreach (var peerId in _peerToPlayerMap.Keys)
					{
						if (_peerLastActivityMsec.TryGetValue(peerId, out long lastAct) && (now - lastAct > 10000))
						{
							silentPeers ??= new List<int>();
							silentPeers.Add(peerId);
						}
					}
					if (silentPeers != null)
					{
						foreach (var p in silentPeers)
						{
							GD.Print($"[NetworkManager] Peer {p} timed out (>10s silent), disconnecting.");
							try { Multiplayer.MultiplayerPeer?.DisconnectPeer(p); } catch { }
							OnPeerDisconnected(p);
						}
					}
				}
			}
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerPing(long clientTimestamp)
		{
			if (!IsHost) return;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0 || !CheckRateLimit(senderId, ActionPing, 3)) return;
			_peerLastActivityMsec[senderId] = (long)Time.GetTicksMsec();
			RpcId(senderId, nameof(RpcClientPong), clientTimestamp);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false)]
		private void RpcClientPong(long clientTimestamp)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			CurrentPingMs = Math.Max(0, (int)((long)Time.GetTicksMsec() - clientTimestamp));
		}

		// Auto-start via CLI args (e.g. --player=1 or --player=2)
		private void CheckAutoStartArguments()
		{
			var cmdArgs = OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).ToList();
			int targetPlayer = 0;
			bool forceClient = false;
			bool forceHost = false;

			foreach (var arg in cmdArgs)
			{
				if (arg.Equals("--client", StringComparison.OrdinalIgnoreCase) || arg.Equals("-client", StringComparison.OrdinalIgnoreCase))
				{
					forceClient = true;
				}
				else if (arg.Equals("--host", StringComparison.OrdinalIgnoreCase) || arg.Equals("-host", StringComparison.OrdinalIgnoreCase) || arg.Equals("--server", StringComparison.OrdinalIgnoreCase))
				{
					forceHost = true;
				}
				else if (arg.StartsWith("--player=", StringComparison.OrdinalIgnoreCase))
				{
					if (int.TryParse(arg.Substring("--player=".Length), out int p)) targetPlayer = p;
				}
				else if (arg.StartsWith("-player=", StringComparison.OrdinalIgnoreCase))
				{
					if (int.TryParse(arg.Substring("-player=".Length), out int p)) targetPlayer = p;
				}
			}

			if (forceClient || targetPlayer == 2)
			{
				GD.Print("[NetworkManager] CLI args detected: auto-joining as Player 2...");
				StartClient(DefaultAddress, DefaultPort);
			}
			else if (forceHost || targetPlayer == 1)
			{
				GD.Print("[NetworkManager] CLI args detected: auto-hosting as Player 1...");
				StartHost(DefaultPort);
			}
		}

		// Host & Client Lifecycle
		public void SetHostConnectedForTesting(bool connected)
		{
			_isHosting = connected;
			_isConnected = connected;
			SetProcess(connected);
			SetPhysicsProcess(connected);
			if (connected)
			{
				_peerToPlayerMap[1] = 1;
				PlayerManager.Instance?.SetLocalPlayer(1);
			}
			else
			{
				_peerToPlayerMap.Clear();
			}
		}

		public bool StartHost(int port = DefaultPort)
		{
			DisconnectNetwork();

			var peer = new ENetMultiplayerPeer();
			var err = peer.CreateServer(port, 7); // Max 7 clients (total 8 players)
			if (err != Error.Ok)
			{
				GD.PrintErr($"[NetworkManager] Failed to create server on port {port}: {err}");
				SetStatus($"Host Error: {err}", false, false);
				return false;
			}

			Multiplayer.MultiplayerPeer = peer;
			_isHosting = true;
			_isConnected = true;
			_peerToPlayerMap.Clear();
			_peerToPlayerMap[1] = 1; // Server peer 1 is Player 1
			_tokenToPlayerMap.Clear();
			_tokenToPlayerMap[ClientSessionToken] = 1;

			PlayerManager.Instance?.SetLocalPlayer(1);
			MoeChess.UI.ShopUI.Instance?.PushLocalShopToNetwork();
			SetStatus($"Hosting (Player 1) on :{port}", true, true);
			GameChatLog.Net($"Host on :{port}. Waiting for P2...");
			return true;
		}

		public string LastConnectedHostAddress { get; private set; } = DefaultAddress;
		public int LastConnectedHostPort { get; private set; } = DefaultPort;
		public bool HasConnectedBefore { get; private set; } = false;
		public bool CanAttemptReconnect => !_isConnected && !_isHosting && HasConnectedBefore && !string.IsNullOrEmpty(LastConnectedHostAddress);

		public bool TryReconnect()
		{
			if (_isConnected || _isHosting) return false;
			GD.Print($"[NetworkManager] Attempting reconnect to {LastConnectedHostAddress}:{LastConnectedHostPort}...");
			return StartClient(LastConnectedHostAddress, LastConnectedHostPort);
		}

		public bool StartClient(string address = DefaultAddress, int port = DefaultPort)
		{
			LastConnectedHostAddress = address;
			LastConnectedHostPort = port;
			HasConnectedBefore = true;
			DisconnectNetwork();

			var peer = new ENetMultiplayerPeer();
			var err = peer.CreateClient(address, port);
			if (err != Error.Ok)
			{
				GD.PrintErr($"[NetworkManager] Failed to connect to {address}:{port}: {err}");
				SetStatus($"Connect Error: {err}", false, false);
				return false;
			}

			Multiplayer.MultiplayerPeer = peer;
			_isHosting = false;
			_isConnected = false;
			SetStatus($"Connecting to {address}:{port}...", false, false);
			GameChatLog.Net($"Connecting to {address}:{port}...");
			return true;
		}

		public void DisconnectNetwork(string statusText = "Solo (Local)")
		{
			if (IsConnectedToGame && CombatSimulationController.Instance is { IsStageLoopActive: true } stage)
				stage.ResetStageLoop();
			_isHosting = false;
			_isConnected = false;
			if (Multiplayer.HasMultiplayerPeer())
			{
				Multiplayer.MultiplayerPeer.Close();
				Multiplayer.MultiplayerPeer = null;
			}
			_peerToPlayerMap.Clear();
			_rateLimitBuckets.Clear();
			_hostCombatHashes.Clear();
			_desyncedPeers.Clear();
			_lastSentAvatarPos = new Vector3(-999f, -999f, -999f);
			_lastSentAvatarRot = -999f;
			_lastSentAvatarAnim = "";
			_lastSentAvatarMoving = false;
			InvalidatePlayerStatsCache();
			MarkAllPlayerBoardsDirty();
			if (IsInsideTree())
			{
				PlayerManager.Instance?.SetLocalPlayer(1);
				PlayerManager.Instance?.ResetGameOverState();
			}
			SetStatus(statusText, false, false);
		}

		private void SetStatus(string text, bool isConnected, bool isHost)
		{
			SetProcess(isConnected);
			SetPhysicsProcess(isConnected);
			ConnectionStatusText = text;
			EmitSignal(SignalName.NetworkStatusChanged, text, isConnected, isHost);
		}

		// Multiplayer Callbacks
		public void OnPeerConnected(long id)
		{
			GD.Print($"[NetworkManager] Peer connected: {id}");
		}

		public void OnPeerDisconnected(long id)
		{
			GD.Print($"[NetworkManager] Peer disconnected: {id}");
			int peerId = (int)id;
			_peerLastActivityMsec.Remove(peerId);
			var staleBuckets = _rateLimitBuckets.Keys.Where(k => k.peerId == peerId).ToList();
			foreach (var k in staleBuckets) _rateLimitBuckets.Remove(k);
			_desyncedPeers.Remove(peerId);
			_consecutiveDesyncCount.Remove(peerId);

			if (_peerToPlayerMap.TryGetValue(peerId, out int pId))
			{
				_peerToPlayerMap.Remove(peerId);
				PlayerManager.Instance?.HandlePlayerDisconnected(pId);
				GameChatLog.Net($"Player {pId} disconnected");
			}
			if (IsHost)
			{
				SetStatus($"Hosting (Player 1) | {_peerToPlayerMap.Count} Players", true, true);
			}
		}

		private void OnConnectedToServer()
		{
			GD.Print("[NetworkManager] Successfully connected to host!");
			_isConnected = true;
			_isHosting = false;
			SetStatus("Connected to Host. Registering session...", true, false);
			RpcId(1, nameof(RpcServerRegisterSession), ClientSessionToken, ProtocolVersion);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerRegisterSession(string token, int protocolVersion)
		{
			if (!IsHost) return;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0) return;

			_peerLastActivityMsec[senderId] = (long)Time.GetTicksMsec();

			if (!CheckRateLimit(senderId, ActionRegisterSession, 3))
			{
				GD.PushWarning($"[NetworkManager] Rate limit exceeded on RpcServerRegisterSession from Peer {senderId}");
				return;
			}

			if (protocolVersion != ProtocolVersion)
			{
				GD.PushWarning($"[NetworkManager] Rejecting peer {senderId}: protocol mismatch (host v{ProtocolVersion}, client v{protocolVersion})");
				RpcId(senderId, nameof(RpcAssignSlot), -1, ProtocolVersion);
				return;
			}

			if (string.IsNullOrWhiteSpace(token))
			{
				token = Guid.NewGuid().ToString("N");
			}

			InvalidatePlayerStatsCache();
			MarkAllPlayerBoardsDirty();

			int assignedPlayerId = 0;
			bool isReconnecting = false;

			// 1. Reuse slot if token matches a disconnected player (2..8)
			if (_tokenToPlayerMap.TryGetValue(token, out int prevPlayerId) && prevPlayerId >= 2 && prevPlayerId <= 8 && !_peerToPlayerMap.ContainsValue(prevPlayerId))
			{
				assignedPlayerId = prevPlayerId;
				isReconnecting = true;
			}
			else
			{
				// 2. Assign next open slot (2..8), keeping tokened slots reserved
				var activeOrReserved = _peerToPlayerMap.Values.Concat(_tokenToPlayerMap.Values).ToHashSet();
				for (int p = 2; p <= 8; p++)
				{
					if (!activeOrReserved.Contains(p))
					{
						assignedPlayerId = p;
						break;
					}
				}

				if (assignedPlayerId == 0)
				{
					GD.PushWarning($"[NetworkManager] Server full (8 players)! Rejecting peer {senderId}");
					RpcId(senderId, nameof(RpcAssignSlot), 0, ProtocolVersion);
					return;
				}

				_tokenToPlayerMap[token] = assignedPlayerId;
			}

			_peerToPlayerMap[senderId] = assignedPlayerId;

			PlayerManager.Instance?.HandleHumanPlayerConnected(assignedPlayerId);
			GameChatLog.Net(isReconnecting ? $"P{assignedPlayerId} reconnected" : $"P{assignedPlayerId} joined");

			RpcId(senderId, nameof(RpcAssignSlot), assignedPlayerId, ProtocolVersion);
			EnsureShopForPlayer(assignedPlayerId);
			SyncFullGameStateToClient(senderId);

			SetStatus($"Hosting (Player 1) | {_peerToPlayerMap.Count} Players", true, true);
		}

		private void OnConnectionFailed()
		{
			GD.PrintErr("[NetworkManager] Connection failed!");
			GameChatLog.Net("Connection failed");
			DisconnectNetwork("Connection Failed");
		}

		private void OnServerDisconnected()
		{
			GD.Print("[NetworkManager] Server disconnected!");
			GameChatLog.Net("Host disconnected");
			DisconnectNetwork("Host Disconnected (Match Ended)");
		}

		// RPCs: Slot Assignment & State Synchronization
		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false)]
		private void RpcAssignSlot(int assignedPlayerId, int protocolVersion)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			if (protocolVersion != ProtocolVersion)
			{
				GD.PushWarning($"[NetworkManager] Protocol mismatch: host v{protocolVersion}, client v{ProtocolVersion}");
				DisconnectNetwork("Version mismatch");
				return;
			}
			if (assignedPlayerId < 1 || assignedPlayerId > 8) return;
			GD.Print($"[NetworkManager] Received slot assignment: Player {assignedPlayerId}");
			PlayerManager.Instance?.SetLocalPlayer(assignedPlayerId);
			SetStatus($"Connected as Player {assignedPlayerId}", true, false);
			GameChatLog.Net($"Connected as Player {assignedPlayerId}");
		}

		public void BroadcastPlayerBoard(int playerId, bool force = false)
		{
			if (!IsConnectedToGame) return;

			var player = PlayerManager.Instance?.GetPlayer(playerId);
			if (player == null) return;

			long now = (long)Time.GetTicksMsec();
			if (!force && playerId >= 1 && playerId <= 8)
			{
				if (now - _lastBoardBroadcastMsec[playerId] < 150)
				{
					_pendingBoardBroadcast[playerId] = true;
					return;
				}
			}

			if (playerId >= 1 && playerId <= 8)
			{
				_lastBoardBroadcastMsec[playerId] = now;
				_pendingBoardBroadcast[playerId] = false;
			}

			if (!OptimizationConfig.Enabled || playerId < 1 || playerId > 8 || _isBoardJsonDirty[playerId] || _cachedDeployedJson[playerId] == null || _cachedBenchJson[playerId] == null)
			{
				string freshDeployed = JsonSerializer.Serialize(player.DeployedUnits);
				string freshBench = JsonSerializer.Serialize(player.BenchUnits);
				if (playerId >= 1 && playerId <= 8)
				{
					_cachedDeployedJson[playerId] = freshDeployed;
					_cachedBenchJson[playerId] = freshBench;
					_isBoardJsonDirty[playerId] = false;
				}
			}
			string deployedJson = (OptimizationConfig.Enabled && playerId >= 1 && playerId <= 8 && _cachedDeployedJson[playerId] != null)
				? _cachedDeployedJson[playerId]
				: JsonSerializer.Serialize(player.DeployedUnits);
			string benchJson = (OptimizationConfig.Enabled && playerId >= 1 && playerId <= 8 && _cachedBenchJson[playerId] != null)
				? _cachedBenchJson[playerId]
				: JsonSerializer.Serialize(player.BenchUnits);

			if (OptimizationConfig.Enabled && !force && playerId >= 1 && playerId <= 8)
			{
				if (_lastSentDeployedJson[playerId] == deployedJson && _lastSentBenchJson[playerId] == benchJson)
				{
					return; // Unchanged board delta suppression
				}
			}

			if (playerId >= 1 && playerId <= 8)
			{
				_lastSentDeployedJson[playerId] = deployedJson;
				_lastSentBenchJson[playerId] = benchJson;
			}

			RpcCountBoardUpdates++;
			RecordSentBytes(deployedJson.Length + benchJson.Length + 16);

			// Update Client mirror (simulating what Client receives over network)
			bool dropPacket = (SimulatedPacketLossRate > 0.0f && _simulatedLossRng.NextDouble() < SimulatedPacketLossRate);
			if (!dropPacket && ClientMirroredPlayers.TryGetValue(playerId, out var mirror))
			{
				mirror.DeployedUnits = player.DeployedUnits != null ? new List<UnitPlacementData>(player.DeployedUnits) : new();
				mirror.BenchUnits = player.BenchUnits != null ? new List<UnitPlacementData>(player.BenchUnits) : new();
			}

			if (IsHost)
			{
				int revision = ++player.BoardRevision;
				RelayBoardUpdate(playerId, revision, deployedJson, benchJson);
			}
			else
			{
				// Client sends their updated board to host (who will relay)
				if (Multiplayer.HasMultiplayerPeer())
				{
					RpcId(1, nameof(RpcServerReceiveBoardUpdate), playerId, deployedJson, benchJson);
				}
			}
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerReceiveBoardUpdate(int playerId, string deployedJson, string benchJson)
		{
			if (!IsHost) return;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0 || !_peerToPlayerMap.TryGetValue(senderId, out int mappedId)) return;
			if (mappedId != playerId)
			{
				GD.PushWarning($"[NetworkManager] Rejecting board update: sender peer {senderId} (Player {mappedId}) attempted updating Player {playerId}");
				return;
			}
			if (!CheckRateLimit(senderId, ActionUpdateBoard, 6)) return;

			if (playerId < 1 || playerId > 8) return;
			var pm = PlayerManager.Instance;
			bool stagedBoardLocked = CombatSimulationController.Instance is { IsStageLoopActive: true, AreStageFieldsLocked: true };
			if (pm == null || ((pm.IsInCombatRound || pm.IsCombatActive || pm.IsPostCombatPhase) && !stagedBoardLocked)) return;

			if (!ValidateBoardPayload(playerId, deployedJson, benchJson, out string error))
			{
				GD.PushWarning($"[NetworkManager] Rejecting board update for Player {playerId}: {error}");
				return;
			}

			var player = pm.GetPlayer(playerId);
			if (player == null) return;

			int revision = ++player.BoardRevision;
			ApplyBoardUpdate(playerId, revision, deployedJson, benchJson);
			string authoritativeDeployedJson = JsonSerializer.Serialize(player.DeployedUnits ?? new List<UnitPlacementData>());
			string authoritativeBenchJson = JsonSerializer.Serialize(player.BenchUnits ?? new List<UnitPlacementData>());
			RelayBoardUpdate(playerId, revision, authoritativeDeployedJson, authoritativeBenchJson);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcUpdatePlayerBoard(int playerId, int revision, string deployedJson, string benchJson)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			var player = PlayerManager.Instance?.GetPlayer(playerId);
			if (player != null && revision > 0 && revision <= player.BoardRevision) return;

			if (!IsHost && player != null && player.BoardRevision > 0 && revision > player.BoardRevision + 1 && Multiplayer.HasMultiplayerPeer())
			{
				GD.PushWarning($"[NetworkManager] Board revision gap detected for Player {playerId}! Expected {player.BoardRevision + 1}, received {revision}. Requesting resync...");
				RpcId(1, nameof(RpcServerRequestResyncBoard), playerId);
			}

			ApplyBoardUpdate(playerId, revision, deployedJson, benchJson);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerRequestResyncBoard(int playerId)
		{
			if (!IsHost) return;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0 || !_peerToPlayerMap.ContainsKey(senderId)) return;
			if (!CheckRateLimit(senderId, ActionResyncBoard, 2)) return;
			if (playerId < 1 || playerId > 8) return;
			BroadcastPlayerBoard(playerId, force: true);
		}

		private void ApplyBoardUpdate(int playerId, int revision, string deployedJson, string benchJson)
		{
			var player = PlayerManager.Instance?.GetPlayer(playerId);
			var pm = PlayerManager.Instance;
			var board = pm?.GetBoard(playerId);
			if (player == null || board == null) return;

			try
			{
				var deployed = JsonSerializer.Deserialize<List<UnitPlacementData>>(deployedJson) ?? new();
				var bench = JsonSerializer.Deserialize<List<UnitPlacementData>>(benchJson) ?? new();

				bool stagedBoardLocked = CombatSimulationController.Instance is { IsStageLoopActive: true, AreStageFieldsLocked: true };
				if (stagedBoardLocked && pm?.HasDeployedVisitorBench(playerId) == true
					&& pm.GetMatchForPlayer(playerId) is { } visitorMatch)
				{
					board = pm.GetBoard(visitorMatch.HostPlayerId);
				}
				if (board == null) return;

				if (IsHost)
				{
					ReconcileAuthoritativeUnitData(player, deployed, bench);
				}

				if (!stagedBoardLocked)
					player.DeployedUnits = deployed;
				player.BenchUnits = bench;
				if (revision > 0) player.BoardRevision = revision;

				if (ClientMirroredPlayers.TryGetValue(playerId, out var mirror))
				{
					mirror.DeployedUnits = deployed != null ? new List<UnitPlacementData>(deployed) : new();
					mirror.BenchUnits = bench != null ? new List<UnitPlacementData>(bench) : new();
				}

				if (playerId >= 1 && playerId <= 8)
				{
					_cachedDeployedJson[playerId] = deployedJson;
					_cachedBenchJson[playerId] = benchJson;
					_isBoardJsonDirty[playerId] = false;
				}

				// Suppress stale-board sync so received JSON is not overwritten.
				pm.SuppressBoardDataSync = true;
				try
				{
					if (stagedBoardLocked)
					{
						board.ApplyStageBenchState(player, pm.HasDeployedVisitorBench(playerId));
						pm.TakeBenchSnapshot(playerId);
					}
					else if (!pm.IsCombatActive)
					{
						board.DeployHomeUnits(player);
						pm.TakeBoardSnapshot(playerId);
					}
				}
				finally
				{
					pm.SuppressBoardDataSync = false;
				}
				board.UpdateBoardLabel(player);
				SynergyUI.Instance?.UpdateSynergies();
				foreach (var u in UnitBase.AllUnits)
				{
					if (u != null && GodotObject.IsInstanceValid(u) && u.HealthBar3D != null)
					{
						u.HealthBar3D.UpdateBars();
					}
				}
				PlayerManager.Instance.EmitSignal(PlayerManager.SignalName.PlayersUpdated);
			}
			catch (Exception ex)
			{
				GD.PrintErr($"[NetworkManager] Failed to apply board update for Player {playerId}: {ex.Message}");
			}
		}

		private void RelayBoardUpdate(int playerId, int revision, string deployedJson, string benchJson)
		{
			if (!Multiplayer.HasMultiplayerPeer()) return;
			foreach (int peerId in Multiplayer.GetPeers())
			{
				// Bench is private: only the owner receives it.
				int mappedId = _peerToPlayerMap.TryGetValue(peerId, out int m) ? m : 0;
				string benchForPeer = mappedId == playerId ? benchJson : "[]";
				RpcId(peerId, nameof(RpcUpdatePlayerBoard), playerId, revision, deployedJson, benchForPeer);
			}
		}

		private bool ValidateBoardPayload(int playerId, string deployedJson, string benchJson, out string error)
		{
			error = null;
			List<UnitPlacementData> deployed;
			List<UnitPlacementData> bench;
			try
			{
				deployed = JsonSerializer.Deserialize<List<UnitPlacementData>>(deployedJson) ?? new();
				bench = JsonSerializer.Deserialize<List<UnitPlacementData>>(benchJson) ?? new();
			}
			catch (Exception ex)
			{
				error = $"invalid json: {ex.Message}";
				return false;
			}

			var p = PlayerManager.Instance?.GetPlayer(playerId);
			int maxField = p?.MaxFieldUnits ?? p?.Level ?? 9;
			int allowedField = GameActions.IsCombatOngoing(playerId) ? Math.Max(maxField, p?.DeployedUnits?.Count ?? maxField) : maxField;
			if (deployed.Count > allowedField) { error = $"field overflow: {deployed.Count} > {allowedField}"; return false; }
			if (bench.Count > 10) { error = "bench overflow"; return false; }

			var hexes = new HashSet<Vector2I>();
			foreach (var u in deployed)
			{
				if (u == null) { error = "null field unit"; return false; }
				if (ItemAnvilDefinition.IsAnvil(u)) { error = "anvil cannot be deployed"; return false; }
				if (u.StarLevel < 1 || u.StarLevel > 3) { error = "bad star"; return false; }
				if (u.HexRow < 0 || u.HexRow > 3 || u.HexCol < 0 || u.HexCol > 8) { error = "bad hex"; return false; }
				if (!hexes.Add(new Vector2I(u.HexRow, u.HexCol))) { error = "duplicate hex"; return false; }
				if (string.IsNullOrWhiteSpace(u.UnitName) || GameDatabase.GetUnit(u.UnitName) == null) { error = "unknown unit"; return false; }
				if (u.Items != null)
				{
					if (u.Items.Count > 3) { error = "too many items"; return false; }
					for (int i = 0; i < u.Items.Count; i++)
					{
						if (GameDatabase.GetItem(u.Items[i]) == null) { error = $"invalid item: {u.Items[i]}"; return false; }
					}
				}
			}

			var slots = new HashSet<int>();
			foreach (var u in bench)
			{
				if (u == null) { error = "null bench unit"; return false; }
				if (ItemAnvilDefinition.IsAnvil(u) && (u.StarLevel != 1 || u.Items?.Count > 0)) { error = "invalid anvil"; return false; }
				if (u.StarLevel < 1 || u.StarLevel > 3) { error = "bad star"; return false; }
				if (u.BenchSlot < 0 || u.BenchSlot > 9) { error = "bad bench slot"; return false; }
				if (!slots.Add(u.BenchSlot)) { error = "duplicate bench slot"; return false; }
				if (string.IsNullOrWhiteSpace(u.UnitName) || GameDatabase.GetUnit(u.UnitName) == null) { error = "unknown unit"; return false; }
				if (u.Items != null)
				{
					if (u.Items.Count > 3) { error = "too many items"; return false; }
					for (int i = 0; i < u.Items.Count; i++)
					{
						if (GameDatabase.GetItem(u.Items[i]) == null) { error = $"invalid item: {u.Items[i]}"; return false; }
					}
				}
			}

			// Validate unit ownership and copy counts against host roster
			if (p != null)
			{
				var hostCopies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

				if (p.DeployedUnits != null)
				{
					foreach (var u in p.DeployedUnits)
					{
						if (u != null && !string.IsNullOrWhiteSpace(u.UnitName))
							hostCopies[u.UnitName] = hostCopies.GetValueOrDefault(u.UnitName, 0) + CopiesForStarLevel(u.StarLevel);
					}
				}
				if (p.BenchUnits != null)
				{
					foreach (var u in p.BenchUnits)
					{
						if (u != null && !string.IsNullOrWhiteSpace(u.UnitName))
							hostCopies[u.UnitName] = hostCopies.GetValueOrDefault(u.UnitName, 0) + CopiesForStarLevel(u.StarLevel);
					}
				}

				var hostItems = CountEquippedItems((p.DeployedUnits ?? Enumerable.Empty<UnitPlacementData>())
					.Concat(p.BenchUnits ?? Enumerable.Empty<UnitPlacementData>()));
				foreach (var (item, quantity) in CountEquippedItems(deployed.Concat(bench)))
				{
					if (quantity <= hostItems.GetValueOrDefault(item)) continue;
					error = $"unowned equipment: {item}";
					return false;
				}

				var incomingCopies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
				foreach (var u in deployed)
					incomingCopies[u.UnitName] = incomingCopies.GetValueOrDefault(u.UnitName, 0) + CopiesForStarLevel(u.StarLevel);
				foreach (var u in bench)
					incomingCopies[u.UnitName] = incomingCopies.GetValueOrDefault(u.UnitName, 0) + CopiesForStarLevel(u.StarLevel);

				foreach (var kvp in incomingCopies)
				{
					if (!hostCopies.TryGetValue(kvp.Key, out int allowedCopies) || kvp.Value > allowedCopies)
					{
						error = $"unowned unit or star injection for {kvp.Key}: claimed {kvp.Value} copies, host has {allowedCopies}";
						return false;
					}
				}
			}

			return true;
		}

		private static Dictionary<(string Type, int Item), int> CountEquippedItems(IEnumerable<UnitPlacementData> units)
		{
			var counts = new Dictionary<(string, int), int>();
			foreach (var unit in units)
			{
				if (unit?.Items == null || string.IsNullOrEmpty(unit.UnitName)) continue;
				string type = unit.UnitName.ToUpperInvariant();
				foreach (int itemId in unit.Items)
					counts[(type, itemId)] = counts.GetValueOrDefault((type, itemId)) + 1;
			}
			return counts;
		}

		private static void ReconcileAuthoritativeUnitData(PlayerData player, List<UnitPlacementData> deployed, List<UnitPlacementData> bench)
		{
			if (player == null) return;
			var pool = new List<UnitPlacementData>();
			if (player.DeployedUnits != null) pool.AddRange(player.DeployedUnits);
			if (player.BenchUnits != null) pool.AddRange(player.BenchUnits);
			if (pool.Count == 0) return;

			void ReconcileList(List<UnitPlacementData> list)
			{
				if (list == null) return;
				for (int i = 0; i < list.Count; i++)
				{
					var incoming = list[i];
					if (incoming == null) continue;
					bool SameUnit(UnitPlacementData h) => h != null && h.StarLevel == incoming.StarLevel
						&& string.Equals(h.UnitName, incoming.UnitName, StringComparison.OrdinalIgnoreCase);
					int matchIdx = pool.FindIndex(h => SameUnit(h)
						&& (h.Items ?? Enumerable.Empty<int>()).SequenceEqual(incoming.Items ?? Enumerable.Empty<int>()));
					if (matchIdx < 0) matchIdx = pool.FindIndex(SameUnit);
					if (matchIdx >= 0)
					{
						var hostUnit = pool[matchIdx];
						pool.RemoveAt(matchIdx);
						incoming.Items = hostUnit.Items != null ? new List<int>(hostUnit.Items) : new();
						incoming.PermanentBonuses = hostUnit.PermanentBonuses != null ? new Dictionary<string, float>(hostUnit.PermanentBonuses) : new();
						incoming.KeyedPermanentBonuses = hostUnit.KeyedPermanentBonuses != null ? new Dictionary<string, Dictionary<string, float>>(hostUnit.KeyedPermanentBonuses, StringComparer.OrdinalIgnoreCase) : new();
						incoming.PermanentStatuses = hostUnit.PermanentStatuses != null ? new List<string>(hostUnit.PermanentStatuses) : new();
						incoming.PersistentStacks = hostUnit.PersistentStacks != null ? new Dictionary<string, float>(hostUnit.PersistentStacks) : new();
					}
				}
			}

			ReconcileList(deployed);
			ReconcileList(bench);
		}

		// Shop / economy: host owns offers and gold, clients send intents.
		private readonly System.Random _shopRng = new();
		private readonly Dictionary<string, int> _sharedUnitPool = new(StringComparer.OrdinalIgnoreCase);

		public void ResetSharedUnitPool() => InitializeSharedUnitPool();

		private void InitializeSharedUnitPool()
		{
			_sharedUnitPool.Clear();
			foreach (var u in GameDatabase.Units.Values)
			{
				if (u == null || u.Cost <= 0 || string.IsNullOrWhiteSpace(u.Name)) continue;
				int poolCount = u.Cost switch
				{
					1 => 29,
					2 => 22,
					3 => 18,
					4 => 12,
					_ => 10
				};
				_sharedUnitPool[u.Name] = poolCount;
			}
		}

		public void ReturnUnitToPool(string unitName, int starLevel = 1)
		{
			if (string.IsNullOrWhiteSpace(unitName)) return;
			int copies = CopiesForStarLevel(starLevel);
			_sharedUnitPool[unitName] = _sharedUnitPool.GetValueOrDefault(unitName, 0) + copies;
		}

		public void DeductUnitFromPool(string unitName, int starLevel = 1)
		{
			if (starLevel <= 1)
			{
				TryTakeShopCopies(unitName, 1);
				return;
			}
			TryTakeShopCopies(unitName, CopiesForStarLevel(starLevel));
		}

		public bool TryTakeShopCopies(string unitName, int quantity)
		{
			if (string.IsNullOrWhiteSpace(unitName) || quantity <= 0) return false;
			if (!IsConnectedToGame || !IsHost) return true;
			if (_sharedUnitPool.Count == 0) InitializeSharedUnitPool();
			int current = _sharedUnitPool.GetValueOrDefault(unitName, 0);
			if (current < quantity) return false;
			_sharedUnitPool[unitName] = current - quantity;
			return true;
		}

		private static int CopiesForStarLevel(int starLevel) => starLevel switch
		{
			3 => UnitLevelManager.CopiesPerUpgrade * UnitLevelManager.CopiesPerUpgrade,
			2 => UnitLevelManager.CopiesPerUpgrade,
			_ => 1
		};

		public string[] GetShopOffers(int playerId)
			=> PlayerManager.Instance?.GetPlayer(playerId)?.ShopOffers;

		public bool GetShopLocked(int playerId)
			=> PlayerManager.Instance?.GetPlayer(playerId)?.ShopLocked ?? false;

		private string[] RollShopOffers(int playerLevel = 1)
		{
			if (_sharedUnitPool.Count == 0) InitializeSharedUnitPool();
			var offers = new string[5];
			for (int i = 0; i < 5; i++)
			{
				UnitData chosen = null;
				for (int attempt = 0; attempt < 3; attempt++)
				{
					var candidate = MoeChess.UI.ShopUI.RollUnitForLevel(playerLevel, _shopRng);
					if (candidate != null && _sharedUnitPool.TryGetValue(candidate.Name, out int count) && count > 0)
					{
						chosen = candidate;
						break;
					}
					chosen = candidate;
				}
				if (chosen == null || !_sharedUnitPool.TryGetValue(chosen.Name, out int c) || c <= 0)
				{
					var available = _sharedUnitPool.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
					if (available.Count > 0)
					{
						offers[i] = available[_shopRng.Next(available.Count)];
						continue;
					}
				}
				offers[i] = chosen != null ? chosen.Name : "";
			}
			return offers;
		}

		private static string EncodeOffers(string[] offers) => offers == null ? "" : string.Join("|", offers);

		private static string[] DecodeOffers(string encoded)
		{
			var parts = string.IsNullOrEmpty(encoded) ? new string[0] : encoded.Split('|');
			var offers = new string[5];
			for (int i = 0; i < offers.Length; i++) offers[i] = i < parts.Length ? parts[i] : "";
			return offers;
		}

		private static int EncodeBought(bool[] bought)
		{
			int mask = 0;
			if (bought == null) return mask;
			for (int i = 0; i < bought.Length && i < 5; i++)
				if (bought[i]) mask |= 1 << i;
			return mask;
		}

		private static bool[] DecodeBought(int mask)
		{
			var bought = new bool[5];
			for (int i = 0; i < bought.Length; i++) bought[i] = (mask & (1 << i)) != 0;
			return bought;
		}

		// Host-only: roll a fresh shop for one player.
		public void HostSetShop(int playerId, bool charge, bool broadcast)
		{
			if (!IsHost) return;
			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null) return;
			if (charge && (CombatSimulationController.Instance?.IsOpeningStage == true || !GameActions.SpendGold(playerId, 2, "REROLL"))) return;

			p.ShopOffers = RollShopOffers(p.Level);
			p.ShopBought = new bool[5];
			if (charge) BroadcastPlayerStats(playerId, force: true);
			if (broadcast) BroadcastShopState(playerId);
		}

		public void HostToggleShopLock(int playerId)
		{
			if (!IsHost) return;
			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null || PlayerManager.Instance.IsSpectatingOnly(playerId)
				|| CombatSimulationController.Instance?.IsOpeningStage == true) return;
			p.ShopLocked = !p.ShopLocked;
			BroadcastShopState(playerId);
		}

		// Host-only: refresh every living player's shop at the start of Preparation.
		public void HostRefreshShopsForRound()
		{
			if (!IsHost) return;
			for (int id = 1; id <= 8; id++)
			{
				var p = PlayerManager.Instance?.GetPlayer(id);
				if (p == null || !p.IsAlive || p.ShopLocked) continue;
				HostSetShop(id, charge: false, broadcast: true);
			}
		}

		public void BroadcastShopState(int playerId)
		{
			if (!IsHost) return;
			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null) return;

			ApplyShopLocally(playerId);
			if (!Multiplayer.HasMultiplayerPeer()) return;

			string encoded = EncodeOffers(p.ShopOffers);
			int mask = EncodeBought(p.ShopBought);
			foreach (int peerId in Multiplayer.GetPeers())
			{
				if (!_peerToPlayerMap.TryGetValue(peerId, out int mappedId) || mappedId != playerId) continue;
				RpcId(peerId, nameof(RpcApplyShopState), playerId, encoded, mask, p.ShopLocked);
			}
		}

		private void ApplyShopLocally(int playerId)
		{
			var pm = PlayerManager.Instance;
			var p = pm?.GetPlayer(playerId);
			if (p == null || p.Id != pm.LocalPlayerId) return;
			MoeChess.UI.ShopUI.Instance?.ApplyOfferingsFromData(p.ShopOffers, p.ShopBought, p.ShopLocked);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcApplyShopState(int playerId, string offers, int boughtMask, bool locked)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null) return;
			p.ShopOffers = DecodeOffers(offers);
			p.ShopBought = DecodeBought(boughtMask);
			p.ShopLocked = locked;
			ApplyShopLocally(playerId);
		}

		// Host-only: make sure a joining player starts with a shop.
		public void EnsureShopForPlayer(int playerId)
		{
			if (!IsHost) return;
			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null) return;
			if (p.ShopOffers == null || p.ShopOffers.Length != 5 || p.ShopBought == null || p.ShopBought.Length != 5)
			{
				p.ShopOffers = RollShopOffers(p.Level);
				p.ShopBought = new bool[5];
			}
		}

		// Client -> host intents.
		public void RequestShopReroll() => Rpc(nameof(RpcServerRequestShopReroll));
		public void RequestShopBuy(int slotIndex) => Rpc(nameof(RpcServerRequestShopBuy), slotIndex);
		public void RequestShopBuyXp() => Rpc(nameof(RpcServerRequestShopBuyXp));
		public void RequestShopLock() => Rpc(nameof(RpcServerRequestShopLock));
		public void RequestSellUnit(int playerId, Vector2I hex, int benchSlot) => Rpc(nameof(RpcServerRequestSellUnit), playerId, hex, benchSlot);
		private bool TryResolveIntentSender(int actionId, int maxPerSecond, out int playerId)
		{
			playerId = 0;
			if (!IsHost) return false;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0 || !_peerToPlayerMap.TryGetValue(senderId, out playerId)) return false;
			if (!CheckRateLimit(senderId, actionId, maxPerSecond)) return false;
			return true;
		}

		private bool EconomyLocked()
		{
			var pm = PlayerManager.Instance;
			return pm != null && (pm.IsCombatActive || pm.IsInCombatRound || pm.IsPostCombatPhase);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerRequestShopReroll()
		{
			if (!TryResolveIntentSender(ActionShopReroll, 5, out int playerId) || EconomyLocked()) return;
			HostSetShop(playerId, charge: true, broadcast: true);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcServerRequestShopBuy(int slotIndex)
		{
			if (!TryResolveIntentSender(ActionShopBuy, 5, out int playerId)) return;
			if (slotIndex < 0 || slotIndex >= 5) return;
			GameActions.BuyShopSlot(playerId, slotIndex);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerRequestShopBuyXp()
		{
			if (!TryResolveIntentSender(ActionShopBuyXp, 5, out int playerId) || EconomyLocked()) return;
			GameActions.BuyXp(playerId);
			BroadcastPlayerStats(playerId, force: true);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerRequestShopLock()
		{
			if (!TryResolveIntentSender(ActionShopLock, 3, out int playerId)) return;
			HostToggleShopLock(playerId);
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcServerRequestSellUnit(int playerId, Vector2I hex, int benchSlot)
		{
			if (!TryResolveIntentSender(ActionSellUnit, 6, out int mappedId) || mappedId != playerId) return;
			bool stagedLocked = CombatSimulationController.Instance is { IsStageLoopActive: true, AreStageFieldsLocked: true };
			if (stagedLocked ? benchSlot < 0 : EconomyLocked()) return;
			if (benchSlot < 0 && (hex.X < 0 || hex.Y < 0)) return;

			bool isVisiting = PlayerManager.Instance?.HasDeployedVisitorBench(playerId) == true;
			UnitBase target = benchSlot >= 0
				? UnitBase.FindBenchedUnit(playerId, benchSlot, isVisiting)
				: UnitBase.FindFieldUnit(playerId, hex);
			if (target == null) return;
			GameActions.SellUnit(target);
		}

		public void BroadcastPlayerStats(int playerId, bool force = false)
		{
			if (!IsConnectedToGame || !IsHost) return;
			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null) return;

			var currentTuple = (p.Health, p.Gold, p.Level, p.CurrentXp, p.Streak, (int)p.State);
			if (OptimizationConfig.Enabled && !force && playerId >= 1 && playerId <= 8 && _hasSentStats[playerId] && _lastSentStats[playerId] == currentTuple)
			{
				return; // Delta suppression: stats unchanged
			}

			if (playerId >= 1 && playerId <= 8)
			{
				_lastSentStats[playerId] = currentTuple;
				_hasSentStats[playerId] = true;
			}

			RecordSentBytes(28);
			RpcCountPlayerStats++;

			if (ClientMirroredPlayers.TryGetValue(playerId, out var statMirror))
			{
				statMirror.Health = p.Health;
				statMirror.Gold = p.Gold;
				statMirror.Level = p.Level;
				statMirror.CurrentXp = p.CurrentXp;
				statMirror.Streak = p.Streak;
			}

			if (Multiplayer.HasMultiplayerPeer())
			{
				Rpc(nameof(RpcUpdatePlayerStats), playerId, p.Health, p.Gold, p.Level, p.CurrentXp, p.Streak, (int)p.State);
			}
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		public void RpcUpdatePlayerStats(int playerId, int health, int gold, int level, int xp, int streak, int state)
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null) return;
			p.Health = health;
			p.Gold = gold;
			p.Level = level;
			p.CurrentXp = xp;
			p.Streak = streak;
			p.State = (PlayerLifecycleState)state;

			if (ClientMirroredPlayers.TryGetValue(playerId, out var mirror))
			{
				mirror.Health = health;
				mirror.Gold = gold;
				mirror.Level = level;
				mirror.CurrentXp = xp;
				mirror.Streak = streak;
			}

			PlayerManager.Instance?.GetBoard(playerId)?.UpdateBoardLabel(p);
			PlayerManager.Instance?.EmitSignal(PlayerManager.SignalName.PlayersUpdated);
		}

		// Full Game State Sync (Comprehensive DTOs)
		public class PlayerSyncData
		{
			public int PlayerId { get; set; }
			public string Name { get; set; } = "";
			public bool IsHuman { get; set; }
			public int Level { get; set; }
			public int CurrentXp { get; set; }
			public int Health { get; set; }
			public int MaxHealth { get; set; } = 100;
			public int Gold { get; set; }
			public int Streak { get; set; }
			public int State { get; set; }
			public float ColorR { get; set; }
			public float ColorG { get; set; }
			public float ColorB { get; set; }
			public float ColorA { get; set; } = 1.0f;
			public string StrategyBio { get; set; } = "";
			public string AvatarScenePath { get; set; } = "";
			public int BoardRevision { get; set; }
			public string[] ShopOffers { get; set; } = new string[5];
			public bool[] ShopBought { get; set; } = new bool[5];
			public bool ShopLocked { get; set; }
			public List<UnitPlacementData> DeployedUnits { get; set; } = new();
			public List<UnitPlacementData> BenchUnits { get; set; } = new();
			public List<int> ItemInventory { get; set; } = new();
			public List<ShardSyncData> Shards { get; set; } = new();
		}

		public class MatchSyncData
		{
			public int MatchId { get; set; }
			public int HostPlayerId { get; set; }
			public int VisitorPlayerId { get; set; }
			public int WinnerPlayerId { get; set; }
			public int DamageDealt { get; set; }
			public bool IsFinished { get; set; }
			public bool IsGhostMatch { get; set; }
		}

		public class FullGameSyncData
		{
			public int RoundNumber { get; set; } = 1;
			public bool IsInCombatRound { get; set; } = false;
			public bool IsCombatActive { get; set; } = false;
			public bool IsPostCombatPhase { get; set; } = false;
			public bool IsGameOver { get; set; } = false;
			public float CombatCountdownTimer { get; set; } = 0f;
			public float CombatTimer { get; set; } = 45.0f;
			public float PostCombatTimer { get; set; } = 0f;
			public bool AreEnemiesDecided { get; set; } = false;
			public ulong CombatSeed { get; set; } = 1337UL;
			public long CurrentTick { get; set; } = 0;
			public bool StageLoopActive { get; set; }
			public int Stage { get; set; } = 1;
			public int StageRound { get; set; } = 1;
			public int StagePhase { get; set; }
			public float StageTime { get; set; }
			public bool StageBoardsRestored { get; set; }
			public List<ItemDropData> ItemDrops { get; set; } = new();
			public ItemAnvilOffer AnvilOffer { get; set; }
			public ShardOffer ShardOffer { get; set; }
			public List<MatchSyncData> Matches { get; set; } = new();
			public List<PlayerSyncData> Players { get; set; } = new();
		}

		public string SerializeFullGameState(int recipientPlayerId = 0)
		{
			if (PlayerManager.Instance == null) return "{}";
			var pm = PlayerManager.Instance;
			var sim = CombatSimulationController.Instance;

			var fullSync = new FullGameSyncData
			{
				RoundNumber = pm.CurrentRound,
				IsInCombatRound = pm.IsInCombatRound,
				IsCombatActive = pm.IsCombatActive,
				IsPostCombatPhase = pm.IsPostCombatPhase,
				IsGameOver = pm.IsGameOver,
				CombatCountdownTimer = pm.CombatCountdownTimer,
				CombatTimer = sim != null ? sim.CombatTimer : 45.0f,
				PostCombatTimer = pm.PostCombatTimer,
				AreEnemiesDecided = pm.AreEnemiesDecided,
				CombatSeed = CurrentCombatSeed,
				CurrentTick = CombatSimulationController.CurrentTick,
				StageLoopActive = sim?.IsStageLoopActive == true,
				Stage = sim?.StageRound.Stage ?? 1,
				StageRound = sim?.StageRound.Round ?? 1,
				StagePhase = sim != null ? (int)sim.StagePhase : 0,
				StageTime = sim?.StagePhaseTime ?? 0f,
				StageBoardsRestored = sim?.IsStageBoardRestored ?? false,
				ItemDrops = NeutralItemLoot.Instance?.Capture() ?? new(),
				AnvilOffer = ItemAnvilService.Instance?.Capture(recipientPlayerId),
				ShardOffer = ShardService.Instance?.Capture(recipientPlayerId)
			};

			// Matches
			if (pm.CurrentMatches != null)
			{
				foreach (var m in pm.CurrentMatches)
				{
					fullSync.Matches.Add(new MatchSyncData
					{
						MatchId = m.MatchId,
						HostPlayerId = m.HostPlayerId,
						VisitorPlayerId = m.VisitorPlayerId,
						WinnerPlayerId = m.WinnerPlayerId,
						DamageDealt = m.DamageDealt,
						IsFinished = m.IsFinished,
						IsGhostMatch = m.IsGhostMatch
					});
				}
			}

			// All 8 players
			for (int p = 1; p <= 8; p++)
			{
				var player = pm.GetPlayer(p);
				if (player != null)
				{
					bool isHuman = (p == 1 || _peerToPlayerMap.ContainsValue(p));
					fullSync.Players.Add(new PlayerSyncData
					{
						PlayerId = p,
						Name = player.Name,
						IsHuman = isHuman,
						Level = player.Level,
						CurrentXp = player.CurrentXp,
						Health = player.Health,
						MaxHealth = player.MaxHealth,
						Gold = player.Gold,
						Streak = player.Streak,
						State = (int)player.State,
						ColorR = player.ColorTheme.R,
						ColorG = player.ColorTheme.G,
						ColorB = player.ColorTheme.B,
						ColorA = player.ColorTheme.A,
						StrategyBio = player.StrategyBio,
						AvatarScenePath = player.AvatarScenePath,
						BoardRevision = player.BoardRevision,
						// Shop is private: only the recipient gets their own offers.
						ShopOffers = (recipientPlayerId == 0 || recipientPlayerId == p)
							? (player.ShopOffers != null ? (string[])player.ShopOffers.Clone() : new string[5])
							: new string[5],
						ShopBought = (recipientPlayerId == 0 || recipientPlayerId == p)
							? (player.ShopBought != null ? (bool[])player.ShopBought.Clone() : new bool[5])
							: new bool[5],
						ShopLocked = recipientPlayerId == 0 || recipientPlayerId == p ? player.ShopLocked : false,
						DeployedUnits = player.DeployedUnits != null ? new List<UnitPlacementData>(player.DeployedUnits) : new(),
						// Bench is private: only the recipient gets their own bench.
						BenchUnits = (recipientPlayerId == 0 || recipientPlayerId == p || fullSync.StageLoopActive)
							? (player.BenchUnits != null ? new List<UnitPlacementData>(player.BenchUnits) : new())
							: new(),
						// Inventories are synchronized for read-only scouting views.
						ItemInventory = player.ItemInventory != null ? new List<int>(player.ItemInventory) : new(),
						Shards = player.Shards.Select(ShardSyncData.FromInstance).ToList()
					});
				}
			}

			return JsonSerializer.Serialize(fullSync);
		}

		public void SyncFullGameStateToClient(long peerId)
		{
			if (!IsHost || PlayerManager.Instance == null) return;

			var pm = PlayerManager.Instance;

			// 1. Re-read only host's board; remote boards live in PlayerData.
			if (!pm.IsCombatActive)
			{
				pm.SyncPlayerDataFromBoard(pm.LocalPlayerId);
			}

			int recipientPlayerId = _peerToPlayerMap.TryGetValue((int)peerId, out int rp) ? rp : 0;
			string fullJson = SerializeFullGameState(recipientPlayerId);
			RecordSentBytes(fullJson.Length + 16);
			RpcCountFullSync++;
			if (Multiplayer.HasMultiplayerPeer() && Multiplayer.GetPeers().Contains((int)peerId))
			{
				RpcId(peerId, nameof(RpcSyncFullGameState), fullJson, pm.CurrentRound);
			}
			GD.Print($"[NetworkManager] Sent authoritative host game data to Peer {peerId} (Round {pm.CurrentRound}).");
		}

		public void SyncFullGameStateToAll()
		{
			if (!IsHost || PlayerManager.Instance == null || !Multiplayer.HasMultiplayerPeer()) return;
			foreach (int peerId in Multiplayer.GetPeers())
			{
				SyncFullGameStateToClient(peerId);
			}
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		public void RpcSyncFullGameState(string fullJson, int roundNumber)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			if (string.IsNullOrEmpty(fullJson) || PlayerManager.Instance == null) return;
			try
			{
				var pm = PlayerManager.Instance;
				FullGameSyncData fullSync = null;

				if (fullJson.TrimStart().StartsWith("{"))
				{
					fullSync = JsonSerializer.Deserialize<FullGameSyncData>(fullJson);
				}
				else
				{
					var playerList = JsonSerializer.Deserialize<List<PlayerSyncData>>(fullJson);
					fullSync = new FullGameSyncData
					{
						RoundNumber = roundNumber,
						Players = playerList ?? new()
					};
				}

				if (fullSync == null || fullSync.Players == null) return;

				// 1. Update Game and Round State from Host
				pm.CurrentRound = fullSync.RoundNumber;
				pm.IsInCombatRound = fullSync.IsInCombatRound;
				pm.IsCombatActive = fullSync.IsCombatActive;
				pm.IsPostCombatPhase = fullSync.IsPostCombatPhase;
				pm.CombatCountdownTimer = fullSync.CombatCountdownTimer;
				pm.PostCombatTimer = fullSync.PostCombatTimer;
				pm.AreEnemiesDecided = fullSync.AreEnemiesDecided;
				if (!fullSync.IsGameOver)
				{
					pm.ResetGameOverState();
					ScoutingUI.Instance?.HideGameOverOverlay();
				}
				else
				{
					pm.SetGameOverFromNetwork(0);
				}

				// 2. Restore Match Pairings from Host
				if (fullSync.Matches != null)
				{
					pm.CurrentMatches.Clear();
					foreach (var mDto in fullSync.Matches)
					{
						pm.CurrentMatches.Add(new CombatMatch
						{
							MatchId = mDto.MatchId,
							HostPlayerId = mDto.HostPlayerId,
							VisitorPlayerId = mDto.VisitorPlayerId,
							WinnerPlayerId = mDto.WinnerPlayerId,
							DamageDealt = mDto.DamageDealt,
							IsFinished = mDto.IsFinished,
							IsGhostMatch = mDto.IsGhostMatch
						});
					}
					pm.RebuildMatchFastLookup();
				}
				else if (!fullSync.StageLoopActive)
				{
					pm.GenerateRoundMatches(fullSync.RoundNumber);
				}

				// 3. Update all 8 players' data to match Host exactly
				foreach (var sync in fullSync.Players)
				{
					int pId = sync.PlayerId;
					var p = pm.GetPlayer(pId);
					if (p != null)
					{
						if (!string.IsNullOrEmpty(sync.Name)) p.Name = sync.Name;
						p.IsHuman = (pId == pm.LocalPlayerId) || sync.IsHuman;
						p.Level = sync.Level;
						p.CurrentXp = sync.CurrentXp;
						p.Health = sync.Health;
						if (sync.MaxHealth > 0) p.MaxHealth = sync.MaxHealth;
						p.Gold = sync.Gold;
						p.Streak = sync.Streak;
						p.State = (PlayerLifecycleState)sync.State;
						if (sync.ColorA > 0f) p.ColorTheme = new Color(sync.ColorR, sync.ColorG, sync.ColorB, sync.ColorA);
						if (!string.IsNullOrEmpty(sync.StrategyBio)) p.StrategyBio = sync.StrategyBio;
						if (!string.IsNullOrEmpty(sync.AvatarScenePath)) p.AvatarScenePath = sync.AvatarScenePath;

						p.BoardRevision = sync.BoardRevision;
						p.ShopOffers = sync.ShopOffers ?? new string[5];
						p.ShopBought = sync.ShopBought ?? new bool[5];
						p.ShopLocked = sync.ShopLocked;
						if (sync.DeployedUnits != null) p.DeployedUnits = sync.DeployedUnits;
						if (sync.BenchUnits != null) p.BenchUnits = sync.BenchUnits;
						if (sync.ItemInventory != null) p.ItemInventory = new List<int>(sync.ItemInventory);
						p.Shards = sync.Shards?.Select(s => s.ToInstance()).ToList() ?? new();
						ShardService.Instance?.MarkTelemetryChanged();
						pm.NotifyPlayerShardsUpdated(p.Id);
					}
				}

				// 4. Ensure Local Avatar matches the synced AvatarScenePath for LocalPlayerId
				pm.EnsureLocalPlayerAvatar(pm.LocalPlayerId);
				ApplyShopLocally(pm.LocalPlayerId);
				var sim = CombatSimulationController.Instance;
				var stagePhase = (MoeChess.Combat.MatchRoundPhase)fullSync.StagePhase;
				if (fullSync.StageLoopActive)
				{
					sim?.SyncStageSnapshot(fullSync.Stage, fullSync.StageRound, stagePhase,
						fullSync.StageTime, fullSync.StageBoardsRestored);
				}
				else if (sim?.IsStageLoopActive == true)
				{
					sim.ResetStageLoop();
				}

				// 5. Deploy units and refresh models on all 8 physical boards
				for (int i = 1; i <= 8; i++)
				{
					var p = pm.GetPlayer(i);
					var b = pm.GetBoard(i);
					if (p != null && b != null)
					{
						// Deploy exact home units
						b.DeployHomeUnits(p);
						if (fullSync.StageLoopActive)
						{
							p.CreateBoardSnapshot();
							b.ClearVisitingUnits();
							b.UpdateModels(false, p, null, pm.LocalPlayerAvatar);
						}
						// Handle visiting units if combat is in progress
						else if (fullSync.IsInCombatRound || fullSync.IsCombatActive)
						{
							var match = pm.CurrentMatches.FirstOrDefault(m => m.HostPlayerId == i);
							if (match != null)
							{
								var visitor = pm.GetPlayer(match.VisitorPlayerId);
								b.DeployVisitingUnits(visitor);
								b.UpdateModels(true, p, visitor, pm.LocalPlayerAvatar);
							}
							else
							{
								b.ClearVisitingUnits();
								b.UpdateModels(true, p, null, pm.LocalPlayerAvatar);
							}
						}
						else
						{
							b.ClearVisitingUnits();
							b.UpdateModels(false, p, null, pm.LocalPlayerAvatar);
						}

						b.UpdateBoardLabel(p);
					}
				}

				// 6. Point UnitDragController to local player's board components
				var localBoard = pm.GetBoard(pm.LocalPlayerId);
				if (localBoard != null && UnitDragController.Instance != null)
				{
					UnitDragController.Instance.SetBoardReferences(
						localBoard.PlayerBench,
						localBoard.PlayerHexField,
						localBoard.EnemyHexField
					);
				}

				// 7. Restore the active simulation phase after rebuilding clean home boards.
				if (fullSync.CombatSeed != 0)
				{
					CurrentCombatSeed = fullSync.CombatSeed;
					MoeChess.Combat.Determinism.CombatRng.Init(fullSync.CombatSeed);
				}

				if (fullSync.StageLoopActive && sim != null)
				{
					var stageRound = MoeChess.Combat.StageRoundRules.GetRound(fullSync.Stage, fullSync.StageRound);
					switch (stagePhase)
					{
						case MoeChess.Combat.MatchRoundPhase.Planning:
							sim.SyncStagePlanningFromNetwork(fullSync.RoundNumber, fullSync.Stage, fullSync.StageRound, fullSync.StageTime);
							break;
						case MoeChess.Combat.MatchRoundPhase.Transition:
							sim.StartPvpSimulationFromNetwork(fullSync.RoundNumber, fullSync.StageTime, autoDeploy: false);
							break;
						case MoeChess.Combat.MatchRoundPhase.Combat:
						case MoeChess.Combat.MatchRoundPhase.Overtime:
							sim.StartPvpSimulationFromNetwork(fullSync.RoundNumber, 0f, autoDeploy: false);
							sim.StartCombatPhaseFromNetwork(fullSync.CombatTimer, fullSync.CurrentTick);
							break;
						case MoeChess.Combat.MatchRoundPhase.Results:
							if (!fullSync.StageBoardsRestored && fullSync.IsInCombatRound)
								pm.StartCombatRound(autoDeploy: false);
							sim.SyncStageResultsFromNetwork(stageRound.IncludesPvp || stageRound.NeutralEnemyCount > 0);
							break;
					}
					sim.SyncStageSnapshot(fullSync.Stage, fullSync.StageRound, stagePhase,
						fullSync.StageTime, fullSync.StageBoardsRestored);
				}
				else if (fullSync.IsCombatActive)
				{
					sim?.StartCombatPhaseFromNetwork(fullSync.CombatTimer, fullSync.CurrentTick);
				}
				else if (fullSync.IsInCombatRound && fullSync.CombatCountdownTimer > 0f)
				{
					sim?.StartPvpSimulationFromNetwork(fullSync.RoundNumber, fullSync.CombatCountdownTimer);
				}

				NeutralItemLoot.Instance?.Restore(fullSync.ItemDrops);
				MoeChess.UI.ShopUI.Instance?.ShowAnvilOffer(fullSync.AnvilOffer);
				ShardService.Instance?.NotifyLocalOfferFromNetwork(fullSync.ShardOffer);

				// 8. Snapshot, Synergies, HealthBars, and UI signals
				pm.TakeAllBoardSnapshots();
				SynergyUI.Instance?.UpdateSynergies();

				foreach (var u in UnitBase.AllUnits)
				{
					if (u != null && GodotObject.IsInstanceValid(u) && u.HealthBar3D != null)
					{
						u.HealthBar3D.UpdateBars();
					}
				}

				pm.EmitSignal(PlayerManager.SignalName.PlayersUpdated);
				pm.EmitSignal(PlayerManager.SignalName.RoundMatchesUpdated, fullSync.RoundNumber);

				// Update Client mirror representation
				foreach (var sync in fullSync.Players)
				{
					if (ClientMirroredPlayers.TryGetValue(sync.PlayerId, out var m))
					{
						m.DeployedUnits = sync.DeployedUnits != null ? new List<UnitPlacementData>(sync.DeployedUnits) : new();
						m.BenchUnits = sync.BenchUnits != null ? new List<UnitPlacementData>(sync.BenchUnits) : new();
						m.Health = sync.Health;
						m.Gold = sync.Gold;
						m.Level = sync.Level;
						m.CurrentXp = sync.CurrentXp;
						m.Streak = sync.Streak;
					}
				}

				GD.Print($"[NetworkManager] Full game state successfully synchronized with host ({fullSync.Players.Count} players, Round {fullSync.RoundNumber}).");
			}
			catch (Exception ex)
			{
				GD.PrintErr($"[NetworkManager] Error syncing full game state: {ex.Message}");
			}
		}

		public static int CompareHostStateVsClientState(int round, out List<string> mismatchLogs)
		{
			mismatchLogs = new List<string>();
			int mismatches = 0;
			var pm = PlayerManager.Instance;
			if (pm == null) return 0;

			for (int pId = 1; pId <= 8; pId++)
			{
				var hostP = pm.GetPlayer(pId);
				if (hostP == null) continue;
				if (!ClientMirroredPlayers.TryGetValue(pId, out var clientP))
				{
					mismatches++;
					mismatchLogs.Add($"[Rd {round}] Player {pId} missing in client mirror!");
					continue;
				}

				if (hostP.Health != clientP.Health)
				{
					mismatches++;
					mismatchLogs.Add($"[Rd {round}] Player {pId} HP mismatch: Host={hostP.Health}, Client={clientP.Health}");
				}
				if (hostP.Gold != clientP.Gold)
				{
					mismatches++;
					mismatchLogs.Add($"[Rd {round}] Player {pId} Gold mismatch: Host={hostP.Gold}, Client={clientP.Gold}");
				}
				if (hostP.Level != clientP.Level)
				{
					mismatches++;
					mismatchLogs.Add($"[Rd {round}] Player {pId} Level mismatch: Host={hostP.Level}, Client={clientP.Level}");
				}
				if (hostP.CurrentXp != clientP.CurrentXp)
				{
					mismatches++;
					mismatchLogs.Add($"[Rd {round}] Player {pId} XP mismatch: Host={hostP.CurrentXp}, Client={clientP.CurrentXp}");
				}
				if (hostP.Streak != clientP.Streak)
				{
					mismatches++;
					mismatchLogs.Add($"[Rd {round}] Player {pId} Streak mismatch: Host={hostP.Streak}, Client={clientP.Streak}");
				}

				// Deployed Units
				if (hostP.DeployedUnits.Count != clientP.DeployedUnits.Count)
				{
					mismatches++;
					mismatchLogs.Add($"[Rd {round}] Player {pId} Deployed count mismatch: Host={hostP.DeployedUnits.Count}, Client={clientP.DeployedUnits.Count}");
				}
				else
				{
					for (int u = 0; u < hostP.DeployedUnits.Count; u++)
					{
						var hU = hostP.DeployedUnits[u];
						var cU = clientP.DeployedUnits[u];
						if (hU.UnitId != cU.UnitId || hU.HexRow != cU.HexRow || hU.HexCol != cU.HexCol || hU.StarLevel != cU.StarLevel)
						{
							mismatches++;
							mismatchLogs.Add($"[Rd {round}] Player {pId} Deployed[{u}] mismatch: Host=({hU.UnitId},{hU.HexRow},{hU.HexCol},★{hU.StarLevel}) vs Client=({cU.UnitId},{cU.HexRow},{cU.HexCol},★{cU.StarLevel})");
						}
					}
				}

				// Bench Units
				if (hostP.BenchUnits.Count != clientP.BenchUnits.Count)
				{
					mismatches++;
					mismatchLogs.Add($"[Rd {round}] Player {pId} Bench count mismatch: Host={hostP.BenchUnits.Count}, Client={clientP.BenchUnits.Count}");
				}
				else
				{
					for (int u = 0; u < hostP.BenchUnits.Count; u++)
					{
						var hB = hostP.BenchUnits[u];
						var cB = clientP.BenchUnits[u];
						if (hB.UnitId != cB.UnitId || hB.BenchSlot != cB.BenchSlot || hB.StarLevel != cB.StarLevel)
						{
							mismatches++;
							mismatchLogs.Add($"[Rd {round}] Player {pId} Bench[{u}] mismatch: Host=({hB.UnitId},slot{hB.BenchSlot},★{hB.StarLevel}) vs Client=({cB.UnitId},slot{cB.BenchSlot},★{cB.StarLevel})");
						}
					}
				}
			}

			return mismatches;
		}

		// RPCs: Avatar Movement & Animation Replication
		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
		private void RpcServerReceiveAvatar(int playerId, Vector3 globalPos, float rotationY, string animName, bool isMoving)
		{
			if (!IsHost) return;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0 || !_peerToPlayerMap.TryGetValue(senderId, out int mappedId)) return;
			if (mappedId != playerId) return;
			if (!CheckRateLimit(senderId, ActionAvatarMove, 35)) return;
			if (!globalPos.IsFinite()) return;
			PlayerManager.Instance?.ApplyRemoteAvatarState(playerId, globalPos, rotationY, animName, isMoving);
			NeutralItemLoot.Instance?.CollectAt(playerId, globalPos);
			Rpc(nameof(RpcSyncAvatar), playerId, globalPos, rotationY, animName, isMoving);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
		private void RpcSyncAvatar(int playerId, Vector3 globalPos, float rotationY, string animName, bool isMoving)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			if (playerId == PlayerManager.Instance?.LocalPlayerId) return;
			PlayerManager.Instance?.ApplyRemoteAvatarState(playerId, globalPos, rotationY, animName, isMoving);
		}

		// RPCs: Authoritative Combat Actions Synchronization
		public ulong CurrentCombatSeed { get; private set; } = 1337UL;
		private readonly Dictionary<long, ulong> _hostCombatHashes = new();
		private readonly HashSet<int> _desyncedPeers = new();
		private readonly Dictionary<int, int> _consecutiveDesyncCount = new();

		public void ReportCombatHash(long tick, ulong hash)
		{
			if (!IsConnectedToGame) return;
			if (IsHost)
			{
				_hostCombatHashes[tick] = hash;
			}
			else if (Multiplayer.HasMultiplayerPeer())
			{
				RpcId(1, nameof(RpcServerReportCombatHash), tick, hash);
			}
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerReportCombatHash(long tick, ulong clientHash)
		{
			if (!IsHost) return;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0 || !_peerToPlayerMap.TryGetValue(senderId, out int playerId)) return;
			if (!CheckRateLimit(senderId, ActionReportHash, 3)) return;

			if (_hostCombatHashes.TryGetValue(tick, out ulong hostHash))
			{
				if (hostHash != clientHash)
				{
					GD.PushWarning($"[NetworkManager] Combat desync detected at tick {tick}! Host: 0x{hostHash:X16}, Player {playerId} (Peer {senderId}): 0x{clientHash:X16}");
					_desyncedPeers.Add(senderId);
					int count = _consecutiveDesyncCount.GetValueOrDefault(senderId, 0) + 1;
					_consecutiveDesyncCount[senderId] = count;
					if (count >= 3)
					{
						GD.PushWarning($"[NetworkManager] Peer {senderId} has {count} consecutive desyncs. Triggering mid-round authoritative state resync...");
						SyncFullGameStateToClient(senderId);
						_consecutiveDesyncCount[senderId] = 0;
					}
				}
				else
				{
					_consecutiveDesyncCount[senderId] = 0;
				}
			}
		}

		public void BroadcastCombatStart(int roundNumber, float countdown = 5.0f)
		{
			if (!IsConnectedToGame || !IsHost) return;
			RpcCountCombat++;
			InvalidatePlayerStatsCache();
			_hostCombatHashes.Clear();
			_desyncedPeers.Clear();
			_consecutiveDesyncCount.Clear();
			ulong combatSeed = (ulong)GD.Randi() ^ ((ulong)GD.Randi() << 32);
			if (combatSeed == 0) combatSeed = 1337UL;
			CurrentCombatSeed = combatSeed;
			MoeChess.Combat.Determinism.CombatRng.Init(combatSeed);
			Rpc(nameof(RpcClientStartCombatRound), roundNumber, countdown, combatSeed);
		}

		public void BroadcastStagePlanning(int absoluteRound, int stage, int round, float time)
		{
			if (!IsConnectedToGame || !IsHost) return;
			Rpc(nameof(RpcClientStagePlanning), absoluteRound, stage, round, time);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcClientStagePlanning(int absoluteRound, int stage, int round, float time)
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			CombatSimulationController.Instance?.SyncStagePlanningFromNetwork(absoluteRound, stage, round, time);
		}

		public void BroadcastStageResults(bool hasCombat)
		{
			if (!IsConnectedToGame || !IsHost) return;
			var matches = PlayerManager.Instance?.CurrentMatches?.Select(match => new MatchSyncData
			{
				MatchId = match.MatchId,
				HostPlayerId = match.HostPlayerId,
				VisitorPlayerId = match.VisitorPlayerId,
				WinnerPlayerId = match.WinnerPlayerId,
				DamageDealt = match.DamageDealt,
				IsFinished = match.IsFinished,
				IsGhostMatch = match.IsGhostMatch
			}).ToList() ?? new List<MatchSyncData>();
			Rpc(nameof(RpcClientStageResults), hasCombat, JsonSerializer.Serialize(matches));
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcClientStageResults(bool hasCombat, string matchesJson)
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			var pm = PlayerManager.Instance;
			if (pm == null) return;
			var matches = JsonSerializer.Deserialize<List<MatchSyncData>>(matchesJson) ?? new();
			pm.CurrentMatches.Clear();
			foreach (var match in matches)
			{
				pm.CurrentMatches.Add(new CombatMatch
				{
					MatchId = match.MatchId,
					HostPlayerId = match.HostPlayerId,
					VisitorPlayerId = match.VisitorPlayerId,
					WinnerPlayerId = match.WinnerPlayerId,
					DamageDealt = match.DamageDealt,
					IsFinished = match.IsFinished,
					IsGhostMatch = match.IsGhostMatch
				});
			}
			pm.RebuildMatchFastLookup();
			CombatSimulationController.Instance?.SyncStageResultsFromNetwork(hasCombat);
		}

		public void BroadcastStageFinished()
		{
			if (!IsConnectedToGame || !IsHost) return;
			Rpc(nameof(RpcClientStageFinished));
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcClientStageFinished()
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			CombatSimulationController.Instance?.ResetStageLoop();
		}

		public void BroadcastCombatCountdown(float timeLeft)
		{
			if (!IsConnectedToGame || !IsHost) return;
			RpcCountCombat++;
			Rpc(nameof(RpcSyncCombatCountdown), timeLeft);
		}

		public void BroadcastActiveCombat()
		{
			if (!IsConnectedToGame || !IsHost) return;
			RpcCountCombat++;
			Rpc(nameof(RpcClientStartActiveCombat));
		}

		public void BroadcastCombatEnd()
		{
			if (!IsConnectedToGame || !IsHost) return;
			RpcCountCombat++;
			Rpc(nameof(RpcClientResetCombat));
		}

		public void BroadcastCombatRoundFinished(int nextRound)
		{
			if (!IsConnectedToGame || !IsHost) return;
			RpcCountCombat++;
			InvalidatePlayerStatsCache();
			Rpc(nameof(RpcClientEndCombatRound), nextRound);
			ResyncDesyncedCombatPeers();
		}

		public void ResyncDesyncedCombatPeers()
		{
			if (!IsConnectedToGame || !IsHost || _desyncedPeers.Count == 0) return;
			foreach (int peerId in _desyncedPeers)
			{
				GD.Print($"[NetworkManager] Resyncing Peer {peerId} after a combat hash mismatch.");
				SyncFullGameStateToClient(peerId);
			}
			_desyncedPeers.Clear();
		}

		public void BroadcastCombatCancel()
		{
			if (!IsConnectedToGame || !IsHost) return;
			Rpc(nameof(RpcClientCancelCombat));
		}

		public void RequestStartPvpCombat()
		{
			if (!IsConnectedToGame || IsHost) return;
			RpcId(1, nameof(RpcServerRequestStartPvpCombat));
		}

		public void RequestCancelCombat()
		{
			if (!IsConnectedToGame || IsHost) return;
			RpcId(1, nameof(RpcServerRequestCancelCombat));
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerRequestStartPvpCombat()
		{
			if (!IsHost) return;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0 || !_peerToPlayerMap.ContainsKey(senderId)) return;
			if (!CheckRateLimit(senderId, ActionStartCombat, 1, 2000)) return;
			var sim = CombatSimulationController.Instance;
			if (sim == null || sim.IsSimulating) return;
			sim.StartPvpSimulation();
		}

		[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false)]
		private void RpcServerRequestCancelCombat()
		{
			if (!IsHost) return;
			int senderId = Multiplayer.GetRemoteSenderId();
			if (senderId == 0 || !_peerToPlayerMap.ContainsKey(senderId)) return;
			if (!CheckRateLimit(senderId, ActionCancelCombat, 1, 2000)) return;
			var sim = CombatSimulationController.Instance;
			if (sim == null || !sim.IsSimulating) return;
			sim.EndSimulation();
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcClientStartCombatRound(int roundNumber, float countdown, ulong combatSeed)
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			MoeChess.Combat.Determinism.CombatRng.Init(combatSeed);
			var sim = CombatSimulationController.Instance;
			sim?.StartPvpSimulationFromNetwork(roundNumber, countdown, autoDeploy: !sim.IsStageLoopActive);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
		private void RpcSyncCombatCountdown(float timeLeft)
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			CombatSimulationController.Instance?.SyncCountdownFromNetwork(timeLeft);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcClientStartActiveCombat()
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			CombatSimulationController.Instance?.StartCombatPhaseFromNetwork();
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false)]
		private void RpcClientResetCombat()
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			CombatSimulationController.Instance?.EndCombatFromNetwork();
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false)]
		private void RpcClientEndCombatRound(int nextRound)
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			CombatSimulationController.Instance?.FinishPostCombatPhaseFromNetwork(nextRound);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false)]
		private void RpcClientCancelCombat()
		{
			if (IsHost || Multiplayer.GetRemoteSenderId() != 1) return;
			CombatSimulationController.Instance?.EndSimulationFromNetwork();
		}

		public void BroadcastGameOver(int winnerPlayerId)
		{
			if (!IsConnectedToGame || !IsHost) return;
			Rpc(nameof(RpcClientGameOver), winnerPlayerId);
		}

		[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
		private void RpcClientGameOver(int winnerPlayerId)
		{
			if (Multiplayer.GetRemoteSenderId() != 1) return;
			PlayerManager.Instance?.SetGameOverFromNetwork(winnerPlayerId);
		}
	}
}
