using System;
using Godot;

// Data-only health bar state rendered batched by HealthBarRenderer.
public partial class UnitHealthBar3D : Node3D
{
	private UnitBase _unit;
	public UnitBase OwnerUnit => _unit;
	internal bool PreviewVisible { get; set; }
	private UnitEquipmentIcons _equipmentIcons;

	private int _cachedHp = -1;
	private int _cachedMaxHp = -1;
	private int _cachedMana = -1;
	private int _cachedMaxMana = -1;
	private Color _cachedColor = Colors.Transparent;
	private int _cachedStar = -1;
	private bool _cachedIsReaved = false;

	private bool _renderState;
	private float _hpRatio = 1f;
	private float _manaRatio = 1f;
	private float _targetHpRatio = 1f;
	private float _currentHpRatio = 1f;
	private float _targetManaRatio = 1f;
	private float _currentManaRatio = 1f;
	private bool _initializedRatios;

	private int _star = 1;
	private Color _fillColor = Colors.White;
	private PovVisibilityTier _povTier = PovVisibilityTier.Full;

	public bool ShouldRender => _renderState && Visible && _povTier == PovVisibilityTier.Full;
	public float HpRatio => _hpRatio;
	public float ManaRatio => _manaRatio;
	public float DivSpacingRatio
	{
		get
		{
			float maxHp = _cachedMaxHp > 0 ? _cachedMaxHp : (_unit?.Stats != null ? _unit.Stats.health_total : 1f);
			return maxHp > 1200f ? (1200f / maxHp) : 0f;
		}
	}
	public int Star => _star;
	public Color FillColor => _fillColor;
	public bool IsReaved => _unit?.Stats != null && _unit.Stats.IsReaved;
	public Color ManaColor => IsReaved ? CombatUiStyle.BarManaFillReaved : CombatUiStyle.BarManaFill;
	public float Pulse { get; private set; }

	public void InvalidateColor() => _cachedColor = Colors.Transparent;

	public void ApplyPovTier(PovVisibilityTier tier)
	{
		if (_povTier == tier) return;
		_povTier = tier;
		RefreshEquipmentIcons();

		if (tier != PovVisibilityTier.Full)
		{
			_currentHpRatio = _targetHpRatio;
			_currentManaRatio = _targetManaRatio;
			_hpRatio = _targetHpRatio;
			_manaRatio = _targetManaRatio;
			SetProcess(false);
		}
		else if (_renderState)
		{
			bool animating = (Mathf.Abs(_currentHpRatio - _targetHpRatio) > 0.001f) || (Mathf.Abs(_currentManaRatio - _targetManaRatio) > 0.001f);
			if (animating)
			{
				SetProcess(true);
			}
		}
	}

	public override void _Ready()
	{
		Node parent = GetParent();
		_unit = parent as UnitBase ?? parent?.GetParent() as UnitBase;
		if (_unit != null) _unit.Stats.EquipmentChanged += UpdateBars;
		HealthBarRenderer.Ensure();
		UpdatePosition();
		UpdateBars();
	}

	public void UpdatePosition()
	{
		if (_unit == null) return;
		float scale = _unit.ModelScale > 0.1f ? _unit.ModelScale : 1.0f;
		float headY = Mathf.Clamp(_unit.GetHeadHeight(), 1.4f, 3.5f);
		float overheadGap = 0.32f + 0.05f * scale;

		Vector3 modelOffset = _unit.VisualModel != null ? _unit.VisualModel.Position : Vector3.Zero;
		Position = new Vector3(modelOffset.X, headY + overheadGap, modelOffset.Z);
	}

	private void RefreshEquipmentIcons()
	{
		if (_unit != null) RefreshEquipmentIconsAt(_unit.GetVisualWorldPosition() + Position);
	}

	public void RefreshEquipmentIconsAt(Vector3 barWorldPosition, CameraFrustumSnapshot cameraSnapshot = null)
	{
		if (_unit == null) return;
		if (_unit.Stats.GetEquippedItemCount() == 0)
		{
			_equipmentIcons?.Hide();
			return;
		}
		_equipmentIcons ??= new UnitEquipmentIcons(_unit);
		_equipmentIcons.Refresh(_unit, barWorldPosition, _povTier, cameraSnapshot);
	}

	public bool TryGetEquipmentItemAtScreen(Vector2 position, out int itemId, out Rect2 screenRect, out int slotIndex)
	{
		if (_unit != null && _equipmentIcons != null)
			return _equipmentIcons.TryGetItemAtScreen(_unit, position, out itemId, out screenRect, out slotIndex);
		itemId = 0;
		screenRect = default;
		slotIndex = -1;
		return false;
	}

	public bool TryGetEquipmentItemRect(int slotIndex, int expectedItemId, out Rect2 screenRect)
	{
		if (_unit != null && _equipmentIcons != null)
			return _equipmentIcons.TryGetItemRect(_unit, slotIndex, expectedItemId, out screenRect);
		screenRect = default;
		return false;
	}


	private int _refreshDeferralDepth;
	private bool _refreshPending;

	public void BeginRefreshDeferral() => _refreshDeferralDepth++;

	public void EndRefreshDeferral()
	{
		if (_refreshDeferralDepth == 0) return;
		if (--_refreshDeferralDepth == 0 && _refreshPending)
		{
			_refreshPending = false;
			UpdateBars();
		}
	}

