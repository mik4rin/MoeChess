using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Players;
using MoeChess.UI;

public partial class ScoutingUI : CanvasLayer
{
	public static ScoutingUI Instance { get; private set; }

	// UI Layout Nodes
	private Control _rootControl;
	private PanelContainer _leaderboardPanel;
	private VBoxContainer _playerRowsVBox;

	// Matchups Section
	private Label _matchupsHeaderLabel;
	private Label _matchupsStatusLabel;
	private VBoxContainer _matchupsVBox;
	private readonly List<MatchupRowView> _matchupViews = new();

	// Top Banner
	private PanelContainer _topBannerPanel;
	private Label _topBannerLabel;
	private Button _topBtnPrev;
	private Button _topBtnReturnHome;
	private Button _topBtnNext;

	// Matchups & Minimap
	private VBoxContainer _matchupsSectionContainer;
	private PanelContainer _minimapPanel;
	private GridContainer _minimapGrid;
	private readonly Dictionary<int, Button> _minimapButtons = new();

	private readonly List<PlayerRowView> _rowViews = new();
	private Label _fpsLabel;
	private Timer _fpsUpdateTimer;

	// Multiplayer Panel
	private PanelContainer _netPanel;
	private Label _netStatusLabel;
	private LineEdit _ipInput;
	private Button _btnHost;
	private Button _btnJoin;
	private Button _btnReconnect;
	private Button _btnDisconnect;
	private long _lastNetBtnTick = 0;

	// Game Over / Victory Overlay
	private PanelContainer _gameOverOverlay;
	private Label _gameOverTitleLabel;
	private Label _gameOverSubtitleLabel;
	private Button _btnPlayAgain;
	private Label _waitingForHostLabel;
	private bool CheckNetBtnDebounce(int cooldownMsec = 500)
	{
		long now = (long)Time.GetTicksMsec();
		if (now - _lastNetBtnTick < cooldownMsec) return false;
		_lastNetBtnTick = now;
		return true;
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		Instance = this;
	}

	public override void _Ready()
	{
		base._Ready();
		Layer = 8; // Under inspect card (10) and synergy UI (9)
		BuildUI();

		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.PlayerScouted += OnPlayerScouted;
			PlayerManager.Instance.PlayersUpdated += RefreshUI;
			PlayerManager.Instance.RoundMatchesUpdated += OnRoundMatchesUpdated;
			PlayerManager.Instance.CombatPhaseChanged += OnCombatPhaseChanged;
			PlayerManager.Instance.MatchEnded += OnMatchEnded;
			PlayerManager.Instance.PlayerDamaged += HandlePlayerDamage;
		}

		if (MoeChess.Network.NetworkManager.Instance != null)
		{
			MoeChess.Network.NetworkManager.Instance.NetworkStatusChanged += OnNetworkStatusChanged;
			OnNetworkStatusChanged(
				MoeChess.Network.NetworkManager.Instance.ConnectionStatusText,
				MoeChess.Network.NetworkManager.Instance.IsConnectedToGame,
				MoeChess.Network.NetworkManager.Instance.IsHost
			);
		}

		SetProcess(false);
		_fpsUpdateTimer = new Timer
		{
			Name = "FpsUpdateTimer",
			WaitTime = 0.25,
			OneShot = false,
			Autostart = true
		};
		_fpsUpdateTimer.Timeout += RefreshFpsLabel;
		AddChild(_fpsUpdateTimer);

