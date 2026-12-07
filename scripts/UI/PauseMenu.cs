using System;
using Godot;

namespace MoeChess.UI
{
	// Pause menu opened via ESC or Start (Resume, Settings, Overlay, Exit).
	public partial class PauseMenu : CanvasLayer
	{
		public static PauseMenu Instance { get; private set; }

		private Control _rootControl;
		private PanelContainer _panel;
		private Button _btnResume;
		private Button _btnSettings;
		private Button _btnOverlay;
		private Button _btnQuit;

		public bool IsOpen => Visible;

		public override void _EnterTree()
		{
			base._EnterTree();
			Instance = this;
			Layer = 30; // Above HUD (25), below GraphicsSettingsUI (32)
		}

		public override void _Ready()
		{
			base._Ready();
			ProcessMode = ProcessModeEnum.Always;
			BuildUI();
			Visible = false;
		}

		public void Open()
		{
			Visible = true;
			bool isMultiplayer = MoeChess.Network.NetworkManager.Instance != null && MoeChess.Network.NetworkManager.Instance.IsConnectedToGame;
			if (!isMultiplayer && (PlayerManager.Instance == null || PlayerManager.Instance.PlayerCount <= 1))
			{
				GetTree().Paused = true;
			}
			_btnResume?.GrabFocus();
		}

		public void Close()
		{
			Visible = false;
			if (GetTree().Paused)
			{
				GetTree().Paused = false;
			}
		}

		public void Toggle()
		{
			if (Visible) Close();
			else Open();
		}

		public override void _Input(InputEvent @event)
		{
			if (LoadingScreen.IsLoading) return;

			if (@event is InputEventKey key && key.Pressed && !key.Echo)
			{
				if (key.Keycode == Key.Escape)
				{
					// If settings UI or debug chat is open, let them handle ESC
					if (GraphicsSettingsUI.Instance != null && GraphicsSettingsUI.Instance.IsOpen)
					{
						return;
					}
					if (DebugSpawnController.Instance != null && DebugSpawnController.Instance.IsChatOpen)
					{
						return;
					}

					Toggle();
					GetViewport()?.SetInputAsHandled();
				}
			}
			else if (@event is InputEventJoypadButton joy && joy.Pressed)
			{
				if (joy.ButtonIndex == JoyButton.Start)
				{
					if (GraphicsSettingsUI.Instance != null && GraphicsSettingsUI.Instance.IsOpen)
					{
						GraphicsSettingsUI.Instance.Close();
						return;
					}
					Toggle();
					GetViewport()?.SetInputAsHandled();
				}
				else if (joy.ButtonIndex == JoyButton.B && Visible)
				{
					Close();
					GetViewport()?.SetInputAsHandled();
				}
			}
		}

		private void BuildUI()
		{
			_rootControl = new Control
			{
				Name = "PauseMenuRoot",
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			_rootControl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			AddChild(_rootControl);

			// Semi-transparent dim background
			var dim = new ColorRect
			{
				Color = new Color(0, 0, 0, 0.55f),
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			_rootControl.AddChild(dim);

			// Center Dialog
			_panel = new PanelContainer
			{
				Name = "PausePanel",
				CustomMinimumSize = new Vector2(320, 360)
			};
			_panel.SetAnchorsPreset(Control.LayoutPreset.Center);
			_panel.OffsetLeft = -160;
			_panel.OffsetTop = -180;
			_panel.OffsetRight = 160;
			_panel.OffsetBottom = 180;

			_panel.AddThemeStyleboxOverride("panel", _panel.GetThemeStylebox(UiTokens.PausePanel, UiTokens.ThemeType));
			_rootControl.AddChild(_panel);

			var vBox = new VBoxContainer();
			vBox.AddThemeConstantOverride("separation", 14);
			vBox.Alignment = BoxContainer.AlignmentMode.Center;
			_panel.AddChild(vBox);

			var titleLabel = new Label
			{
				Text = "GAME PAUSED",
				HorizontalAlignment = HorizontalAlignment.Center
			};
			titleLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(titleLabel, UiTokens.AccentGold));
			titleLabel.AddThemeFontSizeOverride("font_size", 18);
			vBox.AddChild(titleLabel);

			// Menu Buttons
			_btnResume = CreateMenuButton("Resume Game");
			_btnResume.Pressed += Close;
			vBox.AddChild(_btnResume);

			_btnSettings = CreateMenuButton("Graphics Settings");
			_btnSettings.Pressed += () =>
			{
				Close();
				GraphicsSettingsUI.Instance?.Open();
			};
			vBox.AddChild(_btnSettings);

			_btnOverlay = CreateMenuButton("Toggle Performance HUD (F3)");
			_btnOverlay.Pressed += () =>
			{
				PerformanceOverlay.Instance?.Toggle();
			};
			vBox.AddChild(_btnOverlay);

			_btnQuit = CreateMenuButton("Exit Game");
			_btnQuit.Pressed += () =>
			{
				GetTree()?.Quit();
			};
			vBox.AddChild(_btnQuit);
		}

		private Button CreateMenuButton(string text)
		{
			var btn = new Button
			{
				Text = text,
				CustomMinimumSize = new Vector2(250, 36),
				FocusMode = Control.FocusModeEnum.All
			};
			return btn;
		}
	}
}
