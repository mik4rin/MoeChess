using System.Linq;
using Godot;
using MoeChess.Network;

public partial class ItemInventoryUI : CanvasLayer
{
	private GridContainer _grid;
	private Label _empty;
	private int _selectedItem;
	private string _inventorySignature;
	public static ItemInventoryUI Instance { get; private set; }
	internal bool HasSelection => _selectedItem != 0 && Visible;

	public override void _Ready()
	{
		Instance = this;
		Layer = 8;
		var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
		AddChild(panel);
		panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
		panel.GrowVertical = Control.GrowDirection.Begin;
		panel.OffsetLeft = 24;
		panel.OffsetRight = 252;
		panel.OffsetTop = -59;
		panel.OffsetBottom = -59;

		var column = new VBoxContainer();
		panel.AddChild(column);
		column.AddChild(new Label { Text = "Items" });
		_grid = new GridContainer { Columns = 4 };
		column.AddChild(_grid);
		_empty = new Label { Text = "Empty" };
		column.AddChild(_empty);

		PlayerManager.Instance.PlayersUpdated += Refresh;
		Refresh();
	}

	public override void _ExitTree()
	{
		if (PlayerManager.Instance is { } players) players.PlayersUpdated -= Refresh;
		if (Instance == this) Instance = null;
	}

	private void Refresh()
	{
		var manager = PlayerManager.Instance;
		var player = manager?.LocalPlayer;
		Visible = player != null && !manager.IsSpectatingOnly(player.Id);
		var counts = player?.ItemInventory.GroupBy(id => id).OrderBy(group => group.Key)
			.Select(group => (Id: group.Key, Count: group.Count())).ToArray();
		if (_selectedItem > 0 && (counts == null || !counts.Any(group => group.Id == _selectedItem))) _selectedItem = 0;
		string signature = $"{_selectedItem}:" + (counts == null ? "" : string.Join(",", counts));
		if (signature == _inventorySignature) return;
		_inventorySignature = signature;
		foreach (Node child in _grid.GetChildren())
		{
			_grid.RemoveChild(child);
			child.QueueFree();
		}

		_empty.Visible = counts == null || counts.Length == 0;
		if (counts == null) return;
		foreach (var stack in counts)
		{
			if (GameDatabase.GetItem(stack.Id) is not { } item) continue;
			int itemId = stack.Id;
			var button = ItemIconButton.Create(item, stack.Count, "Click, then select a unit to equip.");
			button.ToggleMode = true;
			button.ButtonPressed = _selectedItem == itemId;
			button.Pressed += () =>
			{
				_selectedItem = _selectedItem == itemId ? 0 : itemId;
				Refresh();
			};
			_grid.AddChild(button);
		}
	}

	internal bool HandleUnitClick(UnitBase unit)
	{
		if (_selectedItem == 0 || !Visible) return false;
		var network = NetworkManager.Instance;
		int playerId = PlayerManager.Instance.LocalPlayerId;
		if (network?.CanEditUnitItems(unit) == true && ItemEquipment.HasRoomFor(unit, _selectedItem)
			&& unit.GetEquipmentTarget(out var hex, out int benchSlot))
		{
			network.RequestEquipItemFromInventory(playerId, _selectedItem, hex, benchSlot);
			_selectedItem = 0;
			Refresh();
		}
		return true;
	}

	internal bool CancelSelection()
	{
		if (_selectedItem == 0) return false;
		_selectedItem = 0;
		Refresh();
		return true;
	}
}

public static class ItemIconButton
{
	public static Button Create(ItemData item, int count = 0, string action = "")
	{
		var button = new Button
		{
			CustomMinimumSize = new Vector2(48f, 48f),
			Icon = ItemCatalog.GetIcon(item.Id),
			ExpandIcon = true,
			IconAlignment = HorizontalAlignment.Center,
			FocusMode = Control.FocusModeEnum.None,
			TooltipText = string.IsNullOrEmpty(action) ? $"{item.Name}\n{item.Description}" : $"{item.Name}\n{item.Description}\n{action}"
		};
		if (count <= 0) return button;

		var shade = new TextureRect
		{
			Texture = new GradientTexture2D
			{
				Gradient = new Gradient { Colors = new[] { new Color(0f, 0f, 0f, 0f), new Color(0f, 0f, 0f, 0.95f) } },
				FillFrom = new Vector2(0.15f, 0.1f),
				FillTo = Vector2.One
			},
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		button.AddChild(shade);
		shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
		shade.OffsetLeft = -30;
		shade.OffsetTop = -23;
		shade.OffsetRight = -2;
		shade.OffsetBottom = -2;

		var label = new Label
		{
			Text = count.ToString(),
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Bottom,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		label.AddThemeFontSizeOverride("font_size", 14);
		label.AddThemeColorOverride("font_outline_color", Colors.Black);
		label.AddThemeConstantOverride("outline_size", 3);
		shade.AddChild(label);
		label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		label.OffsetRight = -2;
		return button;
	}
}