	public void UpdateBars()
	{
		if (_refreshDeferralDepth > 0) { _refreshPending = true; return; }
		if (_unit == null) return;

		int curHp = _unit.Stats.health_current;
		int maxHp = Mathf.Max(1, _unit.Stats.health_total);
		int curMana = _unit.Stats.mana_current;
		int maxMana = Mathf.Max(1, _unit.Stats.mana_total);

		// Only show when fielded on hexes and not dead
		bool shouldBeVisible = PreviewVisible || (_unit.CurrentState == UnitState.OnField
			&& !_unit.IsBeingDragged
			&& !_unit.Stats.IsDead);

		bool visibilityChanged = (_renderState != shouldBeVisible);
		if (visibilityChanged)
		{
			_renderState = shouldBeVisible;
			Visible = shouldBeVisible;
			if (Visible)
			{
				UpdatePosition();
				_currentHpRatio = Mathf.Clamp((float)curHp / maxHp, 0f, 1f);
				_currentManaRatio = Mathf.Clamp((float)curMana / maxMana, 0f, 1f);
				_hpRatio = _currentHpRatio;
				_manaRatio = _currentManaRatio;
			}
		}

		RefreshEquipmentIcons();
		if (!shouldBeVisible)
		{
			SetProcess(false);
			return;
		}
		int localPlayerId = PlayerManager.Instance != null ? PlayerManager.Instance.LocalPlayerId : 1;
		bool isOwnUnit = (_unit.OwningPlayerNumber == localPlayerId);

		// HP bar color: green (own), orange (scouted visitor), red (other enemy)
		Color hpColor = _cachedColor;
		if (hpColor == Colors.Transparent)
		{
			if (isOwnUnit)
			{
				hpColor = CombatUiStyle.BarHpOwn;
			}
			else
			{
				int bId = _unit.BoardId > 0 ? _unit.BoardId : localPlayerId;
				bool boardHasLocalPlayer = false;
				var boardUnits = UnitBase.GetUnitsForBoard(bId);
				if (boardUnits != null)
				{
					for (int i = 0; i < boardUnits.Count; i++)
					{
						if (boardUnits[i].OwningPlayerNumber == localPlayerId)
						{
							boardHasLocalPlayer = true;
							break;
						}
					}
				}

				hpColor = (!boardHasLocalPlayer && _unit.IsEnemyUnit)
					? CombatUiStyle.BarHpEnemyOrange
					: CombatUiStyle.BarHpEnemy;
			}
		}

		int star = Mathf.Clamp(_unit.Stats.star_lv, 1, 3);
		bool starChanged = star != _cachedStar;
		bool isReaved = IsReaved;
		bool reavedChanged = isReaved != _cachedIsReaved;

		_targetHpRatio = Mathf.Clamp((float)curHp / maxHp, 0f, 1f);
		_targetManaRatio = Mathf.Clamp((float)curMana / maxMana, 0f, 1f);

		if (!_initializedRatios)
		{
			_initializedRatios = true;
			_currentHpRatio = _targetHpRatio;
			_currentManaRatio = _targetManaRatio;
			_hpRatio = _targetHpRatio;
			_manaRatio = _targetManaRatio;
		}

		// Skip update when metrics and visibility are unchanged
		if (!visibilityChanged && !starChanged && !reavedChanged && curHp == _cachedHp && maxHp == _cachedMaxHp && curMana == _cachedMana && maxMana == _cachedMaxMana && hpColor == _cachedColor)
		{
			return;
		}

		_cachedHp = curHp;
		_cachedMaxHp = maxHp;
		_cachedMana = curMana;
		_cachedMaxMana = maxMana;
		_cachedColor = hpColor;
		_cachedStar = star;
		_cachedIsReaved = isReaved;

		_star = star;
		_fillColor = new Color(hpColor.R, hpColor.G, hpColor.B, isReaved ? 1.0f : 0.0f);

		bool animating = (Mathf.Abs(_currentHpRatio - _targetHpRatio) > 0.001f) || (Mathf.Abs(_currentManaRatio - _targetManaRatio) > 0.001f);
		Pulse = 0f;
		if (_povTier != PovVisibilityTier.Full)
		{
			_currentHpRatio = _targetHpRatio;
			_currentManaRatio = _targetManaRatio;
			_hpRatio = _targetHpRatio;
			_manaRatio = _targetManaRatio;
			SetProcess(false);
		}
		else
		{
			SetProcess(animating);
		}
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		float easeT = 1.0f - Mathf.Exp(-14.0f * dt);

		bool animating = false;
		if (Mathf.Abs(_currentHpRatio - _targetHpRatio) > 0.001f)
		{
			_currentHpRatio = Mathf.Lerp(_currentHpRatio, _targetHpRatio, easeT);
			animating = true;
		}
		else
		{
			_currentHpRatio = _targetHpRatio;
		}

		if (Mathf.Abs(_currentManaRatio - _targetManaRatio) > 0.001f)
		{
			_currentManaRatio = Mathf.Lerp(_currentManaRatio, _targetManaRatio, easeT);
			animating = true;
		}
		else
		{
			_currentManaRatio = _targetManaRatio;
		}

		_hpRatio = _currentHpRatio;
		_manaRatio = _currentManaRatio;

		if (!animating)
		{
			SetProcess(false);
		}
	}
}
