using System.Collections.Generic;
using System;
using Godot;
using MoeChess.UI;

public partial class UnitInspectCard : CanvasLayer
{
	private PanelContainer _cardPanel;
	private Label _unitNameLabel;
	private Label _starLabel;
	private Label _costLabel;
	private Label _ownerLabel;
	private Label _originTraitLabel;
	private ProgressBar _hpBar;
	private Label _hpText;
	private Label _hpBonusLabel;
	private ProgressBar _mpBar;
	private Label _mpText;
	private Label _mpBonusLabel;
	private StyleBoxFlat _mpStyle;

	// Combat stats
	private Label _adLabel;
	private Label _apLabel;
	private Label _armorLabel;
	private Label _mrLabel;
	private Label _asLabel;
	private Label _critLabel;
	private Label _rangeLabel;
	private Label _msLabel;
	private Label _magicDmgDealtLabel;
	private Label _physDmgDealtLabel;
	private Label _adBonusLabel, _apBonusLabel, _armorBonusLabel, _mrBonusLabel, _asBonusLabel, _critBonusLabel;

	// Ability & Extra
	private Label _abilityTitleLabel;
	private RichTextLabel _abilityDescLabel;
	private static readonly StyleBoxFlat FilledItemSlot = CreateItemSlotStyle(new Color(0.08f, 0.09f, 0.13f, 0.94f));
	private static readonly StyleBoxFlat EmptyItemSlot = CreateItemSlotStyle(new Color(0.03f, 0.04f, 0.06f, 0.45f));
	private static StyleBoxFlat CreateItemSlotStyle(Color background) => new()
	{
		BgColor = background,
		BorderColor = new Color(0.66f, 0.56f, 0.34f, 0.8f),
		BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
		ContentMarginLeft = 0, ContentMarginTop = 0, ContentMarginRight = 0, ContentMarginBottom = 0
	};
	private HBoxContainer _itemControls;
	private HBoxContainer _recommendedRow;
	private HBoxContainer _recommendedControls;
	private string _recommendedRole = "";
	private string _itemControlsSignature = "";
	private Label _statusLabel;
	private Label _buffsLabel;
	private Button _sellButton;
	private float _dynamicStatsTimer;

	public static UnitInspectCard Instance { get; private set; }
	public UnitBase InspectedUnit { get; private set; }
	public bool IsCardVisible => _cardPanel != null && _cardPanel.Visible;
	public bool BlocksItemPreview(Vector2 position) => IsCardVisible && _cardPanel?.GetGlobalRect().HasPoint(position) == true;
	public PanelContainer CardPanel => _cardPanel;
	public ProgressBar HpBar => _hpBar;
	public ProgressBar MpBar => _mpBar;
	public Label StatusLabel => _statusLabel;
	public Label BuffsLabel => _buffsLabel;
	public Label MagicDmgDealtLabel => _magicDmgDealtLabel;
	public Label PhysDmgDealtLabel => _physDmgDealtLabel;

	public override void _Ready()
	{
		Instance = this;
		Layer = 10; // Top overlay
		BuildUI();
		HideCard();
	}

	public override void _ExitTree()
	{
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	public override void _Input(InputEvent @event)
	{
		if (ShopUI.Instance?.IsHoldingCard == true && @event is InputEventMouse) return;
		if (!IsCardVisible) return;

		// Close inspect card when clicking LMB outside its panel
		if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left && mb.Pressed)
		{
			if (_cardPanel != null && _cardPanel.Visible && _cardPanel.GetGlobalRect().HasPoint(mb.Position))
			{
				return;
			}
			HideCard();
			// Leave input unhandled so unit dragging and movement still work
		}
	}

	private void BuildUI()
	{
		if (_cardPanel != null) return;

		// Right-centered card panel with auto-fit height
		_cardPanel = new PanelContainer();
		_cardPanel.Name = "CardPanel";
		_cardPanel.CustomMinimumSize = new Vector2(475, 0);
		_cardPanel.MouseFilter = Control.MouseFilterEnum.Stop;
		_cardPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);

