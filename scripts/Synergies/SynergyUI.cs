using System;
using System.Collections.Generic;
using Godot;
using MoeChess.UI;

public partial class SynergyUI : CanvasLayer
{
	public const float RowWidth = 230f;
	public const float RowHeight = 54f;
	private const float TooltipWidth = 420f;
	private const int RowNameFontSize = 15;
	private const int RowDetailFontSize = 12;
	private const int TooltipNameFontSize = 20;
	private const int TooltipTextFontSize = 14;
	public bool _tooltipPinned;
	public bool _unitDetailPinned;
	public static SynergyUI Instance { get; private set; }

	private Control _sidebarContainer;
	private VBoxContainer _rowsVBox;

	// Tooltip Controls 
	private PanelContainer _tooltipPanel;
	private Label _tooltipHeaderName;
	private TextureRect _tooltipHeaderIcon;
	private Label _tooltipHeaderIconLabel;
	private RichTextLabel _tooltipDescLabel;
	private VBoxContainer _tooltipTiersVBox;
	private HFlowContainer _tooltipUnitsGrid;

	// Unit Detail Card Controls (Top Right Inspect)
	private PanelContainer _unitDetailPanel;
	private PanelContainer _unitDetailIconBox;
	private TextureRect _unitDetailIcon;
	private Label _unitDetailName;
	private HFlowContainer _unitDetailSynergies;
	private Label _unitDetailAbilityTitle;

	private readonly List<SynergyRowItem> _rowItems = new();
	private readonly List<UnitBase> _sceneUnits = new();
	private readonly List<SynergyStatus> _visibleStatuses = new();
	private SynergyStatus _hoveredStatus = null;
	public SynergyStatus HoveredStatus => _hoveredStatus;
	private int _lastUnitsSignature = -1;
	private bool _synergyRefreshQueued;
	private bool _playerSignalsConnected;

	public override void _EnterTree()
	{
		Instance = this;
	}

	public override void _ExitTree()
	{
		DisconnectSynergyEvents();
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	// GDScript / Testing bridge helpers
	public int GetTierForPlayer(int playerNumber, string synergyId) => SynergyManager.GetTier(playerNumber, synergyId);
	public bool HasSynergyForPlayer(int playerNumber, string synergyId) => SynergyManager.HasActiveSynergy(playerNumber, synergyId);
	public int GetTotalRegisteredSynergies() => SynergyTable.All.Count;
	public bool IsSynergyRegistered(string synergyId) => SynergyTable.HasSynergy(synergyId);
	public string FormatDescriptionForSynergy(string synergyId, int activeTier = 0) => 
		FormatDescriptionForSynergy(PlayerManager.Instance?.CurrentScoutedPlayerId ?? 1, synergyId, activeTier);

	public string FormatDescriptionForSynergy(int playerNumber, string synergyId, int activeTier = 0) => 
		SynergyTable.FormatDescriptionForPlayer(playerNumber, synergyId, activeTier);
	public string FormatTierEffectForSynergy(string synergyId, int tierIndex, int activeTier = 0) => SynergyTable.Get(synergyId)?.FormatTierEffect(tierIndex, activeTier) ?? "";
	public void LockCombat() => SynergyManager.LockCombatSynergies();
	public void UnlockCombat() => SynergyManager.UnlockCombatSynergies();
	public int GetVisibleRowsCount() => _visibleStatuses.Count;

	public float GetBonusStatValue(string synergyId, int statIndex, int tier) => SynergyTable.Get(synergyId)?.GetBonusStatValue(statIndex, tier) ?? 0f;
	public float GetBonusEffectValue(string synergyId, int effectIndex, int tier) => SynergyTable.Get(synergyId)?.GetBonusEffectValue(effectIndex, tier) ?? 0f;
	public void CallShowTooltipForTest(string synergyId)
	{
		var def = SynergyTable.Get(synergyId);
		if (def == null) return;
		var status = new SynergyStatus
		{
			Definition = def,
			CurrentOnHexCount = 1,
			ActiveTier = (def.Breakpoints != null && def.Breakpoints.Length > 0 && 1 >= def.Breakpoints[0]) ? 1 : 0
		};
		ShowTooltip(status, new Vector2(250, 100));
	}

	public override void _Ready()
	{
		Layer = 9; // Below inspect card (10)
		BuildUI();
		SetProcess(false);
		SetProcessInput(false);
		ConnectSynergyEvents();
		CallDeferred(nameof(ConnectPlayerManagerSignals));
		UpdateSynergies();
	}

	private void ConnectSynergyEvents()
	{
		GameplayEvents.OnBoardStateChanged += OnBoardStateChangedEvent;
		GameplayEvents.OnUnitPlaced += OnUnitPlacedEvent;
		GameplayEvents.OnUnitCombined += OnUnitCombinedEvent;
		GameplayEvents.OnUnitSold += OnUnitEconomyEvent;
		GameplayEvents.OnUnitBought += OnUnitEconomyEvent;
		CombatEvents.OnUnitDied += OnCombatUnitDiedEvent;
		ConnectPlayerManagerSignals();
	}

	private void ConnectPlayerManagerSignals()
	{
		if (_playerSignalsConnected || PlayerManager.Instance == null) return;
		_playerSignalsConnected = true;
		PlayerManager.Instance.PlayerScouted += OnPlayerScoutedEvent;
		PlayerManager.Instance.PlayersUpdated += RequestSynergyRefresh;
		PlayerManager.Instance.CombatPhaseChanged += OnCombatPhaseChangedEvent;
	}

	private void DisconnectSynergyEvents()
	{
		GameplayEvents.OnBoardStateChanged -= OnBoardStateChangedEvent;
		GameplayEvents.OnUnitPlaced -= OnUnitPlacedEvent;
		GameplayEvents.OnUnitCombined -= OnUnitCombinedEvent;
		GameplayEvents.OnUnitSold -= OnUnitEconomyEvent;
		GameplayEvents.OnUnitBought -= OnUnitEconomyEvent;
		CombatEvents.OnUnitDied -= OnCombatUnitDiedEvent;
		if (_playerSignalsConnected && PlayerManager.Instance != null && GodotObject.IsInstanceValid(PlayerManager.Instance))
		{
			PlayerManager.Instance.PlayerScouted -= OnPlayerScoutedEvent;
			PlayerManager.Instance.PlayersUpdated -= RequestSynergyRefresh;
			PlayerManager.Instance.CombatPhaseChanged -= OnCombatPhaseChangedEvent;
		}
		_playerSignalsConnected = false;
	}

	private void OnBoardStateChangedEvent(int _) => RequestSynergyRefresh();
	private void OnUnitPlacedEvent(UnitBase _, int __, Vector2I ___) => RequestSynergyRefresh();
	private void OnUnitCombinedEvent(UnitBase _, int __) => RequestSynergyRefresh();
	private void OnUnitEconomyEvent(int _, UnitBase __, int ___) => RequestSynergyRefresh();
	private void OnPlayerScoutedEvent(int _, string __) => RequestSynergyRefresh();
	private void OnCombatPhaseChangedEvent(string _) => RequestSynergyRefresh();
	private void OnCombatUnitDiedEvent(UnitBase _)
	{
		if (!SynergyManager.IsCombatLocked || (_tooltipPanel != null && _tooltipPanel.Visible))
		{
			RequestSynergyRefresh();
		}
	}

	private void RequestSynergyRefresh()
	{
		if (_synergyRefreshQueued) return;
		_synergyRefreshQueued = true;
		CallDeferred(nameof(FlushSynergyRefresh));
	}

	private void FlushSynergyRefresh()
	{
		_synergyRefreshQueued = false;
		if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;
		if (UnitDragController.Instance != null && UnitDragController.Instance.IsDragging) return;
		UpdateSynergies();
	}

	private void ClampTooltipPanels()
	{
		if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;
		var viewportSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);

		if (_tooltipPanel != null && _tooltipPanel.Visible)
		{
			_tooltipPanel.ResetSize();
			float panelH = _tooltipPanel.Size.Y;
			float posY = Mathf.Clamp(_tooltipPanel.Position.Y, 20, Mathf.Max(20, viewportSize.Y - panelH - 20));
			if (Mathf.Abs(_tooltipPanel.Position.Y - posY) > 0.5f)
			{
				_tooltipPanel.Position = new Vector2(_tooltipPanel.Position.X, posY);
			}
		}

		if (_unitDetailPanel != null && _unitDetailPanel.Visible)
		{
			_unitDetailPanel.ResetSize();
			float panelH = _unitDetailPanel.Size.Y;
			float idealX = (_tooltipPanel != null && _tooltipPanel.Visible)
				? _tooltipPanel.Position.X + _tooltipPanel.Size.X + 12
				: _unitDetailPanel.Position.X;

			if (idealX + TooltipWidth + 20 > viewportSize.X && _tooltipPanel != null && _tooltipPanel.Position.X - TooltipWidth - 12 >= 10)
			{
				idealX = _tooltipPanel.Position.X - TooltipWidth - 12;
			}

			float idealY = (_tooltipPanel != null && _tooltipPanel.Visible)
				? _tooltipPanel.Position.Y
				: _unitDetailPanel.Position.Y;
			idealY = Mathf.Clamp(idealY, 20, Mathf.Max(20, viewportSize.Y - panelH - 20));

			_unitDetailPanel.Position = new Vector2(idealX, idealY);
		}
	}

