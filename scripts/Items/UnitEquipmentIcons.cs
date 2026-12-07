using Godot;

internal sealed class UnitEquipmentIcons
{
	private readonly Node3D _root;
	private readonly Sprite3D[] _icons = new Sprite3D[3];
	private readonly int[] _shownItems = new int[3];

	public UnitEquipmentIcons(UnitBase unit)
	{
		_root = new Node3D { Name = "EquipmentIcons" };
		unit.AddChild(_root);
		for (int slot = 0; slot < _icons.Length; slot++)
		{
			var icon = new Sprite3D
			{
				Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				PixelSize = 0.0055f,
				Visible = false
			};
			_root.AddChild(icon);
			_icons[slot] = icon;
		}
	}

	public void Refresh(UnitBase unit, Vector3 healthBarPosition, PovVisibilityTier tier)
	{
		_root.Visible = tier == PovVisibilityTier.Full && !unit.Stats.IsDead && !unit.IsBeingDragged
			&& (unit.CurrentState == UnitState.OnField || unit.CurrentState == UnitState.Benched);
		if (!_root.Visible) return;
		_root.GlobalPosition = unit.ToGlobal(healthBarPosition) + Vector3.Up * 0.42f;
		var camera = unit.GetViewport()?.GetCamera3D();
		if (camera == null) return;
		Vector3 right = camera.GlobalBasis.X.Normalized();
		int count = unit.Stats.GetEquippedItemCount();
		int shown = 0;
		for (int slot = 0; slot < _icons.Length; slot++)
		{
			var icon = _icons[slot];
			int itemId = unit.Stats.items[slot];
			if (_shownItems[slot] != itemId)
			{
				_shownItems[slot] = itemId;
				icon.Texture = ItemCatalog.GetIcon(itemId);
				icon.Visible = icon.Texture != null;
			}
			if (itemId > 0) icon.GlobalPosition = _root.GlobalPosition + right * ((shown++ - (count - 1) * 0.5f) * 0.39f);
		}
	}
}
