using Godot;

internal sealed class UnitEquipmentIcons
{
	public static uint ScreenRectRevision { get; private set; }
	private readonly Node3D _root;
	private readonly Sprite3D[] _icons = new Sprite3D[3];
	private readonly int[] _shownItems = new int[3];
	private readonly Rect2[] _screenRects = new Rect2[3];
	private readonly bool[] _screenRectValid = new bool[3];
	private Camera3D _cachedCamera;
	private Transform3D _cachedCameraTransform;
	private Projection _cachedProjection;
	private Vector2 _cachedViewportSize;
	private Vector3 _cachedBarCenter;
	private bool _hasLayoutCache;

	public UnitEquipmentIcons(UnitBase unit)
	{
		_root = new Node3D { Name = "EquipmentIcons" };
		_root.TopLevel = true;
		unit.AddChild(_root);
		for (int slot = 0; slot < _icons.Length; slot++)
		{
			var icon = new Sprite3D
			{
				Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				PixelSize = CombatUiStyle.BarPixelSize * 0.75f,
				NoDepthTest = true,
				RenderPriority = 21,
				AlphaCut = SpriteBase3D.AlphaCutMode.Disabled,
				Visible = false
			};
			_root.AddChild(icon);
			_icons[slot] = icon;
		}
	}

	public void Refresh(UnitBase unit, Vector3 barCenter, PovVisibilityTier tier, CameraFrustumSnapshot cameraSnapshot = null)
	{
		bool shouldShow = tier == PovVisibilityTier.Full && !unit.Stats.IsDead && !unit.IsBeingDragged
			&& (unit.CurrentState == UnitState.OnField || unit.CurrentState == UnitState.Benched);
		if (!shouldShow)
		{
			Hide();
			return;
		}
		var items = unit.Stats.items;
		bool hasAnyItem = items != null && (items[0] > 0 || items[1] > 0 || items[2] > 0);
		if (!hasAnyItem)
		{
			if (_shownItems[0] != 0 || _shownItems[1] != 0 || _shownItems[2] != 0)
			{
				for (int slot = 0; slot < _icons.Length; slot++)
				{
					_shownItems[slot] = 0;
					_icons[slot].Texture = null;
					_icons[slot].Visible = false;
				}
				ScreenRectRevision++;
			}
			Hide();
			return;
		}
		Camera3D camera;
		Transform3D cameraTransform;
		Projection projection;
		Vector2 viewportSize;
		if (cameraSnapshot != null && cameraSnapshot.IsValid && cameraSnapshot.Camera != null)
		{
			camera = cameraSnapshot.Camera;
			cameraTransform = cameraSnapshot.Transform;
			projection = cameraSnapshot.Projection;
			viewportSize = cameraSnapshot.ViewportSize;
		}
		else
		{
			var viewport = unit.GetViewport();
			camera = viewport?.GetCamera3D();
			if (camera == null) { Hide(); return; }
			cameraTransform = camera.GetCameraTransform();
			projection = camera.GetCameraProjection();
			viewportSize = viewport.GetVisibleRect().Size;
		}
		bool itemsChanged = false;
		for (int slot = 0; slot < _icons.Length; slot++)
			if (_shownItems[slot] != unit.Stats.items[slot]) { itemsChanged = true; break; }
		if (_hasLayoutCache && _root.Visible && !itemsChanged && camera == _cachedCamera
			&& cameraTransform == _cachedCameraTransform && projection == _cachedProjection
			&& viewportSize == _cachedViewportSize && barCenter.IsEqualApprox(_cachedBarCenter)) return;
		_root.Visible = true;
		_cachedCamera = camera;
		_cachedCameraTransform = cameraTransform;
		_cachedProjection = projection;
		_cachedViewportSize = viewportSize;
		_cachedBarCenter = barCenter;
		_hasLayoutCache = true;
		Vector3 right = camera.GlobalBasis.X.Normalized();
		Vector3 up = camera.GlobalBasis.Y.Normalized();
		float scale = Mathf.Clamp(camera.GlobalPosition.DistanceTo(barCenter) / 28.5f, 0.70f, 1.25f);
		float pixel = CombatUiStyle.BarPixelSize * scale;
		float barWorldWidth = CombatUiStyle.BarPlateWidth * pixel;
		float gap = 3f * pixel;
		float iconWorld = (barWorldWidth - gap * 2f) / 3f;
		_root.GlobalPosition = barCenter + up * ((CombatUiStyle.BarPlateHeight * 0.5f) * pixel + iconWorld * 0.5f + gap);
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
				ScreenRectRevision++;
			}
			icon.PixelSize = iconWorld / 64f;
			if (itemId > 0)
			{
				float left = -barWorldWidth * 0.5f + shown * (iconWorld + gap);
				icon.GlobalPosition = _root.GlobalPosition + right * (left + iconWorld * 0.5f);
				CacheScreenRect(camera, slot, icon.GlobalPosition, right, up, icon.PixelSize);
				shown++;
			}
			else InvalidateRect(slot);
		}
	}

	public void Hide()
	{
		if (!_root.Visible && !_hasLayoutCache) return;
		_root.Visible = false;
		_hasLayoutCache = false;
		InvalidateRects();
	}

	private void CacheScreenRect(Camera3D camera, int slot, Vector3 position, Vector3 right, Vector3 up, float pixelSize)
	{
		Vector3 halfX = right * (32f * pixelSize);
		Vector3 halfY = up * (32f * pixelSize);
		Vector2 center = camera.UnprojectPosition(position);
		Vector2 edgeX = camera.UnprojectPosition(position + halfX);
		Vector2 edgeY = camera.UnprojectPosition(position + halfY);
		Vector2 size = new(center.DistanceTo(edgeX) * 2f, center.DistanceTo(edgeY) * 2f);
		var rect = new Rect2(center - size * 0.5f, size);
		if (!_screenRectValid[slot] || !_screenRects[slot].Position.IsEqualApprox(rect.Position)
			|| !_screenRects[slot].Size.IsEqualApprox(rect.Size)) ScreenRectRevision++;
		_screenRects[slot] = rect;
		_screenRectValid[slot] = true;
	}

	private void InvalidateRect(int slot)
	{
		if (!_screenRectValid[slot]) return;
		_screenRectValid[slot] = false;
		ScreenRectRevision++;
	}

	private void InvalidateRects()
	{
		for (int i = 0; i < _screenRectValid.Length; i++) InvalidateRect(i);
	}

	public bool TryGetItemAtScreen(UnitBase unit, Vector2 screenPosition, out int itemId, out Rect2 screenRect, out int slotIndex)
	{
		itemId = 0;
		screenRect = default;
		slotIndex = -1;
		if (!_root.Visible) return false;
		for (int slot = 0; slot < _icons.Length; slot++)
		{
			var icon = _icons[slot];
			if (!icon.Visible || icon.Texture == null || !_screenRectValid[slot]) continue;
			var rect = _screenRects[slot];
			if (!rect.HasPoint(screenPosition)) continue;
			itemId = unit.Stats.items[slot];
			screenRect = rect;
			slotIndex = slot;
			return itemId > 0;
		}
		return false;
	}

	public bool TryGetItemRect(UnitBase unit, int slot, int expectedItemId, out Rect2 screenRect)
	{
		screenRect = default;
		if (!_root.Visible || slot < 0 || slot >= _icons.Length || unit.Stats.items[slot] != expectedItemId) return false;
		var icon = _icons[slot];
		if (!icon.Visible || unit.Stats.items[slot] <= 0 || !_screenRectValid[slot]) return false;
		screenRect = _screenRects[slot];
		return true;
	}
}