	private void SyncTooltipInputState()
	{
		bool needsInput = _tooltipPinned
			|| _unitDetailPinned
			|| (_tooltipPanel != null && _tooltipPanel.Visible)
			|| (_unitDetailPanel != null && _unitDetailPanel.Visible);
		SetProcessInput(needsInput);
	}

	private void BuildUI()
	{
		// 1. Sidebar Container docked to the left (Header removed as requested)
		_sidebarContainer = new Control();
		_sidebarContainer.Name = "SynergySidebar";
		_sidebarContainer.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		_sidebarContainer.OffsetLeft = 20;
		_sidebarContainer.OffsetTop = 188;
		_sidebarContainer.CustomMinimumSize = new Vector2(250, 0);
		_sidebarContainer.MouseFilter = Control.MouseFilterEnum.Pass;
		AddChild(_sidebarContainer);

		_rowsVBox = new VBoxContainer();
		_rowsVBox.Name = "SynergyRows";
		_rowsVBox.AddThemeConstantOverride("separation", 6);
		_sidebarContainer.AddChild(_rowsVBox);

		// 2. Hover Tooltip Card (Matching Image 2 Reference)
		BuildTooltip();

		// 3. Unit Detail Card on Top Right (0 delay inspect)
		BuildUnitDetailCard();
	}