		var styleBox = new StyleBoxFlat
		{
			BgColor = new Color(0.07f, 0.08f, 0.11f, 0.94f),
			BorderColor = new Color(0.85f, 0.72f, 0.35f, 0.9f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 18,
			ContentMarginTop = 15,
			ContentMarginRight = 18,
			ContentMarginBottom = 15
		};
		_cardPanel.AddThemeStyleboxOverride("panel", styleBox);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", UiTokens.GetSize(vbox, UiTokens.SpaceSm));
		vbox.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
		_cardPanel.AddChild(vbox);

		// 1. Header row (Stars, Name, Cost, Close [X])
		var headerHBox = new HBoxContainer();
		headerHBox.AddThemeConstantOverride("separation", 10);

		_starLabel = new Label();
		_starLabel.Modulate = UiTokens.GetColor(_starLabel, UiTokens.AccentGold);
		_starLabel.Text = "★";
		_starLabel.AddThemeFontSizeOverride("font_size", 16);
		headerHBox.AddChild(_starLabel);

		_unitNameLabel = new Label();
		_unitNameLabel.Text = "Unit Name";
		_unitNameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		_unitNameLabel.AutowrapMode = TextServer.AutowrapMode.Off;
		_unitNameLabel.AddThemeFontSizeOverride("font_size", 19);
		headerHBox.AddChild(_unitNameLabel);

		_costLabel = new Label();
		_costLabel.Modulate = new Color(1.0f, 0.82f, 0.25f);
		_costLabel.Text = "Cost: 1g";
		_costLabel.AddThemeFontSizeOverride("font_size", 16);
		headerHBox.AddChild(_costLabel);

		var closeBtn = new Button();
		closeBtn.Text = " ✕ ";
		closeBtn.AddThemeFontSizeOverride("font_size", 15);
		closeBtn.Pressed += HideCard;
		headerHBox.AddChild(closeBtn);

		vbox.AddChild(headerHBox);

		// 2. Owner & Class / Trait row
		_ownerLabel = new Label();
		_ownerLabel.Text = "Owner: Player 1 (Controlling Player)";
		_ownerLabel.AutowrapMode = TextServer.AutowrapMode.Off;
		_ownerLabel.Modulate = new Color(0.35f, 0.85f, 1.0f);
		_ownerLabel.AddThemeFontSizeOverride("font_size", 15);
		vbox.AddChild(_ownerLabel);

		_originTraitLabel = new Label();
		_originTraitLabel.Text = "Origin: Warrior | Trait: Human, Hero";
		_originTraitLabel.AutowrapMode = TextServer.AutowrapMode.Off;
		_originTraitLabel.Modulate = new Color(0.9f, 0.8f, 0.6f);
		_originTraitLabel.AddThemeFontSizeOverride("font_size", 14);
		vbox.AddChild(_originTraitLabel);

		vbox.AddChild(new HSeparator());

		// 3. Health & Mana Bars
		var hpBox = new VBoxContainer();
		hpBox.AddThemeConstantOverride("separation", 3);
		_hpText = new Label { Text = "HP: 650 / 650", Modulate = new Color(0.4f, 0.95f, 0.5f) };
		_hpText.AddThemeFontSizeOverride("font_size", 15);
		_hpBonusLabel = BonusLabel(new Color("#33D959"));
		var hpHeading = new HBoxContainer(); hpHeading.AddChild(_hpText); hpHeading.AddChild(_hpBonusLabel); hpBox.AddChild(hpHeading);

		_hpBar = new ProgressBar { CustomMinimumSize = new Vector2(0, 18), ShowPercentage = false, MaxValue = 650, Value = 650 };
		var hpStyle = new StyleBoxFlat { BgColor = new Color(0.15f, 0.75f, 0.32f), CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0, CornerRadiusBottomLeft = 0, CornerRadiusBottomRight = 0 };
		var bgStyle = new StyleBoxFlat { BgColor = new Color(0.12f, 0.14f, 0.16f), CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0, CornerRadiusBottomLeft = 0, CornerRadiusBottomRight = 0 };
		_hpBar.AddThemeStyleboxOverride("fill", hpStyle);
		_hpBar.AddThemeStyleboxOverride("background", bgStyle);
		hpBox.AddChild(_hpBar);
		vbox.AddChild(hpBox);

		var mpBox = new VBoxContainer();
		mpBox.AddThemeConstantOverride("separation", 3);
		_mpText = new Label { Text = "Mana: 0 / 100", Modulate = new Color(0.4f, 0.75f, 1.0f) };
		_mpText.AddThemeFontSizeOverride("font_size", 15);
		_mpBonusLabel = BonusLabel(new Color("#77c4ff"));
		var mpHeading = new HBoxContainer(); mpHeading.AddChild(_mpText); mpHeading.AddChild(_mpBonusLabel); mpBox.AddChild(mpHeading);

		_mpBar = new ProgressBar { CustomMinimumSize = new Vector2(0, 15), ShowPercentage = false, MaxValue = 100, Value = 0 };
		_mpStyle = new StyleBoxFlat { BgColor = new Color(0.2f, 0.55f, 0.95f), CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0, CornerRadiusBottomLeft = 0, CornerRadiusBottomRight = 0 };
		_mpBar.AddThemeStyleboxOverride("fill", _mpStyle);
		_mpBar.AddThemeStyleboxOverride("background", bgStyle);
		mpBox.AddChild(_mpBar);
		vbox.AddChild(mpBox);

		vbox.AddChild(new HSeparator());

		// 4. Combat Stats 2-column Grid (no emojis)
		var grid = new GridContainer { Columns = 2 };
		grid.AddThemeConstantOverride("h_separation", UiTokens.GetSize(grid, UiTokens.SpaceMd));
		grid.AddThemeConstantOverride("v_separation", 4);

		_adLabel = new Label { Text = "ATK DMG: 55" };
		_apLabel = new Label { Text = "ABI POW: 100%" };
		_armorLabel = new Label { Text = "Armor: 35 (26%)" };
		_mrLabel = new Label { Text = "Magic Res: 30 (23%)" };
		_asLabel = new Label { Text = "Atk Spd: 0.70" };
		_critLabel = new Label { Text = "Crit: 25% (1.5x)" };
		_rangeLabel = new Label { Text = "Range: 1 Hex" };
		_msLabel = new Label { Text = "Move Spd: 5.0" };
		_magicDmgDealtLabel = new Label { Text = "magic dmg dealt: 0.00" };
		_physDmgDealtLabel = new Label { Text = "phys dmg dealt: 0.00" };
		_adBonusLabel = BonusLabel(new Color("#ff7777"));
		_apBonusLabel = BonusLabel(new Color("#77c4ff"));
		_armorBonusLabel = BonusLabel(new Color("#ffdd44"));
		_mrBonusLabel = BonusLabel(new Color("#55ffff"));
		_asBonusLabel = BonusLabel(new Color("#97b9d2"));
		_critBonusLabel = BonusLabel(Colors.White);

		var statRows = new (Label Total, Label Bonus)[]
		{
			(_adLabel,_adBonusLabel), (_apLabel,_apBonusLabel), (_armorLabel,_armorBonusLabel), (_mrLabel,_mrBonusLabel),
			(_asLabel,_asBonusLabel), (_critLabel,_critBonusLabel), (_rangeLabel,null), (_msLabel,null), (_magicDmgDealtLabel,null), (_physDmgDealtLabel,null)
		};
		foreach (var (total, bonus) in statRows) grid.AddChild(StatRow(total, bonus));
		vbox.AddChild(grid);

		vbox.AddChild(new HSeparator());

		// 5. Ability Details
		_abilityTitleLabel = new Label { Text = "Ability: Strike", AutowrapMode = TextServer.AutowrapMode.Off };
		_abilityTitleLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(_abilityTitleLabel, UiTokens.AccentGoldHover));
		_abilityTitleLabel.AddThemeFontSizeOverride("font_size", 16);
		_abilityDescLabel = new RichTextLabel
		{
			BbcodeEnabled = true,
			FitContent = true,
			ScrollActive = false,
			SelectionEnabled = false,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			CustomMinimumSize = new Vector2(440, 0)
		};
		_abilityDescLabel.AddThemeFontSizeOverride("normal_font_size", 14);
		vbox.AddChild(_abilityTitleLabel);
		vbox.AddChild(_abilityDescLabel);

