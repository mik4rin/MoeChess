using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Players;
using MoeChess.Settings;

namespace MoeChess.UI
{
	// In-game Graphics & Display Settings menu with tabs.
	public partial class GraphicsSettingsUI : CanvasLayer
	{
		public static GraphicsSettingsUI Instance { get; private set; }

		// UI Container nodes
		private Control _rootControl;
		private PanelContainer _mainPanel;
		private TabContainer _tabContainer;

		// Bottom action buttons
		private Button _btnResetDefault;
		private Button _btnClose;

		// UI Controls: Tab 1 - Display & FPS
		private OptionButton _optOverallPreset;
		private OptionButton _shadowQuality;
		private OptionButton _antiAliasing;
		private OptionButton _anisotropy;
		private static readonly int[] AnisotropyLevels = { 0, 2, 4, 8, 16 };
		private OptionButton _optVsync;
		private OptionButton _optFpsCap;
		private CheckBox _chkUnlockFps;
		private OptionButton _optWindowMode;
		private OptionButton _optResolution;
		private HSlider _sliderRenderScale;
		private Label _lblRenderScaleValue;
		private OptionButton _optScalingMode;

		// UI Controls: Tab 3 - Effects & Units
		private CheckBox _chkGlow;
		private CheckBox _chkSsao;
		private CheckBox _chkSsr;
		private CheckBox _chkFog;
		private CheckBox _chkCombatText;
		private CheckBox _chkOverlay;
		private CheckBox _chkPathLines;

		// UI Controls: Tab 4 - Arena Board
		private OptionButton _optBoardTargetPlayer;
		private OptionButton _optBoardTheme;
		private Button _btnPrevBoard;
		private Button _btnNextBoard;
		private GridContainer _boardQuickGrid;
		private Label _lblBoardDescription;
		private Label _lblBoardHint;
		private readonly List<BoardDefinition> _boardOptions = new();
		private readonly List<int> _boardTargetPlayerIds = new();
		private readonly Dictionary<string, Button> _boardQuickButtons = new(StringComparer.OrdinalIgnoreCase);

		// Hardware Info
		private Label _rendererInfoLabel;

		private bool _isUpdatingUi = false;

		private static readonly Vector2I[] AvailableResolutions = new[]
		{
			new Vector2I(1280, 720),
			new Vector2I(1600, 900),
			new Vector2I(1920, 1080),
			new Vector2I(2560, 1440),
			new Vector2I(3840, 2160)
		};

		public bool IsOpen => Visible;

		public override void _EnterTree()
		{
			base._EnterTree();
			Instance = this;
			Layer = 32; // Above PauseMenu (30) & held-unit overlay (25), below LoadingScreen (100)
		}

		public override void _Ready()
		{
			base._Ready();
			ProcessMode = ProcessModeEnum.Always;
			BuildUI();
			Visible = false;
			SetProcess(false);
			SetProcessInput(false);

			if (SettingsManager.Instance != null)
			{
				SettingsManager.Instance.SettingsChanged += SyncUiFromSettings;
			}
			SyncUiFromSettings();
		}

		public void Open()
		{
			Visible = true;
			SetProcessInput(true);
			SyncUiFromSettings();
			_optVsync?.GrabFocus();
		}

		public void Close()
		{
			Visible = false;
			SetProcess(false);
			SetProcessInput(false);
		}

		public void Toggle()
		{
			if (Visible) Close();
			else Open();
		}