	private static Control CreateDivider()
	{
		var divider = new Panel();
		divider.CustomMinimumSize = new Vector2(TooltipWidth - 36, 1);
		divider.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		var lineStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.40f, 0.45f, 0.55f, 0.90f)
		};
		divider.AddThemeStyleboxOverride("panel", lineStyle);
		return divider;
	}

	private void BuildTooltip()
	{
		_tooltipPanel = new PanelContainer();
		_tooltipPanel.Name = "SynergyTooltip";
		_tooltipPanel.Visible = false;
		_tooltipPanel.MouseFilter = Control.MouseFilterEnum.Stop;
		_tooltipPanel.MouseExited += OnTooltipMouseExited;
		_tooltipPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		_tooltipPanel.CustomMinimumSize = new Vector2(TooltipWidth, 0);

		_tooltipPanel.AddThemeStyleboxOverride("panel", UiTokens.GetStyleBox(_tooltipPanel, UiTokens.TooltipPanel));

		var tooltipVBox = new VBoxContainer();
		tooltipVBox.AddThemeConstantOverride("separation", 10);
		tooltipVBox.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
		tooltipVBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		tooltipVBox.CustomMinimumSize = new Vector2(TooltipWidth - 36, 0);
		_tooltipPanel.AddChild(tooltipVBox);

		// Section 1: Header Row: [Small Icon] [Trait/Origin Name]
		var headerHBox = new HBoxContainer();
		headerHBox.AddThemeConstantOverride("separation", 10);

		var iconBox = new PanelContainer();
		iconBox.CustomMinimumSize = new Vector2(34, 34);
		iconBox.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		iconBox.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		iconBox.ClipContents = true;
		var circleStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.18f, 0.20f, 0.26f, 0.95f),
			CornerRadiusTopLeft = 999,
			CornerRadiusTopRight = 999,
			CornerRadiusBottomLeft = 999,
			CornerRadiusBottomRight = 999
		};
		iconBox.AddThemeStyleboxOverride("panel", circleStyle);

		_tooltipHeaderIcon = new TextureRect();
		ScaleAdaptiveRenderOptimizer.ApplyToUiIcon(_tooltipHeaderIcon, circularMask: true);
		_tooltipHeaderIcon.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_tooltipHeaderIcon.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
		_tooltipHeaderIcon.CustomMinimumSize = new Vector2(30, 30);
		_tooltipHeaderIcon.MouseFilter = Control.MouseFilterEnum.Ignore;
		iconBox.AddChild(_tooltipHeaderIcon);

		_tooltipHeaderIconLabel = new Label();
		_tooltipHeaderIconLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_tooltipHeaderIconLabel.VerticalAlignment = VerticalAlignment.Center;
		_tooltipHeaderIconLabel.AddThemeFontSizeOverride("font_size", 12);
		_tooltipHeaderIconLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
		iconBox.AddChild(_tooltipHeaderIconLabel);

		headerHBox.AddChild(iconBox);

		_tooltipHeaderName = new Label();
		_tooltipHeaderName.Text = "Synergy Name";
		_tooltipHeaderName.AddThemeFontSizeOverride("font_size", TooltipNameFontSize);
		_tooltipHeaderName.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		headerHBox.AddChild(_tooltipHeaderName);

		tooltipVBox.AddChild(headerHBox);

		// Divider Line between Header and Description
		tooltipVBox.AddChild(CreateDivider());

		// Section 2: Formatted Description (RichTextLabel for BBCode variables)
		_tooltipDescLabel = new RichTextLabel();
		_tooltipDescLabel.BbcodeEnabled = true;
		_tooltipDescLabel.FitContent = true;
		_tooltipDescLabel.ScrollActive = false;
		_tooltipDescLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_tooltipDescLabel.CustomMinimumSize = new Vector2(TooltipWidth - 36, 0);
		_tooltipDescLabel.AddThemeFontSizeOverride("normal_font_size", TooltipTextFontSize);
		_tooltipDescLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
		tooltipVBox.AddChild(_tooltipDescLabel);

		// Section 3: Breakpoints List (Active tier highlighted, inactive dimmed)
		_tooltipTiersVBox = new VBoxContainer();
		_tooltipTiersVBox.AddThemeConstantOverride("separation", 4);
		_tooltipTiersVBox.CustomMinimumSize = new Vector2(TooltipWidth - 36, 0);
		tooltipVBox.AddChild(_tooltipTiersVBox);
		tooltipVBox.AddChild(CreateDivider());

		// Section 4: Units 1x1 small icons grid (sorted by cost asc, name asc)
		_tooltipUnitsGrid = new HFlowContainer();
		_tooltipUnitsGrid.AddThemeConstantOverride("h_separation", UiTokens.GetSize(_tooltipUnitsGrid, UiTokens.SpaceSm));
		_tooltipUnitsGrid.AddThemeConstantOverride("v_separation", UiTokens.GetSize(_tooltipUnitsGrid, UiTokens.SpaceSm));
		_tooltipUnitsGrid.CustomMinimumSize = new Vector2(TooltipWidth - 36, 0);
		tooltipVBox.AddChild(_tooltipUnitsGrid);

		AddChild(_tooltipPanel);
	}

	private void BuildUnitDetailCard()
	{
		_unitDetailPanel = new PanelContainer();
		_unitDetailPanel.Name = "UnitDetailCard";
		_unitDetailPanel.Visible = false;
		_unitDetailPanel.MouseFilter = Control.MouseFilterEnum.Stop;
		_unitDetailPanel.MouseExited += OnTooltipMouseExited;
		_unitDetailPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		_unitDetailPanel.CustomMinimumSize = new Vector2(TooltipWidth, 0);

		_unitDetailPanel.AddThemeStyleboxOverride("panel", UiTokens.GetStyleBox(_unitDetailPanel, UiTokens.TooltipPanel));

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 10);
		vbox.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
		vbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		vbox.CustomMinimumSize = new Vector2(TooltipWidth - 36, 0);
		_unitDetailPanel.AddChild(vbox);

		// Unit header: icon and name
		var headerHBox = new HBoxContainer();
		headerHBox.AddThemeConstantOverride("separation", 10);

		_unitDetailIconBox = new PanelContainer();
		_unitDetailIconBox.CustomMinimumSize = new Vector2(36, 36);
		_unitDetailIconBox.ClipContents = true;
		_unitDetailIcon = new TextureRect();
		_unitDetailIcon.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_unitDetailIcon.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
		ScaleAdaptiveRenderOptimizer.ApplyToUiIcon(_unitDetailIcon, circularMask: false);
		_unitDetailIcon.CustomMinimumSize = new Vector2(32, 32);
		_unitDetailIcon.MouseFilter = Control.MouseFilterEnum.Ignore;
		_unitDetailIconBox.AddChild(_unitDetailIcon);
		headerHBox.AddChild(_unitDetailIconBox);

		_unitDetailName = new Label();
		_unitDetailName.Text = "Unit Name";
		_unitDetailName.AddThemeFontSizeOverride("font_size", TooltipNameFontSize);
		_unitDetailName.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		headerHBox.AddChild(_unitDetailName);
		vbox.AddChild(headerHBox);
		vbox.AddChild(CreateDivider());

		// Synergy badges
		_unitDetailSynergies = new HFlowContainer();
		_unitDetailSynergies.AddThemeConstantOverride("h_separation", 6);
		_unitDetailSynergies.AddThemeConstantOverride("v_separation", 4);
		_unitDetailSynergies.CustomMinimumSize = new Vector2(TooltipWidth - 36, 0);
		vbox.AddChild(_unitDetailSynergies);
		vbox.AddChild(CreateDivider());

		// Ability name and mana cost
		_unitDetailAbilityTitle = new Label();
		_unitDetailAbilityTitle.Text = "Ability";
		_unitDetailAbilityTitle.AddThemeFontSizeOverride("font_size", 15);
		_unitDetailAbilityTitle.AddThemeColorOverride("font_color", new Color(0.35f, 0.70f, 1.0f));
		vbox.AddChild(_unitDetailAbilityTitle);

		AddChild(_unitDetailPanel);
	}

	public static ShaderMaterial CreateCircularIconMaterial() =>
		ScaleAdaptiveRenderOptimizer.GetUiIconMaterial(circularMask: true);

	public static string GetTierColor(int tierIndex, int tierCount)
	{
		if (tierCount == 1 || tierIndex >= tierCount - 1) return "#" + UiTokens.GetColor(UiTokens.SynergyGold).ToHtml(false);
		if (tierIndex > 0) return "#" + UiTokens.GetColor(UiTokens.SynergySilver).ToHtml(false);
		return "#" + UiTokens.GetColor(UiTokens.SynergyBronze).ToHtml(false);
	}

	private static int GetSynergyGroup(SynergyStatus s)
	{
		var def = s.Definition;
		bool isOrigin = def.Type == SynergyType.Origin;
		bool isUniqueOrigin = isOrigin && def.Breakpoints != null && def.Breakpoints.Length == 1 && def.Breakpoints[0] == 1;
		bool isMaxBreakpoint = s.ActiveTier > 0 && def.Breakpoints != null && s.ActiveTier == def.Breakpoints.Length;
		bool isActivated = s.ActiveTier > 0;

		// 1. trait/origin with max activated breakpoint
		if (isMaxBreakpoint) return 1;

		// 2. UNIQUE origin
		if (isUniqueOrigin) return 2;

		// 3. activated origin, then activated traits
		if (isActivated)
		{
			return isOrigin ? 3 : 4;
		}

		// 4. unactivated origin, then unactivated traits
		return isOrigin ? 5 : 6;
	}

	public void UpdateSynergies()
	{
		int targetPlayerId = PlayerManager.Instance?.CurrentScoutedPlayerId ?? 1;
		var units = FindSceneUnits();
		int sig = 17;
		sig = sig * 31 + targetPlayerId;
		for (int i = 0; i < units.Count; i++)
		{
			var u = units[i];
			sig = sig * 31 + (int)u.GetInstanceId();
			sig = sig * 31 + (u.Stats?.star_lv ?? 1);
			sig = sig * 31 + (int)u.CurrentState;
			sig = sig * 31 + u.HexCoord.X;
			sig = sig * 31 + u.HexCoord.Y;
		}

		// When board is unchanged, do not thrash ShowTooltip!
		if (sig == _lastUnitsSignature && _rowItems.Count == _visibleStatuses.Count)
		{
			if (_hoveredStatus != null && _tooltipPanel.Visible)
			{
				var definition = _hoveredStatus.Definition;
				_tooltipDescLabel.Text = SynergyTable.FormatDescriptionForPlayer(
					_hoveredStatus.PlayerNumber, definition.Id, _hoveredStatus.ActiveTier)
					.Replace("[b]", "", StringComparison.OrdinalIgnoreCase)
					.Replace("[/b]", "", StringComparison.OrdinalIgnoreCase) + "\n";
			}
			return;
		}
		_lastUnitsSignature = sig;

		var allStatuses = SynergyManager.Calculate(units, targetPlayerId);

		// Only show synergies with at least 1 unit on hex
		_visibleStatuses.Clear();
		for (int i = 0; i < allStatuses.Count; i++)
		{
			var status = allStatuses[i];
			if (status.CurrentOnHexCount > 0)
			{
				_visibleStatuses.Add(status);
			}
		}

		// Sort by synergy group priority, then fielded unit count descending.
		_visibleStatuses.Sort((a, b) =>
		{
			int groupA = GetSynergyGroup(a);
			int groupB = GetSynergyGroup(b);
			if (groupA != groupB) return groupA.CompareTo(groupB);

			int countComp = b.CurrentOnHexCount.CompareTo(a.CurrentOnHexCount);
			if (countComp != 0) return countComp;

			int tierComp = b.ActiveTier.CompareTo(a.ActiveTier);
			if (tierComp != 0) return tierComp;

			return string.Compare(a.Definition.Name, b.Definition.Name, StringComparison.OrdinalIgnoreCase);
		});

		// Synchronize row items using pooling (toggle Visible instead of QueueFree)
		while (_rowItems.Count < _visibleStatuses.Count)
		{
			var row = new SynergyRowItem(this);
			_rowsVBox.AddChild(row);
			_rowItems.Add(row);
		}

		for (int i = 0; i < _rowItems.Count; i++)
		{
			if (i < _visibleStatuses.Count)
			{
				_rowItems[i].Visible = true;
				_rowItems[i].Bind(_visibleStatuses[i]);
			}
			else
			{
				_rowItems[i].Visible = false;
			}
		}

		// Auto-fit height for sidebar based on rows
		_rowsVBox.ResetSize();
		float rowsH = _rowsVBox.GetCombinedMinimumSize().Y;
		_sidebarContainer.CustomMinimumSize = new Vector2(RowWidth, rowsH);
		_sidebarContainer.Size = new Vector2(RowWidth, rowsH);

		// Refresh tooltip only if currently hovered and state changed
		if (_hoveredStatus != null && _tooltipPanel.Visible)
		{
			var updated = allStatuses.Find(s => s.Definition.Id == _hoveredStatus.Definition.Id);
			if (updated != null)
			{
				ShowTooltip(updated, _tooltipPanel.Position);
			}
		}
	}

	private List<UnitBase> FindSceneUnits()
	{
		int targetPlayerId = PlayerManager.Instance?.CurrentScoutedPlayerId ?? 1;
		_sceneUnits.Clear();

		var boardUnits = UnitBase.GetUnitsForBoard(targetPlayerId);
		for (int i = 0; i < boardUnits.Count; i++)
		{
			var u = boardUnits[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && !u.IsQueuedForDeletion())
			{
				if (u.OwningPlayerNumber == targetPlayerId && u.CurrentState == UnitState.OnField)
				{
					_sceneUnits.Add(u);
				}
			}
		}

		if (_sceneUnits.Count == 0)
		{
			var allUnits = UnitBase.AllUnits;
			for (int i = 0; i < allUnits.Count; i++)
			{
				var u = allUnits[i];
				if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && !u.IsQueuedForDeletion())
				{
					if (u.OwningPlayerNumber == targetPlayerId && u.CurrentState == UnitState.OnField)
					{
						_sceneUnits.Add(u);
					}
				}
			}
		}
		return _sceneUnits;
	}

	public void ShowTooltip(SynergyStatus status, Vector2 targetScreenPos)
	{
		if (_hoveredStatus == null || _hoveredStatus.Definition.Id != status.Definition.Id)
		{
			// Initial synergy description panel changed -> unpin and hide unit detail
			_unitDetailPinned = false;
			HideUnitDetail();
		}
		_hoveredStatus = status;
		var def = status.Definition;

		// 1. Header: Icon + Name
		_tooltipHeaderName.Text = def.Name;
		if (!string.IsNullOrEmpty(def.IconPath) && ResourceLoader.Exists(def.IconPath))
		{
			_tooltipHeaderIcon.Texture = GD.Load<Texture2D>(def.IconPath);
			_tooltipHeaderIcon.Visible = true;
			_tooltipHeaderIconLabel.Visible = false;
		}
		else
		{
			_tooltipHeaderIconLabel.Text = def.Icon;
			_tooltipHeaderIconLabel.Visible = true;
			_tooltipHeaderIcon.Visible = false;
		}

		// 2. Formatted Description
		_tooltipDescLabel.Text = SynergyTable.FormatDescriptionForPlayer(status.PlayerNumber, def.Id, status.ActiveTier)
			.Replace("[b]", "", StringComparison.OrdinalIgnoreCase)
			.Replace("[/b]", "", StringComparison.OrdinalIgnoreCase);

		// 3. Breakpoint rows
		foreach (var child in _tooltipTiersVBox.GetChildren())
		{
			_tooltipTiersVBox.RemoveChild(child);
			child.QueueFree();
		}

		bool hasBreakpoints = def.ShowBreakpointsInTooltip && def.Breakpoints != null && def.Breakpoints.Length > 0;
		_tooltipTiersVBox.Visible = hasBreakpoints;
		if (hasBreakpoints)
		{
			for (int i = 0; i < def.Breakpoints.Length; i++)
			{
				int bp = def.Breakpoints[i];
				bool isThisTierActive = (status.ActiveTier == i + 1);

				var tierLabel = new RichTextLabel();
				tierLabel.BbcodeEnabled = true;
				tierLabel.FitContent = true;
				tierLabel.ScrollActive = false;
				tierLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
				tierLabel.CustomMinimumSize = new Vector2(TooltipWidth - 36, 0);
				tierLabel.AddThemeFontSizeOverride("normal_font_size", TooltipTextFontSize);

				string tierEffect = def.FormatTierEffect(i, status.ActiveTier);
				string prefix = $"({bp}) ";
				string fullText = prefix + tierEffect;

				if (isThisTierActive)
				{
					tierLabel.Text = $"[color=#FFFFFF]{fullText}[/color]";
				}
				else
				{
					tierLabel.Text = $"[color=#707580]{fullText}[/color]";
				}

				_tooltipTiersVBox.AddChild(tierLabel);
			}
		}

		// 4. Units grid (1x1 icons, sorted by cost asc, name asc)
		foreach (var child in _tooltipUnitsGrid.GetChildren())
		{
			_tooltipUnitsGrid.RemoveChild(child);
			child.QueueFree();
		}

		foreach (var unitName in def.Units)
		{
			var unitData = UnitRegistry.Get(unitName) ?? GameDatabase.GetUnit(unitName);
			int cost = unitData?.Cost ?? 1;
			string iconPath = unitData?.IconPath ?? "";

			var unitBox = new PanelContainer();
			unitBox.CustomMinimumSize = new Vector2(36, 36);
			unitBox.ClipContents = true;
			unitBox.MouseFilter = Control.MouseFilterEnum.Stop;

			Color borderColor = cost switch
			{
				1 => UiTokens.GetColor(UiTokens.Tier1),
				2 => UiTokens.GetColor(UiTokens.Tier2),
				3 => UiTokens.GetColor(UiTokens.Tier3),
				4 => UiTokens.GetColor(UiTokens.Tier4),
				_ => UiTokens.GetColor(UiTokens.Tier5)
			};

			var boxStyle = new StyleBoxFlat
			{
				BgColor = new Color(0.05f, 0.05f, 0.08f, 0.95f),
				BorderColor = borderColor,
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 2,
				CornerRadiusTopLeft = 4,
				CornerRadiusTopRight = 4,
				CornerRadiusBottomLeft = 4,
				CornerRadiusBottomRight = 4
			};
			unitBox.AddThemeStyleboxOverride("panel", boxStyle);

			var texRect = new TextureRect();
			texRect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
			texRect.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
			ScaleAdaptiveRenderOptimizer.ApplyToUiIcon(texRect, circularMask: false);
			texRect.CustomMinimumSize = new Vector2(32, 32);
			texRect.MouseFilter = Control.MouseFilterEnum.Ignore;

			if (!string.IsNullOrEmpty(iconPath) && ResourceLoader.Exists(iconPath))
			{
				texRect.Texture = GD.Load<Texture2D>(iconPath);
			}

			bool isOnBoard = status.ActiveUnits.Contains(unitName) || status.InactiveUnits.Contains(unitName);
			if (isOnBoard)
			{
				texRect.Modulate = Colors.White;
			}
			else
			{
				texRect.Modulate = new Color(0.30f, 0.30f, 0.35f, 0.75f); // Greyed out
			}

			unitBox.AddChild(texRect);

			// Instant display with 0 delay on unit detail card on top-right
			string capturedUnitName = unitName;
			unitBox.MouseEntered += () => ShowUnitDetail(capturedUnitName);
			unitBox.MouseExited += () =>
			{
				if (!_unitDetailPinned)
				{
					HideUnitDetail();
				}
			};
			unitBox.GuiInput += (ev) =>
			{
				if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
				{
					_tooltipPinned = true;
					_unitDetailPinned = true;
					ShowUnitDetail(capturedUnitName);
					GetViewport().SetInputAsHandled();
				}
			};

			_tooltipUnitsGrid.AddChild(unitBox);
		}

		_tooltipPanel.Visible = true;
		_tooltipPanel.CustomMinimumSize = new Vector2(TooltipWidth, 0);
		_tooltipPanel.ResetSize();
		var viewportSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
		float panelW = TooltipWidth;
		float panelH = _tooltipPanel.GetCombinedMinimumSize().Y;
		float posX = Mathf.Min(targetScreenPos.X, viewportSize.X - panelW - 20);
		float posY = Mathf.Clamp(targetScreenPos.Y, 20, Mathf.Max(20, viewportSize.Y - panelH - 20));
		_tooltipPanel.Position = new Vector2(posX, posY);
		_tooltipPanel.Size = new Vector2(panelW, panelH);
		SyncTooltipInputState();
		CallDeferred(nameof(ClampTooltipPanels));
	}

	public void ShowUnitDetail(string unitName)
	{
		var unitData = UnitRegistry.Get(unitName) ?? GameDatabase.GetUnit(unitName);
		if (unitData == null || _unitDetailPanel == null) return;

		_unitDetailName.Text = unitData.Name;
		_unitDetailIconBox.AddThemeStyleboxOverride("panel", new StyleBoxFlat
		{
			BgColor = new Color(0.05f, 0.05f, 0.08f, 0.95f),
			BorderColor = new Color(0.30f, 0.34f, 0.40f, 1.0f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 4,
			CornerRadiusTopRight = 4,
			CornerRadiusBottomLeft = 4,
			CornerRadiusBottomRight = 4
		});

		if (!string.IsNullOrEmpty(unitData.IconPath) && ResourceLoader.Exists(unitData.IconPath))
		{
			_unitDetailIcon.Texture = GD.Load<Texture2D>(unitData.IconPath);
		}
		else
		{
			_unitDetailIcon.Texture = null;
		}

		foreach (var child in _unitDetailSynergies.GetChildren())
		{
			_unitDetailSynergies.RemoveChild(child);
			child.QueueFree();
		}

		var allSyns = new List<(string Name, bool IsOrigin)>();
		if (unitData.Origins != null)
		{
			foreach (var origin in unitData.Origins)
				if (!string.IsNullOrEmpty(origin)) allSyns.Add((origin, true));
		}
		if (unitData.Traits != null)
		{
			foreach (var trait in unitData.Traits)
				if (!string.IsNullOrEmpty(trait)) allSyns.Add((trait, false));
		}

		foreach (var synergy in allSyns)
		{
			var badge = new PanelContainer();
			var badgeStyle = new StyleBoxFlat
			{
				BgColor = new Color(0.15f, 0.18f, 0.24f, 0.90f),
				BorderColor = synergy.IsOrigin ? UiTokens.GetColor(UiTokens.SynergyGold) : UiTokens.GetColor(UiTokens.SynergySilver),
				BorderWidthLeft = 1,
				BorderWidthTop = 1,
				BorderWidthRight = 1,
				BorderWidthBottom = 1,
				CornerRadiusTopLeft = 4,
				CornerRadiusTopRight = 4,
				CornerRadiusBottomLeft = 4,
				CornerRadiusBottomRight = 4,
				ContentMarginLeft = 8,
				ContentMarginRight = 8,
				ContentMarginTop = 3,
				ContentMarginBottom = 3
			};
			badge.AddThemeStyleboxOverride("panel", badgeStyle);
			var label = new Label();
			label.Text = synergy.Name;
			label.AddThemeFontSizeOverride("font_size", 12);
			badge.AddChild(label);
			_unitDetailSynergies.AddChild(badge);
		}

		var abilityDef = UnitAbilities.GetDefinition(unitData.AbilityId);
		var abilityData = GameDatabase.GetAbility(unitData.AbilityId);
		string abilityName = !string.IsNullOrEmpty(abilityDef?.Name) ? abilityDef.Name : abilityData?.Name ?? "Standard Attack";
		int manaCost = abilityData?.ManaCost ?? 0;
		_unitDetailAbilityTitle.Text = abilityName + (manaCost > 0 ? $" ({manaCost} Mana)" : "");

		// Position beside origin/trait detail card
		var viewportSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
		_unitDetailPanel.Visible = true;
		_unitDetailPanel.CustomMinimumSize = new Vector2(TooltipWidth, 0);
		_unitDetailPanel.ResetSize();

		float posX = (_tooltipPanel != null && _tooltipPanel.Visible)
			? _tooltipPanel.Position.X + _tooltipPanel.Size.X + 12
			: viewportSize.X - TooltipWidth - 20;

		if (posX + TooltipWidth + 20 > viewportSize.X)
		{
			if (_tooltipPanel != null && _tooltipPanel.Visible && _tooltipPanel.Position.X - TooltipWidth - 12 >= 10)
			{
				posX = _tooltipPanel.Position.X - TooltipWidth - 12;
			}
			else
			{
				posX = Mathf.Max(10, viewportSize.X - TooltipWidth - 20);
			}
		}

		float posY = (_tooltipPanel != null && _tooltipPanel.Visible)
			? _tooltipPanel.Position.Y
			: 20;
		float panelH = _unitDetailPanel.GetCombinedMinimumSize().Y;
		posY = Mathf.Clamp(posY, 20, Mathf.Max(20, viewportSize.Y - panelH - 20));

		_unitDetailPanel.Position = new Vector2(posX, posY);
		SyncTooltipInputState();
		CallDeferred(nameof(ClampTooltipPanels));
	}

	public void HideUnitDetail()
	{
		_unitDetailPinned = false;
		if (_unitDetailPanel != null)
		{
			_unitDetailPanel.Visible = false;
		}
		SyncTooltipInputState();
	}

	public void HideTooltip()
	{
		if (_tooltipPinned || IsPointerOverTooltipOrRows()) return;
		_unitDetailPinned = false;
		HideTooltipNow();
	}

	public void PinTooltip() => _tooltipPinned = true;
	public void UnpinTooltip()
	{
		_tooltipPinned = false;
		_unitDetailPinned = false;
		HideTooltipNow();
	}
	public void PinUnitDetail() => _unitDetailPinned = true;
	public void UnpinUnitDetail()
	{
		_unitDetailPinned = false;
		HideUnitDetail();
	}

	public override void _Input(InputEvent inputEvent)
	{
		// Any mouse click outside card unpins and hides
		if (inputEvent is InputEventMouseButton mouseButton && mouseButton.Pressed)
		{
			bool overTooltip = _tooltipPanel.Visible && _tooltipPanel.GetGlobalRect().HasPoint(mouseButton.Position);
			bool overUnitDetail = _unitDetailPanel != null && _unitDetailPanel.Visible && _unitDetailPanel.GetGlobalRect().HasPoint(mouseButton.Position);
			bool overRows = IsPointerOverRows(mouseButton.Position);

			if (overUnitDetail)
			{
				_tooltipPinned = true;
				_unitDetailPinned = true;
			}
			else if (overTooltip)
			{
				_tooltipPinned = true;
				_unitDetailPinned = false;
				HideUnitDetail();
			}
			else if (overRows)
			{
				_tooltipPinned = true;
			}
			else
			{
				if (_tooltipPinned || _tooltipPanel.Visible)
				{
					_tooltipPinned = false;
					_unitDetailPinned = false;
					HideTooltipNow();
				}
			}
		}
		// Escape closes the description; modifier keys leave it pinned.
		else if (inputEvent is InputEventKey keyEvent && keyEvent.Pressed && keyEvent.Keycode == Key.Escape)
		{
			if (_tooltipPinned || _tooltipPanel.Visible)
			{
				_tooltipPinned = false;
				_unitDetailPinned = false;
				HideTooltipNow();
				GetViewport().SetInputAsHandled();
			}
		}
	}

	private void OnTooltipMouseExited() => CallDeferred(nameof(CheckTooltipPointer));

	private void CheckTooltipPointer()
	{
		if (!_tooltipPinned && !IsPointerOverTooltipOrRows())
		{
			_unitDetailPinned = false;
			HideTooltipNow();
		}
	}

	private bool IsPointerOverTooltipOrRows(Vector2 pointer = default)
	{
		if (pointer == default)
		{
			pointer = _tooltipPanel.GetGlobalMousePosition();
		}
		bool overTooltip = _tooltipPanel.Visible && _tooltipPanel.GetGlobalRect().HasPoint(pointer);
		bool overUnitDetail = _unitDetailPanel != null && _unitDetailPanel.Visible && _unitDetailPanel.GetGlobalRect().HasPoint(pointer);
		return overTooltip || overUnitDetail || IsPointerOverRows(pointer);
	}

	private bool IsPointerOverRows(Vector2 pointer)
	{
		foreach (var row in _rowItems)
			if (row.Visible && row.GetGlobalRect().HasPoint(pointer)) return true;
		return false;
	}

	private void HideTooltipNow()
	{
		_hoveredStatus = null;
		_tooltipPinned = false;
		_unitDetailPinned = false;
		_tooltipPanel.Visible = false;
		HideUnitDetail();
		SyncTooltipInputState();
	}
}

