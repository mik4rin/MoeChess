using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Players;
using MoeChess.UI;

namespace MoeChess.UI
{
	public class ShopCardOffering
	{
		public string UnitName { get; set; } = "";
		public int Cost { get; set; } = 1;
		public string Origins { get; set; } = "";
		public string Traits { get; set; } = "";
		public bool IsBought { get; set; } = false;
	}

	public enum UpgradeGlowType
	{
		None,
		Silver,
		Gold
	}

	// Shop HUD panel with tabs, XP/reroll controls, and 5 drag-to-buy cards.
	public partial class ShopUI : CanvasLayer
	{
		public static ShopUI Instance { get; private set; }
		public bool BlocksItemPreview(Vector2 position) => Visible && _shopContainer?.IsVisibleInTree() == true && _shopContainer.GetGlobalRect().HasPoint(position);

		// Dark neutral palette (slate / steel charcoal)
		private static readonly Color NeutralBorderColor = new Color(0.18f, 0.24f, 0.32f, 1.0f);
		private static readonly Color NeutralDarkBg = new Color(0.04f, 0.05f, 0.08f, 0.98f);
		private static readonly Color NeutralPanelBg = new Color(0.05f, 0.07f, 0.11f, 0.98f);

		private sealed class AnvilChoiceView
		{
			public PanelContainer Card;
			public TextureRect Icon;
			public int ItemId;
		}

		// UI Container Nodes
		private Control _rootControl;
		private PanelContainer _warningBanner;
		private Label _warningLabel;
		private float _warningTimer;
		private VBoxContainer _shopContainer;
		private HBoxContainer _topTabsHBox;
		private PanelContainer _mainTrayPanel;
		private HBoxContainer _shopBodyHBox;
		private VBoxContainer _anvilSelectorVBox;
		private ProgressBar _anvilTimerBar;
		private StyleBoxFlat _anvilTimerFillStyle;
		private readonly AnvilChoiceView[] _anvilChoices = new AnvilChoiceView[ItemAnvilService.ChoiceCount];
		private ItemAnvilOffer _activeAnvilOffer;
		private ulong _anvilOfferStartMsec;
		private double _anvilInitialRemaining;
		private bool _anvilChoiceSubmitted;
		private PanelContainer _sellOverlayPanel;
		private Label _lblSellText;
		private HBoxContainer _cardsHBox;
		private bool _isOpen = true;
		public bool HasActiveAnvilOffer => _activeAnvilOffer != null;

		// Top Status Bar Widgets
		private Label _lblLevel;
		private ProgressBar _xpProgressBar;
		private Label _lblXpProgress;
		private readonly Label[] _oddsLabels = new Label[5];
		private Label _lblGold;
		private Label _lblStreak;
		private Button _btnLock;
		private bool _isLocked = false;

		// Left Action Panel Widgets (Combined Buy XP & Reroll)
		private Button _btnBuyXp;
		private Label _lblBuyXpCost;
		private Button _btnReroll;
		private Label _lblRerollCost;

		// 5 Shop Offerings & Card Nodes (5:4 aspect ratio = 190x152)
		private readonly ShopCardOffering[] _offerings = new ShopCardOffering[5];
		private readonly PanelContainer[] _cardPanels = new PanelContainer[5];
		private readonly TextureRect[] _cardArtworks = new TextureRect[5];
		private readonly VBoxContainer[] _cardTraitsVBoxes = new VBoxContainer[5];
		private readonly Label[] _cardNameLabels = new Label[5];
		private readonly Label[] _cardCostLabels = new Label[5];
		private readonly PanelContainer[] _cardBottomPanels = new PanelContainer[5];
		private readonly PanelContainer[] _cardSoldPanels = new PanelContainer[5];
		private readonly Color[] _tierBorderColors = new Color[5];
		private readonly Color[] _tierBgColors = new Color[5];
		private readonly ColorRect[] _cardGlowOverlays = new ColorRect[5];
		private readonly Panel[] _cardBorderOverlays = new Panel[5];
		private readonly HBoxContainer[] _cardStarsHBoxes = new HBoxContainer[5];
		private static Shader _upgradeTrailShader;
		private static Shader _cardGradientShader;
		private static ShaderMaterial _cardGradientMaterial;

		// Drag & Ghost Follow Tracking
		private int _activeDragSlot = -1;
		private Vector2 _dragStartPos = Vector2.Zero;
		private bool _isDragActive = false;
		private bool _hasDraggedOutside = false;
		private PanelContainer _dragGhostCard;
		private CanvasLayer _cardHoldLayer;
		private Control _cardHoldShield;
		public bool IsHoldingCard => _activeDragSlot >= 0;

		private void CancelCardHold()
		{
			int slot = _activeDragSlot;
			_activeDragSlot = -1;
			_isDragActive = false;
			_hasDraggedOutside = false;
			_cardHoldShield?.Hide();
			SynergyUI.Instance?.SetShopInteraction(false);
			if (slot >= 0 && slot < _cardPanels.Length && GodotObject.IsInstanceValid(_cardPanels[slot]))
			{
				_cardPanels[slot].Modulate = Colors.White;
				OnCardHover(slot, false);
			}
			HideDragGhost();
			if (!HasActiveAnvilOffer && _warningTimer <= 0f) SetProcess(false);
		}

		public override void _Notification(int what)
		{
			if (what == NotificationApplicationFocusOut && IsHoldingCard) CancelCardHold();
		}
		private TextureRect _ghostArtwork;
		private VBoxContainer _ghostTraitsVBox;
		private Label _ghostNameLabel;
		private Label _ghostCostLabel;
		private ColorRect _ghostGlowOverlay;
		private Panel _ghostBorderOverlay;
		private HBoxContainer _ghostStarsHBox;

		// Dynamically queried unit pool from registered unit definitions
		private static UnitData[] _availableUnitsCache;
		private static Dictionary<int, UnitData[]> _unitsByCostCache;

		// Tier roll odds (%) for costs 1..5 by player level (1..9)
		public static readonly int[][] LevelShopOdds = new int[][]
		{
			new int[] { 100,  0,  0,  0,  0 }, // Level 1
			new int[] { 100,  0,  0,  0,  0 }, // Level 2
			new int[] {  75, 25,  0,  0,  0 }, // Level 3
			new int[] {  55, 30, 15,  0,  0 }, // Level 4
			new int[] {  45, 33, 20,  2,  0 }, // Level 5
			new int[] {  30, 40, 25,  5,  0 }, // Level 6
			new int[] {  19, 35, 30, 15,  1 }, // Level 7
			new int[] {  15, 25, 35, 20,  5 }, // Level 8
			new int[] {  10, 15, 30, 30, 15 }, // Level 9
		};

		internal static UnitData[] GetAvailableUnits()
		{
			if (_availableUnitsCache != null && _availableUnitsCache.Length > 0)
			{
				return _availableUnitsCache;
			}
			GameDatabase.Initialize();
			_availableUnitsCache = System.Linq.Enumerable.ToArray(
				System.Linq.Enumerable.Where(UnitRegistry.GetAll(), u => u.Cost > 0 && !string.IsNullOrEmpty(u.ScenePath))
			);
			return _availableUnitsCache;
		}

		internal static UnitData[] GetUnitsByCost(int cost)
		{
			if (_unitsByCostCache == null)
			{
				var all = GetAvailableUnits();
				_unitsByCostCache = new Dictionary<int, UnitData[]>();
				for (int c = 1; c <= 5; c++)
				{
					_unitsByCostCache[c] = System.Linq.Enumerable.ToArray(
						System.Linq.Enumerable.Where(all, u => u.Cost == c)
					);
				}
			}
			return _unitsByCostCache.TryGetValue(cost, out var list) ? list : System.Array.Empty<UnitData>();
		}

		public static UnitData RollUnitForLevel(int level, System.Random rng = null)
		{
			rng ??= System.Random.Shared;
			int lvlIdx = Math.Clamp(level - 1, 0, LevelShopOdds.Length - 1);
			int[] odds = LevelShopOdds[lvlIdx];
			int roll = rng.Next(100);
			int chosenCost = 1;
			int cumulative = 0;
			for (int t = 0; t < odds.Length; t++)
			{
				cumulative += odds[t];
				if (roll < cumulative)
				{
					chosenCost = t + 1;
					break;
				}
			}

			var costPool = GetUnitsByCost(chosenCost);
			if (costPool != null && costPool.Length > 0)
			{
				return costPool[rng.Next(costPool.Length)];
			}

			var fallback = GetAvailableUnits();
			return fallback.Length > 0 ? fallback[rng.Next(fallback.Length)] : null;
		}

		public bool IsOpen => _isOpen && Visible;
		public bool IsLocked => _isLocked;

		public override void _EnterTree()
		{
			base._EnterTree();
			Instance = this;
			Layer = 8;
			_upgradeTrailShader ??= GD.Load<Shader>("res://shaders/shop_upgrade_trail.gdshader");
			_cardGradientShader ??= GD.Load<Shader>("res://shaders/shop_card_gradient.gdshader");
			if (_cardGradientMaterial == null && _cardGradientShader != null)
			{
				_cardGradientMaterial = new ShaderMaterial { Shader = _cardGradientShader };
			}
		}

		public override void _Ready()
		{
			base._Ready();
			BuildUI();

			if (PlayerManager.Instance != null)
			{
				PlayerManager.Instance.PlayersUpdated += RefreshEconomyState;
				PlayerManager.Instance.CombatPhaseChanged += OnCombatPhaseChanged;
			}

			// Pre-warm all unit portraits so rolls never hitch decompressing textures
			var allUnits = GetAvailableUnits();
			for (int u = 0; u < allUnits.Length; u++)
			{
				GetUnitPortrait(allUnits[u].Name);
			}

			// Generate initial shop offerings
			RerollShop(free: true);
			RefreshEconomyState();
			if (_warningTimer <= 0f) SetProcess(false);
		}

		public override void _ExitTree()
		{
			if (IsHoldingCard) CancelCardHold();
			if (PlayerManager.Instance != null)
			{
				PlayerManager.Instance.PlayersUpdated -= RefreshEconomyState;
				PlayerManager.Instance.CombatPhaseChanged -= OnCombatPhaseChanged;
			}
			_portraitCache.Clear();
			_negativePortraitCache.Clear();
			_boardCountsCache.Clear();
			if (Instance == this) Instance = null;
			base._ExitTree();
		}

		public void ShowWarning(string message, float duration = 5f)
		{
			_warningLabel.Text = message;
			_warningBanner.Show();
			_warningTimer = Mathf.Max(1f, duration);
			SetProcess(true);
		}

		public override void _Process(double delta)
		{
			base._Process(delta);
			if (_warningTimer > 0f)
			{
				_warningTimer -= (float)delta;
				if (_warningTimer <= 0f) _warningBanner.Hide();
			}
			if (!Visible || !_rootControl.IsVisibleInTree()) { if (IsHoldingCard) CancelCardHold(); return; }
			if (_activeAnvilOffer != null) UpdateAnvilTimerDisplay();
			if (!_isDragActive || _dragGhostCard == null || !_dragGhostCard.Visible)
			{
				if (!IsHoldingCard && !HasActiveAnvilOffer && _warningTimer <= 0f) SetProcess(false);
				return;
			}
			var mousePos = GetViewport()?.GetMousePosition() ?? Vector2.Zero;
			_dragGhostCard.GlobalPosition = mousePos - new Vector2(95, 76);
		}

		public override void _Input(InputEvent @event)
		{
			if (!Visible) return;
			bool heldMouse = IsHoldingCard && @event is InputEventMouse;
			if (@event is InputEventMouseMotion mm && _activeDragSlot >= 0)
			{
				float dist = mm.GlobalPosition.DistanceTo(_dragStartPos);
				if (!_isDragActive && dist > 6f)
				{
					_isDragActive = true;
					SetProcess(true);
					ShowDragGhost(_activeDragSlot);
				}

				if (_isDragActive)
				{
					UpdateDragGhostPosition(mm.GlobalPosition);
					if (!IsPointInsideShop(mm.GlobalPosition))
					{
						_hasDraggedOutside = true;
					}
				}
			}
			else if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left && !mb.Pressed)
			{
				if (_activeDragSlot >= 0)
				{
					int slot = _activeDragSlot;
					bool wasDragging = _isDragActive;
					bool releasedOutside = !IsPointInsideShop(mb.GlobalPosition);
					CancelCardHold();
					if (!wasDragging || releasedOutside)
					{
						TryBuySlot(slot);
					}
				}
			}

			if (heldMouse) { GetViewport().SetInputAsHandled(); return; }
			if (HasActiveAnvilOffer) return;
			if (MoeChess.Shards.ShardUI.Instance?.IsSelectionOverlayOpen == true) return;
			if (@event is not InputEventKey key || !key.Pressed || key.Echo)
				return;