		public override void _Input(InputEvent @event)
		{
			if (!Visible) return;

			if (@event is InputEventKey key && key.Pressed && !key.Echo)
			{
				if (key.Keycode == Key.Escape)
				{
					Close();
					GetViewport()?.SetInputAsHandled();
				}
			}
			else if (@event is InputEventJoypadButton joy && joy.Pressed)
			{
				// Gamepad B / Circle to close
				if (joy.ButtonIndex == JoyButton.B)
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
				Name = "SettingsRoot",
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			_rootControl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			AddChild(_rootControl);

			// Dark background backdrop
			var backdrop = new ColorRect
			{
				Name = "Backdrop",
				Color = new Color(0, 0, 0, 0.72f),
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			_rootControl.AddChild(backdrop);

			// Main Panel (Spacious 820x600 dialog)
			_mainPanel = new PanelContainer
			{
				Name = "MainPanel",
				CustomMinimumSize = new Vector2(820, 600)
			};
			_mainPanel.SetAnchorsPreset(Control.LayoutPreset.Center);
			_mainPanel.OffsetLeft = -410;
			_mainPanel.OffsetTop = -300;
			_mainPanel.OffsetRight = 410;
			_mainPanel.OffsetBottom = 300;

			var panelBg = new StyleBoxFlat
			{
				BgColor = UiTokens.GetColor(_mainPanel, UiTokens.DialogSurface),
				BorderColor = new Color(0.82f, 0.68f, 0.28f, 0.92f), // Gold border
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 2,
				CornerRadiusTopLeft = 0,
				CornerRadiusTopRight = 0,
				CornerRadiusBottomLeft = 0,
				CornerRadiusBottomRight = 0,
				ContentMarginLeft = 20,
				ContentMarginTop = 16,
				ContentMarginRight = 20,
				ContentMarginBottom = 16
			};
			_mainPanel.AddThemeStyleboxOverride("panel", panelBg);
			_rootControl.AddChild(_mainPanel);

			var mainVBox = new VBoxContainer();
			mainVBox.AddThemeConstantOverride("separation", UiTokens.GetSize(mainVBox, UiTokens.SpaceMd));
			_mainPanel.AddChild(mainVBox);

			// Header Bar with Title, Renderer pill, and Close X
			var headerHBox = new HBoxContainer();
			headerHBox.AddThemeConstantOverride("separation", 10);
			mainVBox.AddChild(headerHBox);

			var headerTitleVBox = new VBoxContainer();
			headerTitleVBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			headerTitleVBox.AddThemeConstantOverride("separation", 2);
			headerHBox.AddChild(headerTitleVBox);

			var headerLabel = new Label
			{
				Text = "⚙  GAME & GRAPHICS SETTINGS"
			};
			headerLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.88f, 0.38f));
			headerLabel.AddThemeFontSizeOverride("font_size", 18);
			headerTitleVBox.AddChild(headerLabel);

			// Renderer Pill Note
			_rendererInfoLabel = new Label
			{
				Text = $"[ Active: {SettingsManager.GetActiveRendererName()} ]"
			};
			_rendererInfoLabel.AddThemeColorOverride("font_color", new Color(0.55f, 0.82f, 0.98f));
			_rendererInfoLabel.AddThemeFontSizeOverride("font_size", 11);
			headerTitleVBox.AddChild(_rendererInfoLabel);

			var headerCloseBtn = new Button
			{
				Text = "✕",
				CustomMinimumSize = new Vector2(32, 32),
				FocusMode = Control.FocusModeEnum.All
			};
			headerCloseBtn.Pressed += Close;
			headerHBox.AddChild(headerCloseBtn);

			// Tab Container with custom godot-ui-theming styling
			_tabContainer = new TabContainer
			{
				SizeFlagsVertical = Control.SizeFlags.ExpandFill,
				FocusMode = Control.FocusModeEnum.All
			};

			var tabSelected = new StyleBoxFlat
			{
				BgColor = new Color(0.12f, 0.16f, 0.24f, 0.98f),
				BorderColor = new Color(0.95f, 0.82f, 0.35f, 0.95f), // Glowing gold active tab line
				BorderWidthTop = 3,
				CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0,
				ContentMarginLeft = 16, ContentMarginRight = 16, ContentMarginTop = 8, ContentMarginBottom = 8
			};
			var tabUnselected = new StyleBoxFlat
			{
				BgColor = new Color(0.06f, 0.08f, 0.12f, 0.85f),
				BorderColor = new Color(0.24f, 0.30f, 0.40f, 0.40f),
				BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1,
				CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0,
				ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 8, ContentMarginBottom = 8
			};
			var tabHover = new StyleBoxFlat
			{
				BgColor = new Color(0.16f, 0.22f, 0.32f, 0.95f),
				BorderColor = new Color(0.85f, 0.72f, 0.30f, 0.70f),
				BorderWidthTop = 2,
				CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0,
				ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 8, ContentMarginBottom = 8
			};
			var tabContainerPanel = new StyleBoxFlat
			{
				BgColor = new Color(0.05f, 0.07f, 0.10f, 0.92f),
				BorderColor = new Color(0.72f, 0.58f, 0.22f, 0.45f),
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
				CornerRadiusBottomLeft = 0, CornerRadiusBottomRight = 0,
				ContentMarginLeft = 12, ContentMarginTop = 12, ContentMarginRight = 12, ContentMarginBottom = 12
			};

			_tabContainer.AddThemeStyleboxOverride("tab_selected", tabSelected);
			_tabContainer.AddThemeStyleboxOverride("tab_unselected", tabUnselected);
			_tabContainer.AddThemeStyleboxOverride("tab_hovered", tabHover);
			_tabContainer.AddThemeStyleboxOverride("panel", tabContainerPanel);
			_tabContainer.AddThemeColorOverride("font_selected_color", UiTokens.GetColor(_tabContainer, UiTokens.AccentGold));
			_tabContainer.AddThemeColorOverride("font_unselected_color", UiTokens.GetColor(_tabContainer, UiTokens.TextSecondary));
			_tabContainer.AddThemeColorOverride("font_hovered_color", UiTokens.GetColor(_tabContainer, UiTokens.TextPrimary));

			mainVBox.AddChild(_tabContainer);

			// 1. Tab: Display & FPS
			_tabContainer.AddChild(BuildTabDisplayAndFps());

			// 2. Tab: Quality & Shadows
			_tabContainer.AddChild(BuildTabQualityAndShadows());

			// 3. Tab: Effects & Units
			_tabContainer.AddChild(BuildTabEffectsAndUnits());

			// 4. Tab: Arena Board
			_tabContainer.AddChild(BuildTabArenaBoard());

			// Bottom Buttons Bar
			var btnHBox = new HBoxContainer();
			btnHBox.AddThemeConstantOverride("separation", 14);
			mainVBox.AddChild(btnHBox);

			_btnResetDefault = CreateStyledButton("↺ Reset to Default");
			_btnResetDefault.Pressed += OnResetToDefaultPressed;
			btnHBox.AddChild(_btnResetDefault);

			var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			btnHBox.AddChild(spacer);

			_btnClose = CreateStyledButton("✓ Close");
			_btnClose.Pressed += Close;
			btnHBox.AddChild(_btnClose);


		}

