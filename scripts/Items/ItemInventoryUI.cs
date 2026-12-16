using System;
using System.Linq;
using System.Collections.Generic;
using Godot;
using MoeChess.Network;
using MoeChess.Players;
using MoeChess.UI;

public partial class ItemInventoryUI : CanvasLayer
{
	public static float ItemIconSize => LeftSidebarLayout.CurrentIconSize;
	private float TooltipWidth => LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size).TooltipWidth;
	private int TooltipTitleFontSize => LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size).TooltipTitleFontSize;
	private int TooltipBodyFontSize => LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size).TooltipBodyFontSize;
	private float CellGap => LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size).CellGap;
	private float PanelPadding => LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size).PanelPadding;
	private GridContainer _grid;
	private VBoxContainer _panelColumn;
	private Label _header;
	private int[] _cachedInventoryItems = Array.Empty<int>();
	private int _displayedPlayerId = -1;
	private int _dragItem;
	private Vector2 _dragStart;
	private bool _dragging;
	private bool _readOnly;
	private bool _lastReadOnly;
	private bool _dragAllowed;
	private StackEntry _dragStack;
	private int _dragIndex = -1;
	private Vector2 _dragSourceScreen;
	private Control _dragSourceControl;
	private ScrollContainer _scroll;
	private TextureRect _dragGhost;
	private PanelContainer _itemTooltip;
	private readonly Dictionary<int, Control> _itemButtons = new();
	private readonly List<SlotView> _slotViews = new();
	private readonly List<SlotView> _pooledSlots = new();
	private readonly List<VBoxContainer> _columnBoxes = new();
	private static readonly StyleBoxFlat SharedInteractiveSlotStyle = new()
	{
		BgColor = new Color(0.03f, 0.04f, 0.06f, 0.25f),
		BorderColor = new Color(0.66f, 0.56f, 0.34f, 0.8f),
		BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
		CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0, CornerRadiusBottomLeft = 0, CornerRadiusBottomRight = 0
	};
	private readonly Dictionary<int, List<StackEntry>> _ordersByPlayer = new();
	private readonly List<ReturnFlight> _returnFlights = new();
	private readonly Dictionary<int, PendingDrop> _pendingDrops = new();
	private int _nextRequestId;
	private int _visibleRows = 1;
	private int _slotRows;
	private int _slotColumns;
	private PointerFlight _pointerFlight;
	private readonly List<PointerFlight> _slotFlights = new();
	private readonly HashSet<SlotView> _hiddenFlightSlots = new();
	private Control _dragShield;
	private CanvasLayer _overlayLayer;
	private sealed class StackEntry { public int Item, Count; }
	private sealed class SlotView { public Button Button; public Label CountLabel; public StackEntry Stack; public int Index; public Control Control => Button; }
	private sealed class PointerFlight { public TextureRect Visual; public Vector2 Start, End; public float Elapsed; }
	private sealed class PendingDrop { public int Item; public float Elapsed; public Vector2 Start, Return, End; }
	private readonly List<int> _expiredDropIds = new();
	private sealed class ReturnFlight
	{
		public int Item;
		public Vector3 Source;
		public bool UseScreenSource;
		public Vector2 ScreenSource;
		public float Delay, Elapsed;
		public TextureRect Visual;
	}
	public static ItemInventoryUI Instance { get; private set; }
	public float PanelWidth { get; private set; } = 64f;
	public float PanelHeight { get; private set; } = 220f;
	public float PanelTop => _panel?.Position.Y ?? 0f;
	private PanelContainer _panel;
	private VBoxContainer _tooltipContent;
	private Label _tooltipName;
	private VBoxContainer _tooltipStats;
	private Label _tooltipDescription;
	private ColorRect _tooltipTelemetryDivider;
	private Label _tooltipTelemetry;
	private ColorRect _tooltipRecipesDivider;
	private VBoxContainer _tooltipRecipesBox;
	private HBoxContainer _tooltipRecipesRow;
	private UnitBase _tooltipOwnerUnit;
	private ulong _lastTooltipOwnerUnitId;
	private int _tooltipOwnerSlot = -1;
	private int _lastTooltipOwnerSlot = -1;
	private string _lastTooltipTelemetry = "";
	private int _lastTooltipTelemetryRevision = -1;
	private bool _lastTooltipShowRecipes;
	private ColorRect _tooltipStatsDivider;
	private ColorRect _tooltipDescriptionDivider;
	private ColorRect _craftIndicatorDivider;
	private VBoxContainer _craftIndicatorBox;
	private Label _craftIndicatorLabel;
	private StyleBoxFlat _craftProgressFill;
	private bool _tooltipShowingCraftIndicator;
	private Rect2 _tooltipAnchor;
	private int _tooltipItemId;
	private Control _tooltipSourceControl;
	private UnitHealthBar3D _tooltipSourceHealthBar;
	private int _tooltipSourceSlot = -1;
	private bool _hoveringItem;
	private bool _suppressUnitHoverUntilMotion;
	private uint _lastEquipmentRectRevision;
	private bool _hoverRefreshNeeded;
	private Vector2 _lastHoverViewportSize;
	private Control _lastHoveredControl;
	private const float CraftHoldDuration = 0.8f;
	private SlotView _craftTarget;
	private float _craftElapsed;
	private ulong _craftStarted;
	private bool _craftDisarmed, _leftSource;
	private ProgressBar _craftProgress;
	private UnitBase _previewUnit;
	private UnitBase _outlinedDropTarget;
	private float _previewScanElapsed;
	private Vector2 _previewPointer = new(float.NaN, float.NaN);
	internal bool IsPointerDragging => _dragItem != 0;
	internal bool SuppressUnitHover => IsPointerDragging || _hoveringItem || _pendingDrops.Count > 0 || _suppressUnitHoverUntilMotion;
	public bool IsInventoryVisible => _panel?.Visible == true;

	public override void _Ready()
	{
		Instance = this;
		Layer = 8;
		_panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
		AddChild(_panel);
		_panel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);

        var m = LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size);
        _panel.AddThemeStyleboxOverride("panel", LeftSidebarLayout.CreateSidebarPanelStyle((int)m.PanelPadding));

		var column = _panelColumn = new VBoxContainer();
		column.AddThemeConstantOverride("separation", (int)m.HeaderGap);
		_panel.AddChild(column);
		_header = new Label { Text = "Items", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, CustomMinimumSize = new Vector2(0f, m.HeaderHeight), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _header.AddThemeFontSizeOverride("font_size", m.HeaderFontSize);
		column.AddChild(_header);
		_scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		column.AddChild(_scroll);
		_grid = new GridContainer { Columns = 1, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_grid.AddThemeConstantOverride("h_separation", (int)CellGap);
		_scroll.AddChild(_grid);

		PlayerManager.Instance.PlayersUpdated += Refresh;
		PlayerManager.Instance.PlayerScouted += OnPlayerScouted;
		PlayerManager.Instance.PlayerInventoryUpdated += OnPlayerInventoryUpdated;
		_overlayLayer = new CanvasLayer { Layer = 26 };
		AddChild(_overlayLayer);
		_dragShield = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop, ZIndex = 1 };
		_dragShield.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_overlayLayer.AddChild(_dragShield);
		_dragGhost = new TextureRect { CustomMinimumSize = new Vector2(ItemIconSize, ItemIconSize), CustomMaximumSize = new Vector2(ItemIconSize, ItemIconSize), Size = new Vector2(ItemIconSize, ItemIconSize), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, ZIndex = 2 };
		_overlayLayer.AddChild(_dragGhost);
		_itemTooltip = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(TooltipWidth, 0f), Size = new Vector2(TooltipWidth, 0f), ZIndex = 3 };
        _itemTooltip.AddThemeStyleboxOverride("panel", LeftSidebarLayout.CreateTooltipStyle(_itemTooltip));
		_tooltipContent = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
		_tooltipContent.CustomMinimumSize = new Vector2(m.TooltipWidth - 24f, 0f);
		_tooltipContent.AddThemeConstantOverride("separation", 6);
		_itemTooltip.AddChild(_tooltipContent);
		_tooltipName = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore, AutowrapMode = TextServer.AutowrapMode.WordSmart };
		_tooltipName.AddThemeFontSizeOverride("font_size", TooltipTitleFontSize);
		_tooltipContent.AddChild(_tooltipName);
		_tooltipStatsDivider = CreateTooltipDivider();
		_tooltipContent.AddChild(_tooltipStatsDivider);
		_tooltipStats = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
		_tooltipStats.AddThemeConstantOverride("separation", 3);
		_tooltipContent.AddChild(_tooltipStats);
		_tooltipDescription = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
		_tooltipDescription.AddThemeFontSizeOverride("font_size", TooltipBodyFontSize);
		_tooltipDescriptionDivider = CreateTooltipDivider();
		_tooltipContent.AddChild(_tooltipDescriptionDivider);
		_tooltipContent.AddChild(_tooltipDescription);
		_tooltipTelemetryDivider = CreateTooltipDivider();
		_tooltipContent.AddChild(_tooltipTelemetryDivider);
		_tooltipTelemetry = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
		_tooltipTelemetry.AddThemeFontSizeOverride("font_size", TooltipBodyFontSize);
		_tooltipTelemetry.AddThemeColorOverride("font_color", new Color(1.0f, 0.86f, 0.45f));
		_tooltipContent.AddChild(_tooltipTelemetry);

		_tooltipRecipesDivider = CreateTooltipDivider();
		_tooltipContent.AddChild(_tooltipRecipesDivider);
		_tooltipRecipesBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
		_tooltipRecipesBox.AddThemeConstantOverride("separation", 5);
		var recipesLabel = new Label { Text = "Builds into:", MouseFilter = Control.MouseFilterEnum.Ignore };
		recipesLabel.AddThemeFontSizeOverride("font_size", 12);
		recipesLabel.AddThemeColorOverride("font_color", new Color(0.74f, 0.78f, 0.86f));
		_tooltipRecipesBox.AddChild(recipesLabel);
		_tooltipRecipesRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
		_tooltipRecipesRow.AddThemeConstantOverride("separation", 4);
		_tooltipRecipesBox.AddChild(_tooltipRecipesRow);
		_tooltipContent.AddChild(_tooltipRecipesBox);
		_craftIndicatorDivider = CreateTooltipDivider();
		_tooltipContent.AddChild(_craftIndicatorDivider);
		_craftIndicatorBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
		_craftIndicatorBox.AddThemeConstantOverride("separation", 4);
		_tooltipContent.AddChild(_craftIndicatorBox);
		_craftIndicatorLabel = new Label { Text = "Hold to combine...", MouseFilter = Control.MouseFilterEnum.Ignore };
		_craftIndicatorLabel.AddThemeFontSizeOverride("font_size", 12);
		_craftIndicatorLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.88f, 0.45f));
		_craftIndicatorBox.AddChild(_craftIndicatorLabel);
		_craftProgress = new ProgressBar { ShowPercentage = false, Step = 0, MinValue = 0, MaxValue = CraftHoldDuration, CustomMinimumSize = new Vector2(0f, 8f), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
		_craftProgress.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(0.05f, 0.06f, 0.09f, 0.95f) });
		_craftProgressFill = new StyleBoxFlat { BgColor = new Color(1.0f, 0.84f, 0.30f, 0.98f) };
		_craftProgress.AddThemeStyleboxOverride("fill", _craftProgressFill);
		_craftIndicatorBox.AddChild(_craftProgress);
		_overlayLayer.AddChild(_itemTooltip);
		Refresh();
	}

	public override void _ExitTree()
	{
		SetItemDropOutline(null);
		CancelSlotFlights();
		if (PlayerManager.Instance is { } players)
		{
			players.PlayersUpdated -= Refresh;
			players.PlayerScouted -= OnPlayerScouted;
			players.PlayerInventoryUpdated -= OnPlayerInventoryUpdated;
		}
		for (int i = 0; i < _pooledSlots.Count; i++)
		{
			var button = _pooledSlots[i].Button;
			if (GodotObject.IsInstanceValid(button))
			{
				button.GetParent()?.RemoveChild(button);
				button.Free();
			}
		}
		_pooledSlots.Clear();
		if (Instance == this) Instance = null;
	}

	private static PlayerData GetDisplayedPlayer()
	{
		var manager = PlayerManager.Instance;
		return manager?.CurrentScoutedPlayer ?? manager?.LocalPlayer;
	}

	private void OnPlayerInventoryUpdated(int playerId)
	{
		if (GetDisplayedPlayer()?.Id == playerId || _displayedPlayerId == playerId) Refresh();
	}

	private void Refresh()
	{
		var manager = PlayerManager.Instance;
		var player = GetDisplayedPlayer();
		Visible = player != null;
		if (player == null)
		{
			CancelSlotFlights();
			foreach (int requestId in _pendingDrops.Keys.ToArray()) ResolveItemDrop(requestId, false);
			CancelReturnFlights();
			ClearDrag();
			_panel.Visible = false;
			_overlayLayer.Visible = false;
			_tooltipOwnerUnit = null;
			_lastTooltipTelemetryRevision = -1;
			_tooltipOwnerSlot = -1;
			_itemTooltip.Hide();
			SynergyUI.Instance?.SetItemInteraction(false);
			_displayedPlayerId = -1;
			_cachedInventoryItems = Array.Empty<int>();
			SyncLayout(0);
			return;
		}
		_overlayLayer.Visible = true;
		_readOnly = manager?.IsScoutingOtherPlayer == true || manager?.IsSpectatingOnly(manager.LocalPlayerId) == true;
		bool samePlayer = _displayedPlayerId == player.Id;
		if (samePlayer && _lastReadOnly == _readOnly && _slotRows >= _visibleRows && InventoryMatches(player.ItemInventory)) return;
		CancelSlotFlights();
		if (IsPointerDragging) ClearDrag();
		if (_displayedPlayerId != (player?.Id ?? -1))
		{
			foreach (int requestId in _pendingDrops.Keys.ToArray()) ResolveItemDrop(requestId, false);
			CancelReturnFlights();
			ClearDrag();
			_tooltipOwnerUnit = null;
			_lastTooltipTelemetryRevision = -1;
			_tooltipOwnerSlot = -1;
			_itemTooltip.Hide();
			SynergyUI.Instance?.SetItemInteraction(false);
			_tooltipSourceControl = null;
			_tooltipSourceHealthBar = null;
			_tooltipSourceSlot = -1;
			_displayedPlayerId = player?.Id ?? -1;
			_cachedInventoryItems = Array.Empty<int>();
		}
		_lastReadOnly = _readOnly;
		_cachedInventoryItems = player.ItemInventory.ToArray();
		var counts = _cachedInventoryItems.GroupBy(id => id).OrderBy(group => group.Key)
			.Select(group => (Id: group.Key, Count: group.Count())).ToArray();
		_panel.Visible = true;
		var stacks = ReconcileOrder(player.Id, counts ?? Array.Empty<(int Id, int Count)>());
		SyncLayout(stacks.Count);
		int columns = 1;
        int rows = Math.Max(_visibleRows, stacks.Count);
        if (_slotRows != rows || _slotColumns != columns) RebuildSlotControls(columns, rows);
		UpdateSlotControls(stacks);
	}

	private bool InventoryMatches(IReadOnlyList<int> inventory)
	{
		if (inventory == null || inventory.Count != _cachedInventoryItems.Length) return false;
		for (int i = 0; i < inventory.Count; i++) if (inventory[i] != _cachedInventoryItems[i]) return false;
		return true;
	}

	private List<StackEntry> ReconcileOrder(int playerId, IReadOnlyList<(int Id, int Count)> counts)
	{
		if (!_ordersByPlayer.TryGetValue(playerId, out var order)) _ordersByPlayer[playerId] = order = new List<StackEntry>();
		var remaining = counts.ToDictionary(entry => entry.Id, entry => entry.Count);
		for (int i = 0; i < order.Count;)
		{
			var stack = order[i];
			int count = remaining.GetValueOrDefault(stack.Item);
			if (count <= 0) { order.RemoveAt(i); continue; }
			stack.Count = Math.Min(99, count);
			remaining[stack.Item] = count - stack.Count;
			i++;
		}
		foreach (var entry in counts)
		{
			int count = remaining.GetValueOrDefault(entry.Id);
			while (count > 0)
			{
				int chunk = Math.Min(99, count);
				order.Add(new StackEntry { Item = entry.Id, Count = chunk });
				count -= chunk;
			}
		}
		return order;
	}

	private void RebuildSlotControls(int columns, int rows)
	{
		for (int i = 0; i < _slotViews.Count; i++)
		{
			var button = _slotViews[i].Button;
			if (GodotObject.IsInstanceValid(button)) button.GetParent()?.RemoveChild(button);
		}
		for (int i = _columnBoxes.Count - 1; i >= columns; i--)
		{
			var box = _columnBoxes[i];
			_columnBoxes.RemoveAt(i);
			if (GodotObject.IsInstanceValid(box))
			{
				_grid.RemoveChild(box);
				box.Free();
			}
		}
		_grid.Columns = columns;
		while (_columnBoxes.Count < columns)
		{
			var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Begin, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin, MouseFilter = Control.MouseFilterEnum.Ignore };
			box.AddThemeConstantOverride("separation", (int)CellGap);
			_grid.AddChild(box);
			_columnBoxes.Add(box);
		}
		int targetCount = columns * rows;
		while (_slotViews.Count > targetCount)
		{
			int last = _slotViews.Count - 1;
			var surplus = _slotViews[last];
			_slotViews.RemoveAt(last);
			surplus.Stack = null;
			_pooledSlots.Add(surplus);
		}
		while (_slotViews.Count < targetCount)
		{
			SlotView slot = null;
			while (_pooledSlots.Count > 0)
			{
				int last = _pooledSlots.Count - 1;
				var candidate = _pooledSlots[last];
				_pooledSlots.RemoveAt(last);
				if (GodotObject.IsInstanceValid(candidate.Button)) { slot = candidate; break; }
			}
			slot ??= CreateInventorySlot(_slotViews.Count);
			_slotViews.Add(slot);
		}
		for (int i = 0; i < targetCount; i++)
		{
			var slot = _slotViews[i];
			slot.Index = i;
			_columnBoxes[i / rows].AddChild(slot.Button);
		}
		_slotRows = rows;
		_slotColumns = columns;
	}

	private SlotView CreateInventorySlot(int index)
	{
		var button = new Button
		{
			CustomMinimumSize = Vector2.One * ItemIconSize,
			CustomMaximumSize = Vector2.One * ItemIconSize,
			Size = Vector2.One * ItemIconSize,
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
			ExpandIcon = true,
			IconAlignment = HorizontalAlignment.Center,
			FocusMode = Control.FocusModeEnum.None,
			MouseFilter = Control.MouseFilterEnum.Stop,
			TooltipText = "",
			ClipContents = true
		};
		var bg = new StyleBoxFlat
		{
			BgColor = new Color(0.03f, 0.04f, 0.06f, 0.25f),
			BorderColor = new Color(0.66f, 0.56f, 0.34f, 0.8f),
			BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
			CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0, CornerRadiusBottomLeft = 0, CornerRadiusBottomRight = 0
		};
		button.AddThemeStyleboxOverride("normal", bg);
		button.AddThemeStyleboxOverride("hover", SharedInteractiveSlotStyle);
		button.AddThemeStyleboxOverride("pressed", SharedInteractiveSlotStyle);
		button.AddThemeStyleboxOverride("focus", SharedInteractiveSlotStyle);
		var count = new Label { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, MouseFilter = Control.MouseFilterEnum.Ignore };
		button.AddChild(count);
		count.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		count.OffsetRight = -3; count.OffsetBottom = -1; count.AddThemeFontSizeOverride("font_size", LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size).CounterFontSize);
		count.AddThemeColorOverride("font_color", Colors.White);
		count.AddThemeColorOverride("font_outline_color", Colors.Black);
		count.AddThemeConstantOverride("outline_size", 3);
		return new SlotView { Button = button, CountLabel = count, Index = index };
	}

	private void UpdateSlotControls(List<StackEntry> stacks)
	{
		_itemButtons.Clear();
		for (int i = 0; i < _slotViews.Count; i++)
		{
			var slot = _slotViews[i];
			var stack = i < stacks.Count ? stacks[i] : null;
			slot.Index = i;
			slot.Stack = stack;
			var button = slot.Button;
			button.Icon = stack == null ? null : ItemCatalog.GetIcon(stack.Item);
			button.SetMeta("item_id", stack?.Item ?? 0);
			slot.CountLabel.Visible = ShouldShowStackCount(stack);
			slot.CountLabel.Text = stack?.Count.ToString() ?? "";
			var bg = (StyleBoxFlat)button.GetThemeStylebox("normal");
			bg.BgColor = stack == null ? new Color(0.03f, 0.04f, 0.06f, 0.25f) : new Color(0.08f, 0.09f, 0.13f, 0.94f);
			if (stack != null && !_itemButtons.ContainsKey(stack.Item)) _itemButtons[stack.Item] = button;
		}
		_hoverRefreshNeeded = true;
	}

	public override void _Process(double delta)
	{
		if (!Visible) return;
		bool shopHold = ShopUI.Instance?.IsHoldingCard == true;
		if (shopHold) HideForShopHold();
		var viewportSize = GetViewport().GetVisibleRect().Size;
		if (viewportSize != _lastHoverViewportSize) CancelSlotFlights();
		var hoveredControl = GetViewport().GuiGetHoveredControl();
		bool hoverGeometryChanged = _hoverRefreshNeeded || UnitEquipmentIcons.ScreenRectRevision != _lastEquipmentRectRevision
			|| viewportSize != _lastHoverViewportSize || hoveredControl != _lastHoveredControl;
		_hoverRefreshNeeded = false;
		_lastEquipmentRectRevision = UnitEquipmentIcons.ScreenRectRevision;
		_lastHoverViewportSize = viewportSize;
		_lastHoveredControl = hoveredControl;
		if (!shopHold && hoverGeometryChanged && _dragItem == 0 && UnitDragController.Instance?.IsDragging != true)
			UpdateItemHover(GetViewport().GetMousePosition());
		_expiredDropIds.Clear();
		foreach (var entry in _pendingDrops)
		{
			entry.Value.Elapsed += (float)delta;
			if (entry.Value.Elapsed >= 3f) _expiredDropIds.Add(entry.Key);
		}
		foreach (int requestId in _expiredDropIds) ResolveItemDrop(requestId, false);
		if (_dragging && !shopHold) UpdateDragPreview((float)delta);
		else if (_itemTooltip.Visible) UpdateTooltipAnchor();
		for (int i = _slotFlights.Count - 1; i >= 0; i--)
		{
			var flight = _slotFlights[i];
			flight.Elapsed += (float)delta;
			float t = Mathf.Clamp(flight.Elapsed / 0.08f, 0f, 1f);
			flight.Visual.Position = flight.Start.Lerp(flight.End, t) - Vector2.One * (ItemIconSize * 0.5f);
			if (t < 1f) continue;
			flight.Visual.QueueFree();
			_slotFlights.RemoveAt(i);
			if (_slotFlights.Count == 0) { CancelSlotFlights(); Refresh(); }
		}
		if (_pointerFlight != null)
		{
			_pointerFlight.Elapsed += (float)delta;
			float t = Mathf.Clamp(_pointerFlight.Elapsed / 0.12f, 0f, 1f);
			_pointerFlight.Visual.Position = _pointerFlight.Start.Lerp(_pointerFlight.End, t) - Vector2.One * (ItemIconSize * 0.5f);
			if (t >= 1f) { _pointerFlight.Visual.QueueFree(); _pointerFlight = null; }
		}
		for (int i = _returnFlights.Count - 1; i >= 0; i--)
		{
			var flight = _returnFlights[i];
			flight.Elapsed += (float)delta;
			if (flight.Elapsed < flight.Delay) continue;
			float t = Mathf.Clamp((flight.Elapsed - flight.Delay) / ItemInventory.ReturnVisualDuration, 0f, 1f);
			var target = _itemButtons.TryGetValue(flight.Item, out var targetButton) && GodotObject.IsInstanceValid(targetButton)
				? targetButton.GetGlobalRect().GetCenter() : (_panel != null && _panel.Visible ? _panel.GetGlobalRect().GetCenter() : new Vector2(20f + PanelWidth * 0.5f, viewportSize.Y * 0.5f));
			Vector2 start = flight.UseScreenSource
				? flight.ScreenSource
				: (GetViewport().GetCamera3D()?.UnprojectPosition(flight.Source) ?? target);
			flight.Visual.Position = start.Lerp(target, t) - Vector2.One * (ItemIconSize * 0.5f);
			flight.Visual.Scale = Vector2.One;
			flight.Visual.Modulate = Colors.White;
			flight.Visual.Visible = true;
			if (t < 1f) continue;
			flight.Visual.QueueFree();
			_returnFlights.RemoveAt(i);
		}
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationFocusOut) { CancelSlotFlights(); ClearDrag(); }
	}

	public override void _Input(InputEvent @event)
	{
		if (ShopUI.Instance?.IsHoldingCard == true) { HideForShopHold(); return; }
		if (!Visible || !_overlayLayer.Visible) return;
		if (_dragItem != 0 && (@event is InputEventKey { Pressed: true }
			|| @event is InputEventMouseButton { Pressed: true }))
		{
			_craftDisarmed = true;
			ResetCraftTarget();
		}
		if (_dragItem == 0 && UnitDragController.Instance?.IsDragging == true) return;
		if (@event is InputEventMouseMotion hoverMotion && _dragItem == 0 && UnitDragController.Instance?.IsDragging != true)
		{
			_suppressUnitHoverUntilMotion = false;
			UpdateItemHover(hoverMotion.Position);
		}
		if (@event is InputEventMouseMotion motion && _dragItem != 0)
		{
			if (_craftTarget != null && FindSlotAt(motion.Position) != _craftTarget) ResetCraftTarget();
			if (_dragSourceControl != null && !_dragSourceControl.GetGlobalRect().HasPoint(motion.Position)) _leftSource = true;
			if (_dragAllowed && !_dragging && motion.Position.DistanceTo(_dragStart) >= 8f) BeginItemDrag(motion.Position);
			if (_dragging)
			{
				_dragGhost.Position = motion.Position - Vector2.One * (ItemIconSize * 0.5f);
				GetViewport().SetInputAsHandled();
			}
			else GetViewport().SetInputAsHandled();
			return;
		}
		if (@event is not InputEventMouseButton mouse) return;
		if (_dragItem != 0 && mouse.ButtonIndex == MouseButton.Right && mouse.Pressed)
		{
			if (_dragging) AnimatePointerBack();
			ClearDrag();
			GetViewport().SetInputAsHandled();
			return;
		}

		if (_dragging)
		{
			if (mouse.ButtonIndex == MouseButton.Left && !mouse.Pressed) FinishItemDrag(mouse.Position);
			else if (mouse.ButtonIndex == MouseButton.Right && mouse.Pressed) { AnimatePointerBack(); ClearDrag(); }
			GetViewport().SetInputAsHandled();
			return;
		}

		if (mouse.ButtonIndex == MouseButton.Left && mouse.Pressed)
		{
			CancelSlotFlights();
			var hit = FindSlotAt(mouse.Position);
			if (hit?.Stack == null)
			{
				if (TryFindNonInventoryItem(mouse.Position, out _, out _) && _tooltipSourceControl == null) GetViewport().SetInputAsHandled();
				return;
			}
			if (!_readOnly && GetUiAvailableCount(PlayerManager.Instance?.CurrentScoutedPlayer, hit.Stack.Item) > 0)
			{
				_dragStack = hit.Stack;
				_dragIndex = hit.Index;
				_dragItem = hit.Stack.Item;
				_dragStart = mouse.Position;
				_dragSourceScreen = hit.Control.GetGlobalRect().GetCenter();
				_dragSourceControl = hit.Control;
				_dragAllowed = true;
				SynergyUI.Instance?.SetItemInteraction(true);
			}
			GetViewport().SetInputAsHandled();
			return;
		}
		if (_dragItem != 0 && mouse.ButtonIndex == MouseButton.Left && !mouse.Pressed)
		{
			if (_dragAllowed && !_dragging && mouse.Position.DistanceTo(_dragStart) >= 8f) BeginItemDrag(mouse.Position);
			if (_dragging) FinishItemDrag(mouse.Position);
			else
			{
				ClearDrag();
			}
			GetViewport().SetInputAsHandled();
			return;
		}
	}

	private SlotView FindSlotAt(Vector2 position)
	{
		if (!_panel.Visible || !_scroll.Visible || !_scroll.GetGlobalRect().HasPoint(position)) return null;
		if (!_dragging)
		{
			var hovered = GetViewport().GuiGetHoveredControl();
			if (hovered != null && !IsAncestorOf(hovered) && hovered.MouseFilter != Control.MouseFilterEnum.Ignore) return null;
		}
		return _slotViews.FirstOrDefault(slot => slot.Control.GetGlobalRect().HasPoint(position));
	}

	private void BeginItemDrag(Vector2 position)
	{
		_dragging = true;
		_hoveringItem = false;
		UnitDragController.Instance?.ClearHoveredUnitForItemInteraction();
		var sourceSlot = _slotViews.FirstOrDefault(slot => slot.Control == _dragSourceControl);
		if (sourceSlot?.Stack != null && sourceSlot.Stack.Count >= 2)
		{
			sourceSlot.Button.Icon = ItemCatalog.GetIcon(sourceSlot.Stack.Item);
			int remaining = sourceSlot.Stack.Count - 1;
			sourceSlot.CountLabel.Visible = ShouldShowStackCount(remaining, GameDatabase.GetItem(sourceSlot.Stack.Item)?.ToolKind ?? ItemToolKind.None);
			sourceSlot.CountLabel.Text = remaining.ToString();
		}
		else SetSlotContentsVisible(sourceSlot, false);
		_tooltipOwnerUnit = null;
		_lastTooltipTelemetryRevision = -1;
		_tooltipOwnerSlot = -1;
		_itemTooltip.Hide();
		_dragGhost.Texture = ItemCatalog.GetIcon(_dragItem);
		_dragGhost.Position = position - Vector2.One * (ItemIconSize * 0.5f);
		_dragGhost.Show();
		_dragShield.Show();
		SynergyUI.Instance?.SetItemInteraction(true);
	}

	private void ResetCraftTarget()
	{
		_craftTarget = null;
		_craftElapsed = 0f;
		SetCraftIndicatorVisible(false);
	}

	private void SetCraftIndicatorVisible(bool visible)
	{
		if (_craftIndicatorDivider != null) _craftIndicatorDivider.Visible = visible;
		if (_craftIndicatorBox != null) _craftIndicatorBox.Visible = visible;
		if (!visible && _craftProgress != null) _craftProgress.Value = 0f;
	}

	private bool HasInventoryRecipeAt(SlotView target)
	{
		var player = PlayerManager.Instance?.LocalPlayer;
		return !_readOnly && target?.Stack != null && !_hiddenFlightSlots.Contains(target)
			&& (target.Control != _dragSourceControl || _leftSource)
			&& ItemInventory.CanCombine(player, _dragItem, target.Stack.Item)
			&& GetUiAvailableCount(player, _dragItem) >= (_dragItem == target.Stack.Item ? 2 : 1)
			&& GetUiAvailableCount(player, target.Stack.Item) > 0;
	}

	private bool CanCraftAt(SlotView target) => !_craftDisarmed && HasInventoryRecipeAt(target);

	private void UpdateDragPreview(float delta)
	{
		var position = GetViewport().GetMousePosition();
		var slot = FindSlotAt(position);
		if (slot?.Control != _dragSourceControl) _leftSource = true;
		if (HasInventoryRecipeAt(slot))
		{
			SetItemDropOutline(null);
			bool canCraft = CanCraftAt(slot);
			if (canCraft)
			{
				if (_craftTarget != slot) { ResetCraftTarget(); _craftTarget = slot; _craftStarted = Time.GetTicksMsec(); }
				_craftElapsed = Mathf.Min(CraftHoldDuration, (Time.GetTicksMsec() - _craftStarted) / 1000f);
				bool ready = _craftElapsed >= CraftHoldDuration;
				_craftProgress.Value = _craftElapsed;
				_craftIndicatorLabel.Text = ready ? "Release to combine!" : "Hold to combine...";
				var color = ready ? new Color(0.32f, 0.90f, 0.45f) : new Color(1.0f, 0.84f, 0.30f);
				_craftIndicatorLabel.AddThemeColorOverride("font_color", color);
				if (_craftProgressFill != null) _craftProgressFill.BgColor = color;
			}
			else ResetCraftTarget();
			ShowItemTooltip(ItemInventory.GetCombinationRecipe(_dragItem, slot.Stack.Item), slot.Control.GetGlobalRect(), slot.Control, showCraftIndicator: canCraft);
			return;
		}
		ResetCraftTarget();
		if (slot != null || _panel.GetGlobalRect().HasPoint(position) || SynergyUI.Instance?.BlocksItemPreview(position) == true
			|| MoeChess.Shards.ShardUI.Instance?.BlocksItemPreview(position) == true
			|| ShopUI.Instance?.BlocksItemPreview(position) == true || UnitInspectCard.Instance?.BlocksItemPreview(position) == true)
		{ SetItemDropOutline(null); _itemTooltip.Hide(); _hoveringItem = false; _previewUnit = null; return; }
		_previewScanElapsed += delta;
		if (!_previewPointer.IsEqualApprox(position) || _previewScanElapsed >= 0.1f)
		{
			_previewPointer = position;
			_previewScanElapsed = 0f;
			_previewUnit = UnitDragController.Instance?.FindUnitAtScreen(position, false);
		}
		var players = PlayerManager.Instance;
		bool canDrop = players != null && GodotObject.IsInstanceValid(_previewUnit)
			&& ItemEquipment.CanDrop(players.LocalPlayerId, players.LocalPlayer, _previewUnit, _dragItem);
		UnitDragController.Instance?.ClearHoveredUnitForItemInteraction();
		if (canDrop
			&& ItemEquipment.GetAddRecipe(_previewUnit.Stats.items, _dragItem, out _) is { } recipe)
		{
			_tooltipSourceControl = null;
			_tooltipSourceHealthBar = null;
			ShowItemTooltip(recipe, new Rect2(position - Vector2.One * ItemIconSize * 0.5f, Vector2.One * ItemIconSize));
		}
		else { _itemTooltip.Hide(); _hoveringItem = false; }
		SetItemDropOutline(canDrop ? _previewUnit : null);
	}

	private void SetItemDropOutline(UnitBase target)
	{
		if (ReferenceEquals(_outlinedDropTarget, target)) return;
		if (GodotObject.IsInstanceValid(_outlinedDropTarget)) _outlinedDropTarget.SetOutlineVisible(false);
		_outlinedDropTarget = target;
		if (GodotObject.IsInstanceValid(_outlinedDropTarget)) _outlinedDropTarget.SetOutlineVisible(true);
	}

	private void FinishItemDrag(Vector2 position)
	{
		_suppressUnitHoverUntilMotion = true;
		var stack = _dragStack;
		int item = _dragItem;
		var target = FindSlotAt(position);
		if (target == _craftTarget && _craftElapsed >= CraftHoldDuration && CanCraftAt(target))
		{
			int second = target.Stack.Item;
			if (NetworkManager.Instance is { } craftingNetwork)
			{
				int requestId = ++_nextRequestId;
				_pendingDrops[requestId] = new PendingDrop { Item = item, Start = position, Return = _dragSourceScreen, End = target.Control.GetGlobalRect().GetCenter() };
				ClearDrag();
				craftingNetwork.RequestCombineInventoryItems(item, second, requestId);
			}
			else
			{
				Vector2 end = target.Control.GetGlobalRect().GetCenter();
				bool combined = ItemInventory.TryCombine(PlayerManager.Instance?.LocalPlayerId ?? 1, item, second);
				ClearDrag();
				AnimatePointerFlight(position, combined ? end : _dragSourceScreen, item);
			}
			return;
		}
		if (target != null)
		{
			if (_ordersByPlayer.TryGetValue(_displayedPlayerId, out var order) && _dragIndex >= 0 && _dragIndex < order.Count)
			{
				var oldPositions = _slotViews.Where(slot => slot.Stack != null).ToDictionary(slot => slot.Stack, slot => slot.Control.GetGlobalRect().GetCenter());
				if (target.Stack != null && target.Index >= 0 && target.Index < order.Count)
					(order[_dragIndex], order[target.Index]) = (order[target.Index], order[_dragIndex]);
				else if (target.Stack == null)
				{
					order.RemoveAt(_dragIndex);
					order.Insert(Math.Clamp(target.Index, 0, order.Count), stack);
				}
				UpdateSlotControls(order);
				ClearDrag();
				foreach (var destination in _slotViews)
				{
					if (destination.Stack == null || !oldPositions.TryGetValue(destination.Stack, out var previousCenter)) continue;
					Vector2 end = destination.Control.GetGlobalRect().GetCenter();
					if (destination.Stack != stack && previousCenter.IsEqualApprox(end)) continue;
					_slotFlights.Add(CreatePointerFlight(destination.Stack == stack ? position : previousCenter, end, destination.Stack.Item));
					_hiddenFlightSlots.Add(destination);
					SetSlotContentsVisible(destination, false);
				}
				return;
			}
		}
		_dragShield.Hide();
		GetViewport().UpdateMouseCursorState();
		if (_panel.GetGlobalRect().HasPoint(position))
		{
			AnimatePointerBack();
			ClearDrag();
			return;
		}
		var hovered = GetViewport().GuiGetHoveredControl();
		if (hovered != null && hovered.MouseFilter != Control.MouseFilterEnum.Ignore && !IsAncestorOf(hovered))
		{
			AnimatePointerBack();
			ClearDrag();
			return;
		}

		var camera = GetViewport().GetCamera3D();
		var controller = UnitDragController.Instance;
		var unit = camera != null && controller != null
			? controller.FindUnitAtScreen(position, false)
			: null;
		var network = NetworkManager.Instance;
		var players = PlayerManager.Instance;
		var player = players?.GetPlayer(players.LocalPlayerId);
		if (network != null && players != null && unit != null && ItemEquipment.CanDrop(players.LocalPlayerId, player, unit, item)
			&& players.TryGetUnitItemAddress(unit, out var hex, out int benchSlot))
		{
			Vector2 end = camera.UnprojectPosition(unit.GetAttachmentWorldPosition("chest"));
			int requestId = ++_nextRequestId;
			_pendingDrops[requestId] = new PendingDrop { Item = item, Start = position, Return = _dragSourceScreen, End = end };
			if (GameDatabase.GetItem(item)?.ToolKind != ItemToolKind.None)
				network.RequestUseItemTool(players.LocalPlayerId, item, hex, benchSlot, requestId);
			else network.RequestEquipItemFromInventory(players.LocalPlayerId, item, hex, benchSlot, requestId);
		}
		else AnimatePointerBack();
		ClearDrag();
	}

	public void ResolveItemDrop(int requestId, bool accepted)
	{
		if (!_pendingDrops.Remove(requestId, out var drop)) return;
		AnimatePointerFlight(drop.Start, accepted ? drop.End : drop.Return, drop.Item);
		if (_pendingDrops.Count == 0 && !IsPointerDragging) SynergyUI.Instance?.SetItemInteraction(false);
	}

	private void AnimatePointerBack() => AnimatePointerFlight(GetViewport().GetMousePosition(), _dragSourceScreen, _dragItem);

	private void AnimatePointerFlight(Vector2 start, Vector2 end, int item)
	{
		if (item <= 0) return;
		if (_pointerFlight != null && GodotObject.IsInstanceValid(_pointerFlight.Visual)) _pointerFlight.Visual.QueueFree();
		_pointerFlight = CreatePointerFlight(start, end, item);
	}

	private PointerFlight CreatePointerFlight(Vector2 start, Vector2 end, int item)
	{
		var visual = new TextureRect
		{
			Texture = ItemCatalog.GetIcon(item),
			CustomMinimumSize = Vector2.One * ItemIconSize,
			CustomMaximumSize = Vector2.One * ItemIconSize,
			Size = Vector2.One * ItemIconSize,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Position = start - Vector2.One * (ItemIconSize * 0.5f)
		};
		_overlayLayer.AddChild(visual);
		return new PointerFlight { Visual = visual, Start = start, End = end };
	}

	internal static bool ShouldShowStackCount(int count, ItemToolKind toolKind) => count > 1 && toolKind != ItemToolKind.Dismisser;

	private static bool ShouldShowStackCount(StackEntry stack) =>
		stack != null && ShouldShowStackCount(stack.Count, GameDatabase.GetItem(stack.Item)?.ToolKind ?? ItemToolKind.None);

	private void SetSlotContentsVisible(SlotView slot, bool visible)
	{
		if (slot == null || !GodotObject.IsInstanceValid(slot.Button)) return;
		slot.Button.Icon = visible && slot.Stack != null ? ItemCatalog.GetIcon(slot.Stack.Item) : null;
		slot.CountLabel.Visible = visible && ShouldShowStackCount(slot.Stack);
		if (visible && slot.Stack != null) slot.CountLabel.Text = slot.Stack.Count.ToString();
	}

	private void CancelSlotFlights()
	{
		foreach (var flight in _slotFlights) if (GodotObject.IsInstanceValid(flight.Visual)) flight.Visual.QueueFree();
		_slotFlights.Clear();
		foreach (var slot in _hiddenFlightSlots) SetSlotContentsVisible(slot, true);
		_hiddenFlightSlots.Clear();
		_hoverRefreshNeeded = true;
	}

	public void HideForShopHold()
	{
		_tooltipOwnerUnit = null;
		_lastTooltipTelemetryRevision = -1;
		_tooltipOwnerSlot = -1;
		_itemTooltip.Hide();
		_hoveringItem = false;
		_hoverRefreshNeeded = true;
	}

	public void AnimateReturn(int owner, int item, Vector3 source, float delay)
	{
		if (PlayerManager.Instance?.CurrentScoutedPlayerId != owner || !Visible || !source.IsFinite()) return;
		if (_itemButtons.TryGetValue(item, out var target) && GodotObject.IsInstanceValid(target)) _scroll.EnsureControlVisible(target);
		var ghost = new TextureRect { Texture = ItemCatalog.GetIcon(item), CustomMinimumSize = Vector2.One * ItemIconSize, CustomMaximumSize = Vector2.One * ItemIconSize, Size = Vector2.One * ItemIconSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
		_overlayLayer.AddChild(ghost);
		_returnFlights.Add(new ReturnFlight { Item = item, Source = source, Delay = delay, Visual = ghost });
	}

	public void AnimateReturnFromScreen(int owner, int item, Vector2 screenSource, float delay = 0f)
	{
		if (PlayerManager.Instance?.CurrentScoutedPlayerId != owner || !Visible || !screenSource.IsFinite()) return;
		if (_itemButtons.TryGetValue(item, out var target) && GodotObject.IsInstanceValid(target)) _scroll.EnsureControlVisible(target);
		var ghost = new TextureRect { Texture = ItemCatalog.GetIcon(item), CustomMinimumSize = Vector2.One * ItemIconSize, CustomMaximumSize = Vector2.One * ItemIconSize, Size = Vector2.One * ItemIconSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
		_overlayLayer.AddChild(ghost);
		_returnFlights.Add(new ReturnFlight { Item = item, UseScreenSource = true, ScreenSource = screenSource, Delay = delay, Visual = ghost });
	}

	private void OnPlayerScouted(int playerId, string playerName) => Refresh();

    public void SyncLayout(int stackCount = -1)
    {
        if (_panel == null || _scroll == null) return;
        var m = LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size);
        PanelWidth = m.ItemWidth;
        PanelHeight = m.BodyHeight;
        _panel.Position = m.ItemRect.Position;
        _panel.CustomMinimumSize = _panel.CustomMaximumSize = _panel.Size = m.ItemRect.Size;
        _panel.AddThemeStyleboxOverride("panel", LeftSidebarLayout.CreateSidebarPanelStyle((int)m.PanelPadding));
        _panelColumn?.AddThemeConstantOverride("separation", (int)m.HeaderGap);
        _header.CustomMinimumSize = new Vector2(0f, m.HeaderHeight);
        _header.AddThemeFontSizeOverride("font_size", m.HeaderFontSize);
        _dragGhost.CustomMinimumSize = _dragGhost.CustomMaximumSize = _dragGhost.Size = Vector2.One * m.IconSize;
        foreach (var slot in _slotViews.Concat(_pooledSlots))
        {
            slot.Button.CustomMinimumSize = slot.Button.CustomMaximumSize = slot.Button.Size = Vector2.One * m.IconSize;
            slot.CountLabel.AddThemeFontSizeOverride("font_size", m.CounterFontSize);
        }
        int oldRows = _visibleRows;
        _visibleRows = m.ItemVisibleRows;
        _grid.Columns = 1;
        _grid.CustomMinimumSize = Vector2.Zero;
        _scroll.CustomMinimumSize = Vector2.Zero;
        _grid.AddThemeConstantOverride("v_separation", (int)m.CellGap);
        foreach (var column in _columnBoxes) column.AddThemeConstantOverride("separation", (int)m.CellGap);
        SyncTooltipLayout();
        SynergyUI.Instance?.SyncLayout();
        MoeChess.Shards.ShardUI.Instance?.SyncLayout();
        if (oldRows != _visibleRows && _slotRows != 0) CallDeferred(nameof(Refresh));
    }

    private void SyncTooltipLayout()
    {
        var m = LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size);
        var size = new Vector2(m.TooltipWidth - 24f, 0f);
        _tooltipContent.CustomMinimumSize = size;
        _tooltipName.CustomMinimumSize = _tooltipDescription.CustomMinimumSize = _tooltipTelemetry.CustomMinimumSize = size;
        _tooltipName.AddThemeFontSizeOverride("font_size", m.TooltipTitleFontSize);
        _tooltipDescription.AddThemeFontSizeOverride("font_size", m.TooltipBodyFontSize);
        _tooltipTelemetry.AddThemeFontSizeOverride("font_size", m.TooltipSmallFontSize);
        foreach (Label label in _tooltipStats.GetChildren()) label.AddThemeFontSizeOverride("font_size", m.TooltipBodyFontSize);
        RefitItemTooltip();
    }

    private void RefitItemTooltip()
    {
        if (!_itemTooltip.Visible) return;
        var view = GetViewport().GetVisibleRect().Size;
        var m = LeftSidebarLayout.Compute(view);
        LeftSidebarLayout.FitTooltipPanel(_itemTooltip, m.TooltipWidth);
        PositionItemTooltip(view, m.TooltipWidth);
    }

	private void CancelReturnFlights()
	{
		foreach (var flight in _returnFlights)
			if (GodotObject.IsInstanceValid(flight.Visual)) flight.Visual.QueueFree();
		_returnFlights.Clear();
	}

	private static ColorRect CreateTooltipDivider() => new()
	{
		Visible = false,
		Color = LeftSidebarLayout.DividerColor,
		CustomMinimumSize = new Vector2(0, 1),
		SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
		MouseFilter = Control.MouseFilterEnum.Ignore
	};

	private void UpdateTooltipDividers()
	{
		_tooltipStatsDivider.Visible = _tooltipStats.Visible || _tooltipDescription.Visible || _tooltipTelemetry.Visible || _tooltipRecipesBox.Visible || _craftIndicatorBox.Visible;
		_tooltipDescriptionDivider.Visible = _tooltipStats.Visible && _tooltipDescription.Visible;
		_tooltipTelemetryDivider.Visible = _tooltipTelemetry.Visible && (_tooltipStats.Visible || _tooltipDescription.Visible);
		_tooltipRecipesDivider.Visible = _tooltipRecipesBox.Visible && (_tooltipStats.Visible || _tooltipDescription.Visible || _tooltipTelemetry.Visible);
		_craftIndicatorDivider.Visible = _craftIndicatorBox.Visible && (_tooltipStats.Visible || _tooltipDescription.Visible || _tooltipTelemetry.Visible || _tooltipRecipesBox.Visible);
	}

	private static bool HolderHasItem(UnitBase unit, int itemId, int slot)
	{
		if (unit?.Stats?.items == null || itemId <= 0) return false;
		if (slot >= 0 && slot < unit.Stats.items.Length) return unit.Stats.items[slot] == itemId;
		return Array.IndexOf(unit.Stats.items, itemId) >= 0;
	}

	private void ShowItemTooltip(ItemData item, Rect2 iconRect, Control sourceControl = null, bool showCraftIndicator = false)
	{
		if (item == null) return;
		SynergyUI.Instance?.SetItemInteraction(true);
		_hoveringItem = true;
		UnitDragController.Instance?.ClearHoveredUnitForItemInteraction();
		bool changed = _tooltipItemId != item.Id;
		ulong ownerId = GodotObject.IsInstanceValid(_tooltipOwnerUnit) ? _tooltipOwnerUnit.GetInstanceId() : 0UL;
		bool holderHasItem = ownerId != 0UL && HolderHasItem(_tooltipOwnerUnit, item.Id, _tooltipOwnerSlot);
		_lastTooltipTelemetryRevision = holderHasItem ? (_tooltipOwnerUnit.ItemEffects?.TelemetryRevision ?? -1) : -1;
		string telemetry = !showCraftIndicator && holderHasItem ? _tooltipOwnerUnit.ItemEffects?.GetItemSummary(item.Id, _tooltipOwnerSlot) ?? "" : "";
		bool ownerChanged = ownerId != _lastTooltipOwnerUnitId || _tooltipOwnerSlot != _lastTooltipOwnerSlot;
		_lastTooltipOwnerUnitId = ownerId;
		_lastTooltipOwnerSlot = _tooltipOwnerSlot;
		bool showRecipes = !showCraftIndicator && item.Tier == 1 && item.ToolKind == ItemToolKind.None;
		bool telemetryChanged = telemetry != _lastTooltipTelemetry;
		bool recipesChanged = showRecipes != _lastTooltipShowRecipes;
		_lastTooltipTelemetry = telemetry;
		_lastTooltipShowRecipes = showRecipes;
		_tooltipTelemetry.Text = string.IsNullOrWhiteSpace(telemetry) ? "" : $"This round: {telemetry}";
		_tooltipTelemetry.Visible = !string.IsNullOrWhiteSpace(telemetry);
		if (changed || recipesChanged)
		{
			_tooltipRecipesBox.Visible = showRecipes;
			if (showRecipes)
			{
				foreach (Node child in _tooltipRecipesRow.GetChildren())
				{
					_tooltipRecipesRow.RemoveChild(child);
					child.QueueFree();
				}
				foreach (int other in ItemCatalog.BasicItemIds)
				{
					var recipe = ItemCatalog.GetRecipe(item.Id, other);
					if (recipe == null) continue;
					_tooltipRecipesRow.AddChild(new TextureRect
					{
						CustomMinimumSize = Vector2.One * 26f,
						Texture = ItemCatalog.GetIcon(recipe.Id),
						ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
						StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
						MouseFilter = Control.MouseFilterEnum.Ignore
					});
				}
			}
		}
		bool indicatorChanged = _tooltipShowingCraftIndicator != showCraftIndicator;
		_tooltipItemId = item.Id;
		_tooltipShowingCraftIndicator = showCraftIndicator;
		if (sourceControl != null)
		{
			_tooltipSourceControl = sourceControl;
			_tooltipSourceHealthBar = null;
			_tooltipSourceSlot = -1;
		}
		if (changed) BuildTooltip(item);
		SetCraftIndicatorVisible(showCraftIndicator);
		UpdateTooltipDividers();
		var view = GetViewport().GetVisibleRect().Size;
		var m = LeftSidebarLayout.Compute(view);
		if (changed || ownerChanged || indicatorChanged || telemetryChanged || recipesChanged || !_itemTooltip.Visible)
		{
            SyncTooltipLayout();
            LeftSidebarLayout.FitTooltipPanel(_itemTooltip, m.TooltipWidth);
		}
		bool moved = !_tooltipAnchor.Position.IsEqualApprox(iconRect.Position) || !_tooltipAnchor.Size.IsEqualApprox(iconRect.Size);
		_tooltipAnchor = iconRect;
		if (changed || ownerChanged || indicatorChanged || telemetryChanged || recipesChanged || moved || !_itemTooltip.Visible) PositionItemTooltip(view, m.TooltipWidth);
		_itemTooltip.Show();
        CallDeferred(nameof(RefitItemTooltip));
	}

	private void PositionItemTooltip(Vector2 view, float width)
	{
		float height = _itemTooltip.Size.Y;
		if (_tooltipSourceControl != null && GodotObject.IsInstanceValid(_tooltipSourceControl)
			&& _tooltipSourceControl.HasMeta("tooltip_above") && _tooltipSourceControl.GetMeta("tooltip_above").AsBool())
		{
			float aboveX = Mathf.Clamp(_tooltipAnchor.GetCenter().X - width * 0.5f, 8f, view.X - width - 8f);
			float aboveY = Mathf.Clamp(_tooltipAnchor.Position.Y - height - 10f, 8f, view.Y - height - 8f);
			_itemTooltip.Position = new Vector2(Mathf.Round(aboveX), Mathf.Round(aboveY));
			return;
		}
		float x = _tooltipAnchor.GetCenter().X < view.X * 0.5f ? _tooltipAnchor.End.X + 8f : _tooltipAnchor.Position.X - width - 8f;
		float y = _tooltipAnchor.GetCenter().Y - height * 0.5f;
		_itemTooltip.Position = new Vector2(Mathf.Round(Mathf.Clamp(x, 0f, Mathf.Max(0f, view.X - width))), Mathf.Round(Mathf.Clamp(y, 0f, Mathf.Max(0f, view.Y - height))));
	}

	private void UpdateTooltipAnchor()
	{
		if (_tooltipOwnerUnit != null)
		{
			if (!GodotObject.IsInstanceValid(_tooltipOwnerUnit) || !HolderHasItem(_tooltipOwnerUnit, _tooltipItemId, _tooltipOwnerSlot))
			{
				_tooltipOwnerUnit = null;
				_lastTooltipTelemetryRevision = -1;
				_tooltipOwnerSlot = -1;
				_lastTooltipOwnerUnitId = 0;
				_lastTooltipOwnerSlot = -1;
				_lastTooltipTelemetry = "";
				_itemTooltip.Hide();
				_hoveringItem = false;
				_tooltipSourceControl = null;
				_tooltipSourceHealthBar = null;
				_hoverRefreshNeeded = true;
				SynergyUI.Instance?.SetItemInteraction(false);
				return;
			}
			int rev = _tooltipOwnerUnit.ItemEffects?.TelemetryRevision ?? -1;
			if (rev != _lastTooltipTelemetryRevision)
			{
				_lastTooltipTelemetryRevision = rev;
				string telemetry = _tooltipShowingCraftIndicator ? "" : _tooltipOwnerUnit.ItemEffects?.GetItemSummary(_tooltipItemId, _tooltipOwnerSlot) ?? "";
				if (telemetry != _lastTooltipTelemetry)
					ShowItemTooltip(GameDatabase.GetItem(_tooltipItemId), _tooltipAnchor, showCraftIndicator: _tooltipShowingCraftIndicator);
			}
		}
		Rect2 rect;
		if (_tooltipSourceControl != null)
		{
			if (GodotObject.IsInstanceValid(_tooltipSourceControl) && _tooltipSourceControl.IsVisibleInTree())
			{
				rect = _tooltipSourceControl.GetGlobalRect();
				UpdateTooltipPositionIfMoved(rect);
				return;
			}
		}
		if (_tooltipSourceHealthBar != null && GodotObject.IsInstanceValid(_tooltipSourceHealthBar)
			&& _tooltipSourceHealthBar.TryGetEquipmentItemRect(_tooltipSourceSlot, _tooltipItemId, out rect))
		{
			UpdateTooltipPositionIfMoved(rect);
			return;
		}
		_tooltipOwnerUnit = null;
		_lastTooltipTelemetryRevision = -1;
		_tooltipOwnerSlot = -1;
		_itemTooltip.Hide();
		_hoveringItem = false;
		_tooltipSourceControl = null;
		_tooltipSourceHealthBar = null;
		SynergyUI.Instance?.SetItemInteraction(false);
	}

	private void UpdateTooltipPositionIfMoved(Rect2 rect)
	{
		if (_tooltipAnchor.Position.IsEqualApprox(rect.Position) && _tooltipAnchor.Size.IsEqualApprox(rect.Size)) return;
		_tooltipAnchor = rect;
		PositionItemTooltip(GetViewport().GetVisibleRect().Size, _itemTooltip.Size.X);
	}

	private void UpdateItemHover(Vector2 position)
	{
		if (ShopUI.Instance?.IsHoldingCard == true) { HideForShopHold(); return; }
		var slot = FindSlotAt(position);
		if (slot != null && _hiddenFlightSlots.Contains(slot)) { _tooltipOwnerUnit = null; _lastTooltipTelemetryRevision = -1; _tooltipOwnerSlot = -1; _itemTooltip.Hide(); return; }
		if (slot?.Stack != null)
		{
			_tooltipOwnerUnit = null;
			_lastTooltipTelemetryRevision = -1;
			_tooltipOwnerSlot = -1;
			ShowItemTooltip(GameDatabase.GetItem(slot.Stack.Item), slot.Control.GetGlobalRect(), slot.Control);
			return;
		}
		if (TryFindNonInventoryItem(position, out int itemId, out var rect))
		{
			ShowItemTooltip(GameDatabase.GetItem(itemId), rect);
			return;
		}
		_hoveringItem = false;
		_tooltipOwnerUnit = null;
		_lastTooltipTelemetryRevision = -1;
		_tooltipOwnerSlot = -1;
		_itemTooltip.Hide();
		_tooltipSourceControl = null;
		_tooltipSourceHealthBar = null;
		_tooltipSourceSlot = -1;
		SynergyUI.Instance?.SetItemInteraction(false);
	}

	private int GetUiAvailableCount(PlayerData player, int itemId) => Math.Max(0,
		ItemInventory.GetAvailableCount(player, itemId) - _pendingDrops.Values.Count(drop => drop.Item == itemId));

	private bool TryFindNonInventoryItem(Vector2 position, out int itemId, out Rect2 rect)
	{
		_tooltipOwnerUnit = null;
		_lastTooltipTelemetryRevision = -1;
		_tooltipOwnerSlot = -1;
		_tooltipSourceControl = null;
		_tooltipSourceHealthBar = null;
		_tooltipSourceSlot = -1;
		var hovered = GetViewport().GuiGetHoveredControl();
		if (hovered != null)
		{
			if (!IsAncestorOf(hovered) && hovered.HasMeta("item_id"))
			{
				itemId = (int)hovered.GetMeta("item_id").AsInt32();
				if (hovered.HasMeta("item_owner_unit") && UnitInspectCard.Instance?.InspectedUnit is { } inspected
					&& GodotObject.IsInstanceValid(inspected) && inspected.GetInstanceId() == hovered.GetMeta("item_owner_unit").AsUInt64())
				{
					_tooltipOwnerUnit = inspected;
					_tooltipOwnerSlot = hovered.HasMeta("item_slot") ? hovered.GetMeta("item_slot").AsInt32() : -1;
				}
				rect = hovered.GetGlobalRect();
				_tooltipSourceControl = hovered;
				return GameDatabase.GetItem(itemId) != null;
			}
			itemId = 0;
			rect = default;
			return false;
		}
		int viewedBoard = PovRenderOptimizer.ViewedBoardId;
		var viewedUnits = UnitBase.GetUnitsForBoard(viewedBoard);
		if (viewedUnits == null) { itemId = 0; rect = default; return false; }
		for (int i = 0; i < viewedUnits.Count; i++)
		{
			var unit = viewedUnits[i];
			if (!GodotObject.IsInstanceValid(unit) || unit.HealthBar3D == null) continue;
			if (unit.BoardId != viewedBoard || unit.CurrentPovTier != PovVisibilityTier.Full || !unit.IsVisibleInTree()) continue;
			if (unit.HealthBar3D.TryGetEquipmentItemAtScreen(position, out itemId, out rect, out int slot))
			{
				_tooltipOwnerUnit = unit;
				_tooltipOwnerSlot = slot;
				_tooltipSourceHealthBar = unit.HealthBar3D;
				_tooltipSourceSlot = slot;
				return true;
			}
		}
		itemId = 0;
		rect = default;
		return false;
	}

	private void BuildTooltip(ItemData item)
	{
		_tooltipName.Text = item.Name;
		foreach (Node child in _tooltipStats.GetChildren()) { _tooltipStats.RemoveChild(child); child.QueueFree(); }
		int bodyFont = LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size).TooltipBodyFontSize;
		foreach (var (text, colorHex) in ItemCatalog.GetStatLines(item))
		{
			var label = new Label { Text = text, Modulate = new Color(colorHex), MouseFilter = Control.MouseFilterEnum.Ignore };
			label.AddThemeFontSizeOverride("font_size", bodyFont);
			_tooltipStats.AddChild(label);
		}
		_tooltipStats.Visible = _tooltipStats.GetChildCount() > 0;
		_tooltipDescription.Text = item.can_ability_crit ? "Abilities can crit." : item.ToolKind != ItemToolKind.None || ItemCatalog.HasUniqueEffect(item) ? item.Description : "";
		_tooltipDescription.Visible = !string.IsNullOrWhiteSpace(_tooltipDescription.Text);
	}
	internal void ClearDrag()
	{
		SetItemDropOutline(null);
		ResetCraftTarget();
		_craftDisarmed = false;
		_leftSource = false;
		_previewUnit = null;
		_previewPointer = new Vector2(float.NaN, float.NaN);
		if (_dragging) _itemTooltip.Hide();
		_hoverRefreshNeeded = true;
		if (_dragging) _suppressUnitHoverUntilMotion = true;
		_dragItem = 0;
		_dragging = false;
		_dragAllowed = false;
		_dragStack = null;
		_dragIndex = -1;
		SetSlotContentsVisible(_slotViews.FirstOrDefault(slot => slot.Control == _dragSourceControl), true);
		_dragSourceControl = null;
		if (_dragGhost != null) _dragGhost.Hide();
		if (_dragShield != null) _dragShield.Hide();
		if (_pendingDrops.Count == 0 && !_itemTooltip.Visible) SynergyUI.Instance?.SetItemInteraction(false);
	}

	internal bool CancelSelection()
	{
		if (_dragItem == 0) return false;
		ClearDrag();
		Refresh();
		return true;
	}
}