		vbox.AddChild(new HSeparator());

		// 6. Items, Status & Buffs
		_statusLabel = new Label { Text = "Status:\n- None", AutowrapMode = TextServer.AutowrapMode.Off };
		_statusLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(_statusLabel, UiTokens.TextSecondary));
		_statusLabel.AddThemeFontSizeOverride("font_size", 14);
		_buffsLabel = new Label { Text = "Buffs:\n- None", Modulate = new Color(0.6f, 0.9f, 0.7f), AutowrapMode = TextServer.AutowrapMode.Off };
		_buffsLabel.AddThemeFontSizeOverride("font_size", 14);
		_itemControls = new HBoxContainer();
		_itemControls.AddThemeConstantOverride("separation", 4);
		vbox.AddChild(_itemControls);
		_recommendedRow = new HBoxContainer { Visible = false };
		_recommendedRow.AddThemeConstantOverride("separation", 6);
		var recLabel = new Label { Text = "Recommended:", VerticalAlignment = VerticalAlignment.Center };
		recLabel.AddThemeFontSizeOverride("font_size", 12);
		recLabel.AddThemeColorOverride("font_color", UiTokens.GetColor(recLabel, UiTokens.TextSecondary));
		_recommendedRow.AddChild(recLabel);
		_recommendedControls = new HBoxContainer();
		_recommendedControls.AddThemeConstantOverride("separation", 4);
		_recommendedRow.AddChild(_recommendedControls);
		vbox.AddChild(_recommendedRow);
		vbox.AddChild(_statusLabel);
		vbox.AddChild(_buffsLabel);

		vbox.AddChild(new HSeparator());

		// 7. Sell Unit Button
		_sellButton = new Button
		{
			Text = "Sell unit for 0 Gold",
			FocusMode = Control.FocusModeEnum.None,
			CustomMinimumSize = new Vector2(0, 36)
		};
		var sellBtnStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.35f, 0.12f, 0.12f, 0.95f),
			BorderColor = new Color(0.85f, 0.65f, 0.25f, 0.9f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0
		};
		var sellBtnDisabledStyle = (StyleBoxFlat)sellBtnStyle.Duplicate();
		sellBtnDisabledStyle.BgColor = new Color(0.20f, 0.18f, 0.18f, 0.85f);
		sellBtnDisabledStyle.BorderColor = new Color(0.45f, 0.40f, 0.35f, 0.6f);
		_sellButton.AddThemeStyleboxOverride("normal", sellBtnStyle);
		_sellButton.AddThemeStyleboxOverride("disabled", sellBtnDisabledStyle);
		_sellButton.AddThemeFontSizeOverride("font_size", 15);
		_sellButton.AddThemeColorOverride("font_color", UiTokens.GetColor(_sellButton, UiTokens.AccentGoldHover));
		_sellButton.AddThemeColorOverride("font_color_disabled", new Color(0.65f, 0.60f, 0.55f, 0.8f));
		_sellButton.Pressed += OnSellButtonPressed;
		vbox.AddChild(_sellButton);

		AddChild(_cardPanel);
	}

	private void OnSellButtonPressed()
	{
		if (_sellButton != null && _sellButton.Disabled) return;

		if (InspectedUnit != null && GodotObject.IsInstanceValid(InspectedUnit))
		{
			var unitToSell = InspectedUnit;
			if (GameActions.SellUnit(unitToSell)) HideCard();
		}
	}

	public void DisplayUnit(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;
		int localId = UnitDragController.Instance?.LocalPlayerId ?? PlayerManager.Instance?.LocalPlayerId ?? 1;
		if (!ItemAnvilDefinition.CanInteract(unit, localId)) return;
		BuildUI();

		InspectedUnit = unit;
		var stats = unit.Stats;

		// Header (no emojis)
		_starLabel.Text = $"[Lv.{stats.star_lv}]";
		_unitNameLabel.Text = unit.UnitName;
		_costLabel.Text = $"{unit.Cost} Gold";

		// Ownership
		string ownerStr = unit.GetOwnerDescription();
		_ownerLabel.Text = UIHelper.WrapText(_ownerLabel, $"Owner: {ownerStr}", 440f);
		_ownerLabel.Modulate = unit.IsEnemyUnit ? new Color(1.0f, 0.45f, 0.45f) : new Color(0.35f, 0.85f, 1.0f);

		RefreshOriginTraits();

		// Health, Mana, Combat Stats, Status
		UpdateDynamicStats();

		RefreshItemControls();

		// Sell Button state
		UpdateSellButtonState();

		_cardPanel.Visible = true;
		SetProcess(true);
		SetProcessInput(true);
		_cardPanel.ResetSize();

		var vpSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
		var minSize = _cardPanel.GetCombinedMinimumSize();
		float cardW = 475f;
		float cardH = minSize.Y;

		// Right-most centered vertically:
		float posX = vpSize.X - cardW - 20;
		float posY = Mathf.Max(20, (vpSize.Y - cardH) / 2f);

		_cardPanel.Position = new Vector2(posX, posY);
		_cardPanel.Size = new Vector2(cardW, cardH); // Auto-fit height with fixed width
	}

	public override void _Process(double delta)
	{
		if (!IsCardVisible || InspectedUnit == null) return;

		if (!GodotObject.IsInstanceValid(InspectedUnit) || InspectedUnit.IsQueuedForDeletion())
		{
			HideCard();
			return;
		}

		_dynamicStatsTimer -= (float)delta;
		if (_dynamicStatsTimer <= 0f)
		{
			_dynamicStatsTimer = 0.1f;
			UpdateDynamicStats();
			RefreshItemControls();
			AdjustCardLayout();
		}
	}

	private void AdjustCardLayout()
	{
		if (_cardPanel == null || !_cardPanel.Visible) return;
		var minSize = _cardPanel.GetCombinedMinimumSize();
		if (Mathf.Abs(_cardPanel.Size.Y - minSize.Y) > 1.0f)
		{
			var vpSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
			float cardW = 475f;
			float cardH = minSize.Y;
			float posX = vpSize.X - cardW - 20;
			float posY = Mathf.Max(20, (vpSize.Y - cardH) / 2f);
			_cardPanel.Position = new Vector2(posX, posY);
			_cardPanel.Size = new Vector2(cardW, cardH);
		}
	}

	private void UpdateDynamicStats()
	{
		if (InspectedUnit == null || !GodotObject.IsInstanceValid(InspectedUnit)) return;
		var stats = InspectedUnit.Stats;
		if (stats == null) return;

		// Health & Mana in real time
		_hpBar.MaxValue = Mathf.Max(1, stats.health_total);
		_hpBar.Value = Mathf.Clamp(stats.health_current, 0, stats.health_total);
		_hpText.Text = $"HP: {Mathf.RoundToInt(stats.health_current)} / {stats.health_total}";
		SetBonus(_hpBonusLabel, stats.ItemHealthBonus);

		_mpBar.MaxValue = Mathf.Max(1, stats.mana_total);
		_mpBar.Value = Mathf.Clamp(stats.mana_current, 0, stats.mana_total);
		_mpText.Text = $"Mana: {stats.mana_current} / {stats.mana_total} (Start: {stats.mana_starting})";
		SetBonus(_mpBonusLabel, stats.ItemStartingManaBonus);
		if (_mpStyle != null)
		{
			_mpStyle.BgColor = stats.IsReaved ? CombatUiStyle.BarManaFillReaved : new Color(0.2f, 0.55f, 0.95f);
		}

		// Combat Stats in real time
		int armorRed = Mathf.RoundToInt((1f - UnitStats.GetArmorMultiplier(stats.armor)) * 100f);
		int mrRed = Mathf.RoundToInt((1f - UnitStats.GetMagicResMultiplier(stats.magicres)) * 100f);

		_adLabel.Text = $"ATK DMG: {stats.atk_dmg}";
		SetBonus(_adBonusLabel, stats.ItemAttackBonus);
		_apLabel.Text = $"AP: {stats.ap}";
		SetBonus(_apBonusLabel, stats.ItemAbilityBonus);
		_armorLabel.Text = $"Armor: {stats.armor} ({armorRed}%)";
		SetBonus(_armorBonusLabel, stats.ItemArmorBonus);
		_mrLabel.Text = $"Magic Res: {stats.magicres} ({mrRed}%)";
		SetBonus(_mrBonusLabel, stats.ItemMagicResistBonus);
		_asLabel.Text = $"Atk Spd: {stats.GetEffectiveAttackSpeed():F2}";
		SetBonus(_asBonusLabel, stats.ItemAttackSpeedBonus, percent: true);
		_critLabel.Text = $"Crit: {stats.crit_ch * 100:F0}% ({stats.EffectiveCritDamage:F2}x)";
		SetBonus(_critBonusLabel, stats.ItemCritChanceBonus, percent: true);
		_rangeLabel.Text = stats.range <= 1 ? "Range: 1 Hex (Melee)" : $"Range: {stats.range} Hexes";
		_msLabel.Text = $"Move Spd: {stats.ms:F1}";
		if (_magicDmgDealtLabel != null)
		{
			_magicDmgDealtLabel.Text = $"magic dmg dealt: {InspectedUnit.RoundMagicDamageDealt:F2}";
		}
		if (_physDmgDealtLabel != null)
		{
			_physDmgDealtLabel.Text = $"phys dmg dealt: {InspectedUnit.RoundPhysicalDamageDealt:F2}";
		}

		// Star Level in real time
		string starText = $"[Lv.{stats.star_lv}]";
		if (_starLabel.Text != starText)
		{
			_starLabel.Text = starText;
		}

		// Ability
		var abi = GameDatabase.GetAbility(stats.ability);
		if (abi != null)
		{
			string critStr = InspectedUnit.CanAbilityCrit ? "Yes" : "No";
			string titleRaw = $"Ability: {abi.Name} (Cast: {stats.cast_time:F1}s | Can Crit: {critStr})";
			_abilityTitleLabel.Text = UIHelper.WrapText(_abilityTitleLabel, titleRaw, 352f);
			string template = !string.IsNullOrEmpty(abi.RawDescription) ? abi.RawDescription : abi.Description;
			_abilityDescLabel.Text = UnitAbilities.FormatDescription(abi.Id, template, InspectedUnit);
		}
		else
		{
			_abilityTitleLabel.Text = UIHelper.WrapText(_abilityTitleLabel, $"Ability: None (ID {stats.ability})", 352f);
			_abilityDescLabel.Text = "No ability assigned.";
		}

		// Status & Buffs in real time with remaining duration (0.00)
		var activeStatuses = InspectedUnit.ActiveStatuses;
		string statusBulletStr = activeStatuses != null && activeStatuses.Count > 0
			? string.Join("\n", System.Linq.Enumerable.Select(activeStatuses, s => float.IsPositiveInfinity(s.Duration) ? $"- {s.Name}" : $"- {s.Name} ({Mathf.Max(0f, s.Duration):F2})"))
			: "- None";
		_statusLabel.Text = UIHelper.WrapText(_statusLabel, $"Status:\n{statusBulletStr}", 352f);

		var activeBuffs = InspectedUnit.ActiveBuffs;
		string buffBulletStr = activeBuffs != null && activeBuffs.Count > 0
			? string.Join("\n", System.Linq.Enumerable.Select(activeBuffs, b => float.IsPositiveInfinity(b.Duration) ? $"- {b.Name}" : $"- {b.Name} ({Mathf.Max(0f, b.Duration):F2})"))
			: "- None";
		if (_buffsLabel != null)
		{
			_buffsLabel.Text = UIHelper.WrapText(_buffsLabel, $"Buffs:\n{buffBulletStr}", 352f);
		}

		UpdateSellButtonState();
	}

	private bool IsCombatOrPrepOrResetOngoing()
	{
		// 1. CombatSimulationController (prep, combat, and reset phases)
		if (CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsSimulating)
			return true;

		// 2. PlayerManager (covers multi-board round states: prep, combat, reset)
		if (PlayerManager.Instance != null && (PlayerManager.Instance.IsInCombatRound || PlayerManager.Instance.IsCombatActive || PlayerManager.Instance.IsPostCombatPhase))
			return true;

		// 3. Unit-level combat active
		if (InspectedUnit != null && InspectedUnit.CombatAI != null && InspectedUnit.CombatAI.IsCombatActive)
			return true;

		return false;
	}

	private void UpdateSellButtonState()
	{
		if (_sellButton == null || InspectedUnit == null || !GodotObject.IsInstanceValid(InspectedUnit)) return;

		int localId = UnitDragController.Instance != null ? UnitDragController.Instance.LocalPlayerId : 1;
		bool isVisitor = PlayerManager.Instance != null && PlayerManager.Instance.IsPlayerVisitorInMatch(localId);
		bool isOwnUnit = InspectedUnit.OwningPlayerNumber == localId && (!InspectedUnit.IsEnemyUnit || isVisitor);
		if (!isOwnUnit)
		{
			_sellButton.Visible = false;
			return;
		}

		_sellButton.Visible = true;
		if (ItemAnvilDefinition.IsAnvil(InspectedUnit))
		{
			bool offerActive = ShopUI.Instance?.HasActiveAnvilOffer == true;
			_sellButton.Disabled = offerActive;
			_sellButton.Text = offerActive ? "Finish active item selection first" : "Sell Item Anvil (Choose Tier-1 Item)";
			_sellButton.TooltipText = offerActive ? "Choose an item from the current anvil selector first." : "";
			return;
		}
		int sellRefund = InspectedUnit.GetSellPrice();

		// Unit is on hex field if OnField or placed on hex grid (not benched)
		bool isOnHexField = InspectedUnit.CurrentState == UnitState.OnField 
			|| (InspectedUnit.CurrentState != UnitState.Benched && InspectedUnit.BenchSlotIndex < 0);

		bool isOngoing = IsCombatOrPrepOrResetOngoing();
		bool shouldDisable = isOnHexField && isOngoing;

		_sellButton.Disabled = shouldDisable;

		if (shouldDisable)
		{
			_sellButton.Text = $"Cannot sell during battle ({sellRefund} Gold)";
			_sellButton.TooltipText = "Cannot sell units on the hex field while prep (5s), combat (45s), or reset (5s) is ongoing.";
		}
		else
		{
			_sellButton.Text = $"Sell unit for {sellRefund} Gold";
			_sellButton.TooltipText = "";
		}
	}

	private void RefreshOriginTraits()
	{
		var stats = InspectedUnit.Stats;
		var origins = new List<string>(stats.unit_origins);
		var traits = new List<string>(stats.unit_traits);
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string name in origins) seen.Add(SynergyTable.NormalizeId(name));
		foreach (string name in traits) seen.Add(SynergyTable.NormalizeId(name));
		foreach (int itemId in stats.items)
		{
			string granted = GameDatabase.GetItem(itemId)?.GrantsSynergy;
			if (string.IsNullOrWhiteSpace(granted)) continue;
			var synergy = SynergyTable.Get(granted);
			if (synergy == null || !seen.Add(SynergyTable.NormalizeId(granted))) continue;
			(synergy.Type == SynergyType.Origin ? origins : traits).Add(synergy.Name);
		}
		string originStr = origins.Count > 0 ? string.Join(", ", origins) : "None";
		string traitStr = traits.Count > 0 ? string.Join(", ", traits) : "None";
		_originTraitLabel.Text = UIHelper.WrapText(_originTraitLabel, $"Role: {stats.unit_role}  |  Origin: [{originStr}]  |  Trait: [{traitStr}]", 440f);
	}

	private void RefreshItemControls()
	{
		var unit = InspectedUnit;
		if (_itemControls == null || !GodotObject.IsInstanceValid(unit)) return;
		string signature = $"{unit.GetInstanceId()}:{string.Join(",", unit.Stats.items)}:{unit.Stats.unit_role}:{unit.Cost}";
		if (signature == _itemControlsSignature) return;
		_itemControlsSignature = signature;
		RefreshOriginTraits();
		foreach (Node child in _itemControls.GetChildren())
		{
			_itemControls.RemoveChild(child);
			child.QueueFree();
		}
		_itemControls.Visible = !ItemAnvilDefinition.IsAnvil(unit) && unit.Cost > 0;
		for (int slot = 0; _itemControls.Visible && slot < 3; slot++)
		{
			int itemId = unit.Stats.items[slot];
			var slotPanel = new PanelContainer
			{
				CustomMinimumSize = Vector2.One * ItemInventoryUI.ItemIconSize,
				CustomMaximumSize = Vector2.One * ItemInventoryUI.ItemIconSize,
				Size = Vector2.One * ItemInventoryUI.ItemIconSize,
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			slotPanel.AddThemeStyleboxOverride("panel", itemId > 0 ? FilledItemSlot : EmptyItemSlot);
			var icon = new TextureRect
			{
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				SizeFlagsVertical = Control.SizeFlags.ExpandFill,
				Texture = ItemCatalog.GetIcon(itemId),
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
				MouseFilter = itemId > 0 ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore,
				TooltipText = ""
			};
			if (itemId > 0)
			{
				icon.SetMeta("item_id", itemId);
				icon.SetMeta("item_owner_unit", unit.GetInstanceId());
				icon.SetMeta("item_slot", slot);
			}
			slotPanel.AddChild(icon);
			_itemControls.AddChild(slotPanel);
		}
		_recommendedRow.Visible = !ItemAnvilDefinition.IsAnvil(unit) && unit.Cost > 0;
		if (_recommendedRow.Visible && (_recommendedRole != (unit.Stats.unit_role ?? "") || _recommendedControls.GetChildCount() == 0))
		{
			_recommendedRole = unit.Stats.unit_role ?? "";
			foreach (Node child in _recommendedControls.GetChildren())
			{
				_recommendedControls.RemoveChild(child);
				child.QueueFree();
			}
			foreach (int recId in ItemCatalog.GetRecommendedItems(unit.Stats.unit_role))
			{
				var icon = new TextureRect
				{
					CustomMinimumSize = Vector2.One * 28f,
					Texture = ItemCatalog.GetIcon(recId),
					ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
					StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
					MouseFilter = Control.MouseFilterEnum.Stop
				};
				icon.SetMeta("item_id", recId);
				_recommendedControls.AddChild(icon);
			}
		}
	}
	private static HBoxContainer StatRow(Label total, Label bonus)
	{
		total.AddThemeFontSizeOverride("font_size", 14);
		var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		row.AddChild(total);
		if (bonus != null) row.AddChild(bonus);
		return row;
	}

	private static Label BonusLabel(Color color)
	{
		var label = new Label { Visible = false, Modulate = color, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
		label.AddThemeFontSizeOverride("font_size", 14);
		return label;
	}

	private static void SetBonus(Label label, float value, bool percent = false)
	{
		if (label == null) return;
		label.Visible = Mathf.Abs(value) > 0.0001f;
		label.Text = !label.Visible ? "" : percent ? $" (+{value:P0})" : $" (+{value:0.##})";
	}
	public void HideCard()
	{
		if (_cardPanel != null)
		{
			_cardPanel.Visible = false;
		}
		InspectedUnit = null;
		SetProcess(false);
		SetProcessInput(false);
	}
}


public static class UIHelper
{
	// Wraps text with explicit newlines to avoid Godot 4 autowrap width bugs.
	public static string WrapText(Label label, string text, float maxWidth)
	{
		if (string.IsNullOrEmpty(text)) return "";
		var font = label.HasThemeFontOverride("font") ? label.GetThemeFont("font") : label.GetThemeDefaultFont();
		int fontSize = label.HasThemeFontSizeOverride("font_size") ? label.GetThemeFontSize("font_size") : label.GetThemeDefaultFontSize();
		if (font == null) font = ThemeDB.FallbackFont;

		var lines = text.Split('\n');
		var resultLines = new List<string>();

		foreach (var line in lines)
		{
			if (string.IsNullOrEmpty(line))
			{
				resultLines.Add("");
				continue;
			}

			var words = line.Split(' ');
			string curLine = "";

			foreach (var w in words)
			{
				string testLine = string.IsNullOrEmpty(curLine) ? w : curLine + " " + w;
				var size = font.GetStringSize(testLine, HorizontalAlignment.Left, -1, fontSize);
				if (size.X > maxWidth && !string.IsNullOrEmpty(curLine))
				{
					resultLines.Add(curLine);
					curLine = w;
				}
				else
				{
					curLine = testLine;
				}
			}

			if (!string.IsNullOrEmpty(curLine))
			{
				resultLines.Add(curLine);
			}
		}

		return string.Join("\n", resultLines);
	}
}