public partial class SynergyRowItem : PanelContainer
{
	private const int NameFontSize = 15;
	private const int BreakpointFontSize = 12;
	private readonly SynergyUI _ui;
	private SynergyStatus _status;

	private PanelContainer _badgeContainer;
	private TextureRect _iconTexture;
	private Label _iconLabel;
	private Label _countLabel;
	private Label _nameLabel;
	private RichTextLabel _breakpointsLabel;
	private StyleBoxFlat _rowStyle;
	private StyleBoxFlat _badgeStyle;
	private Tween _shineTween;

	public SynergyRowItem(SynergyUI ui)
	{
		_ui = ui;
		CustomMinimumSize = new Vector2(SynergyUI.RowWidth, SynergyUI.RowHeight);
		CustomMaximumSize = new Vector2(SynergyUI.RowWidth, SynergyUI.RowHeight);
		Size = new Vector2(SynergyUI.RowWidth, SynergyUI.RowHeight);
		MouseFilter = MouseFilterEnum.Stop;
		MouseEntered += OnHoverEnter;
		MouseExited += OnHoverExit;
		GuiInput += OnRowGuiInput;

		BuildRow();
	}

	private void BuildRow()
	{
		// Pill shape matching Image 1: rounded right edge
		_rowStyle = new StyleBoxFlat
		{
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 10,
			ContentMarginTop = 6,
			ContentMarginRight = 10,
			ContentMarginBottom = 6
		};
		AddThemeStyleboxOverride("panel", _rowStyle);

		var hbox = new HBoxContainer();
		hbox.AddThemeConstantOverride("separation", UiTokens.GetSize(hbox, UiTokens.SpaceSm));
		hbox.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		hbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		hbox.Alignment = BoxContainer.AlignmentMode.Begin;
		AddChild(hbox);

		// Circle Badge Container: fixed 34x34 size independent of RowWidth/RowHeight
		_badgeContainer = new PanelContainer();
		_badgeContainer.CustomMinimumSize = new Vector2(34, 34);
		_badgeContainer.CustomMaximumSize = new Vector2(34, 34);
		_badgeContainer.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		_badgeContainer.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		_badgeContainer.ClipContents = true;
		_badgeStyle = new StyleBoxFlat
		{
			CornerRadiusTopLeft = 999,
			CornerRadiusTopRight = 999,
			CornerRadiusBottomLeft = 999,
			CornerRadiusBottomRight = 999,
			ContentMarginLeft = 2,
			ContentMarginTop = 2,
			ContentMarginRight = 2,
			ContentMarginBottom = 2
		};
		_badgeContainer.AddThemeStyleboxOverride("panel", _badgeStyle);

		_iconTexture = new TextureRect();
		ScaleAdaptiveRenderOptimizer.ApplyToUiIcon(_iconTexture, circularMask: true);
		_iconTexture.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_iconTexture.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
		_iconTexture.CustomMinimumSize = new Vector2(24, 24);
		_iconTexture.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		_iconTexture.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		_badgeContainer.AddChild(_iconTexture);

		_iconLabel = new Label();
		_iconLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_iconLabel.VerticalAlignment = VerticalAlignment.Center;
		_iconLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		_iconLabel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		_iconLabel.AddThemeFontSizeOverride("font_size", 12);
		_badgeContainer.AddChild(_iconLabel);
		hbox.AddChild(_badgeContainer);

		// Count Label (e.g. "1", "3", "2") - centered vertically, white color
		_countLabel = new Label();
		_countLabel.CustomMinimumSize = new Vector2(18, 0);
		_countLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_countLabel.VerticalAlignment = VerticalAlignment.Center;
		_countLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		_countLabel.AddThemeFontSizeOverride("font_size", 19);
		hbox.AddChild(_countLabel);

		// Name and Breakpoints in VBox - centered vertically
		var textVBox = new VBoxContainer();
		textVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		textVBox.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		textVBox.Alignment = BoxContainer.AlignmentMode.Center;
		textVBox.AddThemeConstantOverride("separation", 0);

		_nameLabel = new Label();
		_nameLabel.AddThemeFontSizeOverride("font_size", NameFontSize);
		_nameLabel.VerticalAlignment = VerticalAlignment.Center;
		textVBox.AddChild(_nameLabel);

		_breakpointsLabel = new RichTextLabel();
		_breakpointsLabel.BbcodeEnabled = true;
		_breakpointsLabel.FitContent = true;
		_breakpointsLabel.ScrollActive = false;
		_breakpointsLabel.AutowrapMode = TextServer.AutowrapMode.Off;
		_breakpointsLabel.AddThemeFontSizeOverride("normal_font_size", BreakpointFontSize);
		_breakpointsLabel.CustomMinimumSize = new Vector2(0, 16);
		textVBox.AddChild(_breakpointsLabel);

		hbox.AddChild(textVBox);
	}