		private Control BuildTabDisplayAndFps()
		{
			var scroll = new ScrollContainer { Name = "Display & FPS", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
			var rootVBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			rootVBox.AddThemeConstantOverride("separation", 10);
			scroll.AddChild(rootVBox);

			// Overall graphics profile and frame timing
			var cardPreset = CreateSectionCard(rootVBox, "RENDER QUALITY & FRAME RATE");
			_optOverallPreset = CreateOptionRow(cardPreset, "Overall Render Quality", new[] { "Low", "Balanced", "High", "Ultra", "Custom" });
			_optOverallPreset.ItemSelected += index =>
			{
				if (!_isUpdatingUi) SettingsManager.Instance?.ApplyPreset((GraphicsPreset)index);
			};

			_optVsync = CreateOptionRow(cardPreset, "VSync Mode:", new[] { "Disabled (Off)", "Enabled (On)", "Adaptive", "Mailbox" });
			_optVsync.ItemSelected += (idx) =>
			{
				if (_isUpdatingUi) return;
				var cur = SettingsManager.Instance.Current.Clone();
				cur.VSync = (DisplayServer.VSyncMode)idx;
				cur.UnlockFps = false;
				cur.Preset = GraphicsPreset.Custom;
				SettingsManager.Instance.ApplySettings(cur);
			};

			_optFpsCap = CreateOptionRow(cardPreset, "Frame Rate Limit:", new[] { "Unlimited (0)", "30 FPS", "60 FPS", "120 FPS", "144 FPS", "240 FPS" });
			_optFpsCap.ItemSelected += (idx) =>
			{
				if (_isUpdatingUi) return;
				int[] caps = new[] { 0, 30, 60, 120, 144, 240 };
				var cur = SettingsManager.Instance.Current.Clone();
				cur.FpsCap = caps[idx];
				cur.UnlockFps = false;
				cur.Preset = GraphicsPreset.Custom;
				SettingsManager.Instance.ApplySettings(cur);
			};

			_chkUnlockFps = CreateCheckboxRow(cardPreset, "Unlock FPS (VSync Off + Max FPS 0):");
			_chkUnlockFps.Toggled += (on) =>
			{
				if (_isUpdatingUi) return;
				var cur = SettingsManager.Instance.Current.Clone();
				cur.UnlockFps = on;
				cur.Preset = GraphicsPreset.Custom;
				SettingsManager.Instance.ApplySettings(cur);
			};

			// 2. Display Mode & Resolution Card
			var cardDisplay = CreateSectionCard(rootVBox, "DISPLAY & RESOLUTION");

			_optWindowMode = CreateOptionRow(cardDisplay, "Window Mode:", new[] { "Windowed", "Borderless Fullscreen", "Exclusive Fullscreen" });
			_optWindowMode.AllowReselect = true;
			_optWindowMode.ItemSelected += (idx) =>
			{
				if (_isUpdatingUi) return;
				ApplySettingChange((data) => data.WindowMode = (WindowModeSetting)idx);
			};

			var resNames = new List<string>();
			foreach (var r in AvailableResolutions) resNames.Add($"{r.X} x {r.Y}");
			_optResolution = CreateOptionRow(cardDisplay, "Display Resolution:", resNames.ToArray());
			_optResolution.AllowReselect = true;
			_optResolution.ItemSelected += (idx) =>
			{
				if (_isUpdatingUi) return;
				ApplySettingChange((data) => data.Resolution = AvailableResolutions[idx]);
			};

			(_sliderRenderScale, _lblRenderScaleValue) = CreateSliderRow(
				cardDisplay,
				"Resolution Scale (1080p Base):",
				SettingsManager.MinRenderScale,
				SettingsManager.MaxRenderScale,
				SettingsManager.RenderScaleStep);
			_sliderRenderScale.TickCount = 11;
			_sliderRenderScale.TicksOnBorders = true;
			_sliderRenderScale.ValueChanged += (val) =>
			{
				float snapped = SettingsManager.NormalizeRenderScale((float)val);
				if (_lblRenderScaleValue != null)
				{
					_lblRenderScaleValue.Text = $"{Mathf.RoundToInt(snapped * 100f)}%";
				}
				if (_isUpdatingUi) return;
				var cur = SettingsManager.Instance.Current.Clone();
				cur.RenderScale = snapped;
				cur.Preset = GraphicsPreset.Custom;
				SettingsManager.Instance.ApplySettings(cur);
			};

			if (Engine.IsEmbeddedInEditor())
			{
				var standaloneRow = new HBoxContainer();
				cardDisplay.AddChild(standaloneRow);
				var note = new Label
				{
					Text = "Godot sets the preview size. Window settings apply in a standalone game.",
					AutowrapMode = TextServer.AutowrapMode.WordSmart,
					SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
				};
				standaloneRow.AddChild(note);
				var openStandalone = new Button { Text = "Open Standalone" };
				openStandalone.Pressed += () =>
				{
					string projectPath = ProjectSettings.GlobalizePath("res://");
					if (OS.CreateInstance(new[] { "--path", projectPath }) < 0)
						note.Text = "Could not open a standalone game window.";
				};
				standaloneRow.AddChild(openStandalone);
			}

			return scroll;
		}

		private Control BuildTabQualityAndShadows()
		{
			var scroll = new ScrollContainer { Name = "Quality & Shadows", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
			var rootVBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			rootVBox.AddThemeConstantOverride("separation", 10);
			scroll.AddChild(rootVBox);

			var card = CreateSectionCard(rootVBox, "QUALITY & SHADOWS");
			_antiAliasing = CreateOptionRow(card, "Anti-aliasing", new[] { "Off", "MSAA", "FXAA", "TAA" });
			_antiAliasing.ItemSelected += index => ApplySettingChange(d =>
			{
				d.Msaa3D = index == 1 ? MsaaSetting.Msaa4x : MsaaSetting.Off;
				d.UseFxaa = index == 2;
				d.UseTaa = index == 3;
			});
			_anisotropy = CreateOptionRow(card, "Anisotropic filtering", new[] { "Off", "2x", "4x", "8x", "16x" });
			_anisotropy.ItemSelected += index => ApplySettingChange(d => d.AnisotropicFiltering = AnisotropyLevels[index]);
			_shadowQuality = CreateOptionRow(card, "Shadow quality", new[] { "Low", "Mid", "High" });
			_shadowQuality.ItemSelected += index =>
			{
				if (!_isUpdatingUi) SettingsManager.Instance?.ApplyShadowPreset((GraphicsPreset)index);
			};

			return scroll;
		}

		private Control BuildTabEffectsAndUnits()
		{
			var scroll = new ScrollContainer { Name = "Effects & Units", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
			var rootVBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			rootVBox.AddThemeConstantOverride("separation", 10);
			scroll.AddChild(rootVBox);

			// 1. Post-Processing Card
			var cardPost = CreateSectionCard(rootVBox, "POST-PROCESSING & LIGHTING");

			_chkGlow = CreateCheckboxRow(cardPost, "HDR Bloom / Glow:");
			_chkGlow.Toggled += (on) => ApplySettingChange(d => d.GlowEnabled = on);

			_chkSsao = CreateCheckboxRow(cardPost, "Ambient Occlusion (SSAO):");
			_chkSsao.Toggled += (on) => ApplySettingChange(d => d.SsaoEnabled = on);

			// 2. Combat & Effects Card
			var cardCombat = CreateSectionCard(rootVBox, "COMBAT & SPELL EFFECTS");

			_chkCombatText = CreateCheckboxRow(cardCombat, "Floating Damage & Combat Numbers:");
			_chkCombatText.Toggled += (on) => ApplySettingChange(d => d.FloatingCombatTextEnabled = on);

			// 4. Units & HUD Card
			var cardUnits = CreateSectionCard(rootVBox, "HUD & DEBUG OVERLAYS");



			_chkOverlay = CreateCheckboxRow(cardUnits, "Live Performance HUD (Toggle F3):");
			_chkOverlay.Toggled += (on) =>
			{
				if (_isUpdatingUi) return;
				if (PerformanceOverlay.Instance != null)
				{
					PerformanceOverlay.Instance.IsOverlayVisible = on;
				}
				var cur = SettingsManager.Instance.Current.Clone();
				cur.ShowPerformanceOverlay = on;
				SettingsManager.Instance.ApplySettings(cur);
			};

			_chkPathLines = CreateCheckboxRow(cardUnits, "Unit Interaction Radius (Toggle F6):");
			_chkPathLines.Toggled += (on) => ApplySettingChange(d => d.ShowCombatPathLines = on);

			return scroll;
		}

		private Control BuildTabArenaBoard()
		{
			var scroll = new ScrollContainer { Name = "Arena Board", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
			var rootVBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			rootVBox.AddThemeConstantOverride("separation", 10);
			scroll.AddChild(rootVBox);

			var cardBoard = CreateSectionCard(rootVBox, "ARENA BOARD THEME");

			// Target Player selector (defaults to Local Player)
			_optBoardTargetPlayer = CreateOptionRow(cardBoard, "Apply Board To:", Array.Empty<string>());
			_optBoardTargetPlayer.ItemSelected += (_) =>
			{
				if (_isUpdatingUi) return;
				SyncBoardUiFromState();
			};

			// Board dropdown with Prev / Next quick cycle buttons
			var selectorRow = new HBoxContainer();
			selectorRow.AddThemeConstantOverride("separation", 6);
			cardBoard.AddChild(selectorRow);

			var lblBoard = new Label
			{
				Text = "Selected Board:",
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
			};
			lblBoard.AddThemeFontSizeOverride("font_size", 13);
			lblBoard.AddThemeColorOverride("font_color", UiTokens.GetColor(lblBoard, UiTokens.TextPrimary));
			selectorRow.AddChild(lblBoard);

			_btnPrevBoard = new Button
			{
				Text = "◀",
				CustomMinimumSize = new Vector2(34, 30),
				FocusMode = Control.FocusModeEnum.All
			};
			_btnPrevBoard.Pressed += () => CycleBoard(-1);
			selectorRow.AddChild(_btnPrevBoard);

			_optBoardTheme = new OptionButton
			{
				CustomMinimumSize = new Vector2(220, 30),
				FocusMode = Control.FocusModeEnum.All
			};
			_optBoardTheme.ItemSelected += (idx) =>
			{
				if (_isUpdatingUi) return;
				int i = (int)idx;
				if (i >= 0 && i < _boardOptions.Count)
					ApplyBoardSelection(_boardOptions[i]);
			};
			selectorRow.AddChild(_optBoardTheme);

			_btnNextBoard = new Button
			{
				Text = "▶",
				CustomMinimumSize = new Vector2(34, 30),
				FocusMode = Control.FocusModeEnum.All
			};
			_btnNextBoard.Pressed += () => CycleBoard(1);
			selectorRow.AddChild(_btnNextBoard);

			_lblBoardDescription = new Label
			{
				AutowrapMode = TextServer.AutowrapMode.WordSmart
			};
			_lblBoardDescription.AddThemeFontSizeOverride("font_size", 12);
			_lblBoardDescription.AddThemeColorOverride("font_color", new Color(0.76f, 0.85f, 0.94f));
			cardBoard.AddChild(_lblBoardDescription);

			_lblBoardHint = new Label
			{
				Text = "Switches immediately in-game without resetting units or combat. Your local board choice is auto-saved."
			};
			_lblBoardHint.AddThemeFontSizeOverride("font_size", 11);
			_lblBoardHint.AddThemeColorOverride("font_color", new Color(0.56f, 0.70f, 0.62f));
			cardBoard.AddChild(_lblBoardHint);

			// Quick 1-Click Board Cards
			var cardQuick = CreateSectionCard(rootVBox, "QUICK SWITCH BOARDS");
			_boardQuickGrid = new GridContainer
			{
				Columns = 2,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
			};
			_boardQuickGrid.AddThemeConstantOverride("h_separation", 10);
			_boardQuickGrid.AddThemeConstantOverride("v_separation", 10);
			cardQuick.AddChild(_boardQuickGrid);

			RebuildBoardCatalogControls();
			return scroll;
		}

		private void RebuildBoardCatalogControls()
		{
			if (_optBoardTheme == null || _boardQuickGrid == null) return;

			_boardOptions.Clear();
			_boardQuickButtons.Clear();
			_optBoardTheme.Clear();
			foreach (Node child in _boardQuickGrid.GetChildren())
			{
				_boardQuickGrid.RemoveChild(child);
				child.QueueFree();
			}

			var catalog = BoardRegistry.GetAll(refresh: true);
			for (int i = 0; i < catalog.Count; i++)
			{
				var def = catalog[i];
				_boardOptions.Add(def);
				_optBoardTheme.AddItem(def.DisplayName);

				var btn = new Button
				{
					Text = def.DisplayName,
					CustomMinimumSize = new Vector2(0, 44),
					SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
					FocusMode = Control.FocusModeEnum.All
				};
				var captured = def;
				btn.Pressed += () => ApplyBoardSelection(captured);
				_boardQuickGrid.AddChild(btn);
				_boardQuickButtons[def.Id] = btn;
			}
		}

		private void PopulateBoardTargetPlayers()
		{
			if (_optBoardTargetPlayer == null) return;
			int prevSelectedPlayerId = GetSelectedBoardTargetPlayerId();

			_boardTargetPlayerIds.Clear();
			_optBoardTargetPlayer.Clear();

			var pm = PlayerManager.Instance;
			if (pm == null)
			{
				_boardTargetPlayerIds.Add(1);
				_optBoardTargetPlayer.AddItem("Player 1 (You)");
				_optBoardTargetPlayer.Selected = 0;
				return;
			}

			int localId = pm.LocalPlayerId;
			var players = pm.GetAllPlayers();
			int restoreIdx = 0;
			for (int i = 0; i < players.Count; i++)
			{
				var p = players[i];
				_boardTargetPlayerIds.Add(p.Id);
				string label = p.Id == localId ? $"My Board — Player {p.Id} ({p.Name})" : $"Player {p.Id} ({p.Name})";
				_optBoardTargetPlayer.AddItem(label);
				if (p.Id == prevSelectedPlayerId || (prevSelectedPlayerId <= 0 && p.Id == localId))
					restoreIdx = i;
			}
			if (_optBoardTargetPlayer.ItemCount > 0)
				_optBoardTargetPlayer.Selected = restoreIdx;
		}

		private int GetSelectedBoardTargetPlayerId()
		{
			if (_optBoardTargetPlayer == null || _boardTargetPlayerIds.Count == 0)
				return PlayerManager.Instance?.LocalPlayerId ?? 1;
			int idx = _optBoardTargetPlayer.Selected;
			if (idx < 0 || idx >= _boardTargetPlayerIds.Count)
				return PlayerManager.Instance?.LocalPlayerId ?? 1;
			return _boardTargetPlayerIds[idx];
		}

		private void CycleBoard(int step)
		{
			if (_boardOptions.Count == 0) return;
			int currentIdx = _optBoardTheme != null && _optBoardTheme.Selected >= 0 ? _optBoardTheme.Selected : 0;
			int nextIdx = (currentIdx + step + _boardOptions.Count) % _boardOptions.Count;
			ApplyBoardSelection(_boardOptions[nextIdx]);
		}

		public void SelectBoardById(string boardId, int targetPlayerId = -1)
		{
			var def = BoardRegistry.GetById(boardId);
			if (def == null) return;
			if (targetPlayerId > 0 && _optBoardTargetPlayer != null)
			{
				int idx = _boardTargetPlayerIds.IndexOf(targetPlayerId);
				if (idx >= 0) _optBoardTargetPlayer.Selected = idx;
			}
			ApplyBoardSelection(def);
		}

		private void ApplyBoardSelection(BoardDefinition def)
		{
			if (def == null) return;
			var pm = PlayerManager.Instance;
			int targetId = GetSelectedBoardTargetPlayerId();
			int localId = pm?.LocalPlayerId ?? 1;

			if (targetId == localId && SettingsManager.Instance != null)
			{
				SettingsManager.Instance.SetSelectedBoard(def.Id, save: true);
			}
			else
			{
				pm?.SetPlayerBoard(targetId, def.ScenePath);
			}

			SyncBoardUiFromState();
		}

		private void SyncBoardUiFromState()
		{
			if (_optBoardTheme == null) return;
			bool prevUpdating = _isUpdatingUi;
			_isUpdatingUi = true;

			PopulateBoardTargetPlayers();
			int targetId = GetSelectedBoardTargetPlayerId();
			string activeScene = PlayerManager.Instance?.GetPlayerBoardScenePath(targetId) ?? "";
			var activeDef = BoardRegistry.GetByScenePath(activeScene);

			int activeIdx = 0;
			for (int i = 0; i < _boardOptions.Count; i++)
			{
				if (activeDef != null && string.Equals(_boardOptions[i].Id, activeDef.Id, StringComparison.OrdinalIgnoreCase))
				{
					activeIdx = i;
					break;
				}
			}
			if (_optBoardTheme.ItemCount > 0)
				_optBoardTheme.Selected = activeIdx;

			if (_lblBoardDescription != null && activeDef != null)
				_lblBoardDescription.Text = activeDef.Description;

			foreach (var kvp in _boardQuickButtons)
			{
				bool isActive = activeDef != null && string.Equals(kvp.Key, activeDef.Id, StringComparison.OrdinalIgnoreCase);
				var def = BoardRegistry.GetById(kvp.Key);
				string baseName = def?.DisplayName ?? kvp.Key;
				kvp.Value.Text = isActive ? $"★  {baseName}  (Active)" : baseName;

				var style = new StyleBoxFlat
				{
					BgColor = isActive ? new Color(0.14f, 0.22f, 0.28f, 0.96f) : new Color(0.08f, 0.10f, 0.14f, 0.90f),
					BorderColor = isActive ? new Color(0.95f, 0.80f, 0.30f, 0.98f) : new Color(0.24f, 0.32f, 0.44f, 0.55f),
					BorderWidthLeft = isActive ? 2 : 1,
					BorderWidthTop = isActive ? 2 : 1,
					BorderWidthRight = isActive ? 2 : 1,
					BorderWidthBottom = isActive ? 2 : 1,
					ContentMarginLeft = 10,
					ContentMarginRight = 10,
					ContentMarginTop = 6,
					ContentMarginBottom = 6
				};
				kvp.Value.AddThemeStyleboxOverride("normal", style);
				kvp.Value.AddThemeColorOverride("font_color", isActive ? new Color(1.0f, 0.90f, 0.42f) : new Color(0.84f, 0.90f, 0.96f));
			}

			_isUpdatingUi = prevUpdating;
		}

		private void ApplySettingChange(Action<GraphicsSettingsData> updateAction)
		{
			if (_isUpdatingUi) return;
			var cur = SettingsManager.Instance.Current.Clone();
			updateAction(cur);
			cur.Preset = GraphicsPreset.Custom;
			SettingsManager.Instance.ApplySettings(cur);
		}

		private void SyncUiFromSettings()
		{
			if (SettingsManager.Instance == null) return;
			_isUpdatingUi = true;

			var d = SettingsManager.Instance.Current;

			// Preset
			if (_optOverallPreset != null) _optOverallPreset.Selected = (int)d.Preset;
			_antiAliasing.Selected = d.UseTaa ? 3 : d.UseFxaa ? 2 : d.Msaa3D != MsaaSetting.Off ? 1 : 0;
			_anisotropy.Selected = Array.IndexOf(AnisotropyLevels, d.AnisotropicFiltering);
			_shadowQuality.Selected = (int)d.ShadowMode;

			// Display & FPS
			if (_optVsync != null) _optVsync.Selected = (int)d.VSync;
			if (_optFpsCap != null)
			{
				_optFpsCap.Selected = d.FpsCap switch
				{
					30 => 1,
					60 => 2,
					120 => 3,
					144 => 4,
					240 => 5,
					_ => 0
				};
			}
			if (_chkUnlockFps != null) _chkUnlockFps.ButtonPressed = d.UnlockFps;
			if (_optWindowMode != null) _optWindowMode.Selected = (int)d.WindowMode;

			if (_optResolution != null)
			{
				int resIdx = Array.FindIndex(AvailableResolutions, r => r == d.Resolution);
				_optResolution.Selected = resIdx >= 0 ? resIdx : 2; // Default to 1080p
			}
			if (_sliderRenderScale != null)
			{
				float normalizedScale = SettingsManager.NormalizeRenderScale(d.RenderScale);
				_sliderRenderScale.Value = normalizedScale;
				if (_lblRenderScaleValue != null) _lblRenderScaleValue.Text = $"{Mathf.RoundToInt(normalizedScale * 100f)}%";
			}
			if (_optScalingMode != null) _optScalingMode.Selected = (int)d.ScalingMode;

			// Effects & Units
			if (_chkGlow != null) _chkGlow.ButtonPressed = d.GlowEnabled;
			if (_chkSsao != null) _chkSsao.ButtonPressed = d.SsaoEnabled;
			if (_chkSsr != null) _chkSsr.ButtonPressed = d.SsrEnabled;
			if (_chkFog != null) _chkFog.ButtonPressed = d.FogEnabled;
			if (_chkCombatText != null) _chkCombatText.ButtonPressed = d.FloatingCombatTextEnabled;

			if (_chkOverlay != null) _chkOverlay.ButtonPressed = d.ShowPerformanceOverlay;
			if (_chkPathLines != null) _chkPathLines.ButtonPressed = d.ShowCombatPathLines;

			SyncBoardUiFromState();

			_isUpdatingUi = false;
		}

		private void OnResetToDefaultPressed()
		{
			SettingsManager.Instance?.ResetToDefault();
			SyncUiFromSettings();
		}

		// Helper Builders & Theme Styling (godot-ui-control & godot-ui-theming)
		private VBoxContainer CreateSectionCard(VBoxContainer parent, string sectionTitle)
		{
			var panel = new PanelContainer
			{
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
			};
			var cardBg = new StyleBoxFlat
			{
				BgColor = new Color(0.08f, 0.11f, 0.16f, 0.85f),
				BorderColor = new Color(0.20f, 0.28f, 0.40f, 0.60f),
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
				CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0, CornerRadiusBottomLeft = 0, CornerRadiusBottomRight = 0,
				ContentMarginLeft = 14, ContentMarginTop = 10, ContentMarginRight = 14, ContentMarginBottom = 12
			};
			panel.AddThemeStyleboxOverride("panel", cardBg);
			parent.AddChild(panel);

			var vBox = new VBoxContainer();
			vBox.AddThemeConstantOverride("separation", 6);
			panel.AddChild(vBox);

			var header = new Label
			{
				Text = sectionTitle.ToUpperInvariant()
			};
			header.AddThemeColorOverride("font_color", UiTokens.GetColor(header, UiTokens.AccentGold));
			header.AddThemeFontSizeOverride("font_size", 12);
			vBox.AddChild(header);

			var sep = new HSeparator();
			sep.AddThemeConstantOverride("separation", 6);
			var sepStyle = new StyleBoxLine
			{
				Color = new Color(0.30f, 0.40f, 0.55f, 0.35f),
				Thickness = 1
			};
			sep.AddThemeStyleboxOverride("separator", sepStyle);
			vBox.AddChild(sep);

			return vBox;
		}

		private OptionButton CreateOptionRow(VBoxContainer parent, string labelText, string[] options)
		{
			var hBox = new HBoxContainer();
			parent.AddChild(hBox);

			var lbl = new Label
			{
				Text = labelText,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
			};
			lbl.AddThemeFontSizeOverride("font_size", 13);
			lbl.AddThemeColorOverride("font_color", UiTokens.GetColor(lbl, UiTokens.TextPrimary));
			hBox.AddChild(lbl);

			var opt = new OptionButton
			{
				CustomMinimumSize = new Vector2(240, 30),
				FocusMode = Control.FocusModeEnum.All
			};
			foreach (var o in options) opt.AddItem(o);
			hBox.AddChild(opt);

			return opt;
		}

		private CheckBox CreateCheckboxRow(VBoxContainer parent, string labelText)
		{
			var hBox = new HBoxContainer();
			parent.AddChild(hBox);

			var lbl = new Label
			{
				Text = labelText,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
			};
			lbl.AddThemeFontSizeOverride("font_size", 13);
			lbl.AddThemeColorOverride("font_color", UiTokens.GetColor(lbl, UiTokens.TextPrimary));
			hBox.AddChild(lbl);

			var chk = new CheckBox
			{
				FocusMode = Control.FocusModeEnum.All
			};
			hBox.AddChild(chk);

			return chk;
		}

		private (HSlider slider, Label label) CreateSliderRow(VBoxContainer parent, string labelText, float min, float max, float step)
		{
			var hBox = new HBoxContainer();
			parent.AddChild(hBox);

			var lbl = new Label
			{
				Text = labelText,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
			};
			lbl.AddThemeFontSizeOverride("font_size", 13);
			lbl.AddThemeColorOverride("font_color", UiTokens.GetColor(lbl, UiTokens.TextPrimary));
			hBox.AddChild(lbl);

			var slider = new HSlider
			{
				MinValue = min,
				MaxValue = max,
				Step = step,
				CustomMinimumSize = new Vector2(170, 24),
				FocusMode = Control.FocusModeEnum.All
			};
			hBox.AddChild(slider);

			var valLbl = new Label
			{
				CustomMinimumSize = new Vector2(50, 20),
				HorizontalAlignment = HorizontalAlignment.Right
			};
			valLbl.AddThemeFontSizeOverride("font_size", 12);
			valLbl.AddThemeColorOverride("font_color", UiTokens.GetColor(valLbl, UiTokens.StatusInfo));
			hBox.AddChild(valLbl);

			return (slider, valLbl);
		}

		private Button CreateStyledButton(string text)
		{
			var btn = new Button
			{
				Text = text,
				CustomMinimumSize = new Vector2(140, 34),
				FocusMode = Control.FocusModeEnum.All
			};
			return btn;
		}
	}
}