			// Do not capture hotkeys during loading, text entry, debug chat, or modal menus
			if (LoadingScreen.IsLoading) return;
			if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return;
			if (DebugSpawnController.Instance != null && DebugSpawnController.Instance.IsChatOpen) return;
			if (GraphicsSettingsUI.Instance != null && GraphicsSettingsUI.Instance.IsOpen) return;
			if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen) return;

			// Key F: Buy XP / Level Up
			if (key.Keycode == Key.F)
			{
				TryBuyXp();
				GetViewport()?.SetInputAsHandled();
			}
			// Key D: Reroll
			else if (key.Keycode == Key.D)
			{
				TryReroll();
				GetViewport()?.SetInputAsHandled();
			}
		}

		private void BuildUI()
		{
			_rootControl = new Control
			{
				Name = "ShopRootControl",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_rootControl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			AddChild(_rootControl);
			_warningBanner = new PanelContainer
			{
				Name = "WarningBanner",
				GrowHorizontal = Control.GrowDirection.Both,
				GrowVertical = Control.GrowDirection.Begin,
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Visible = false
			};
			_rootControl.AddChild(_warningBanner);
			_warningBanner.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
			_warningBanner.OffsetLeft = -420;
			_warningBanner.OffsetRight = 420;
			_warningBanner.OffsetBottom = -214;
			_warningBanner.OffsetTop = -248;
			_warningBanner.AddThemeStyleboxOverride("panel", new StyleBoxFlat
			{
				BgColor = new Color(0.19f, 0.08f, 0.04f, 0.96f),
				BorderColor = new Color(0.66f, 0.56f, 0.34f, 0.8f),
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1
			});
			_warningLabel = new Label
			{
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_warningLabel.AddThemeFontSizeOverride("font_size", 14);
			_warningLabel.AddThemeColorOverride("font_color", new Color(1f, 0.91f, 0.72f));
			_warningBanner.AddChild(_warningLabel);

			// Total width: 1166px (8px margins/gaps, 160px actions, 5x190px cards)
			_shopContainer = new VBoxContainer
			{
				Name = "ShopContainer",
				CustomMinimumSize = new Vector2(1166, 198),
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Alignment = BoxContainer.AlignmentMode.End
			};
			_shopContainer.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
			_shopContainer.GrowHorizontal = Control.GrowDirection.Both;
			_shopContainer.GrowVertical = Control.GrowDirection.Begin;
			_shopContainer.OffsetLeft = -583;
			_shopContainer.OffsetRight = 583;
			_shopContainer.OffsetTop = -210;
			_shopContainer.OffsetBottom = -6;
			_shopContainer.AddThemeConstantOverride("separation", -2); // Seamless 2px border fuse
			_rootControl.AddChild(_shopContainer);

			// Row 1: Top tabs (Level/XP + Odds on left, Gold/Streak/Lock on right)
			_topTabsHBox = BuildTopTabsRow();
			_shopContainer.AddChild(_topTabsHBox);

			// Row 2: Main Tray Panel (Action Panel + 5 Cards)
			_mainTrayPanel = new PanelContainer
			{
				Name = "ShopTrayPanel",
				CustomMinimumSize = new Vector2(1166, 174),
				SizeFlagsHorizontal = Control.SizeFlags.Fill,
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			var trayBg = new StyleBoxFlat
			{
				BgColor = NeutralDarkBg,
				BorderColor = NeutralBorderColor,
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 2,
				ContentMarginLeft = 8,
				ContentMarginTop = 14,
				ContentMarginRight = 8,
				ContentMarginBottom = 8
			};
			_mainTrayPanel.AddThemeStyleboxOverride("panel", trayBg);
			_shopContainer.AddChild(_mainTrayPanel);

			// Body HBox (Combined Action Panel + 5 Champion Cards)
			_shopBodyHBox = new HBoxContainer
			{
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_shopBodyHBox.AddThemeConstantOverride("separation", UiTokens.GetSize(_shopBodyHBox, UiTokens.SpaceSm));
			_mainTrayPanel.AddChild(_shopBodyHBox);

			// Left Action Panel (Combined Buy XP & Reroll) - Exactly 160px wide, 152px high
			_shopBodyHBox.AddChild(BuildCombinedActionSection());

			// Center: 5 Champion Shop Cards (190x152 each, exactly 5:4 ratio)
			_cardsHBox = new HBoxContainer
			{
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_cardsHBox.AddThemeConstantOverride("separation", UiTokens.GetSize(_cardsHBox, UiTokens.SpaceSm));
			_shopBodyHBox.AddChild(_cardsHBox);

			for (int i = 0; i < 5; i++)
			{
				_cardsHBox.AddChild(BuildShopCard(i));
			}

			// Item Anvil Selector UI (temporarily replaces shop UI while an anvil offer is active)
			BuildAnvilSelectorUI();

			// Drag & Drop Sell Overlay
			_sellOverlayPanel = new PanelContainer
			{
				Name = "SellOverlayPanel",
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Visible = false
			};
			_sellOverlayPanel.SetAnchorsPreset(Control.LayoutPreset.FullRect);

			var sellBg = new StyleBoxFlat
			{
				BgColor = new Color(0.20f, 0.05f, 0.05f, 0.96f),
				BorderColor = new Color(0.95f, 0.75f, 0.25f, 1.0f),
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 2
			};
			_sellOverlayPanel.AddThemeStyleboxOverride("panel", sellBg);

			var centerBox = new CenterContainer
			{
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			centerBox.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			_sellOverlayPanel.AddChild(centerBox);

			_lblSellText = new Label
			{
				Text = "Sell unit for 0 Gold",
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_lblSellText.AddThemeFontSizeOverride("font_size", 22);
			_lblSellText.AddThemeColorOverride("font_color", new Color(1.0f, 0.88f, 0.35f));
			centerBox.AddChild(_lblSellText);

			_mainTrayPanel.AddChild(_sellOverlayPanel);

			// Floating Drag Ghost Card (5:4 ratio, 190x152 exact replica)
			BuildDragGhostCard();
			if (_activeAnvilOffer != null) ShowAnvilOffer(_activeAnvilOffer);
		}

		private void BuildAnvilSelectorUI()
		{
			_anvilSelectorVBox = new VBoxContainer
			{
				Name = "ItemAnvilSelector",
				Visible = false,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				SizeFlagsVertical = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_anvilSelectorVBox.AddThemeConstantOverride("separation", 6);
			_mainTrayPanel.AddChild(_anvilSelectorVBox);

			var title = new Label
			{
				Text = "Select an Item",
				HorizontalAlignment = HorizontalAlignment.Center,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			title.AddThemeFontSizeOverride("font_size", 15);
			title.AddThemeColorOverride("font_color", new Color(1.0f, 0.88f, 0.45f));
			_anvilSelectorVBox.AddChild(title);

			_anvilTimerBar = new ProgressBar
			{
				CustomMinimumSize = new Vector2(0, 8),
				ShowPercentage = false,
				MinValue = 0,
				MaxValue = ItemAnvilService.TimeoutSeconds,
				Step = 0,
				Value = ItemAnvilService.TimeoutSeconds,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_anvilTimerBar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(0.08f, 0.11f, 0.16f, 0.95f) });
			_anvilTimerFillStyle = new StyleBoxFlat { BgColor = new Color(0.22f, 0.84f, 0.96f, 0.98f) };
			_anvilTimerBar.AddThemeStyleboxOverride("fill", _anvilTimerFillStyle);
			_anvilSelectorVBox.AddChild(_anvilTimerBar);

			var choicesRow = new HBoxContainer
			{
				Alignment = BoxContainer.AlignmentMode.Center,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				SizeFlagsVertical = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			choicesRow.AddThemeConstantOverride("separation", 24);
			_anvilSelectorVBox.AddChild(choicesRow);

			for (int i = 0; i < ItemAnvilService.ChoiceCount; i++)
			{
				int slot = i;
				var card = new PanelContainer
				{
					Name = $"AnvilChoiceCard{i}",
					CustomMinimumSize = new Vector2(84, 84),
					SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
					SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
					MouseFilter = Control.MouseFilterEnum.Stop,
					MouseDefaultCursorShape = Control.CursorShape.PointingHand
				};
				card.SetMeta("tooltip_above", true);
				card.SetMeta("item_id", 0);
				ApplyAnvilChoiceCardStyle(card, hovered: false);
				card.MouseEntered += () => ApplyAnvilChoiceCardStyle(card, hovered: true);
				card.MouseExited += () => ApplyAnvilChoiceCardStyle(card, hovered: false);
				card.GuiInput += ev =>
				{
					if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
					{
						SelectAnvilChoice(slot);
						GetViewport()?.SetInputAsHandled();
					}
				};
				choicesRow.AddChild(card);

				var icon = new TextureRect
				{
					CustomMinimumSize = new Vector2(60, 60),
					SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
					SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
					ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
					StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				card.AddChild(icon);

				_anvilChoices[i] = new AnvilChoiceView { Card = card, Icon = icon };
			}
		}

		private static void ApplyAnvilChoiceCardStyle(PanelContainer card, bool hovered)
		{
			if (card == null) return;
			card.AddThemeStyleboxOverride("panel", new StyleBoxFlat
			{
				BgColor = hovered ? new Color(0.12f, 0.16f, 0.24f, 0.98f) : new Color(0.07f, 0.10f, 0.15f, 0.96f),
				BorderColor = hovered ? new Color(1.0f, 0.84f, 0.36f, 1.0f) : new Color(0.32f, 0.44f, 0.58f, 0.9f),
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 2,
				ContentMarginLeft = 10,
				ContentMarginTop = 10,
				ContentMarginRight = 10,
				ContentMarginBottom = 10
			});
		}

		public void ShowAnvilOffer(ItemAnvilOffer offer)
		{
			bool valid = offer?.Choices is { Length: > 0 };
			_activeAnvilOffer = valid ? offer : null;
			_anvilChoiceSubmitted = false;

			if (_anvilSelectorVBox == null || _shopBodyHBox == null) return;

			if (!valid)
			{
				foreach (var view in _anvilChoices)
				{
					view.ItemId = 0;
					view.Card?.SetMeta("item_id", 0);
				}
				ItemInventoryUI.Instance?.HideForShopHold();
				_anvilSelectorVBox.Visible = false;
				_shopBodyHBox.Visible = true;
				if (_topTabsHBox != null) _topTabsHBox.Visible = true;
				RefreshEconomyState();
				if (!IsHoldingCard && _warningTimer <= 0f) SetProcess(false);
				return;
			}

			if (IsHoldingCard) CancelCardHold();
			HideSellOverlay();
			ItemInventoryUI.Instance?.HideForShopHold();

			_anvilOfferStartMsec = Time.GetTicksMsec();
			_anvilInitialRemaining = Math.Clamp(offer.RemainingSeconds, 0.0, ItemAnvilService.TimeoutSeconds);

			for (int i = 0; i < _anvilChoices.Length; i++)
			{
				var view = _anvilChoices[i];
				bool hasChoice = i < offer.Choices.Length;
				int choiceId = hasChoice ? offer.Choices[i] : 0;
				view.Card.Visible = hasChoice;
				view.ItemId = choiceId;
				view.Card.SetMeta("item_id", choiceId);
				if (!hasChoice) continue;

				view.Icon.Texture = ItemCatalog.GetIcon(choiceId);
				ApplyAnvilChoiceCardStyle(view.Card, hovered: false);
			}

			Visible = PlayerManager.Instance?.IsSpectatingOnly(GetLocalPlayerId()) != true;
			if (_topTabsHBox != null) _topTabsHBox.Visible = false;
			_shopBodyHBox.Visible = false;
			_anvilSelectorVBox.Visible = true;
			UpdateAnvilTimerDisplay();
			SetProcess(true);
		}

		private void UpdateAnvilTimerDisplay()
		{
			if (_activeAnvilOffer == null || _anvilTimerBar == null) return;
			double elapsed = (Time.GetTicksMsec() - _anvilOfferStartMsec) / 1000.0;
			double remaining = Math.Clamp(_anvilInitialRemaining - elapsed, 0.0, ItemAnvilService.TimeoutSeconds);
			_anvilTimerBar.MaxValue = ItemAnvilService.TimeoutSeconds;
			_anvilTimerBar.Value = remaining;

			Color color = remaining <= 5.0
				? new Color(1.0f, 0.35f, 0.32f)
				: remaining <= 10.0
					? new Color(1.0f, 0.78f, 0.25f)
					: new Color(0.22f, 0.84f, 0.96f);
			if (_anvilTimerFillStyle != null) _anvilTimerFillStyle.BgColor = color;
		}

		private void SelectAnvilChoice(int slot)
		{
			if (_activeAnvilOffer == null || _anvilChoiceSubmitted) return;
			if (slot < 0 || slot >= _anvilChoices.Length) return;
			int itemId = _anvilChoices[slot].ItemId;
			if (itemId <= 0) return;

			Vector2 sourceCenter = _anvilChoices[slot].Icon.GetGlobalRect().GetCenter();
			ItemInventoryUI.Instance?.HideForShopHold();
			_anvilChoiceSubmitted = true;
			string token = _activeAnvilOffer.Token;
			var net = MoeChess.Network.NetworkManager.Instance;
			if (net != null) net.RequestAnvilChoice(token, itemId);
			else ItemAnvilService.Instance?.Choose(GetLocalPlayerId(), token, itemId);
			ItemInventoryUI.Instance?.AnimateReturnFromScreen(GetLocalPlayerId(), itemId, sourceCenter);
		}

		public bool TryGetAnvilChoiceCenter(int itemId, out Vector2 center)
		{
			center = default;
			if (_anvilSelectorVBox == null || !_anvilSelectorVBox.Visible) return false;
			for (int i = 0; i < _anvilChoices.Length; i++)
			{
				var view = _anvilChoices[i];
				if (view != null && view.ItemId == itemId && view.Card != null && view.Card.Visible && view.Icon != null)
				{
					center = view.Icon.GetGlobalRect().GetCenter();
					return true;
				}
			}
			return false;
		}

		private HBoxContainer BuildTopTabsRow()
		{
			var topHBox = new HBoxContainer
			{
				Name = "TopTabsRow",
				CustomMinimumSize = new Vector2(1166, 32),
				SizeFlagsHorizontal = Control.SizeFlags.Fill,
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Alignment = BoxContainer.AlignmentMode.Begin
			};
			topHBox.AddThemeConstantOverride("separation", 0);

			// Left tab: Level/XP bar + roll odds table (412px, flush left)
			var leftTab = new PanelContainer
			{
				CustomMinimumSize = new Vector2(412, 32),
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			var leftTabStyle = new StyleBoxFlat
			{
				BgColor = NeutralPanelBg,
				BorderColor = NeutralBorderColor,
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 0,
				ContentMarginLeft = 8,
				ContentMarginRight = 8,
				ContentMarginTop = 3,
				ContentMarginBottom = 2
			};
			leftTab.AddThemeStyleboxOverride("panel", leftTabStyle);
			topHBox.AddChild(leftTab);

			var leftTabHBox = new HBoxContainer
			{
				Alignment = BoxContainer.AlignmentMode.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			leftTabHBox.AddThemeConstantOverride("separation", UiTokens.GetSize(leftTabHBox, UiTokens.SpaceSm));
			leftTab.AddChild(leftTabHBox);

			// 1. Level & XP section (160px wide, aligned with action panel)
			var levelVBox = new VBoxContainer
			{
				CustomMinimumSize = new Vector2(160, 0),
				Alignment = BoxContainer.AlignmentMode.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			levelVBox.AddThemeConstantOverride("separation", 2);
			leftTabHBox.AddChild(levelVBox);

			var levelHBox = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			levelVBox.AddChild(levelHBox);

			_lblLevel = new Label
			{
				Text = "Lvl. 1",
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_lblLevel.AddThemeFontSizeOverride("font_size", 13);
			_lblLevel.AddThemeColorOverride("font_color", new Color(0.95f, 0.90f, 0.80f));
			levelHBox.AddChild(_lblLevel);

			_lblXpProgress = new Label
			{
				Text = "0/2",
				HorizontalAlignment = HorizontalAlignment.Right,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_lblXpProgress.AddThemeFontSizeOverride("font_size", 12);
			_lblXpProgress.AddThemeColorOverride("font_color", new Color(0.20f, 0.85f, 0.95f));
			levelHBox.AddChild(_lblXpProgress);

			_xpProgressBar = new ProgressBar
			{
				CustomMinimumSize = new Vector2(0, 4),
				ShowPercentage = false,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			var xpBg = new StyleBoxFlat { BgColor = new Color(0.06f, 0.08f, 0.12f, 0.95f) };
			var xpFill = new StyleBoxFlat { BgColor = new Color(0.18f, 0.82f, 0.95f, 0.95f) };
			_xpProgressBar.AddThemeStyleboxOverride("background", xpBg);
			_xpProgressBar.AddThemeStyleboxOverride("fill", xpFill);
			levelVBox.AddChild(_xpProgressBar);

			// Vertical Divider between Level and Odds Table
			leftTabHBox.AddChild(CreateVerticalSeparator());

			// 2. Roll odds table (5 columns x 38px + 4px gaps = 206px)
			var oddsGrid = new GridContainer
			{
				Columns = 5,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			oddsGrid.AddThemeConstantOverride("h_separation", 4);
			oddsGrid.AddThemeConstantOverride("v_separation", 0);
			leftTabHBox.AddChild(oddsGrid);

			Color[] oddsColors = {
				new Color(0.70f, 0.75f, 0.80f), // Tier 1 Silver
				new Color(0.20f, 0.85f, 0.40f), // Tier 2 Green
				new Color(0.25f, 0.65f, 1.00f), // Tier 3 Blue
				new Color(0.75f, 0.35f, 0.95f), // Tier 4 Purple
				new Color(1.00f, 0.80f, 0.20f)  // Tier 5 Gold
			};
			string[] oddsShapes = { "●", "●", "▲", "◆", "⬡" };

			for (int t = 0; t < 5; t++)
			{
				var cellHBox = new HBoxContainer
				{
					CustomMinimumSize = new Vector2(38, 24),
					Alignment = BoxContainer.AlignmentMode.Center,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				cellHBox.AddThemeConstantOverride("separation", 2);
				oddsGrid.AddChild(cellHBox);

				var iconLbl = new Label
				{
					Text = oddsShapes[t],
					CustomMinimumSize = new Vector2(10, 0),
					HorizontalAlignment = HorizontalAlignment.Center,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				iconLbl.AddThemeFontSizeOverride("font_size", 11);
				iconLbl.AddThemeColorOverride("font_color", oddsColors[t]);
				cellHBox.AddChild(iconLbl);

				var oddsLbl = new Label
				{
					Text = "0%",
					CustomMinimumSize = new Vector2(26, 0),
					HorizontalAlignment = HorizontalAlignment.Left,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				oddsLbl.AddThemeFontSizeOverride("font_size", 11);
				oddsLbl.AddThemeColorOverride("font_color", oddsColors[t]);
				cellHBox.AddChild(oddsLbl);
				_oddsLabels[t] = oddsLbl;
			}

			// Transparent center spacer between left and right tabs (602px)
			var spacer = new Control
			{
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			topHBox.AddChild(spacer);

			// Tab 2: Right Tab: Economy Tab (Gold & Streak)
			var rightTab = new PanelContainer
			{
				CustomMinimumSize = new Vector2(150, 32),
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			var rightTabStyle = new StyleBoxFlat
			{
				BgColor = NeutralPanelBg,
				BorderColor = NeutralBorderColor,
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 0,
				ContentMarginLeft = 8,
				ContentMarginRight = 8,
				ContentMarginTop = 2,
				ContentMarginBottom = 2
			};
			rightTab.AddThemeStyleboxOverride("panel", rightTabStyle);
			topHBox.AddChild(rightTab);

			var econHBox = new HBoxContainer
			{
				Alignment = BoxContainer.AlignmentMode.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			econHBox.AddThemeConstantOverride("separation", UiTokens.GetSize(econHBox, UiTokens.SpaceSm));
			rightTab.AddChild(econHBox);

			var goldBox = new CenterContainer
			{
				CustomMinimumSize = new Vector2(56, 0),
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			econHBox.AddChild(goldBox);

			_lblGold = new Label
			{
				Text = "🪙 0",
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_lblGold.AddThemeFontSizeOverride("font_size", 14);
			_lblGold.AddThemeColorOverride("font_color", new Color(1.0f, 0.85f, 0.25f));
			goldBox.AddChild(_lblGold);

			econHBox.AddChild(CreateVerticalSeparator());

			var streakBox = new CenterContainer
			{
				CustomMinimumSize = new Vector2(44, 0),
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			econHBox.AddChild(streakBox);

			_lblStreak = new Label
			{
				Text = "🔥 0",
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_lblStreak.AddThemeFontSizeOverride("font_size", 14);
			_lblStreak.AddThemeColorOverride("font_color", new Color(1.0f, 0.45f, 0.25f));
			streakBox.AddChild(_lblStreak);

			return topHBox;
		}

		private void BuildDragGhostCard()
		{
			_cardHoldLayer = new CanvasLayer { Layer = 128 };
			AddChild(_cardHoldLayer);
			_cardHoldShield = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
			_cardHoldLayer.AddChild(_cardHoldShield);
			_cardHoldShield.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
			VisibilityChanged += () => { if (!Visible && IsHoldingCard) CancelCardHold(); };
			_dragGhostCard = new PanelContainer
			{
				Name = "ShopDragGhost",
				CustomMinimumSize = new Vector2(190, 152),
				ClipContents = false,
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Visible = false,
				ZIndex = 200,
				Modulate = new Color(1f, 1f, 1f, 0.92f)
			};

			var ghostLayout = new Control
			{
				Name = "GhostLayout",
				ClipContents = false,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			ghostLayout.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			_dragGhostCard.AddChild(ghostLayout);

			var ghostArtClipper = new Control
			{
				Name = "GhostArtworkClipper",
				ClipContents = true,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			ghostArtClipper.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			ghostLayout.AddChild(ghostArtClipper);

			_ghostArtwork = new TextureRect
			{
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			ScaleAdaptiveRenderOptimizer.ApplyToUiIcon(_ghostArtwork, circularMask: false);
			_ghostArtwork.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			ghostArtClipper.AddChild(_ghostArtwork);

			// Dark gradient overlay for text readability on drag ghost
			if (_cardGradientMaterial != null)
			{
				var ghostGradient = new ColorRect
				{
					Name = "GhostTextReadabilityGradient",
					MouseFilter = Control.MouseFilterEnum.Ignore,
					Material = _cardGradientMaterial
				};
				ghostGradient.SetAnchorsPreset(Control.LayoutPreset.FullRect);
				ghostArtClipper.AddChild(ghostGradient);
			}

			// Top-Left: Traits & Origins replica
			var traitsMargin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			traitsMargin.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
			traitsMargin.OffsetLeft = 8;
			traitsMargin.OffsetTop = 14;
			ghostLayout.AddChild(traitsMargin);

			_ghostTraitsVBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			_ghostTraitsVBox.AddThemeConstantOverride("separation", 4);
			traitsMargin.AddChild(_ghostTraitsVBox);

			// Bottom Bar: Name & Cost replica (Exact 28px height match)
			var ghostBottom = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			ghostBottom.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
			ghostBottom.OffsetTop = -28;
			ghostBottom.OffsetBottom = 0;
			var ghostBottomStyle = new StyleBoxFlat
			{
				DrawCenter = false,
				BgColor = Colors.Transparent,
				BorderWidthTop = 0,
				BorderWidthLeft = 0,
				BorderWidthRight = 0,
				BorderWidthBottom = 0,
				ContentMarginLeft = 8,
				ContentMarginRight = 8,
				ContentMarginTop = 0,
				ContentMarginBottom = 0
			};
			ghostBottom.AddThemeStyleboxOverride("panel", ghostBottomStyle);
			ghostLayout.AddChild(ghostBottom);

			var ghostHBox = new HBoxContainer
			{
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Alignment = BoxContainer.AlignmentMode.Center
			};
			ghostBottom.AddChild(ghostHBox);

			_ghostNameLabel = new Label
			{
				Text = "",
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				VerticalAlignment = VerticalAlignment.Center,
				ClipText = true,
				TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_ghostNameLabel.AddThemeFontSizeOverride("font_size", 14);
			ghostHBox.AddChild(_ghostNameLabel);

			_ghostCostLabel = new Label
			{
				Text = "",
				HorizontalAlignment = HorizontalAlignment.Right,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_ghostCostLabel.AddThemeFontSizeOverride("font_size", 14);
			_ghostCostLabel.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.3f));
			ghostHBox.AddChild(_ghostCostLabel);

			// 2px Crisp Tier Outline Overlay on Drag Ghost
			_ghostBorderOverlay = new Panel
			{
				Name = "GhostBorderOverlay",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_ghostBorderOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			var ghostBorderStyle = new StyleBoxFlat
			{
				DrawCenter = false,
				BorderColor = Colors.Transparent,
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 2
			};
			_ghostBorderOverlay.AddThemeStyleboxOverride("panel", ghostBorderStyle);
			ghostLayout.AddChild(_ghostBorderOverlay);

			// Circling Trail Upgrade Glow overlay for drag ghost preview
			_ghostGlowOverlay = new ColorRect
			{
				Name = "GhostUpgradeGlowOverlay",
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Visible = false
			};
			_ghostGlowOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			if (_upgradeTrailShader != null)
			{
				var ghostGlowMat = new ShaderMaterial { Shader = _upgradeTrailShader };
				ghostGlowMat.SetShaderParameter("rect_size", new Vector2(190, 152));
				_ghostGlowOverlay.Material = ghostGlowMat;
			}
			ghostLayout.AddChild(_ghostGlowOverlay);

			// Top-left star level indicator on drag ghost outline
			_ghostStarsHBox = new HBoxContainer
			{
				Name = "GhostStarsHBox",
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Alignment = BoxContainer.AlignmentMode.Begin
			};
			_ghostStarsHBox.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
			_ghostStarsHBox.OffsetLeft = 8;
			_ghostStarsHBox.OffsetTop = -7;
			_ghostStarsHBox.OffsetBottom = 9;
			_ghostStarsHBox.AddThemeConstantOverride("separation", 5);
			ghostLayout.AddChild(_ghostStarsHBox);

			_cardHoldLayer.AddChild(_dragGhostCard);
		}

		private void ShowDragGhost(int slotIndex)
		{
			if (slotIndex < 0 || slotIndex >= _offerings.Length) return;
			var off = _offerings[slotIndex];
			if (off == null || off.IsBought) return;

			int localId = GetLocalPlayerId();

			// Temporarily hide unit box in shop UI during dragging ("picking" effect)
			if (_cardPanels[slotIndex] != null)
			{
				_cardPanels[slotIndex].Modulate = new Color(1f, 1f, 1f, 0.0f);
			}

			_ghostArtwork.Texture = _cardArtworks[slotIndex].Texture;
			_ghostNameLabel.Text = off.UnitName;
			_ghostCostLabel.Text = $"🪙 {off.Cost}";

			Color tierBorder = _tierBorderColors[slotIndex];
			Color tierBg = _tierBgColors[slotIndex];
			_ghostCostLabel.AddThemeColorOverride("font_color", tierBorder);
			ApplyGhostCardStyle(tierBg, tierBorder, 2);

			// Replicate traits and origins on ghost preview
			foreach (Node child in _ghostTraitsVBox.GetChildren())
			{
				child.QueueFree();
			}
			foreach (Node child in _cardTraitsVBoxes[slotIndex].GetChildren())
			{
				if (child is Label srcLbl && srcLbl.Visible)
				{
					var ghostLbl = new Label
					{
						Text = srcLbl.Text,
						MouseFilter = Control.MouseFilterEnum.Ignore
					};
					ghostLbl.AddThemeFontSizeOverride("font_size", 14);
					ghostLbl.AddThemeColorOverride("font_color", new Color(0.95f, 0.95f, 0.95f));
					ghostLbl.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.95f));
					ghostLbl.AddThemeConstantOverride("shadow_offset_x", 1);
					ghostLbl.AddThemeConstantOverride("shadow_offset_y", 1);
					_ghostTraitsVBox.AddChild(ghostLbl);
				}
			}

			// Replicate upgrade stars and circling glow trail on ghost preview
			var glow = CheckUpgradeGlow(localId, off.UnitName);
			if (_ghostStarsHBox != null)
			{
				foreach (Node child in _ghostStarsHBox.GetChildren())
				{
					_ghostStarsHBox.RemoveChild(child);
					child.QueueFree();
				}

				if (glow == UpgradeGlowType.Gold)
				{
					PopulateUpgradeStars(_ghostStarsHBox, 3, new Color(1.0f, 0.96f, 0.70f), new Color(1.0f, 0.80f, 0.15f));
				}
				else if (glow == UpgradeGlowType.Silver)
				{
					PopulateUpgradeStars(_ghostStarsHBox, 2, new Color(0.96f, 0.98f, 1.0f), new Color(0.50f, 0.82f, 1.0f));
				}
			}

			if (_ghostGlowOverlay != null)
			{
				if (glow == UpgradeGlowType.Gold || glow == UpgradeGlowType.Silver)
				{
					_ghostGlowOverlay.Visible = true;
					var ghostMat = _ghostGlowOverlay.Material as ShaderMaterial;
					if (ghostMat != null)
					{
						if (glow == UpgradeGlowType.Gold)
						{
							ghostMat.SetShaderParameter("glow_color", new Color(1.0f, 0.84f, 0.18f, 1.0f));
							ghostMat.SetShaderParameter("speed", 0.35f);
						}
						else
						{
							ghostMat.SetShaderParameter("glow_color", new Color(0.85f, 0.92f, 1.0f, 1.0f));
							ghostMat.SetShaderParameter("speed", 0.30f);
						}
					}
				}
				else
				{
					_ghostGlowOverlay.Visible = false;
				}
			}

			_dragGhostCard.Visible = true;
			UpdateDragGhostPosition(GetViewport()?.GetMousePosition() ?? Vector2.Zero);
		}

		private void UpdateDragGhostPosition(Vector2 mousePos)
		{
			if (_dragGhostCard != null && _dragGhostCard.Visible)
			{
				_dragGhostCard.GlobalPosition = mousePos - new Vector2(95, 76);
			}
		}

		private void HideDragGhost()
		{
			if (_dragGhostCard != null)
			{
				_dragGhostCard.Visible = false;
			}
			if (_ghostGlowOverlay != null)
			{
				_ghostGlowOverlay.Visible = false;
			}
			if (_ghostStarsHBox != null)
			{
				foreach (Node child in _ghostStarsHBox.GetChildren())
				{
					child.QueueFree();
				}
			}
			InvalidateBoardCache();
			UpdateAllCardsAffordability();
			UpdateAllCardsUpgradeGlows();
		}

		public bool IsPointInsideShop(Vector2 screenPos)
		{
			if (!_isOpen || _mainTrayPanel == null || !GodotObject.IsInstanceValid(_mainTrayPanel) || !_mainTrayPanel.IsVisibleInTree())
				return false;

			if (_mainTrayPanel.GetGlobalRect().HasPoint(screenPos)) return true;
			if (_topTabsHBox != null && _topTabsHBox.IsVisibleInTree() && _topTabsHBox.GetGlobalRect().HasPoint(screenPos)) return true;
			return false;
		}

		public void ShowSellOverlay(UnitBase unit)
		{
			if (_sellOverlayPanel == null || _lblSellText == null) return;
			if (ItemAnvilDefinition.IsAnvil(unit))
			{
				_lblSellText.Text = HasActiveAnvilOffer
					? "Finish current item selection first"
					: "Sell Item Anvil (Choose 1 of 4 Tier-1 Items)";
			}
			else
			{
				int refund = unit != null ? unit.GetSellPrice() : 0;
				_lblSellText.Text = $"Sell unit for {refund} Gold";
			}
			_sellOverlayPanel.Visible = true;
		}

		public void HideSellOverlay()
		{
			if (_sellOverlayPanel != null)
			{
				_sellOverlayPanel.Visible = false;
			}
		}

		// Left action panel: Buy XP and Reroll (160x152, matches card height)
		private Control BuildCombinedActionSection()
		{
			var panel = new PanelContainer
			{
				CustomMinimumSize = new Vector2(160, 152),
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			var panelStyle = new StyleBoxFlat
			{
				BgColor = NeutralDarkBg,
				BorderColor = NeutralBorderColor,
				BorderWidthLeft = 1,
				BorderWidthTop = 1,
				BorderWidthRight = 1,
				BorderWidthBottom = 1,
				ContentMarginLeft = 0,
				ContentMarginTop = 0,
				ContentMarginRight = 0,
				ContentMarginBottom = 0
			};
			panel.AddThemeStyleboxOverride("panel", panelStyle);

			var vBox = new VBoxContainer
			{
				Alignment = BoxContainer.AlignmentMode.Begin,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			vBox.AddThemeConstantOverride("separation", 4);
			panel.AddChild(vBox);

			// 1. Buy XP Button (Top) - Exactly 74px height (74 + 4 + 74 = 152px)
			_btnBuyXp = new Button
			{
				CustomMinimumSize = new Vector2(160, 74),
				SizeFlagsVertical = Control.SizeFlags.ExpandFill,
				FocusMode = Control.FocusModeEnum.None
			};
			ApplyActionButtonStyle(_btnBuyXp, new Color(0.08f, 0.14f, 0.22f, 0.95f), new Color(0.20f, 0.36f, 0.52f, 0.90f));
			_btnBuyXp.Pressed += TryBuyXp;
			vBox.AddChild(_btnBuyXp);

			var xpContent = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			xpContent.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			xpContent.AddThemeConstantOverride("margin_left", UiTokens.GetSize(xpContent, UiTokens.SpaceSm));
			xpContent.AddThemeConstantOverride("margin_right", UiTokens.GetSize(xpContent, UiTokens.SpaceSm));
			_btnBuyXp.AddChild(xpContent);

			var xpHBox = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			xpContent.AddChild(xpHBox);

			var xpTextVBox = new VBoxContainer
			{
				Alignment = BoxContainer.AlignmentMode.Center,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			xpTextVBox.AddThemeConstantOverride("separation", 2);
			xpHBox.AddChild(xpTextVBox);

			var lblBuyXpTitle = new Label
			{
				Text = "Buy XP [F]",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			lblBuyXpTitle.AddThemeFontSizeOverride("font_size", 14);
			lblBuyXpTitle.AddThemeColorOverride("font_color", new Color(0.85f, 0.88f, 0.95f));
			xpTextVBox.AddChild(lblBuyXpTitle);

			_lblBuyXpCost = new Label
			{
				Text = "🪙 4",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_lblBuyXpCost.AddThemeFontSizeOverride("font_size", 13);
			_lblBuyXpCost.AddThemeColorOverride("font_color", new Color(0.95f, 0.90f, 0.75f));
			xpTextVBox.AddChild(_lblBuyXpCost);

			var xpIcon = new Label
			{
				Text = "▲",
				HorizontalAlignment = HorizontalAlignment.Right,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			xpIcon.AddThemeFontSizeOverride("font_size", 16);
			xpIcon.AddThemeColorOverride("font_color", new Color(0.20f, 0.75f, 0.95f));
			xpHBox.AddChild(xpIcon);

			// 2. Reroll Button (Bottom) - Exactly 74px height (74 + 4 + 74 = 152px)
			_btnReroll = new Button
			{
				CustomMinimumSize = new Vector2(160, 74),
				SizeFlagsVertical = Control.SizeFlags.ExpandFill,
				FocusMode = Control.FocusModeEnum.None
			};
			ApplyActionButtonStyle(_btnReroll, new Color(0.14f, 0.10f, 0.06f, 0.95f), new Color(0.48f, 0.36f, 0.18f, 0.90f));
			_btnReroll.Pressed += TryReroll;
			vBox.AddChild(_btnReroll);

			var rrContent = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			rrContent.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			rrContent.AddThemeConstantOverride("margin_left", UiTokens.GetSize(rrContent, UiTokens.SpaceSm));
			rrContent.AddThemeConstantOverride("margin_right", UiTokens.GetSize(rrContent, UiTokens.SpaceSm));
			_btnReroll.AddChild(rrContent);

			var rrHBox = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			rrContent.AddChild(rrHBox);

			var rrTextVBox = new VBoxContainer
			{
				Alignment = BoxContainer.AlignmentMode.Center,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			rrTextVBox.AddThemeConstantOverride("separation", 2);
			rrHBox.AddChild(rrTextVBox);

			var lblRerollTitle = new Label
			{
				Text = "Reroll [D]",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			lblRerollTitle.AddThemeFontSizeOverride("font_size", 14);
			lblRerollTitle.AddThemeColorOverride("font_color", new Color(0.85f, 0.88f, 0.95f));
			rrTextVBox.AddChild(lblRerollTitle);

			_lblRerollCost = new Label
			{
				Text = "🪙 2",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_lblRerollCost.AddThemeFontSizeOverride("font_size", 13);
			_lblRerollCost.AddThemeColorOverride("font_color", new Color(0.95f, 0.90f, 0.75f));
			rrTextVBox.AddChild(_lblRerollCost);

			var rrIcon = new Label
			{
				Text = "↺",
				HorizontalAlignment = HorizontalAlignment.Right,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			rrIcon.AddThemeFontSizeOverride("font_size", 16);
			rrIcon.AddThemeColorOverride("font_color", new Color(0.95f, 0.65f, 0.20f));
			rrHBox.AddChild(rrIcon);

			return panel;
		}

		// Champion Shop Cards (Full box clickable & draggable, 190x152, 5:4 ratio)
		private Control BuildShopCard(int slotIndex)
		{
			var cardPanel = new PanelContainer
			{
				Name = $"ShopCard_{slotIndex}",
				CustomMinimumSize = new Vector2(190, 152),
				ClipContents = false,
				FocusMode = Control.FocusModeEnum.None,
				MouseFilter = Control.MouseFilterEnum.Stop
			};
			var cardStyle = new StyleBoxFlat
			{
				BgColor = new Color(0.07f, 0.09f, 0.12f, 0.96f),
				DrawCenter = true,
				ContentMarginLeft = 0, ContentMarginTop = 0, ContentMarginRight = 0, ContentMarginBottom = 0
			};
			cardPanel.AddThemeStyleboxOverride("panel", cardStyle);
			_cardPanels[slotIndex] = cardPanel;

			var cardControl = new Control
			{
				Name = "CardLayout",
				ClipContents = false,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			cardControl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			cardPanel.AddChild(cardControl);

			// Clips artwork and gradient to the 190x152 card rect
			var artClipper = new Control
			{
				Name = "ArtworkClipper",
				ClipContents = true,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			artClipper.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			cardControl.AddChild(artClipper);

			// 1. Artwork - Full Vivid Color (No darkening tint, KeepAspectCovered)
			var artwork = new TextureRect
			{
				Name = "Artwork",
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Modulate = Colors.White
			};
			ScaleAdaptiveRenderOptimizer.ApplyToUiIcon(artwork, circularMask: false);
			artwork.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			artClipper.AddChild(artwork);
			_cardArtworks[slotIndex] = artwork;

			// 1b. Dark gradient overlay for text readability
			if (_cardGradientMaterial != null)
			{
				var gradientOverlay = new ColorRect
				{
					Name = "TextReadabilityGradient",
					MouseFilter = Control.MouseFilterEnum.Ignore,
					Material = _cardGradientMaterial
				};
				gradientOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
				artClipper.AddChild(gradientOverlay);
			}

			// 2. Top-Left: Traits & Origins text column (Pure text, no dots, no containers)
			var traitsMargin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			traitsMargin.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
			traitsMargin.OffsetLeft = 8;
			traitsMargin.OffsetTop = 14;
			cardControl.AddChild(traitsMargin);

			var traitsVBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			traitsVBox.AddThemeConstantOverride("separation", 4);
			traitsMargin.AddChild(traitsVBox);
			_cardTraitsVBoxes[slotIndex] = traitsVBox;

			// 3. Bottom bar (28px): unit name left, cost right
			var bottomBarMargin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			bottomBarMargin.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
			bottomBarMargin.OffsetTop = -28;
			bottomBarMargin.OffsetBottom = 0;
			cardControl.AddChild(bottomBarMargin);

			var bottomPanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
			var bottomStyle = new StyleBoxFlat
			{
				DrawCenter = false,
				BgColor = Colors.Transparent,
				BorderWidthTop = 0,
				BorderWidthLeft = 0,
				BorderWidthRight = 0,
				BorderWidthBottom = 0,
				ContentMarginLeft = 8,
				ContentMarginRight = 8,
				ContentMarginTop = 0,
				ContentMarginBottom = 0
			};
			bottomPanel.AddThemeStyleboxOverride("panel", bottomStyle);
			bottomBarMargin.AddChild(bottomPanel);
			_cardBottomPanels[slotIndex] = bottomPanel;

			var bottomHBox = new HBoxContainer
			{
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Alignment = BoxContainer.AlignmentMode.Center
			};
			bottomPanel.AddChild(bottomHBox);

			var nameLabel = new Label
			{
				Text = "Hero",
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				VerticalAlignment = VerticalAlignment.Center,
				ClipText = true,
				TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			nameLabel.AddThemeFontSizeOverride("font_size", 14);
			bottomHBox.AddChild(nameLabel);
			_cardNameLabels[slotIndex] = nameLabel;

			var costLabel = new Label
			{
				Text = "🪙 1",
				HorizontalAlignment = HorizontalAlignment.Right,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			costLabel.AddThemeFontSizeOverride("font_size", 14);
			costLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(costLabel, UiTokens.AccentGold));
			bottomHBox.AddChild(costLabel);
			_cardCostLabels[slotIndex] = costLabel;

			// 4. Sold Overlay view (shown when slot is bought)
			var soldPanel = new PanelContainer
			{
				Name = "SoldPanel",
				Visible = false,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			soldPanel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			var soldStyle = new StyleBoxFlat
			{
				BgColor = new Color(0.03f, 0.04f, 0.06f, 0.85f),
				BorderColor = new Color(0.12f, 0.16f, 0.22f, 0.6f),
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1
			};
			soldPanel.AddThemeStyleboxOverride("panel", soldStyle);
			cardControl.AddChild(soldPanel);
			_cardSoldPanels[slotIndex] = soldPanel;

			// 5. 2px tier outline overlay above artwork and footer
			var borderOverlay = new Panel
			{
				Name = "BorderOverlay",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			borderOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			var borderStyle = new StyleBoxFlat
			{
				DrawCenter = false,
				BorderColor = Colors.Transparent,
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 2
			};
			borderOverlay.AddThemeStyleboxOverride("panel", borderStyle);
			cardControl.AddChild(borderOverlay);
			_cardBorderOverlays[slotIndex] = borderOverlay;

			// 6. Upgrade Circling Trail Glow Overlay (Silver for 2-star, Gold for 3-star)
			var glowOverlay = new ColorRect
			{
				Name = "UpgradeGlowOverlay",
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Visible = false
			};
			glowOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			if (_upgradeTrailShader != null)
			{
				var trailMat = new ShaderMaterial { Shader = _upgradeTrailShader };
				trailMat.SetShaderParameter("rect_size", new Vector2(190, 152));
				glowOverlay.Material = trailMat;
			}
			cardControl.AddChild(glowOverlay);
			_cardGlowOverlays[slotIndex] = glowOverlay;

			// 7. Top-left star level indicator on top outline
			var starsContainer = new HBoxContainer
			{
				Name = "StarsHBox",
				MouseFilter = Control.MouseFilterEnum.Ignore,
				Alignment = BoxContainer.AlignmentMode.Begin
			};
			starsContainer.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
			starsContainer.OffsetLeft = 8; // Aligned with left of texts
			starsContainer.OffsetTop = -7; // Exactly centered on 2px top outline (center y = 1.0px)
			starsContainer.OffsetBottom = 9;
			starsContainer.AddThemeConstantOverride("separation", 5);
			cardControl.AddChild(starsContainer);
			_cardStarsHBoxes[slotIndex] = starsContainer;

			// 8. Connect Drag & Click interaction + Hover Highlight (2px constant outline)
			int idx = slotIndex;
			cardPanel.GuiInput += (@event) => HandleCardGuiInput(idx, @event);
			cardPanel.MouseEntered += () => OnCardHover(idx, true);
			cardPanel.MouseExited += () => OnCardHover(idx, false);

			return cardPanel;
		}

		private void OnCardHover(int slotIndex, bool isHover)
		{
			if (IsHoldingCard) return;
			if (slotIndex < 0 || slotIndex >= _offerings.Length) return;
			var off = _offerings[slotIndex];
			if (off == null || off.IsBought) return;

			int localId = GetLocalPlayerId();
			var pLocal = PlayerManager.Instance?.GetPlayer(localId);
			int playerGold = pLocal?.Gold ?? 0;
			bool canAfford = playerGold >= off.Cost;

			if (isHover && canAfford)
			{
				// Brighten border and background glow while keeping 2px outline
				Color glowBorder = _tierBorderColors[slotIndex].Lightened(0.50f);
				Color hoverBg = _tierBgColors[slotIndex].Lightened(0.12f);
				ApplyCardStyle(slotIndex, hoverBg, glowBorder, 2);
			}
			else
			{
				ApplyCardStyle(slotIndex, _tierBgColors[slotIndex], _tierBorderColors[slotIndex], 2);
			}
		}

		private void HandleCardGuiInput(int slotIndex, InputEvent @event)
		{
			if (IsHoldingCard || HasActiveAnvilOffer) return;
			if (slotIndex < 0 || slotIndex >= _offerings.Length) return;
			var off = _offerings[slotIndex];
			if (off == null || off.IsBought) return;

			if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
			{
				if (mb.Pressed)
				{
					int localId = GetLocalPlayerId();
					var pLocal = PlayerManager.Instance?.GetPlayer(localId);
					int playerGold = pLocal?.Gold ?? 0;
					if (playerGold < off.Cost)
					{
						GameChatLog.NeedGold(off.Cost, playerGold);
						return;
					}

					_activeDragSlot = slotIndex;
					_dragStartPos = mb.GlobalPosition;
					_isDragActive = false;
					_hasDraggedOutside = false;
					_cardHoldShield.Show();
					SetProcess(true);
					SynergyUI.Instance?.SetShopInteraction(true);
					ItemInventoryUI.Instance?.HideForShopHold();
				}
			}
		}

		private VSeparator CreateVerticalSeparator()
		{
			var sep = new VSeparator { MouseFilter = Control.MouseFilterEnum.Ignore };
			var style = new StyleBoxLine
			{
				Color = new Color(0.25f, 0.35f, 0.48f, 0.45f),
				Vertical = true,
				Thickness = 1
			};
			sep.AddThemeStyleboxOverride("separator", style);
			return sep;
		}

		public void ToggleLock()
		{
			if (HasActiveAnvilOffer || CombatSimulationController.Instance?.IsOpeningStage == true) return;
			int localId = GetLocalPlayerId();
			if (PlayerManager.Instance?.IsSpectatingOnly(localId) == true) return;

			var net = MoeChess.Network.NetworkManager.Instance;
			if (net != null && net.IsConnectedToGame)
			{
				if (net.IsHost) net.HostToggleShopLock(localId);
				else net.RequestShopLock();
				return;
			}

			_isLocked = !_isLocked;
			RefreshLockButton();
			GameChatLog.ShopLock(_isLocked);
		}

		private void RefreshLockButton()
		{
			if (_btnLock == null) return;
			_btnLock.Text = _isLocked ? "🔒" : "🔓";
			_btnLock.AddThemeColorOverride("font_color", _isLocked ? UiTokens.GetColor(_btnLock, UiTokens.AccentGold) : UiTokens.GetColor(_btnLock, UiTokens.TextSecondary));
		}

		public void RerollShop(bool free = false)
		{
			if (!free && (HasActiveAnvilOffer || CombatSimulationController.Instance?.IsOpeningStage == true)) return;
			int localId = GetLocalPlayerId();
			var pm = PlayerManager.Instance;
			if (pm?.IsSpectatingOnly(localId) == true) return;
			var pLocal = pm?.GetPlayer(localId);

			var net = MoeChess.Network.NetworkManager.Instance;
			if (net != null && net.IsConnectedToGame)
			{
				// Host owns offers. Clients only send the intent.
				if (net.IsHost) net.HostSetShop(localId, charge: !free, broadcast: true);
				else if (!free) net.RequestShopReroll();
				return;
			}

			if (!free && pLocal != null)
			{
				if (!GameActions.SpendGold(localId, 2, "REROLL"))
				{
					GameChatLog.NeedRerollGold();
					return;
				}
				MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(localId);
			}

			// Roll 5 new offerings dynamically using level-based tier odds
			int level = pLocal?.Level ?? 1;
			for (int i = 0; i < 5; i++)
			{
				var chosen = RollUnitForLevel(level);
				if (chosen == null) continue;
				_offerings[i] = new ShopCardOffering
				{
					UnitName = chosen.Name,
					Cost = chosen.Cost,
					Origins = chosen.Origins != null ? string.Join(", ", chosen.Origins) : "",
					Traits = chosen.Traits != null ? string.Join(", ", chosen.Traits) : "",
					IsBought = false
				};
			}

			RefreshOfferingsUI();
			RefreshEconomyState(updateCards: false);
			GameplayEvents.EmitShopRerolled(localId);
		}

		private void TryReroll() => RerollShop(free: false);

		public void TryBuyXp()
		{
			if (HasActiveAnvilOffer) return;
			int localId = GetLocalPlayerId();
			if (PlayerManager.Instance?.IsSpectatingOnly(localId) == true) return;

			var net = MoeChess.Network.NetworkManager.Instance;
			if (net != null && net.IsConnectedToGame && !net.IsHost)
			{
				net.RequestShopBuyXp();
				return;
			}

			if (GameActions.BuyXp(localId))
			{
				net?.BroadcastPlayerStats(localId, force: true);
				RefreshEconomyState();
			}
		}

		public bool TryBuySlot(int slotIndex)
		{
			if (HasActiveAnvilOffer || CombatSimulationController.Instance?.IsOpeningStage == true) return false;
			int localId = GetLocalPlayerId();
			if (PlayerManager.Instance?.IsSpectatingOnly(localId) == true) return false;

			var net = MoeChess.Network.NetworkManager.Instance;
			if (net != null && net.IsConnectedToGame && !net.IsHost)
			{
				net.RequestShopBuy(slotIndex);
				return true;
			}

			return GameActions.BuyShopSlot(localId, slotIndex);
		}

		public bool ExecuteBuySlotTransaction(int slotIndex)
			=> BuySlotForPlayer(GetLocalPlayerId(), slotIndex);

		public bool BuySlotForPlayer(int playerId, int slotIndex)
		{
			if (playerId == GetLocalPlayerId())
			{
				return ExecuteBuySlotTransactionForPlayer(playerId, slotIndex, _offerings);
			}

			var p = PlayerManager.Instance?.GetPlayer(playerId);
			if (p == null || p.ShopOffers == null || slotIndex < 0 || slotIndex >= p.ShopOffers.Length) return false;
			if (p.ShopBought != null && slotIndex < p.ShopBought.Length && p.ShopBought[slotIndex]) return false;

			var offers = new ShopCardOffering[p.ShopOffers.Length];
			for (int i = 0; i < p.ShopOffers.Length; i++)
			{
				string uName = p.ShopOffers[i];
				if (string.IsNullOrEmpty(uName)) continue;
				var data = GameDatabase.GetUnit(uName) ?? UnitRegistry.Get(uName);
				if (data == null) continue;
				offers[i] = new ShopCardOffering
				{
					UnitName = data.Name,
					Cost = data.Cost,
					Origins = data.Origins != null ? string.Join(", ", data.Origins) : "",
					Traits = data.Traits != null ? string.Join(", ", data.Traits) : "",
					IsBought = (p.ShopBought != null && i < p.ShopBought.Length) && p.ShopBought[i]
				};
			}

			return ExecuteBuySlotTransactionForPlayer(playerId, slotIndex, offers);
		}

		// Executes a shop buy for any player (used by host for client intents).
		public bool ExecuteBuySlotTransactionForPlayer(int playerId, int slotIndex, ShopCardOffering[] offers)
		{
			if (CombatSimulationController.Instance?.IsOpeningStage == true) return false;
			if (offers == null || slotIndex < 0 || slotIndex >= offers.Length) return false;
			var offering = offers[slotIndex];
			var pm = PlayerManager.Instance;
			var player = pm?.GetPlayer(playerId);
			if (offering == null || offering.IsBought || player == null || pm.IsSpectatingOnly(playerId)) return false;

			bool visiting = pm.HasDeployedVisitorBench(playerId);
			int boardId = visiting ? pm.GetMatchForPlayer(playerId).HostPlayerId : playerId;
			var board = pm.GetBoard(boardId);
			var bench = visiting ? board?.EnemyBench : board?.PlayerBench;
			if (bench == null || board.UnitsContainer == null) return false;

			int emptySlot = (int)bench.Call("find_empty_slot");
			var (oneStarCount, twoStarCount) = GetBoardUnitCounts(playerId, offering.UnitName);
			int secondSlot = -1;
			if (emptySlot < 0 && SimulateUpgrade(oneStarCount, twoStarCount, 1) == UpgradeGlowType.None)
			{
				// A bulk purchase can complete a trio with an existing copy.
				if (oneStarCount > 0 && SimulateUpgrade(oneStarCount, twoStarCount, 2) != UpgradeGlowType.None)
				{
					for (int i = 0; i < offers.Length; i++)
					{
						if (i == slotIndex || offers[i] is not { IsBought: false } choice
							|| !IsSameUnit(choice.UnitName, offering.UnitName)) continue;
						secondSlot = i;
						break;
					}
				}
				if (secondSlot < 0)
				{
					GameChatLog.BenchFull();
					return false;
				}
			}

			int totalCost = offering.Cost + (secondSlot >= 0 ? offers[secondSlot].Cost : 0);
			if (player.Gold < totalCost)
			{
				GameChatLog.NeedGold(totalCost, player.Gold);
				return false;
			}

			var definition = GameDatabase.GetUnit(offering.UnitName) ?? UnitRegistry.Get(offering.UnitName);
			if (definition == null || string.IsNullOrEmpty(definition.ScenePath)) return false;
			var scene = MoeChess.Common.ResourceCache.GetScene(definition.ScenePath);
			if (scene == null) return false;
			int quantity = secondSlot >= 0 ? 2 : 1;
			var network = MoeChess.Network.NetworkManager.Instance;
			if (network != null && !network.TryTakeShopCopies(definition.Name, quantity)) return false;

			GameActions.SpendGold(playerId, totalCost, "BUY_UNIT");
			offering.IsBought = true;
			if (secondSlot >= 0) offers[secondSlot].IsBought = true;
			InvalidateBoardCache();

			var boughtUnits = new UnitBase[quantity];
			for (int index = 0; index < quantity; index++)
			{
				var unit = scene.Instantiate<UnitBase>();
				boughtUnits[index] = unit;
				unit.UnitName = definition.Name;
				unit.Cost = definition.Cost;
				unit.OwningPlayerNumber = playerId;
				unit.OwningPlayerName = player.Name;
				unit.IsEnemyUnit = visiting;
				unit.BoardId = boardId;
				unit.CurrentState = UnitState.Benched;
				unit.BenchSlotIndex = -1;
				board.UnitsContainer.AddChild(unit);

				if (emptySlot >= 0 && (bool)bench.Call("bench_unit", emptySlot, unit))
				{
					unit.BenchSlotIndex = emptySlot;
					unit.RestingPosition = unit.GlobalPosition;
					if (visiting) unit.SetFacingNorth(); else unit.SetFacingSouth();
					emptySlot = (int)bench.Call("find_empty_slot");
				}
				else
				{
					unit.Visible = false;
				}
			}

			UnitLevelManager.CheckAndCombine(GetTree().CurrentScene ?? GetTree().Root, playerId);
			int paid = totalCost;
			for (int index = 0; index < boughtUnits.Length; index++)
			{
				var unit = boughtUnits[index];
				var boughtOffer = offers[index == 0 ? slotIndex : secondSlot];
				if (!unit.IsQueuedForDeletion() && unit.BenchSlotIndex < 0)
				{
					emptySlot = (int)bench.Call("find_empty_slot");
					if (emptySlot >= 0 && (bool)bench.Call("bench_unit", emptySlot, unit))
					{
						unit.Visible = true;
						unit.BenchSlotIndex = emptySlot;
						unit.RestingPosition = unit.GlobalPosition;
						if (visiting) unit.SetFacingNorth(); else unit.SetFacingSouth();
					}
					else
					{
						unit.QueueFree();
						boughtOffer.IsBought = false;
						paid -= boughtOffer.Cost;
						player.Gold += boughtOffer.Cost;
						if (network?.IsConnectedToGame == true) network.ReturnUnitToPool(definition.Name);
						continue;
					}
				}
				GameplayEvents.EmitUnitBought(playerId, unit, boughtOffer.Cost);
			}
			MarkOffersBought(player, offers);
			if (paid > 0) GameChatLog.Purchased(offering.UnitName, paid, player.Gold);
			GameActions.NotifyBoardStateChanged(playerId);
			if (playerId == GetLocalPlayerId()) RefreshOfferingsUI();
			return paid > 0;
		}

		private void MarkOffersBought(PlayerData player, ShopCardOffering[] offers)
		{
			if (player == null || offers == null) return;
			if (player.ShopBought == null || player.ShopBought.Length != offers.Length)
				player.ShopBought = new bool[offers.Length];
			for (int i = 0; i < offers.Length && i < player.ShopBought.Length; i++)
			{
				if (offers[i] != null && offers[i].IsBought)
					player.ShopBought[i] = true;
			}
			MoeChess.Network.NetworkManager.Instance?.BroadcastShopState(player.Id);
		}

		public void PushLocalShopToNetwork()
		{
			int localId = GetLocalPlayerId();
			var p = PlayerManager.Instance?.GetPlayer(localId);
			if (p == null) return;
			p.ShopOffers = new string[5];
			p.ShopBought = new bool[5];
			for (int i = 0; i < 5; i++)
			{
				p.ShopOffers[i] = _offerings[i]?.UnitName ?? "";
				p.ShopBought[i] = _offerings[i]?.IsBought ?? false;
			}
			p.ShopLocked = _isLocked;
		}

		public void ApplyOfferingsFromData(string[] unitNames, bool[] bought, bool locked)
		{
			if (unitNames == null) return;
			for (int i = 0; i < 5; i++)
			{
				string name = i < unitNames.Length ? unitNames[i] : "";
				if (string.IsNullOrEmpty(name))
				{
					_offerings[i] = null;
					continue;
				}
				var data = GameDatabase.GetUnit(name) ?? UnitRegistry.Get(name);
				if (data != null)
				{
					_offerings[i] = new ShopCardOffering
					{
						UnitName = data.Name,
						Cost = data.Cost,
						Origins = data.Origins != null ? string.Join(", ", data.Origins) : "",
						Traits = data.Traits != null ? string.Join(", ", data.Traits) : "",
						IsBought = (bought != null && i < bought.Length) && bought[i]
					};
				}
			}
			_isLocked = locked;
			RefreshLockButton();
			RefreshOfferingsUI();
			RefreshEconomyState(updateCards: false);
		}

		public void InvalidateBoardCache()
		{
			_boardCountsCache.Clear();
			_boardCountsCacheFrame = ulong.MaxValue;
			_benchSlotCacheFrame = ulong.MaxValue;
			_cachedEmptySlot = -1;
		}

		private readonly Dictionary<string, Texture2D> _portraitCache = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _negativePortraitCache = new(StringComparer.OrdinalIgnoreCase);
		private ulong _boardCountsCacheFrame = ulong.MaxValue;
		private readonly Dictionary<(int PlayerId, string UnitName, bool FieldsLocked), (int count1Star, int count2Star)> _boardCountsCache = new();
		private ulong _benchSlotCacheFrame = ulong.MaxValue;
		private int _cachedEmptySlot = -1;

		private Texture2D EnsureMipmappedTexture(Texture2D tex, string cacheKey)
		{
			if (tex == null) return null;
			if (!string.IsNullOrEmpty(cacheKey) && _portraitCache.TryGetValue(cacheKey, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
			{
				return cached;
			}
			try
			{
				var img = tex.GetImage();
				if (img != null)
				{
					if (!img.HasMipmaps())
					{
						img.GenerateMipmaps();
					}
					var smoothTex = ImageTexture.CreateFromImage(img);
					if (smoothTex != null)
					{
						tex = smoothTex;
					}
				}
			}
			catch { }
			if (!string.IsNullOrEmpty(cacheKey))
			{
				_portraitCache[cacheKey] = tex;
			}
			return tex;
		}

		internal Texture2D GetUnitPortrait(string unitName)
		{
			if (string.IsNullOrEmpty(unitName) || _negativePortraitCache.Contains(unitName)) return null;

			if (_portraitCache.TryGetValue(unitName, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
			{
				return cached;
			}

			// Try explicit unit icon path
			var unitData = GameDatabase.GetUnit(unitName) ?? UnitRegistry.Get(unitName);
			if (MoeChess.Common.ResourceCache.Exists(unitData?.IconPath))
			{
				var tex = GD.Load<Texture2D>(unitData.IconPath);
				if (tex != null)
				{
					var ensured = EnsureMipmappedTexture(tex, unitData.IconPath);
					_portraitCache[unitName] = ensured;
					return ensured;
				}
			}

			// Try ability icon path
			string abilityIcon = "";
			if (unitData != null && unitData.AbilityId > 0)
			{
				if (UnitAbilities.TryGetDefinition(unitData.AbilityId, out var abilityDef) && !string.IsNullOrEmpty(abilityDef.Icon))
				{
					abilityIcon = abilityDef.Icon;
				}
				else
				{
					var abData = GameDatabase.GetAbility(unitData.AbilityId);
					if (abData != null && !string.IsNullOrEmpty(abData.Icon))
					{
						abilityIcon = abData.Icon;
					}
				}
			}

			if (!string.IsNullOrEmpty(abilityIcon))
			{
				string lowerUnit = unitName.ToLowerInvariant();
				string[] iconPaths = {
					$"res://assets/icons/{abilityIcon}",
					$"res://assets/characters/{lowerUnit}/textures/{abilityIcon}",
					$"res://assets/characters/{lowerUnit}/{abilityIcon}"
				};
				foreach (var p in iconPaths)
				{
					if (ResourceLoader.Exists(p))
					{
						var tex = GD.Load<Texture2D>(p);
						if (tex != null)
						{
							var ensured = EnsureMipmappedTexture(tex, p);
							_portraitCache[unitName] = ensured;
							return ensured;
						}
					}
				}
			}

			// Try candidate naming paths
			string lower = unitName.ToLowerInvariant();
			string firstWord = lower.Split(' ')[0];
			string[] candidates = {
				$"res://assets/icons/{lower}.png",
				$"res://assets/icons/{lower}.jpg",
				$"res://assets/icons/{lower}.jpeg",
				$"res://assets/icons/{firstWord}.png",
				$"res://assets/icons/{firstWord}.jpg",
				$"res://assets/icons/{firstWord}.jpeg",
				$"res://assets/icons/{lower}_icon.png",
				$"res://assets/icons/{firstWord}_icon.png",
				$"res://assets/characters/{lower}/textures/{lower}_icon.png",
				$"res://assets/characters/{firstWord}/textures/{firstWord}_icon.png",
				$"res://assets/characters/{lower}/{lower}_icon.png"
			};
			foreach (var path in candidates)
			{
				if (ResourceLoader.Exists(path))
				{
					var tex = GD.Load<Texture2D>(path);
					if (tex != null)
					{
						var ensured = EnsureMipmappedTexture(tex, path);
						_portraitCache[unitName] = ensured;
						return ensured;
					}
				}
			}
			_negativePortraitCache.Add(unitName);
			return null;
		}

		private void RefreshOfferingsUI()
		{
			int localId = GetLocalPlayerId();
			var pLocal = PlayerManager.Instance?.GetPlayer(localId);
			int playerGold = pLocal?.Gold ?? 0;

			for (int i = 0; i < 5; i++)
			{
				var off = _offerings[i];
				if (off == null) continue;

				if (off.IsBought)
				{
					if (_cardGlowOverlays[i] != null) _cardGlowOverlays[i].Visible = false;
					if (_cardStarsHBoxes[i] != null)
					{
						foreach (Node child in _cardStarsHBoxes[i].GetChildren())
							if (child is CanvasItem ci) ci.Visible = false;
					}
					_cardSoldPanels[i].Visible = true;
					_cardNameLabels[i].Text = "";
					_cardCostLabels[i].Text = "";
					_cardArtworks[i].Visible = false;
					if (_cardTraitsVBoxes[i] != null)
					{
						foreach (Node child in _cardTraitsVBoxes[i].GetChildren())
							if (child is CanvasItem ci) ci.Visible = false;
					}
					ApplyCardStyle(i, new Color(0.03f, 0.04f, 0.06f, 0.85f), new Color(0.12f, 0.16f, 0.22f, 0.6f), 1);
				}
				else
				{
					_cardSoldPanels[i].Visible = false;
					_cardArtworks[i].Visible = true;

					// Load portrait if available
					var portrait = GetUnitPortrait(off.UnitName);
					_cardArtworks[i].Texture = portrait;

					_cardNameLabels[i].Text = off.UnitName;
					_cardCostLabels[i].Text = $"🪙 {off.Cost}";

					// Cost-based Tier Colors
					Color tierBorderColor = off.Cost switch
					{
						1 => UiTokens.GetColor(_cardCostLabels[i], UiTokens.Tier1),
						2 => UiTokens.GetColor(_cardCostLabels[i], UiTokens.Tier2),
						3 => UiTokens.GetColor(_cardCostLabels[i], UiTokens.Tier3),
						4 => UiTokens.GetColor(_cardCostLabels[i], UiTokens.Tier4),
						_ => UiTokens.GetColor(_cardCostLabels[i], UiTokens.Tier5)
					};

					Color tierBgColor = off.Cost switch
					{
						1 => new Color(0.07f, 0.09f, 0.12f, 0.96f),
						2 => new Color(0.05f, 0.12f, 0.08f, 0.96f),
						3 => new Color(0.06f, 0.10f, 0.18f, 0.96f),
						4 => new Color(0.12f, 0.07f, 0.18f, 0.96f),
						_ => new Color(0.18f, 0.12f, 0.05f, 0.96f)
					};

					_tierBorderColors[i] = tierBorderColor;
					_tierBgColors[i] = tierBgColor;

					_cardCostLabels[i].AddThemeColorOverride("font_color", tierBorderColor);
					ApplyCardStyle(i, tierBgColor, tierBorderColor, 2);

					var badges = new List<string>();
					if (!string.IsNullOrEmpty(off.Origins))
					{
						foreach (var o in off.Origins.Split(','))
						{
							string trimmed = o.Trim();
							if (!string.IsNullOrEmpty(trimmed) && trimmed != "-" && trimmed != "None") badges.Add(trimmed);
						}
					}
					if (!string.IsNullOrEmpty(off.Traits))
					{
						foreach (var t in off.Traits.Split(','))
						{
							string trimmed = t.Trim();
							if (!string.IsNullOrEmpty(trimmed) && trimmed != "-" && trimmed != "None") badges.Add(trimmed);
						}
					}

					var existingBadges = _cardTraitsVBoxes[i].GetChildren();
					for (int b = 0; b < badges.Count; b++)
					{
						Label badgeLbl;
						if (b < existingBadges.Count && existingBadges[b] is Label existing)
						{
							badgeLbl = existing;
							badgeLbl.Visible = true;
						}
						else
						{
							badgeLbl = new Label
							{
								MouseFilter = Control.MouseFilterEnum.Ignore
							};
							badgeLbl.AddThemeFontSizeOverride("font_size", 14);
							badgeLbl.AddThemeColorOverride("font_color", new Color(0.95f, 0.95f, 0.95f));
							badgeLbl.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.95f));
							badgeLbl.AddThemeConstantOverride("shadow_offset_x", 1);
							badgeLbl.AddThemeConstantOverride("shadow_offset_y", 1);
							_cardTraitsVBoxes[i].AddChild(badgeLbl);
						}
						badgeLbl.Text = badges[b];
					}
					for (int b = badges.Count; b < existingBadges.Count; b++)
					{
						if (existingBadges[b] is CanvasItem ci) ci.Visible = false;
					}
				}
			}

			InvalidateBoardCache();
			UpdateAllCardsAffordability();
			UpdateAllCardsUpgradeGlows();
		}

		public void UpdateCardUpgradeGlow(int slotIndex)
		{
			if (slotIndex < 0 || slotIndex >= _offerings.Length) return;
			var off = _offerings[slotIndex];
			if (off == null || off.IsBought)
			{
				if (_cardGlowOverlays[slotIndex] != null) _cardGlowOverlays[slotIndex].Visible = false;
				if (_cardStarsHBoxes[slotIndex] != null)
				{
					foreach (Node child in _cardStarsHBoxes[slotIndex].GetChildren())
						if (child is CanvasItem ci) ci.Visible = false;
				}
				return;
			}

			int localId = GetLocalPlayerId();
			var glow = CheckUpgradeGlow(localId, off.UnitName);
			if (_cardGlowOverlays[slotIndex] != null)
			{
				if (glow == UpgradeGlowType.Gold)
				{
					_cardGlowOverlays[slotIndex].Visible = true;
					var mat = _cardGlowOverlays[slotIndex].Material as ShaderMaterial;
					mat?.SetShaderParameter("glow_color", new Color(1.0f, 0.84f, 0.18f, 1.0f));
					mat?.SetShaderParameter("speed", 0.35f);
					PopulateUpgradeStars(_cardStarsHBoxes[slotIndex], 3, new Color(1.0f, 0.96f, 0.70f), new Color(1.0f, 0.80f, 0.15f));
				}
				else if (glow == UpgradeGlowType.Silver)
				{
					_cardGlowOverlays[slotIndex].Visible = true;
					var mat = _cardGlowOverlays[slotIndex].Material as ShaderMaterial;
					mat?.SetShaderParameter("glow_color", new Color(0.85f, 0.92f, 1.0f, 1.0f));
					mat?.SetShaderParameter("speed", 0.30f);
					PopulateUpgradeStars(_cardStarsHBoxes[slotIndex], 2, new Color(0.96f, 0.98f, 1.0f), new Color(0.50f, 0.82f, 1.0f));
				}
				else
				{
					_cardGlowOverlays[slotIndex].Visible = false;
					if (_cardStarsHBoxes[slotIndex] != null)
					{
						foreach (Node child in _cardStarsHBoxes[slotIndex].GetChildren())
							if (child is CanvasItem ci) ci.Visible = false;
					}
				}
			}
		}

		public void UpdateAllCardsUpgradeGlows()
		{
			for (int i = 0; i < _offerings.Length; i++)
			{
				UpdateCardUpgradeGlow(i);
			}
		}

		public void UpdateCardAffordability(int slotIndex)
		{
			if (slotIndex < 0 || slotIndex >= _offerings.Length) return;
			var off = _offerings[slotIndex];
			var panel = _cardPanels[slotIndex];
			if (panel == null) return;

			if (off == null || off.IsBought)
			{
				panel.Modulate = Colors.White;
				return;
			}

			int localId = GetLocalPlayerId();
			var pLocal = PlayerManager.Instance?.GetPlayer(localId);
			int playerGold = pLocal?.Gold ?? 0;

			// Required gold cost for this slot
			int requiredCost = off.Cost;

			ulong curFrame = Engine.GetProcessFrames();
			int emptySlot;
			if (_benchSlotCacheFrame == curFrame)
			{
				emptySlot = _cachedEmptySlot;
			}
			else
			{
				_benchSlotCacheFrame = curFrame;
				emptySlot = IsBenchFull(localId) ? -1 : 0;
				_cachedEmptySlot = emptySlot;
			}

			// On full bench, check if buying multiple shop copies triggers upgrade
			if (emptySlot < 0)
			{
				var (c1, c2) = GetBoardUnitCounts(localId, off.UnitName);
				if (c1 >= 1 || c2 >= 1)
				{
					var upgradeSingle = CheckUpgradeGlowSingle(localId, off.UnitName);
					if (upgradeSingle == UpgradeGlowType.None)
					{
						for (int i = 0; i < _offerings.Length; i++)
						{
							if (i != slotIndex && _offerings[i] != null && !_offerings[i].IsBought && IsSameUnit(_offerings[i].UnitName, off.UnitName))
							{
								requiredCost = off.Cost + _offerings[i].Cost;
								break;
							}
						}
					}
				}
			}

			bool canAfford = playerGold >= requiredCost;

			// Grey out unit box when gold is not enough to buy
			panel.Modulate = canAfford ? Colors.White : new Color(0.60f, 0.60f, 0.60f, 0.95f);

			if (_cardCostLabels[slotIndex] != null)
			{
				Color normalTierColor = _tierBorderColors[slotIndex];
				_cardCostLabels[slotIndex].AddThemeColorOverride("font_color", canAfford ? normalTierColor : UiTokens.GetColor(_cardCostLabels[slotIndex], UiTokens.StatusDanger));
			}
		}

		public void UpdateAllCardsAffordability()
		{
			for (int i = 0; i < _offerings.Length; i++)
			{
				UpdateCardAffordability(i);
			}
		}

		private static void PopulateUpgradeStars(HBoxContainer container, int starCount, Color coreColor, Color glowColor)
		{
			if (container == null) return;
			// Ensure 3 reusable star cells exist without recreating them
			while (container.GetChildCount() < 3)
			{
				var starCell = new Control
				{
					CustomMinimumSize = new Vector2(16, 16),
					MouseFilter = Control.MouseFilterEnum.Ignore,
					Visible = false
				};

				var glowLbl = new Label
				{
					Text = "★",
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				glowLbl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
				glowLbl.AddThemeFontSizeOverride("font_size", 13);
				glowLbl.AddThemeConstantOverride("shadow_offset_x", 0);
				glowLbl.AddThemeConstantOverride("shadow_offset_y", 0);
				glowLbl.AddThemeConstantOverride("shadow_outline_size", 6);
				glowLbl.AddThemeConstantOverride("outline_size", 3);
				glowLbl.Modulate = new Color(1f, 1f, 1f, 0.85f);
				starCell.AddChild(glowLbl);

				var coreLbl = new Label
				{
					Text = "★",
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center,
					MouseFilter = Control.MouseFilterEnum.Ignore
				};
				coreLbl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
				coreLbl.AddThemeFontSizeOverride("font_size", 12);
				coreLbl.AddThemeColorOverride("font_outline_color", new Color(0.04f, 0.05f, 0.08f, 0.95f));
				coreLbl.AddThemeConstantOverride("outline_size", 2);
				starCell.AddChild(coreLbl);

				container.AddChild(starCell);
			}

			for (int s = 0; s < 3; s++)
			{
				if (container.GetChild(s) is Control starCell)
				{
					bool show = s < starCount;
					starCell.Visible = show;
					if (show && starCell.GetChildCount() >= 2)
					{
						if (starCell.GetChild(0) is Label glowLbl)
						{
							glowLbl.AddThemeColorOverride("font_color", glowColor);
							glowLbl.AddThemeColorOverride("font_shadow_color", glowColor);
							glowLbl.AddThemeColorOverride("font_outline_color", glowColor);
						}
						if (starCell.GetChild(1) is Label coreLbl)
						{
							coreLbl.AddThemeColorOverride("font_color", coreColor);
						}
					}
				}
			}
		}

		public (int count1Star, int count2Star) GetBoardUnitCounts(int localPlayerId, string unitName)
		{
			if (string.IsNullOrEmpty(unitName)) return (0, 0);
			bool lockedBoardWindow = UnitLevelManager.IsCombatPrepWindow() || GameActions.IsCombatOngoing(localPlayerId);
			var cacheKey = (localPlayerId, unitName.ToUpperInvariant(), lockedBoardWindow);

			ulong curFrame = Engine.GetProcessFrames();
			if (_boardCountsCacheFrame != curFrame)
			{
				_boardCountsCacheFrame = curFrame;
				_boardCountsCache.Clear();
			}
			else if (_boardCountsCache.TryGetValue(cacheKey, out var cached))
			{
				return cached;
			}

			int count1Star = 0;
			int count2Star = 0;

			var pm = PlayerManager.Instance;
			bool isolateDeployedVisitorCopies = lockedBoardWindow && pm?.HasDeployedVisitorBench(localPlayerId) == true;
			int boardId = isolateDeployedVisitorCopies ? pm.GetMatchForPlayer(localPlayerId).HostPlayerId : localPlayerId;
			var boardUnits = UnitBase.GetUnitsForBoard(boardId);
			if (boardUnits != null && boardUnits.Count > 0)
			{
				for (int i = 0; i < boardUnits.Count; i++)
				{
					var u = boardUnits[i];
					if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
					if (u.OwningPlayerNumber != localPlayerId) continue;
					if (u.Stats.IsDead || u.IsSummonedUnit || u.Cost <= 0 || u.CurrentState == UnitState.Dragging) continue;
					if (isolateDeployedVisitorCopies && !u.IsEnemyUnit) continue;
					if (lockedBoardWindow && u.CurrentState != UnitState.Benched) continue;
					if (!IsSameUnit(u.UnitName, unitName)) continue;

					int star = u.Stats != null ? u.Stats.star_lv : 1;
					if (star == 1) count1Star++;
					else if (star == 2) count2Star++;
				}
			}
			else
			{
				var pLocal = PlayerManager.Instance?.GetPlayer(localPlayerId);
				if (pLocal != null)
				{
					if (pLocal.BenchUnits != null)
					{
						for (int i = 0; i < pLocal.BenchUnits.Count; i++)
						{
							var d = pLocal.BenchUnits[i];
							if (d == null || !IsSameUnit(d.UnitName, unitName)) continue;
							if (d.StarLevel == 1) count1Star++;
							else if (d.StarLevel == 2) count2Star++;
						}
					}
					if (!lockedBoardWindow && pLocal.DeployedUnits != null)
					{
						for (int i = 0; i < pLocal.DeployedUnits.Count; i++)
						{
							var d = pLocal.DeployedUnits[i];
							if (d == null || !IsSameUnit(d.UnitName, unitName)) continue;
							if (d.StarLevel == 1) count1Star++;
							else if (d.StarLevel == 2) count2Star++;
						}
					}
				}
			}

			var result = (count1Star, count2Star);
			_boardCountsCache[cacheKey] = result;
			return result;
		}

		public static UpgradeGlowType SimulateUpgrade(int count1Star, int count2Star, int add1Stars)
		{
			if (add1Stars <= 0) return UpgradeGlowType.None;

			int sim1 = count1Star + add1Stars;
			int sim2 = count2Star;
			bool willUpgrade2 = false;
			bool willUpgrade3 = false;

			while (sim1 >= UnitLevelManager.CopiesPerUpgrade)
			{
				sim1 -= UnitLevelManager.CopiesPerUpgrade;
				sim2 += 1;
				willUpgrade2 = true;
			}

			while (sim2 >= UnitLevelManager.CopiesPerUpgrade)
			{
				sim2 -= UnitLevelManager.CopiesPerUpgrade;
				willUpgrade3 = true;
			}

			if (willUpgrade3) return UpgradeGlowType.Gold;
			if (willUpgrade2) return UpgradeGlowType.Silver;
			return UpgradeGlowType.None;
		}

		public static int GetUnboughtShopCopies(string unitName)
		{
			if (Instance == null || Instance._offerings == null || string.IsNullOrEmpty(unitName)) return 1;
			int count = 0;
			for (int i = 0; i < Instance._offerings.Length; i++)
			{
				var off = Instance._offerings[i];
				if (off != null && !off.IsBought && IsSameUnit(off.UnitName, unitName))
				{
					count++;
				}
			}
			return count > 0 ? count : 1;
		}

		public static bool IsBenchFull(int localPlayerId)
		{
			var bLocal = PlayerManager.Instance?.GetBoard(localPlayerId);
			if (bLocal != null && bLocal.PlayerBench != null)
			{
				Node activeBench = bLocal.PlayerBench;
				bool isVisitorInCombat = PlayerManager.Instance?.HasDeployedVisitorBench(localPlayerId) == true;

				if (isVisitorInCombat)
				{
					var match = PlayerManager.Instance.GetMatchForPlayer(localPlayerId);
					if (match != null)
					{
						var hostBoard = PlayerManager.Instance.GetBoard(match.HostPlayerId);
						if (hostBoard != null && hostBoard.EnemyBench != null)
						{
							activeBench = hostBoard.EnemyBench;
						}
					}
				}

				try
				{
					int emptySlot = (int)activeBench.Call("find_empty_slot");
					return emptySlot < 0;
				}
				catch { }
			}

			// Fallback 1: check PlayerData.BenchUnits
			var p = PlayerManager.Instance?.GetPlayer(localPlayerId);
			if (p?.BenchUnits != null && p.BenchUnits.Count >= 10)
			{
				return true;
			}

			// Fallback 2: check UnitBase.AllUnits
			int benchedCount = 0;
			var allUnits = UnitBase.AllUnits;
			for (int i = 0; i < allUnits.Count; i++)
			{
				var u = allUnits[i];
				if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion()
					&& u.OwningPlayerNumber == localPlayerId && u.CurrentState == UnitState.Benched)
				{
					benchedCount++;
				}
			}
			return benchedCount >= 10;
		}

		public UpgradeGlowType CheckUpgradeGlowSingle(int localPlayerId, string unitName)
		{
			if (string.IsNullOrEmpty(unitName)) return UpgradeGlowType.None;
			var (c1, c2) = GetBoardUnitCounts(localPlayerId, unitName);
			if (c1 < 1) return UpgradeGlowType.None;
			return SimulateUpgrade(c1, c2, 1);
		}

		// Returns Gold (3-star), Silver (2-star), or None upgrade glow for offer.
		public UpgradeGlowType CheckUpgradeGlow(int localPlayerId, string unitName)
		{
			if (string.IsNullOrEmpty(unitName)) return UpgradeGlowType.None;

			var (c1, c2) = GetBoardUnitCounts(localPlayerId, unitName);

			// Require at least 1 copy on board before lighting up
			if (c1 < 1 && c2 < 1) return UpgradeGlowType.None;

			// 1. Check if purchasing 1 copy triggers an upgrade
			var single = SimulateUpgrade(c1, c2, 1);
			if (single != UpgradeGlowType.None) return single;

			if (IsBenchFull(localPlayerId) && GetUnboughtShopCopies(unitName) >= 2
				&& c1 > 0)
				return SimulateUpgrade(c1, c2, 2);

			return UpgradeGlowType.None;
		}

		private static bool IsSameUnit(string a, string b)
		{
			if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
			if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
			var defA = GameDatabase.GetUnit(a) ?? UnitRegistry.Get(a);
			var defB = GameDatabase.GetUnit(b) ?? UnitRegistry.Get(b);
			if (defA != null && defB != null) return defA.Id == defB.Id;
			return false;
		}

		private static readonly int[][] OddsTable = {
			new[] { 100, 0, 0, 0, 0 },   // Lvl 1
			new[] { 100, 0, 0, 0, 0 },   // Lvl 2
			new[] { 100, 0, 0, 0, 0 },   // Lvl 3
			new[] { 55, 30, 15, 0, 0 },   // Lvl 4
			new[] { 45, 33, 20, 2, 0 },   // Lvl 5
			new[] { 30, 40, 25, 5, 0 },   // Lvl 6
			new[] { 19, 35, 35, 10, 1 },  // Lvl 7
			new[] { 15, 25, 35, 20, 5 },  // Lvl 8
			new[] { 10, 15, 30, 30, 15 }  // Lvl 9+
		};

		public void RefreshEconomyState() => RefreshEconomyState(true);

		public void RefreshEconomyState(bool updateCards)
		{
			int localId = GetLocalPlayerId();
			var pm = PlayerManager.Instance;
			Visible = pm?.IsSpectatingOnly(localId) != true && (HasActiveAnvilOffer || CombatSimulationController.Instance?.IsOpeningStage != true);
			var pLocal = pm?.GetPlayer(localId);
			if (pLocal == null) return;

			if (_lblGold != null) _lblGold.Text = $"🪙 {pLocal.Gold}";
			if (_lblLevel != null) _lblLevel.Text = $"Lvl. {pLocal.Level}";

			if (_xpProgressBar != null)
			{
				_xpProgressBar.MaxValue = pLocal.MaxXp;
				_xpProgressBar.Value = pLocal.CurrentXp;
			}

			if (_lblXpProgress != null)
				_lblXpProgress.Text = pLocal.Level >= 9 ? "MAX" : $"{pLocal.CurrentXp}/{pLocal.MaxXp}";

			if (_btnBuyXp != null)
				_btnBuyXp.Disabled = pLocal.Level >= 9 || pLocal.Gold < 4;

			if (_btnReroll != null)
				_btnReroll.Disabled = pLocal.Gold < 2;

			if (_lblStreak != null)
				_lblStreak.Text = pLocal.Streak != 0 ? $"🔥 {Math.Abs(pLocal.Streak)}" : "🔥 0";

			int lvIdx = Mathf.Clamp(pLocal.Level, 1, 9) - 1;
			var odds = OddsTable[lvIdx];

			for (int t = 0; t < 5; t++)
			{
				if (_oddsLabels[t] != null)
				{
					_oddsLabels[t].Text = $"{odds[t]}%";
				}
			}

			if (updateCards)
			{
				InvalidateBoardCache();
				UpdateAllCardsAffordability();
				UpdateAllCardsUpgradeGlows();
			}
		}

		private void OnCombatPhaseChanged(string phaseName)
		{
			if (CombatSimulationController.Instance?.IsStageLoopActive == true)
			{
				RefreshEconomyState();
				return;
			}
			// Free shop reroll at the start of each Preparation phase.
			if (phaseName == "Preparation" && !_isLocked)
			{
				RerollShop(free: true);
			}
			else
			{
				RefreshOfferingsUI();
				RefreshEconomyState();
			}
		}

		public int GetLocalPlayerId() => UnitDragController.Instance?.LocalPlayerId ?? 1;

		// Theme Styling Helpers (Zero rounded corners, crisp outlines)
		private void ApplyCardStyle(int slotIndex, Color bg, Color border, int borderWidth = 2)
		{
			if (slotIndex >= 0 && slotIndex < _cardPanels.Length && _cardPanels[slotIndex] != null)
			{
				if (_cardPanels[slotIndex].GetThemeStylebox("panel") is StyleBoxFlat style)
				{
					if (style.BgColor != bg) style.BgColor = bg;
				}
			}

			if (slotIndex >= 0 && slotIndex < _cardBorderOverlays.Length && _cardBorderOverlays[slotIndex] != null)
			{
				if (_cardBorderOverlays[slotIndex].GetThemeStylebox("panel") is StyleBoxFlat borderStyle)
				{
					if (borderStyle.BorderColor != border) borderStyle.BorderColor = border;
					if (borderStyle.BorderWidthLeft != borderWidth)
					{
						borderStyle.BorderWidthLeft = borderWidth;
						borderStyle.BorderWidthTop = borderWidth;
						borderStyle.BorderWidthRight = borderWidth;
						borderStyle.BorderWidthBottom = borderWidth;
					}
				}
			}
		}

		private void ApplyGhostCardStyle(Color bg, Color border, int borderWidth = 2)
		{
			if (_dragGhostCard != null)
			{
				var style = new StyleBoxFlat
				{
					BgColor = bg,
					BorderColor = border,
					BorderWidthLeft = borderWidth,
					BorderWidthTop = borderWidth,
					BorderWidthRight = borderWidth,
					BorderWidthBottom = borderWidth,
					ContentMarginLeft = 0,
					ContentMarginTop = 0,
					ContentMarginRight = 0,
					ContentMarginBottom = 0
				};
				_dragGhostCard.AddThemeStyleboxOverride("panel", style);
			}

			if (_ghostBorderOverlay != null)
			{
				var borderStyle = new StyleBoxFlat
				{
					DrawCenter = false,
					BorderColor = border,
					BorderWidthLeft = borderWidth,
					BorderWidthTop = borderWidth,
					BorderWidthRight = borderWidth,
					BorderWidthBottom = borderWidth
				};
				_ghostBorderOverlay.AddThemeStyleboxOverride("panel", borderStyle);
			}
		}



		private static void ApplyActionButtonStyle(Button btn, Color bg, Color border)
		{
			var normal = new StyleBoxFlat
			{
				BgColor = bg,
				BorderColor = border,
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1
			};
			var hover = new StyleBoxFlat
			{
				BgColor = bg * 1.35f,
				BorderColor = border * 1.30f,
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1
			};
			var pressed = new StyleBoxFlat
			{
				BgColor = bg * 0.8f,
				BorderColor = border,
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1
			};
			var disabled = new StyleBoxFlat
			{
				BgColor = new Color(0.06f, 0.08f, 0.10f, 0.85f),
				BorderColor = new Color(0.18f, 0.22f, 0.28f, 0.5f),
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1
			};
			var focus = new StyleBoxFlat
			{
				DrawCenter = false,
				BorderColor = new Color(0.2f, 0.85f, 1.0f, 1.0f),
				BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1
			};
			btn.AddThemeStyleboxOverride("normal", normal);
			btn.AddThemeStyleboxOverride("hover", hover);
			btn.AddThemeStyleboxOverride("pressed", pressed);
			btn.AddThemeStyleboxOverride("disabled", disabled);
			btn.AddThemeStyleboxOverride("focus", focus);
		}
	}
}