	public void Bind(SynergyStatus status)
	{
		_status = status;
		var def = status.Definition;

		// Icon / Texture
		if (!string.IsNullOrEmpty(def.IconPath) && ResourceLoader.Exists(def.IconPath))
		{
			_iconTexture.Texture = GD.Load<Texture2D>(def.IconPath);
			_iconTexture.Visible = true;
			_iconLabel.Visible = false;
		}
		else
		{
			_iconLabel.Text = def.Icon;
			_iconLabel.Visible = true;
			_iconTexture.Visible = false;
		}

		// Count is always white
		_countLabel.Text = status.CurrentOnHexCount.ToString();
		_nameLabel.Text = def.Name;

		// Format breakpoints: active in white, inactive dimmed grey
		bool showBreakpoints = def.ShowBreakpointsInTooltip && def.Breakpoints != null && def.Breakpoints.Length > 0;
		_breakpointsLabel.Visible = showBreakpoints;
		if (showBreakpoints)
		{
			if (def.Breakpoints.Length == 1)
			{
				int bp = def.Breakpoints[0];
				if (status.IsActive)
				{
					_breakpointsLabel.Text = $"[color=#FFFFFF]{status.CurrentOnHexCount}[/color] / [color=#FFFFFF]{bp}[/color]";
				}
				else
				{
					_breakpointsLabel.Text = $"[color=#8C9099]{status.CurrentOnHexCount}[/color] / [color=#666666]{bp}[/color]";
				}
			}
			else
			{
				var parts = new List<string>();
				for (int i = 0; i < def.Breakpoints.Length; i++)
				{
					int bp = def.Breakpoints[i];
					if (status.ActiveTier == i + 1)
					{
						// Active breakpoint highlights in white
						parts.Add($"[color=#FFFFFF]{bp}[/color]");
					}
					else if (status.CurrentOnHexCount >= bp)
					{
						parts.Add($"[color=#AEB7C2]{bp}[/color]");
					}
					else
					{
						parts.Add($"[color=#666666]{bp}[/color]");
					}
				}
				_breakpointsLabel.Text = string.Join(" [color=#555555]>[/color] ", parts);
			}
		}
		else
		{
			_breakpointsLabel.Text = "";
		}

		// Solid metal styling for badges
		if (status.IsActive)
		{
			int activeTierIdx = status.ActiveTier - 1;
			int tierCount = def.Breakpoints.Length;
			Color metalBg;
			Color metalBorder;
			Color iconColor;

			if (tierCount == 1 || activeTierIdx >= tierCount - 1)
			{
				// Solid Gold
				metalBg = new Color(0.82f, 0.65f, 0.22f, 1.0f);
				metalBorder = new Color(1.0f, 0.85f, 0.38f, 1.0f);
				iconColor = new Color(0.12f, 0.10f, 0.08f, 1.0f);
			}
			else if (activeTierIdx > 0)
			{
				// Solid Silver
				metalBg = new Color(0.55f, 0.62f, 0.70f, 1.0f);
				metalBorder = new Color(0.82f, 0.88f, 0.94f, 1.0f);
				iconColor = new Color(0.10f, 0.12f, 0.14f, 1.0f);
			}
			else
			{
				// Solid Bronze
				metalBg = new Color(0.60f, 0.36f, 0.22f, 1.0f);
				metalBorder = new Color(0.85f, 0.54f, 0.35f, 1.0f);
				iconColor = new Color(0.14f, 0.08f, 0.05f, 1.0f);
			}

			_badgeStyle.BgColor = metalBg;
			_badgeStyle.BorderColor = metalBorder;
			_badgeStyle.BorderWidthLeft = 2;
			_badgeStyle.BorderWidthTop = 2;
			_badgeStyle.BorderWidthRight = 2;
			_badgeStyle.BorderWidthBottom = 2;

			_iconLabel.AddThemeColorOverride("font_color", iconColor);
			_iconTexture.Modulate = iconColor;

			_rowStyle.BgColor = new Color(0.12f, 0.14f, 0.19f, 0.92f);
			_rowStyle.BorderColor = metalBorder;
			_rowStyle.BorderWidthLeft = 3;
			_rowStyle.BorderWidthTop = 1;
			_rowStyle.BorderWidthRight = 1;
			_rowStyle.BorderWidthBottom = 1;
		}
		else
		{
			// Inactive Solid Gunmetal/Iron
			_badgeStyle.BgColor = new Color(0.16f, 0.18f, 0.22f, 1.0f);
			_badgeStyle.BorderColor = new Color(0.30f, 0.34f, 0.40f, 1.0f);
			_badgeStyle.BorderWidthLeft = 1;
			_badgeStyle.BorderWidthTop = 1;
			_badgeStyle.BorderWidthRight = 1;
			_badgeStyle.BorderWidthBottom = 1;

			var mutedIcon = new Color(0.55f, 0.58f, 0.65f, 1.0f);
			_iconLabel.AddThemeColorOverride("font_color", mutedIcon);
			_iconTexture.Modulate = mutedIcon;

			_rowStyle.BgColor = new Color(0.08f, 0.09f, 0.11f, 0.65f);
			_rowStyle.BorderColor = new Color(0.24f, 0.26f, 0.30f, 0.5f);
			_rowStyle.BorderWidthLeft = 2;
			_rowStyle.BorderWidthTop = 1;
			_rowStyle.BorderWidthRight = 1;
			_rowStyle.BorderWidthBottom = 1;
		}

		if (def.Breakpoints != null && def.Breakpoints.Length == 1 && status.IsActive)
		{
			if (_shineTween == null || !_shineTween.IsRunning())
			{
				_shineTween = CreateTween().SetLoops();
				_shineTween.TweenProperty(_badgeContainer, "modulate", new Color(1.25f, 1.15f, 0.85f), 0.75f);
				_shineTween.TweenProperty(_badgeContainer, "modulate", Colors.White, 0.75f);
			}
		}
		else
		{
			_shineTween?.Kill();
			_badgeContainer.Modulate = Colors.White;
		}
	}

	public void OnHoverEnter()
	{
		if (_status != null)
		{
			var targetPos = new Vector2(GlobalPosition.X + Size.X + 12, GlobalPosition.Y);
			_ui.ShowTooltip(_status, targetPos);
		}
	}

	public void OnHoverExit()
	{
		_ui.CallDeferred("CheckTooltipPointer");
	}

	private void OnRowGuiInput(InputEvent inputEvent)
	{
		if (inputEvent is InputEventMouseButton mouseButton && mouseButton.ButtonIndex == MouseButton.Left && mouseButton.Pressed)
		{
			if (_ui._tooltipPinned && _ui.HoveredStatus?.Definition.Id == _status?.Definition.Id)
			{
				_ui.UnpinTooltip();
			}
			else
			{
				OnHoverEnter();
				_ui.CallDeferred("PinTooltip");
			}
			AcceptEvent();
		}
	}
}