		RefreshFpsLabel();
		RefreshUI();
	}

	public override void _ExitTree()
	{
		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.PlayerScouted -= OnPlayerScouted;
			PlayerManager.Instance.PlayersUpdated -= RefreshUI;
			PlayerManager.Instance.RoundMatchesUpdated -= OnRoundMatchesUpdated;
			PlayerManager.Instance.CombatPhaseChanged -= OnCombatPhaseChanged;
			PlayerManager.Instance.MatchEnded -= OnMatchEnded;
			PlayerManager.Instance.PlayerDamaged -= HandlePlayerDamage;
		}
		if (MoeChess.Network.NetworkManager.Instance != null)
		{
			MoeChess.Network.NetworkManager.Instance.NetworkStatusChanged -= OnNetworkStatusChanged;
		}
		base._ExitTree();
	}

	private int _lastFpsColorTier = -1;

	private void RefreshFpsLabel()
	{
		if (_fpsLabel == null || !GodotObject.IsInstanceValid(_fpsLabel)) return;
		int fps = (int)Engine.GetFramesPerSecond();
		var net = MoeChess.Network.NetworkManager.Instance;
		if (net != null && net.IsConnectedToGame)
		{
			_fpsLabel.Text = net.IsHost ? $"FPS: {fps} | Host" : $"FPS: {fps} | {net.CurrentPingMs}ms";
		}
		else
		{
			_fpsLabel.Text = $"FPS: {fps}";
		}
		int tier = fps >= 55 ? 2 : (fps >= 30 ? 1 : 0);
		if (tier != _lastFpsColorTier)
		{
			_lastFpsColorTier = tier;
			if (tier == 2) _fpsLabel.AddThemeColorOverride("font_color", new Color(0.3f, 0.95f, 0.45f));
			else if (tier == 1) _fpsLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.25f));
			else _fpsLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(_fpsLabel, UiTokens.StatusDanger));
		}
	}

	public override void _Input(InputEvent @event)
	{
		if (LoadingScreen.IsLoading) return;
		if (@event is not InputEventKey key || !key.Pressed || key.Echo)
			return;

		// Do not intercept hotkeys if text input, modal menus, or debug chat is open
		if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit)
			return;
		if (DebugSpawnController.Instance != null && DebugSpawnController.Instance.IsChatOpen)
			return;
		if (GraphicsSettingsUI.Instance != null && GraphicsSettingsUI.Instance.IsOpen)
			return;
		if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen)
			return;

		if (PlayerManager.Instance == null)
			return;

		// 1 to 8: Scout player boards 1 to 8
		if (key.Keycode >= Key.Key1 && key.Keycode <= Key.Key8)
		{
			int targetId = (int)key.Keycode - (int)Key.Key1 + 1;
			PlayerManager.Instance.ScoutPlayer(targetId, immediate: true);
			GetViewport()?.SetInputAsHandled();
		}
		else if (key.Keycode >= Key.Kp1 && key.Keycode <= Key.Kp8)
		{
			int targetId = (int)key.Keycode - (int)Key.Kp1 + 1;
			PlayerManager.Instance.ScoutPlayer(targetId, immediate: true);
			GetViewport()?.SetInputAsHandled();
		}
		// Q: Scout forward (e.g. 1 -> 2)
		else if (key.Keycode == Key.Q)
		{
			PlayerManager.Instance.ScoutNext(immediate: true);
			GetViewport()?.SetInputAsHandled();
		}
		// W: Scout backwards (e.g. 2 -> 1)
		else if (key.Keycode == Key.W)
		{
			PlayerManager.Instance.ScoutPrevious(immediate: true);
			GetViewport()?.SetInputAsHandled();
		}
		// SPACE: Return to owned board
		else if (key.Keycode == Key.Space)
		{
			PlayerManager.Instance.ReturnHome(immediate: true);
			GetViewport()?.SetInputAsHandled();
		}
	}

	private void BuildUI()
	{
		_rootControl = new Control
		{
			Name = "ScoutingUIRoot",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_rootControl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		AddChild(_rootControl);

		BuildFpsCounter();
		BuildMultiplayerPanel();
		BuildLeaderboard();
		BuildTopBanner();
		BuildMinimap();
		BuildGameOverOverlay();
	}

	private void BuildFpsCounter()
	{
		var fpsPanel = new PanelContainer
		{
			Name = "FpsPanel",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		fpsPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		fpsPanel.OffsetLeft = 14;
		fpsPanel.OffsetTop = 10;

		var fpsBg = new StyleBoxFlat
		{
			BgColor = new Color(0.04f, 0.06f, 0.09f, 0.85f),
			BorderColor = new Color(0.2f, 0.85f, 0.4f, 0.6f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 8,
			ContentMarginRight = 8,
			ContentMarginTop = 3,
			ContentMarginBottom = 3
		};
		fpsPanel.AddThemeStyleboxOverride("panel", fpsBg);

		_fpsLabel = new Label
		{
			Name = "FpsLabel",
			Text = "FPS: --",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_fpsLabel.AddThemeFontSizeOverride("font_size", 13);
		_fpsLabel.AddThemeColorOverride("font_color", new Color(0.3f, 0.95f, 0.45f));
		fpsPanel.AddChild(_fpsLabel);

		_rootControl.AddChild(fpsPanel);

		var btnSettings = new Button
		{
			Name = "BtnSettings",
			Text = "⚙ Settings",
			CustomMinimumSize = new Vector2(85, 24),
			FocusMode = Control.FocusModeEnum.All
		};
		btnSettings.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		btnSettings.OffsetLeft = 110;
		btnSettings.OffsetTop = 10;
		btnSettings.Pressed += () =>
		{
			GraphicsSettingsUI.Instance?.Toggle();
		};
		_rootControl.AddChild(btnSettings);
	}

	private void BuildMultiplayerPanel()
	{
		_netPanel = new PanelContainer
		{
			Name = "MultiplayerPanel",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_netPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		_netPanel.OffsetLeft = 14;
		_netPanel.OffsetTop = 46;

		var netBg = new StyleBoxFlat
		{
			BgColor = new Color(0.04f, 0.06f, 0.09f, 0.90f),
			BorderColor = new Color(0.35f, 0.65f, 0.95f, 0.7f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			ContentMarginLeft = 8,
			ContentMarginRight = 8,
			ContentMarginTop = 4,
			ContentMarginBottom = 4
		};
		_netPanel.AddThemeStyleboxOverride("panel", netBg);

		var hBox = new HBoxContainer();
		hBox.AddThemeConstantOverride("separation", 6);
		_netPanel.AddChild(hBox);

		_netStatusLabel = new Label
		{
			Name = "NetStatusLabel",
			Text = "Solo (Local)",
			VerticalAlignment = VerticalAlignment.Center
		};
		_netStatusLabel.AddThemeFontSizeOverride("font_size", 12);
		_netStatusLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(_netStatusLabel, UiTokens.TextSecondary));
		hBox.AddChild(_netStatusLabel);

		_ipInput = new LineEdit
		{
			PlaceholderText = "127.0.0.1:7777",
			Text = "127.0.0.1:7777",
			CustomMinimumSize = new Vector2(110, 20),
			FocusMode = Control.FocusModeEnum.Click
		};
		_ipInput.AddThemeFontSizeOverride("font_size", 10);
		hBox.AddChild(_ipInput);

		_btnHost = new Button
		{
			Text = "[Host P1]",
			FocusMode = Control.FocusModeEnum.None
		};
		_btnHost.AddThemeFontSizeOverride("font_size", 11);
		_btnHost.Pressed += () =>
		{
			if (!CheckNetBtnDebounce()) return;
			int port = 7777;
			string target = _ipInput?.Text?.Trim();
			if (!string.IsNullOrEmpty(target) && target.Contains(':'))
			{
				var parts = target.Split(':');
				if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out int p)) port = p;
			}
			MoeChess.Network.NetworkManager.Instance?.StartHost(port);
		};
		hBox.AddChild(_btnHost);

		_btnJoin = new Button
		{
			Text = "[Join P2]",
			FocusMode = Control.FocusModeEnum.None
		};
		_btnJoin.AddThemeFontSizeOverride("font_size", 11);
		_btnJoin.Pressed += () =>
		{
			if (!CheckNetBtnDebounce()) return;
			string address = "127.0.0.1";
			int port = 7777;
			string target = _ipInput?.Text?.Trim();
			if (!string.IsNullOrEmpty(target))
			{
				var parts = target.Split(':');
				address = parts[0].Trim();
				if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out int p)) port = p;
			}
			MoeChess.Network.NetworkManager.Instance?.StartClient(address, port);
		};
		hBox.AddChild(_btnJoin);

		_btnReconnect = new Button
		{
			Text = "[Reconnect]",
			Visible = false,
			FocusMode = Control.FocusModeEnum.None
		};
		_btnReconnect.AddThemeFontSizeOverride("font_size", 11);
		_btnReconnect.Pressed += () =>
		{
			if (!CheckNetBtnDebounce()) return;
			MoeChess.Network.NetworkManager.Instance?.TryReconnect();
		};
		hBox.AddChild(_btnReconnect);

		_btnDisconnect = new Button
		{
			Text = "[Exit Net]",
			Visible = false,
			FocusMode = Control.FocusModeEnum.None
		};
		_btnDisconnect.AddThemeFontSizeOverride("font_size", 11);
		_btnDisconnect.Pressed += () =>
		{
			if (!CheckNetBtnDebounce()) return;
			MoeChess.Network.NetworkManager.Instance?.DisconnectNetwork();
		};
		hBox.AddChild(_btnDisconnect);

		_rootControl.AddChild(_netPanel);
	}

	private void OnNetworkStatusChanged(string statusText, bool isConnected, bool isHost)
	{
		if (_netStatusLabel != null)
		{
			_netStatusLabel.Text = statusText;
			_netStatusLabel.AddThemeColorOverride("font_color", isConnected ? UiTokens.GetColor(_netStatusLabel, UiTokens.StatusSuccess) : UiTokens.GetColor(_netStatusLabel, UiTokens.TextSecondary));
		}
		if (_ipInput != null) _ipInput.Visible = !isConnected;
		if (_btnHost != null) _btnHost.Visible = !isConnected;
		if (_btnJoin != null) _btnJoin.Visible = !isConnected;
		if (_btnReconnect != null) _btnReconnect.Visible = !isConnected && (MoeChess.Network.NetworkManager.Instance?.CanAttemptReconnect ?? false);
		if (_btnDisconnect != null) _btnDisconnect.Visible = isConnected;
		RefreshFpsLabel();
		RefreshUI();
	}

	private void BuildGameOverOverlay()
	{
		_gameOverOverlay = new PanelContainer
		{
			Name = "GameOverOverlay",
			Visible = false,
			CustomMinimumSize = new Vector2(380, 210)
		};
		_gameOverOverlay.SetAnchorsPreset(Control.LayoutPreset.Center);
		_gameOverOverlay.GrowHorizontal = Control.GrowDirection.Both;
		_gameOverOverlay.GrowVertical = Control.GrowDirection.Both;

		var panelBg = new StyleBoxFlat
		{
			BgColor = new Color(0.06f, 0.08f, 0.12f, 0.94f),
			BorderColor = new Color(0.95f, 0.78f, 0.2f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 10,
			CornerRadiusTopRight = 10,
			CornerRadiusBottomLeft = 10,
			CornerRadiusBottomRight = 10,
			ContentMarginLeft = 24,
			ContentMarginRight = 24,
			ContentMarginTop = 20,
			ContentMarginBottom = 20
		};
		_gameOverOverlay.AddThemeStyleboxOverride("panel", panelBg);

		var vBox = new VBoxContainer
		{
			Alignment = BoxContainer.AlignmentMode.Center
		};
		vBox.AddThemeConstantOverride("separation", 14);

		_gameOverTitleLabel = new Label
		{
			Name = "GameOverTitle",
			Text = "VICTORY!",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_gameOverTitleLabel.AddThemeFontSizeOverride("font_size", 32);
		_gameOverTitleLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(_gameOverTitleLabel, UiTokens.AccentGold));
		vBox.AddChild(_gameOverTitleLabel);

		_gameOverSubtitleLabel = new Label
		{
			Name = "GameOverSubtitle",
			Text = "You are the last champion standing!",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_gameOverSubtitleLabel.AddThemeFontSizeOverride("font_size", 14);
		_gameOverSubtitleLabel.AddThemeColorOverride("font_color", new Color(0.85f, 0.9f, 0.95f));
		vBox.AddChild(_gameOverSubtitleLabel);

		var btnReturn = new Button
		{
			Name = "BtnGameOverReturn",
			Text = "Return Home / Continue",
			CustomMinimumSize = new Vector2(180, 34),
			FocusMode = Control.FocusModeEnum.None
		};
		btnReturn.Pressed += () =>
		{
			_gameOverOverlay.Visible = false;
			PlayerManager.Instance?.ReturnHome(immediate: true);
		};
		vBox.AddChild(btnReturn);

		_btnPlayAgain = new Button
		{
			Name = "BtnGameOverPlayAgain",
			Text = "Start Rematch / Play Again",
			CustomMinimumSize = new Vector2(180, 34),
			FocusMode = Control.FocusModeEnum.None
		};
		_btnPlayAgain.Pressed += () =>
		{
			_gameOverOverlay.Visible = false;
			CombatSimulationController.Instance?.StartStageLoop();
		};
		vBox.AddChild(_btnPlayAgain);

		_waitingForHostLabel = new Label
		{
			Name = "LblGameOverWaitingHost",
			Text = "Waiting for host to start rematch...",
			HorizontalAlignment = HorizontalAlignment.Center,
			Visible = false
		};
		_waitingForHostLabel.AddThemeFontSizeOverride("font_size", 14);
		_waitingForHostLabel.AddThemeColorOverride("font_color", new Color(0.7f, 0.75f, 0.85f));
		vBox.AddChild(_waitingForHostLabel);

		_gameOverOverlay.AddChild(vBox);
		_rootControl.AddChild(_gameOverOverlay);
	}

	public void HideGameOverOverlay()
	{
		if (_gameOverOverlay != null)
			_gameOverOverlay.Visible = false;
	}

	private void HandlePlayerDamage(int playerId, int damageTaken, int remainingHp)
	{
		int localId = PlayerManager.Instance?.LocalPlayerId ?? 1;
		if (playerId == localId && remainingHp <= 0)
		{
			PlayerManager.Instance?.ScoutToFirstAlivePlayer();
		}
	}

	private void OnMatchEnded(int winnerPlayerId)
	{
		if (_gameOverOverlay == null) return;
		int localId = PlayerManager.Instance?.LocalPlayerId ?? 1;
		bool isWinner = winnerPlayerId == localId;

		_gameOverTitleLabel.Text = isWinner ? "VICTORY!" : (winnerPlayerId > 0 ? "DEFEAT" : "MATCH DRAW");
		_gameOverTitleLabel.AddThemeColorOverride("font_color", isWinner ? UiTokens.GetColor(_gameOverTitleLabel, UiTokens.AccentGold) : UiTokens.GetColor(_gameOverTitleLabel, UiTokens.StatusDanger));

		var winnerPlayer = PlayerManager.Instance?.GetPlayer(winnerPlayerId);
		string winnerName = winnerPlayer != null ? winnerPlayer.Name : (winnerPlayerId > 0 ? $"Player {winnerPlayerId}" : "No survivors");
		_gameOverSubtitleLabel.Text = isWinner ? "You are the last champion standing!" : $"Match Winner: {winnerName}";

		var network = MoeChess.Network.NetworkManager.Instance;
		bool isHost = network?.IsConnectedToGame != true || network.IsHost;
		if (_btnPlayAgain != null) _btnPlayAgain.Visible = isHost;
		if (_waitingForHostLabel != null) _waitingForHostLabel.Visible = !isHost;

		_gameOverOverlay.Visible = true;
	}

	private void BuildLeaderboard()
	{
		_leaderboardPanel = new PanelContainer
		{
			Name = "LeaderboardPanel",
			CustomMinimumSize = new Vector2(300, 0)
		};
		_leaderboardPanel.SetAnchorsPreset(Control.LayoutPreset.TopRight);
		_leaderboardPanel.OffsetRight = -20;
		_leaderboardPanel.OffsetTop = 75;
		_leaderboardPanel.OffsetLeft = -320;

		var styleBox = new StyleBoxFlat
		{
			BgColor = new Color(0.06f, 0.08f, 0.12f, 0.92f),
			BorderColor = new Color(0.82f, 0.68f, 0.32f, 0.80f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 10,
			ContentMarginRight = 10,
			ContentMarginTop = 10,
			ContentMarginBottom = 10
		};
		_leaderboardPanel.AddThemeStyleboxOverride("panel", styleBox);
		_rootControl.AddChild(_leaderboardPanel);

		var mainVBox = new VBoxContainer();
		mainVBox.AddThemeConstantOverride("separation", 6);
		_leaderboardPanel.AddChild(mainVBox);

		// Header
		var headerHBox = new HBoxContainer();
		var titleLabel = new Label
		{
			Text = "PLAYERS (8)",
			HorizontalAlignment = HorizontalAlignment.Left
		};
		titleLabel.AddThemeFontSizeOverride("font_size", 16);
		titleLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(titleLabel, UiTokens.AccentGold));
		headerHBox.AddChild(titleLabel);

		var hintLabel = new Label
		{
			Text = "[1/2 to Scout]",
			HorizontalAlignment = HorizontalAlignment.Right,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		hintLabel.AddThemeFontSizeOverride("font_size", 13);
		hintLabel.AddThemeColorOverride("font_color", new Color(0.6f, 0.65f, 0.75f));
		headerHBox.AddChild(hintLabel);
		mainVBox.AddChild(headerHBox);

		var sep = new HSeparator();
		sep.AddThemeConstantOverride("separation", 4);
		mainVBox.AddChild(sep);

		// 8-Player Rows Container
		_playerRowsVBox = new VBoxContainer();
		_playerRowsVBox.AddThemeConstantOverride("separation", 4);
		mainVBox.AddChild(_playerRowsVBox);

		// Matchups container (visible once enemies are decided or in combat)
		_matchupsSectionContainer = new VBoxContainer();
		_matchupsSectionContainer.AddThemeConstantOverride("separation", 5);
		_matchupsSectionContainer.Visible = false;
		mainVBox.AddChild(_matchupsSectionContainer);

		var sep2 = new HSeparator();
		sep2.AddThemeConstantOverride("separation", 6);
		_matchupsSectionContainer.AddChild(sep2);

		// Matchups Header
		var matchupsHeaderHBox = new HBoxContainer();
		_matchupsHeaderLabel = new Label
		{
			Text = "ROUND 1 MATCHUPS",
			HorizontalAlignment = HorizontalAlignment.Left
		};
		_matchupsHeaderLabel.AddThemeFontSizeOverride("font_size", 14);
		_matchupsHeaderLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.45f));
		matchupsHeaderHBox.AddChild(_matchupsHeaderLabel);

		_matchupsStatusLabel = new Label
		{
			Text = "[4 Visitors]",
			HorizontalAlignment = HorizontalAlignment.Right,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		_matchupsStatusLabel.AddThemeFontSizeOverride("font_size", 11);
		_matchupsStatusLabel.AddThemeColorOverride("font_color", new Color(0.55f, 0.75f, 0.95f));
		matchupsHeaderHBox.AddChild(_matchupsStatusLabel);
		_matchupsSectionContainer.AddChild(matchupsHeaderHBox);

		// Matchups Rows Container
		_matchupsVBox = new VBoxContainer();
		_matchupsVBox.AddThemeConstantOverride("separation", 4);
		_matchupsSectionContainer.AddChild(_matchupsVBox);
	}

	private void BuildTopBanner()
	{
		_topBannerPanel = new PanelContainer
		{
			Name = "TopBannerPanel",
			CustomMinimumSize = new Vector2(625, 55),
			Visible = false
		};
		_topBannerPanel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		_topBannerPanel.OffsetTop = 18;
		_topBannerPanel.GrowHorizontal = Control.GrowDirection.Both;

		var bannerStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.07f, 0.10f, 0.16f, 0.95f),
			BorderColor = new Color(0.95f, 0.75f, 0.25f, 0.95f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 18,
			ContentMarginRight = 18,
			ContentMarginTop = 8,
			ContentMarginBottom = 8
		};
		_topBannerPanel.AddThemeStyleboxOverride("panel", bannerStyle);
		_rootControl.AddChild(_topBannerPanel);

		var bannerHBox = new HBoxContainer();
		bannerHBox.AddThemeConstantOverride("separation", 12);
		bannerHBox.Alignment = BoxContainer.AlignmentMode.Center;
		_topBannerPanel.AddChild(bannerHBox);

		_topBtnPrev = CreateBannerButton("◄ [1/Q]", () => PlayerManager.Instance?.ScoutPrevious());
		bannerHBox.AddChild(_topBtnPrev);

		_topBannerLabel = new Label
		{
			Text = "👁 SCOUTING: Gwen (Level 6)",
			HorizontalAlignment = HorizontalAlignment.Center,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		_topBannerLabel.AddThemeFontSizeOverride("font_size", 16);
		_topBannerLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(_topBannerLabel, UiTokens.AccentGoldHover));
		bannerHBox.AddChild(_topBannerLabel);

		_topBtnReturnHome = CreateBannerButton("🏠 Return Home [Space]", () => PlayerManager.Instance?.ReturnHome(), isGold: true);
		bannerHBox.AddChild(_topBtnReturnHome);

		_topBtnNext = CreateBannerButton("[2/E] ►", () => PlayerManager.Instance?.ScoutNext());
		bannerHBox.AddChild(_topBtnNext);
	}

	private Button CreateBannerButton(string text, Action onClick, bool isGold = false)
	{
		var btn = new Button
		{
			Text = text,
			FocusMode = Control.FocusModeEnum.None
		};
		btn.AddThemeFontSizeOverride("font_size", 15);

		var style = new StyleBoxFlat
		{
			BgColor = isGold ? new Color(0.35f, 0.25f, 0.08f, 0.9f) : new Color(0.12f, 0.16f, 0.22f, 0.9f),
			BorderColor = isGold ? new Color(1.0f, 0.85f, 0.35f, 1.0f) : new Color(0.4f, 0.5f, 0.65f, 0.8f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 10,
			ContentMarginRight = 10,
			ContentMarginTop = 5,
			ContentMarginBottom = 5
		};
		btn.AddThemeStyleboxOverride("normal", style);

		var hover = (StyleBoxFlat)style.Duplicate();
		hover.BgColor = isGold ? new Color(0.48f, 0.35f, 0.12f, 0.95f) : new Color(0.2f, 0.26f, 0.35f, 0.95f);
		btn.AddThemeStyleboxOverride("hover", hover);

		btn.Pressed += onClick;
		return btn;
	}

	private void BuildMinimap()
	{
		_minimapPanel = new PanelContainer
		{
			Name = "MinimapPanel",
			CustomMinimumSize = new Vector2(218, 218)
		};
		_minimapPanel.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
		_minimapPanel.OffsetRight = -20;
		_minimapPanel.OffsetBottom = -20;
		_minimapPanel.OffsetLeft = -238;
		_minimapPanel.OffsetTop = -238;

		var styleBox = new StyleBoxFlat
		{
			BgColor = new Color(0.06f, 0.08f, 0.12f, 0.92f),
			BorderColor = new Color(0.82f, 0.68f, 0.32f, 0.80f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 8,
			ContentMarginRight = 8,
			ContentMarginTop = 6,
			ContentMarginBottom = 6
		};
		_minimapPanel.AddThemeStyleboxOverride("panel", styleBox);
		_rootControl.AddChild(_minimapPanel);

		var mainVBox = new VBoxContainer();
		mainVBox.AddThemeConstantOverride("separation", 4);
		_minimapPanel.AddChild(mainVBox);

		var headerHBox = new HBoxContainer();
		var titleLabel = new Label
		{
			Text = "MINIMAP",
			HorizontalAlignment = HorizontalAlignment.Left
		};
		titleLabel.AddThemeFontSizeOverride("font_size", 14);
		titleLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(titleLabel, UiTokens.AccentGold));
		headerHBox.AddChild(titleLabel);

		var hintLabel = new Label
		{
			Text = "[Snap POV]",
			HorizontalAlignment = HorizontalAlignment.Right,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		hintLabel.AddThemeFontSizeOverride("font_size", 11);
		hintLabel.AddThemeColorOverride("font_color", new Color(0.6f, 0.65f, 0.75f));
		headerHBox.AddChild(hintLabel);
		mainVBox.AddChild(headerHBox);

		var sep = new HSeparator();
		sep.AddThemeConstantOverride("separation", 3);
		mainVBox.AddChild(sep);

		_minimapGrid = new GridContainer
		{
			Columns = 3,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			SizeFlagsVertical = Control.SizeFlags.ExpandFill
		};
		_minimapGrid.AddThemeConstantOverride("h_separation", 4);
		_minimapGrid.AddThemeConstantOverride("v_separation", 4);
		mainVBox.AddChild(_minimapGrid);

		BuildMinimapGrid();
	}

	private void BuildMinimapGrid()
	{
		if (_minimapGrid == null) return;
		foreach (Node c in _minimapGrid.GetChildren())
		{
			_minimapGrid.RemoveChild(c);
			c.QueueFree();
		}
		_minimapButtons.Clear();

		var players = PlayerManager.Instance?.GetAllPlayers() ?? new List<PlayerData>();
		if (players.Count == 8)
		{
			// 3x3 layout with center empty
			int[] layout = new int[] { 1, 2, 3, 4, 0, 5, 6, 7, 8 };
			_minimapGrid.Columns = 3;
			for (int idx = 0; idx < layout.Length; idx++)
			{
				int playerId = layout[idx];
				if (playerId == 0)
				{
					var centerLabel = new Label
					{
						Text = "--",
						HorizontalAlignment = HorizontalAlignment.Center,
						VerticalAlignment = VerticalAlignment.Center,
						CustomMinimumSize = new Vector2(60, 50),
						SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
						SizeFlagsVertical = Control.SizeFlags.ExpandFill
					};
					centerLabel.AddThemeFontSizeOverride("font_size", 13);
					centerLabel.AddThemeColorOverride("font_color", new Color(0.4f, 0.45f, 0.55f));
					_minimapGrid.AddChild(centerLabel);
				}
				else
				{
					AddMinimapButton(playerId);
				}
			}
		}
		else
		{
			_minimapGrid.Columns = Mathf.Max(2, Mathf.CeilToInt(Mathf.Sqrt(players.Count)));
			foreach (var p in players)
			{
				AddMinimapButton(p.Id);
			}
		}
	}

	private void AddMinimapButton(int pId)
	{
		var btn = new Button
		{
			Name = $"MinimapBtn_{pId}",
			CustomMinimumSize = new Vector2(60, 50),
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			FocusMode = Control.FocusModeEnum.None
		};
		btn.AddThemeFontSizeOverride("font_size", 13);
		btn.Pressed += () => PlayerManager.Instance?.ScoutPlayer(pId, immediate: true);
		_minimapGrid.AddChild(btn);
		_minimapButtons[pId] = btn;
	}

		private readonly StyleBoxFlat _minimapScoutedStyle = new()
		{
			BgColor = new Color(0.36f, 0.28f, 0.10f, 0.95f),
			BorderColor = new Color(1.0f, 0.85f, 0.35f, 1.0f),
			BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
			ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2
		};
		private readonly StyleBoxFlat _minimapScoutedHoverStyle = new()
		{
			BgColor = new Color(0.46f, 0.38f, 0.20f, 0.95f),
			BorderColor = new Color(1.0f, 0.85f, 0.35f, 1.0f),
			BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
			ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2
		};
		private readonly StyleBoxFlat _minimapDeadStyle = new()
		{
			BgColor = new Color(0.10f, 0.08f, 0.08f, 0.7f),
			BorderColor = new Color(0.3f, 0.2f, 0.2f, 0.5f),
			BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
			ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2
		};
		private readonly StyleBoxFlat _minimapDeadHoverStyle = new()
		{
			BgColor = new Color(0.20f, 0.18f, 0.18f, 0.7f),
			BorderColor = new Color(0.3f, 0.2f, 0.2f, 0.5f),
			BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
			ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2
		};
		private readonly StyleBoxFlat _minimapHomeStyle = new()
		{
			BgColor = new Color(0.10f, 0.18f, 0.22f, 0.85f),
			BorderColor = new Color(0.35f, 0.70f, 0.85f, 0.8f),
			BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
			ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2
		};
		private readonly StyleBoxFlat _minimapHomeHoverStyle = new()
		{
			BgColor = new Color(0.20f, 0.28f, 0.32f, 0.85f),
			BorderColor = new Color(0.35f, 0.70f, 0.85f, 0.8f),
			BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
			ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2
		};
		private readonly StyleBoxFlat _minimapDefaultStyle = new()
		{
			BgColor = new Color(0.10f, 0.13f, 0.18f, 0.85f),
			BorderColor = new Color(0.25f, 0.32f, 0.42f, 0.5f),
			BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
			ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2
		};
		private readonly StyleBoxFlat _minimapDefaultHoverStyle = new()
		{
			BgColor = new Color(0.20f, 0.23f, 0.28f, 0.85f),
			BorderColor = new Color(0.25f, 0.32f, 0.42f, 0.5f),
			BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
			ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2
		};

		private void RefreshMinimap()
	{
		if (PlayerManager.Instance == null) return;
		if (_minimapButtons.Count != PlayerManager.Instance.PlayerCount)
		{
			BuildMinimapGrid();
		}

		int currentScouted = PlayerManager.Instance.CurrentScoutedPlayerId;

		foreach (var kvp in _minimapButtons)
		{
			int pId = kvp.Key;
			var btn = kvp.Value;
			var player = PlayerManager.Instance.GetPlayer(pId);
			if (player == null) continue;

			bool isScouted = (pId == currentScouted);
			bool isHome = (pId == (PlayerManager.Instance?.LocalPlayerId ?? 1));
			bool isDead = !player.IsAlive;

			string statusIcon = "";
			if (isDead)
			{
				statusIcon = "💀";
			}
			else if (PlayerManager.Instance.IsInCombatRound || PlayerManager.Instance.IsCombatActive)
			{
				bool isVisitor = PlayerManager.Instance.IsPlayerVisitorInMatch(pId);
				statusIcon = isVisitor ? "✈" : "⚔";
			}

			string pLabel = isHome ? $"P{pId}★" : $"P{pId}";
			string newText = $"{pLabel} {statusIcon}\n{player.Health}";
			if (btn.Text != newText) btn.Text = newText;

			StyleBoxFlat targetStyle;
			StyleBoxFlat targetHoverStyle;
			Color targetFontColor;

			if (isScouted)
			{
				targetStyle = _minimapScoutedStyle;
				targetHoverStyle = _minimapScoutedHoverStyle;
				targetFontColor = new Color(1.0f, 0.92f, 0.5f);
			}
			else if (isDead)
			{
				targetStyle = _minimapDeadStyle;
				targetHoverStyle = _minimapDeadHoverStyle;
				targetFontColor = new Color(0.5f, 0.5f, 0.5f);
			}
			else
			{
				targetStyle = isHome ? _minimapHomeStyle : _minimapDefaultStyle;
				targetHoverStyle = isHome ? _minimapHomeHoverStyle : _minimapDefaultHoverStyle;
				targetFontColor = player.ColorTheme;
			}

			if (btn.GetThemeStylebox("normal") != targetStyle)
			{
				btn.AddThemeStyleboxOverride("normal", targetStyle);
				btn.AddThemeStyleboxOverride("hover", targetHoverStyle);
			}
			if (btn.GetThemeColor("font_color") != targetFontColor)
				btn.AddThemeColorOverride("font_color", targetFontColor);
		}
	}

	private void OnPlayerScouted(int playerId, string playerName)
	{
		foreach (var row in _rowViews) row.RefreshScouting(playerId);
		foreach (var row in _matchupViews) row.RefreshScouting(playerId);
		RefreshMinimap();
		RefreshTopBanner();
	}
	private void OnRoundMatchesUpdated(int roundNumber) => RefreshUI();
	private void OnCombatPhaseChanged(string phaseName) => RefreshUI();

	public void RefreshUI()
	{
		if (PlayerManager.Instance == null) return;

		var ranked = PlayerManager.Instance.GetRankedPlayers();

		// 1. Sync player rows
		while (_rowViews.Count < ranked.Count)
		{
			var view = new PlayerRowView();
			_playerRowsVBox.AddChild(view);
			_rowViews.Add(view);
		}
		while (_rowViews.Count > ranked.Count)
		{
			var view = _rowViews[_rowViews.Count - 1];
			_rowViews.RemoveAt(_rowViews.Count - 1);
			_playerRowsVBox.RemoveChild(view);
			view.QueueFree();
		}

		for (int i = 0; i < ranked.Count; i++)
		{
			var p = ranked[i];
			_rowViews[i].Bind(i + 1, p);
		}

		// 2. Sync matchups section once enemies are decided or in combat
		bool showMatchups = PlayerManager.Instance.AreEnemiesDecided ||
		                    PlayerManager.Instance.IsInCombatRound ||
		                    PlayerManager.Instance.IsCombatActive ||
		                    PlayerManager.Instance.IsPostCombatPhase;
		if (_matchupsSectionContainer != null)
		{
			_matchupsSectionContainer.Visible = showMatchups;
		}

		if (showMatchups)
		{
			var matches = PlayerManager.Instance.CurrentMatches;
			if (_matchupsHeaderLabel != null)
			{
				_matchupsHeaderLabel.Text = $"ROUND {PlayerManager.Instance.CurrentRound} MATCHUPS";
			}
			if (_matchupsStatusLabel != null)
			{
				if (PlayerManager.Instance.IsPostCombatPhase)
					_matchupsStatusLabel.Text = "[Returning 5s]";
				else if (PlayerManager.Instance.IsCombatActive)
					_matchupsStatusLabel.Text = "[Fighting]";
				else if (PlayerManager.Instance.IsInCombatRound)
					_matchupsStatusLabel.Text = "[Countdown]";
				else
					_matchupsStatusLabel.Text = "[Decided]";
			}

			while (_matchupViews.Count < matches.Count)
			{
				var mView = new MatchupRowView();
				_matchupsVBox.AddChild(mView);
				_matchupViews.Add(mView);
			}
			while (_matchupViews.Count > matches.Count)
			{
				var mView = _matchupViews[_matchupViews.Count - 1];
				_matchupViews.RemoveAt(_matchupViews.Count - 1);
				_matchupsVBox.RemoveChild(mView);
				mView.QueueFree();
			}

			for (int i = 0; i < matches.Count; i++)
			{
				_matchupViews[i].Bind(matches[i]);
			}
		}

		// 3. Minimap
		RefreshMinimap();

		RefreshTopBanner();
	}

	private void RefreshTopBanner()
	{
		bool localDead = PlayerManager.Instance.IsSpectatingOnly(PlayerManager.Instance.LocalPlayerId);
		if (PlayerManager.Instance.IsScoutingOtherPlayer || localDead)
		{
			_topBannerPanel.Visible = true;
			if (_topBtnReturnHome != null) _topBtnReturnHome.Visible = !localDead;
			var scoutedPlayer = PlayerManager.Instance.CurrentScoutedPlayer;
			if (scoutedPlayer != null)
			{
				string modePrefix = localDead ? "👻 SPECTATING: " : "👁 SCOUTING: ";
				if (PlayerManager.Instance.IsInCombatRound)
				{
					int oppId = PlayerManager.Instance.GetOpponentIdForPlayer(scoutedPlayer.Id);
					var opp = PlayerManager.Instance.GetPlayer(oppId);
					string vsText = opp != null ? $" vs {opp.Name}" : "";
					_topBannerLabel.Text = $"{modePrefix}{scoutedPlayer.Name} (Lv {scoutedPlayer.Level}){vsText}";
				}
				else
				{
					_topBannerLabel.Text = $"{modePrefix}{scoutedPlayer.Name} (Lv {scoutedPlayer.Level}) - {scoutedPlayer.Health} HP";
				}
			}
		}
		else
		{
			_topBannerPanel.Visible = false;
		}
	}

	// Nested Player Row View
	private partial class PlayerRowView : PanelContainer
	{
		private Label _rankLabel;
		private Label _nameLabel;
		private Label _levelLabel;
		private ProgressBar _hpBar;
		private Label _hpTextLabel;
		private Label _streakLabel;
		private PanelContainer _avatarBadge;
		private Label _avatarLetter;

		private PlayerData _playerData;
		private StyleBoxFlat _panelStyle;

		public PlayerRowView()
		{
			MouseFilter = MouseFilterEnum.Stop;
			MouseDefaultCursorShape = CursorShape.PointingHand;
			CustomMinimumSize = new Vector2(0, 45);

			_panelStyle = new StyleBoxFlat
			{
				BgColor = new Color(0.10f, 0.13f, 0.18f, 0.85f),
				BorderColor = new Color(0.25f, 0.32f, 0.42f, 0.5f),
				BorderWidthLeft = 1,
				BorderWidthTop = 1,
				BorderWidthRight = 1,
				BorderWidthBottom = 1,
				CornerRadiusTopLeft = 0,
				CornerRadiusTopRight = 0,
				CornerRadiusBottomLeft = 0,
				CornerRadiusBottomRight = 0,
				ContentMarginLeft = 8,
				ContentMarginRight = 8,
				ContentMarginTop = 4,
				ContentMarginBottom = 4
			};
			AddThemeStyleboxOverride("panel", _panelStyle);

			var hBox = new HBoxContainer();
			hBox.AddThemeConstantOverride("separation", 8);
			AddChild(hBox);

			_rankLabel = new Label
			{
				CustomMinimumSize = new Vector2(20, 0),
				HorizontalAlignment = HorizontalAlignment.Center
			};
			_rankLabel.AddThemeFontSizeOverride("font_size", 14);
			hBox.AddChild(_rankLabel);

			_avatarBadge = new PanelContainer
			{
				CustomMinimumSize = new Vector2(25, 25)
			};
			var avatarStyle = new StyleBoxFlat
			{
				BgColor = Colors.DodgerBlue,
				CornerRadiusTopLeft = 0,
				CornerRadiusTopRight = 0,
				CornerRadiusBottomLeft = 0,
				CornerRadiusBottomRight = 0
			};
			_avatarBadge.AddThemeStyleboxOverride("panel", avatarStyle);

			_avatarLetter = new Label
			{
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
			_avatarLetter.AddThemeFontSizeOverride("font_size", 13);
			_avatarLetter.AddThemeColorOverride("font_color", Colors.White);
			_avatarBadge.AddChild(_avatarLetter);
			hBox.AddChild(_avatarBadge);

			var midVBox = new VBoxContainer
			{
				SizeFlagsHorizontal = SizeFlags.ExpandFill
			};
			midVBox.AddThemeConstantOverride("separation", 2);
			hBox.AddChild(midVBox);

			var topHBox = new HBoxContainer();
			_nameLabel = new Label();
			_nameLabel.AddThemeFontSizeOverride("font_size", 14);
			_nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			topHBox.AddChild(_nameLabel);

			_levelLabel = new Label();
			_levelLabel.AddThemeFontSizeOverride("font_size", 11);
			_levelLabel.AddThemeColorOverride("font_color", new Color(0.7f, 0.75f, 0.85f));
			topHBox.AddChild(_levelLabel);
			midVBox.AddChild(topHBox);

			var hpContainer = new Control
			{
				CustomMinimumSize = new Vector2(0, 11),
				SizeFlagsHorizontal = SizeFlags.ExpandFill
			};

			_hpBar = new ProgressBar
			{
				MinValue = 0,
				MaxValue = 100,
				ShowPercentage = false
			};
			_hpBar.SetAnchorsPreset(LayoutPreset.FullRect);

			var hpBg = new StyleBoxFlat
			{
				BgColor = new Color(0.08f, 0.10f, 0.12f, 0.9f),
				CornerRadiusTopLeft = 0,
				CornerRadiusTopRight = 0,
				CornerRadiusBottomLeft = 0,
				CornerRadiusBottomRight = 0
			};
			_hpBar.AddThemeStyleboxOverride("background", hpBg);

			var hpFill = new StyleBoxFlat
			{
				BgColor = new Color(0.2f, 0.75f, 0.35f, 1.0f),
				CornerRadiusTopLeft = 0,
				CornerRadiusTopRight = 0,
				CornerRadiusBottomLeft = 0,
				CornerRadiusBottomRight = 0
			};
			_hpBar.AddThemeStyleboxOverride("fill", hpFill);
			hpContainer.AddChild(_hpBar);

			_hpTextLabel = new Label
			{
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
			_hpTextLabel.SetAnchorsPreset(LayoutPreset.FullRect);
			_hpTextLabel.AddThemeFontSizeOverride("font_size", 10);
			_hpTextLabel.AddThemeColorOverride("font_color", Colors.White);
			hpContainer.AddChild(_hpTextLabel);

			midVBox.AddChild(hpContainer);

			_streakLabel = new Label
			{
				CustomMinimumSize = new Vector2(35, 0),
				HorizontalAlignment = HorizontalAlignment.Right
			};
			_streakLabel.AddThemeFontSizeOverride("font_size", 13);
			hBox.AddChild(_streakLabel);

			GuiInput += OnGuiInput;
		}

		public void Bind(int rank, PlayerData p)
		{
			_playerData = p;

			_rankLabel.Text = $"#{rank}";
			if (rank == 1) _rankLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(_rankLabel, UiTokens.AccentGold));
			else if (rank == 2) _rankLabel.AddThemeColorOverride("font_color", new Color(0.85f, 0.85f, 0.9f));
			else if (rank == 3) _rankLabel.AddThemeColorOverride("font_color", new Color(0.8f, 0.6f, 0.4f));
			else _rankLabel.AddThemeColorOverride("font_color", new Color(0.55f, 0.6f, 0.7f));

			if (_avatarBadge.GetThemeStylebox("panel") is StyleBoxFlat avatarStyle)
			{
				avatarStyle.BgColor = p.ColorTheme;
			}
			_avatarLetter.Text = string.IsNullOrEmpty(p.Name) ? "?" : p.Name.Substring(0, 1).ToUpper();

			bool isLocal = (p.Id == (PlayerManager.Instance?.LocalPlayerId ?? 1));
			string nameFormatted = isLocal ? $"{p.Name} (You)" : p.Name;
			_nameLabel.Text = nameFormatted;
			_nameLabel.AddThemeColorOverride("font_color", isLocal ? new Color(0.4f, 0.9f, 1.0f) : Colors.White);
			_levelLabel.Text = $"Lv {p.Level}";

			_hpBar.Value = p.Health;
			_hpTextLabel.Text = p.IsAlive ? $"{p.Health}" : "OUT";

			if (_hpBar.GetThemeStylebox("fill") is StyleBoxFlat fillStyle)
			{
				if (p.Health > 50) fillStyle.BgColor = new Color(0.2f, 0.78f, 0.4f);
				else if (p.Health > 25) fillStyle.BgColor = new Color(0.95f, 0.75f, 0.2f);
				else fillStyle.BgColor = new Color(0.9f, 0.25f, 0.25f);
			}

			_streakLabel.Text = p.GetStreakFormatted();
			if (p.Streak > 0) _streakLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.65f, 0.2f));
			else if (p.Streak < 0) _streakLabel.AddThemeColorOverride("font_color", new Color(0.4f, 0.7f, 1.0f));
			else _streakLabel.AddThemeColorOverride("font_color", new Color(0.5f, 0.55f, 0.65f));

			Modulate = p.IsAlive ? Colors.White : new Color(0.6f, 0.6f, 0.6f, 0.5f);
			RefreshScouting(PlayerManager.Instance?.CurrentScoutedPlayerId ?? 0);
		}

		public void RefreshScouting(int scoutedPlayerId)
		{
			bool isScouted = _playerData?.Id == scoutedPlayerId;
			if (_panelStyle.BorderWidthLeft == (isScouted ? 2 : 1)) return;
			if (isScouted)
			{
				_panelStyle.BorderColor = new Color(1.0f, 0.85f, 0.3f, 1.0f);
				_panelStyle.BorderWidthLeft = 2;
				_panelStyle.BorderWidthTop = 2;
				_panelStyle.BorderWidthRight = 2;
				_panelStyle.BorderWidthBottom = 2;
				_panelStyle.BgColor = new Color(0.18f, 0.18f, 0.12f, 0.95f);
			}
			else
			{
				_panelStyle.BorderColor = new Color(0.26f, 0.31f, 0.40f, 0.88f);
				_panelStyle.BorderWidthLeft = 1;
				_panelStyle.BorderWidthTop = 1;
				_panelStyle.BorderWidthRight = 1;
				_panelStyle.BorderWidthBottom = 1;
				_panelStyle.BgColor = new Color(0.055f, 0.070f, 0.105f, 0.98f);
			}

		}

		private void OnGuiInput(InputEvent @event)
		{
			if (@event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
			{
				if (_playerData != null && PlayerManager.Instance != null)
				{
					PlayerManager.Instance.ScoutPlayer(_playerData.Id);
					GetViewport()?.SetInputAsHandled();
				}
			}
		}
	}

	// Nested Matchup Row View
	private partial class MatchupRowView : PanelContainer
	{
		private Label _hostLabel;
		private Label _vsLabel;
		private Label _visitorLabel;
		private StyleBoxFlat _boxStyle;
		private CombatMatch _match;

		public MatchupRowView()
		{
			MouseFilter = MouseFilterEnum.Stop;
			MouseDefaultCursorShape = CursorShape.PointingHand;
			CustomMinimumSize = new Vector2(0, 28);

			_boxStyle = new StyleBoxFlat
			{
				BgColor = new Color(0.08f, 0.10f, 0.14f, 0.85f),
				BorderColor = new Color(0.25f, 0.3f, 0.4f, 0.4f),
				BorderWidthLeft = 1,
				BorderWidthTop = 1,
				BorderWidthRight = 1,
				BorderWidthBottom = 1,
				CornerRadiusTopLeft = 0,
				CornerRadiusTopRight = 0,
				CornerRadiusBottomLeft = 0,
				CornerRadiusBottomRight = 0,
				ContentMarginLeft = 5,
				ContentMarginRight = 5,
				ContentMarginTop = 3,
				ContentMarginBottom = 3
			};
			AddThemeStyleboxOverride("panel", _boxStyle);

			var hBox = new HBoxContainer();
			hBox.AddThemeConstantOverride("separation", 5);
			AddChild(hBox);

			_hostLabel = new Label
			{
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
				HorizontalAlignment = HorizontalAlignment.Left
			};
			_hostLabel.AddThemeFontSizeOverride("font_size", 11);
			hBox.AddChild(_hostLabel);

			_vsLabel = new Label
			{
				Text = "vs",
				HorizontalAlignment = HorizontalAlignment.Center
			};
			_vsLabel.AddThemeFontSizeOverride("font_size", 10);
			_vsLabel.AddThemeColorOverride("font_color", new Color(0.6f, 0.65f, 0.7f));
			hBox.AddChild(_vsLabel);

			_visitorLabel = new Label
			{
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
				HorizontalAlignment = HorizontalAlignment.Right
			};
			_visitorLabel.AddThemeFontSizeOverride("font_size", 11);
			hBox.AddChild(_visitorLabel);

			GuiInput += OnGuiInput;
		}

		public void Bind(CombatMatch match)
		{
			_match = match;
			var host = PlayerManager.Instance.GetPlayer(match.HostPlayerId);
			var visitor = PlayerManager.Instance.GetPlayer(match.VisitorPlayerId);

			string hostName = host?.Name ?? $"P{match.HostPlayerId}";
			string visitorName = visitor?.Name ?? (match.VisitorPlayerId <= 0 ? "Neutral Enemies" : $"P{match.VisitorPlayerId}");

			_hostLabel.Text = $"{hostName}";
			_hostLabel.AddThemeColorOverride("font_color", host?.ColorTheme ?? Colors.White);

			_visitorLabel.Text = $"{visitorName} ✈";
			_visitorLabel.AddThemeColorOverride("font_color", visitor?.ColorTheme ?? Colors.LightSalmon);

			RefreshScouting(PlayerManager.Instance.CurrentScoutedPlayerId);
		}

		public void RefreshScouting(int scoutedPlayerId)
		{
			bool involvesScouted = _match?.HasPlayer(scoutedPlayerId) == true;
			if (_boxStyle.BorderWidthLeft == (involvesScouted ? 2 : 1)) return;
			if (involvesScouted)
			{
				_boxStyle.BorderColor = new Color(1.0f, 0.85f, 0.35f, 0.9f);
				_boxStyle.BorderWidthLeft = 2;
				_boxStyle.BorderWidthTop = 2;
				_boxStyle.BorderWidthRight = 2;
				_boxStyle.BorderWidthBottom = 2;
				_boxStyle.BgColor = new Color(0.18f, 0.16f, 0.10f, 0.95f);
			}
			else
			{
				_boxStyle.BorderColor = new Color(0.25f, 0.3f, 0.4f, 0.4f);
				_boxStyle.BorderWidthLeft = 1;
				_boxStyle.BorderWidthTop = 1;
				_boxStyle.BorderWidthRight = 1;
				_boxStyle.BorderWidthBottom = 1;
				_boxStyle.BgColor = new Color(0.08f, 0.10f, 0.14f, 0.85f);
			}
		}

		private void OnGuiInput(InputEvent @event)
		{
			if (@event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
			{
				if (_match != null && PlayerManager.Instance != null)
				{
					// Scout the host of this match
					PlayerManager.Instance.ScoutPlayer(_match.HostPlayerId);
					GetViewport()?.SetInputAsHandled();
				}
			}
		}
	}
}
