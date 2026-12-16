using System;
using System.Collections.Generic;
using Godot;
using System.Linq;
using MoeChess.UI;

public partial class SynergyUI : CanvasLayer
{
	private SidebarMetrics Metrics => LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size);
    private static SidebarMetrics CurrentMetrics => LeftSidebarLayout.Compute(Instance?.GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080));
    public static float RowWidth => CurrentMetrics.SynergyWidth;
	public static float RowHeight => CurrentMetrics.SynergyRowHeight;
	public const float SidebarHeightRatio = 0.55f;
	public const float SidebarTopRatio = (1f - SidebarHeightRatio) / 2f;
	private static float TooltipWidth => CurrentMetrics.TooltipWidth;
	private static int RowNameFontSize => CurrentMetrics.SynergyNameFontSize;
	private static int RowDetailFontSize => CurrentMetrics.SynergyDetailFontSize;
	private static int TooltipNameFontSize => CurrentMetrics.TooltipTitleFontSize;
	private static int TooltipTextFontSize => CurrentMetrics.TooltipBodyFontSize;
	public bool _tooltipPinned;
	public bool _unitDetailPinned;
	private bool _itemInteractionActive;
	private bool _shopInteractionActive;
	private bool _shopTooltipVisible, _shopDetailVisible;
	public void SetShopInteraction(bool active)
	{
		if (_shopInteractionActive == active) return;
		_shopInteractionActive = active;
		if (active)
		{
			_shopTooltipVisible = _tooltipPanel.Visible;
			_shopDetailVisible = _unitDetailPanel.Visible;
			_tooltipPanel.Hide();
			_unitDetailPanel.Hide();
		}
		else
		{
			_tooltipPanel.Visible = _shopTooltipVisible && _tooltipPinned;
			_unitDetailPanel.Visible = _shopDetailVisible && _unitDetailPinned;
		}
		SyncTooltipInputState();
	}
	public static SynergyUI Instance { get; private set; }
	public bool BlocksItemPreview(Vector2 position) =>
		_rowItems.Any(row => row.IsVisibleInTree() && row.GetGlobalRect().HasPoint(position))
        || (_previousPageButton?.IsVisibleInTree() == true && _previousPageButton.GetGlobalRect().HasPoint(position))
        || (_nextPageButton?.IsVisibleInTree() == true && _nextPageButton.GetGlobalRect().HasPoint(position))
		|| (_tooltipPanel?.IsVisibleInTree() == true && _tooltipPanel.GetGlobalRect().HasPoint(position))
		|| (_unitDetailPanel?.IsVisibleInTree() == true && _unitDetailPanel.GetGlobalRect().HasPoint(position));
	public float SidebarTop => _sidebarContainer?.Position.Y ?? 0f;
	public bool IsSidebarVisible => _sidebarContainer?.Visible == true;
	public float SidebarPanelHeight => Metrics.BodyHeight;
    public void SetInventoryWidth(float _) => UpdateSidebarBounds();
    public void SyncLayout() => UpdateSidebarBounds();
    private SynergyRowItem _hoveredRow;
    private bool _pendingTooltipClose;
    private float _hoverCloseTimer;
    private string _detailUnitName;

	private Control _sidebarContainer;
	private VBoxContainer _sidebarVBox;
	private VBoxContainer _rowsVBox;
	private Button _previousPageButton;
	private Button _nextPageButton;
	private int _pageIndex;
	private int _lastScoutedPlayerId = -1;

	// Tooltip Controls
	private PanelContainer _tooltipPanel;
	private Label _tooltipHeaderName;
	private RichTextLabel _tooltipDescLabel;
	private VBoxContainer _tooltipTiersVBox;
	private HFlowContainer _tooltipUnitsGrid;

	// Unit Detail Card Controls (Top Right Inspect)
	private PanelContainer _unitDetailPanel;


	private Label _unitDetailName;
	private Label _unitDetailTags;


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
		if (GetViewport() != null) GetViewport().SizeChanged -= OnViewportSizeChanged;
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
	public int GetVisibleRowsCount() => _rowItems.Count(row => row.Visible);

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
		GetViewport().SizeChanged += OnViewportSizeChanged;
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
	private void OnCombatUnitDiedEvent(UnitBase deadUnit)
	{
		if (deadUnit != null && PlayerManager.Instance != null
			&& deadUnit.BoardId != PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId))
		{
			return;
		}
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
        if (!IsInsideTree()) return;
        var m = Metrics;
        var view = GetViewport().GetVisibleRect().Size;
        if (_tooltipPanel?.Visible == true)
        {
            LeftSidebarLayout.FitTooltipPanel(_tooltipPanel, m.TooltipWidth);
            float x = GodotObject.IsInstanceValid(_hoveredRow) && _hoveredRow.Visible
                ? _hoveredRow.GlobalPosition.X + _hoveredRow.Size.X + 8f : _tooltipPanel.Position.X;
            _tooltipPanel.Position = new Vector2(Mathf.Round(x), Mathf.Round(Mathf.Clamp(_tooltipPanel.Position.Y, 8, Mathf.Max(8, view.Y - _tooltipPanel.Size.Y - 8))));
        }
        if (_unitDetailPanel?.Visible == true)
        {
            LeftSidebarLayout.FitTooltipPanel(_unitDetailPanel, m.UnitTooltipWidth);
            PositionUnitDetailNearCursor();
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
		_sidebarContainer.MouseFilter = Control.MouseFilterEnum.Ignore;
		AddChild(_sidebarContainer);

		_sidebarVBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
		_sidebarVBox.AddThemeConstantOverride("separation", 6);
		_sidebarContainer.AddChild(_sidebarVBox);
        _sidebarVBox.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_previousPageButton = CreatePageButton("▲", () => ChangePage(-1));
		_sidebarVBox.AddChild(_previousPageButton);
		_rowsVBox = new VBoxContainer();
		_rowsVBox.Name = "SynergyRows";
		_rowsVBox.AddThemeConstantOverride("separation", 6);
		_rowsVBox.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
		_sidebarVBox.AddChild(_rowsVBox);
		_nextPageButton = CreatePageButton("▼", () => ChangePage(1));
		_sidebarVBox.AddChild(_nextPageButton);
		UpdateSidebarBounds();

		// 2. Hover Tooltip Card (Matching Image 2 Reference)
		BuildTooltip();

		// 3. Unit Detail Card on Top Right (0 delay inspect)
		BuildUnitDetailCard();
	}

	private Button CreatePageButton(string text, Action pressed)
	{
		var button = new Button { Text = text, CustomMinimumSize = new Vector2(RowWidth, CurrentMetrics.SynergyPageButtonHeight), CustomMaximumSize = new Vector2(RowWidth, CurrentMetrics.SynergyPageButtonHeight), FocusMode = Control.FocusModeEnum.None, Visible = false };
		button.Pressed += pressed;
		return button;
	}

	private void OnViewportSizeChanged()
	{
		UpdateSidebarBounds();
		MoeChess.Shards.ShardUI.Instance?.SyncLayout();
		ItemInventoryUI.Instance?.SyncLayout();
		RequestSynergyRefresh();
	}

    private void UpdateSidebarBounds()
    {
        if (_sidebarContainer == null) return;
        var m = Metrics;
        _sidebarContainer.Position = m.SynergyRect.Position;
        _sidebarContainer.CustomMinimumSize = _sidebarContainer.CustomMaximumSize = _sidebarContainer.Size = m.SynergyRect.Size;
        _sidebarVBox.AddThemeConstantOverride("separation", (int)m.SynergyRowGap);
        _rowsVBox.AddThemeConstantOverride("separation", (int)m.SynergyRowGap);
        float innerWidth = m.SynergyWidth;
        foreach (var button in new[] { _previousPageButton, _nextPageButton })
            button.CustomMinimumSize = button.CustomMaximumSize = new Vector2(innerWidth, m.SynergyPageButtonHeight);
        BindVisibleRows();
        if (_tooltipPanel != null)
        {
            SyncTooltipMetrics();
            if (_hoveredStatus != null && _tooltipPanel.Visible) ShowTooltip(_hoveredStatus, _tooltipPanel.Position);
            if (_unitDetailPanel?.Visible == true && _detailUnitName != null) ShowUnitDetail(_detailUnitName);
        }
    }

	private void ChangePage(int delta)
	{
		_pageIndex = Math.Max(0, _pageIndex + delta);
		if (_tooltipPanel.Visible || _tooltipPinned) HideTooltipNow();
		BindVisibleRows();
	}

	internal static int CalculatePageCapacity(float height, int buttons)
	{
		float rowStep = RowHeight + CurrentMetrics.SynergyRowGap;
		float buttonStep = CurrentMetrics.SynergyPageButtonHeight + CurrentMetrics.SynergyRowGap;
		return Math.Max(1, Mathf.FloorToInt((height + CurrentMetrics.SynergyRowGap - buttons * buttonStep) / rowStep));
	}

	internal static (int Page, int Start, int Count, int Pages) CalculatePage(float height, int total, int page)
	{
		int full = CalculatePageCapacity(height, 0);
		int edge = CalculatePageCapacity(height, 1);
		int middle = CalculatePageCapacity(height, 2);
		if (total <= full) return (0, 0, total, 1);
		int pages = 2 + Math.Max(0, Mathf.CeilToInt(Math.Max(0, total - 2 * edge) / (float)middle));
		page = Math.Clamp(page, 0, pages - 1);
		int start = page == 0 ? 0 : edge + (page - 1) * middle;
		int capacity = page == 0 || page == pages - 1 ? edge : middle;
		return (page, start, Math.Min(capacity, Math.Max(0, total - start)), pages);
	}

	private void BindVisibleRows()
	{
		if (_sidebarContainer == null) return;
		var page = CalculatePage(Metrics.BodyHeight, _visibleStatuses.Count, _pageIndex);
		_pageIndex = page.Page;
		_previousPageButton.Visible = page.Pages > 1 && _pageIndex > 0;
		_nextPageButton.Visible = page.Pages > 1 && _pageIndex < page.Pages - 1;
        _sidebarContainer.Visible = true;
		while (_rowItems.Count < page.Count)
		{
			var row = new SynergyRowItem(this);
			_rowsVBox.AddChild(row);
			_rowItems.Add(row);
		}
		int start = page.Start;
		for (int i = 0; i < _rowItems.Count; i++)
		{
			int statusIndex = start + i;
			bool visible = i < page.Count && statusIndex < _visibleStatuses.Count;
			_rowItems[i].Visible = visible;
			_rowItems[i].SyncLayout(Metrics);
            if (visible) _rowItems[i].Bind(_visibleStatuses[statusIndex]);
		}
	}

	private static Control CreateDivider()
	{
		var divider = new Panel();
		divider.CustomMinimumSize = new Vector2(0, 1);
		divider.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		var lineStyle = new StyleBoxFlat
		{
			BgColor = LeftSidebarLayout.DividerColor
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
        _tooltipPanel.MouseEntered += CancelTooltipClose;
		_tooltipPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		_tooltipPanel.CustomMinimumSize = new Vector2(TooltipWidth, 0);

		_tooltipPanel.AddThemeStyleboxOverride("panel", LeftSidebarLayout.CreateTooltipStyle(_tooltipPanel));

		var tooltipVBox = new VBoxContainer();
		tooltipVBox.AddThemeConstantOverride("separation", 10);
		tooltipVBox.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
		tooltipVBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		tooltipVBox.CustomMinimumSize = new Vector2(TooltipWidth - 24, 0);
		_tooltipPanel.AddChild(tooltipVBox);

        _tooltipHeaderName = new Label
        {
            Text = "Synergy Name", HorizontalAlignment = HorizontalAlignment.Left,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(Metrics.TooltipWidth - 24f, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _tooltipHeaderName.AddThemeFontSizeOverride("font_size", TooltipNameFontSize);
        tooltipVBox.AddChild(_tooltipHeaderName);

		// Divider Line between Header and Description
		tooltipVBox.AddChild(CreateDivider());

		// Section 2: Formatted Description (RichTextLabel for BBCode variables)
		_tooltipDescLabel = new RichTextLabel();
		_tooltipDescLabel.BbcodeEnabled = true;
		_tooltipDescLabel.FitContent = true;
		_tooltipDescLabel.ScrollActive = false;
		_tooltipDescLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_tooltipDescLabel.CustomMinimumSize = new Vector2(TooltipWidth - 24, 0);
		_tooltipDescLabel.AddThemeFontSizeOverride("normal_font_size", TooltipTextFontSize);
		_tooltipDescLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
		tooltipVBox.AddChild(_tooltipDescLabel);

		// Section 3: Breakpoints List (Active tier highlighted, inactive dimmed)
		_tooltipTiersVBox = new VBoxContainer();
		_tooltipTiersVBox.AddThemeConstantOverride("separation", 4);
		_tooltipTiersVBox.CustomMinimumSize = new Vector2(TooltipWidth - 24, 0);
		tooltipVBox.AddChild(_tooltipTiersVBox);
		tooltipVBox.AddChild(CreateDivider());

		// Section 4: Units 1x1 small icons grid (sorted by cost asc, name asc)
		_tooltipUnitsGrid = new HFlowContainer();
		_tooltipUnitsGrid.AddThemeConstantOverride("h_separation", UiTokens.GetSize(_tooltipUnitsGrid, UiTokens.SpaceSm));
		_tooltipUnitsGrid.AddThemeConstantOverride("v_separation", UiTokens.GetSize(_tooltipUnitsGrid, UiTokens.SpaceSm));
		_tooltipUnitsGrid.CustomMinimumSize = new Vector2(TooltipWidth - 24, 0);
		tooltipVBox.AddChild(_tooltipUnitsGrid);

		AddChild(_tooltipPanel);
	}

    private void BuildUnitDetailCard()
    {
        _unitDetailPanel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 12 };
        _unitDetailPanel.AddThemeStyleboxOverride("panel", LeftSidebarLayout.CreateTooltipStyle(_unitDetailPanel));
        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        box.AddThemeConstantOverride("separation", 6);
        _unitDetailPanel.AddChild(box);
        _unitDetailName = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddChild(_unitDetailName);
        var divider = CreateDivider();
        divider.MouseFilter = Control.MouseFilterEnum.Ignore;
        box.AddChild(divider);
        _unitDetailTags = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
        _unitDetailTags.AddThemeColorOverride("font_color", new Color(1.0f, 0.86f, 0.45f));
        box.AddChild(_unitDetailTags);
        AddChild(_unitDetailPanel);
        SyncTooltipMetrics();
    }

    private void SyncTooltipMetrics()
    {
        var m = Metrics;
        var size = new Vector2(m.TooltipWidth - 24f, 0);
        ((Control)_tooltipPanel.GetChild(0)).CustomMinimumSize = size;
        _tooltipDescLabel.CustomMinimumSize = _tooltipTiersVBox.CustomMinimumSize = _tooltipUnitsGrid.CustomMinimumSize = size;
        _tooltipHeaderName.AddThemeFontSizeOverride("font_size", m.TooltipTitleFontSize);
        _tooltipDescLabel.AddThemeFontSizeOverride("normal_font_size", m.TooltipBodyFontSize);
        _tooltipHeaderName.CustomMinimumSize = size;
        if (_unitDetailPanel == null) return;
        var unitSize = new Vector2(m.UnitTooltipWidth - 24f, 0);
        ((Control)_unitDetailPanel.GetChild(0)).CustomMinimumSize = unitSize;
        _unitDetailName.CustomMinimumSize = _unitDetailTags.CustomMinimumSize = unitSize;
        _unitDetailName.AddThemeFontSizeOverride("font_size", m.TooltipTitleFontSize);
        _unitDetailTags.AddThemeFontSizeOverride("font_size", m.TooltipBodyFontSize);
    }

	public static ShaderMaterial CreateCircularIconMaterial() =>
		ScaleAdaptiveRenderOptimizer.GetUiIconMaterial(circularMask: false);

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
		if (_lastScoutedPlayerId != targetPlayerId)
		{
			_lastScoutedPlayerId = targetPlayerId;
			_pageIndex = 0;
		}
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
		if (sig == _lastUnitsSignature)
		{
			if (_hoveredStatus != null && _tooltipPanel.Visible)
			{
				var definition = _hoveredStatus.Definition;
				_tooltipDescLabel.Text = SynergyTable.FormatDescriptionForPlayer(
					_hoveredStatus.PlayerNumber, definition.Id, _hoveredStatus.ActiveTier)
					.Replace("[b]", "", StringComparison.OrdinalIgnoreCase)
					.Replace("[/b]", "", StringComparison.OrdinalIgnoreCase);
                CallDeferred(nameof(ClampTooltipPanels));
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

		// Page through complete rows while keeping the sidebar fixed to the viewport.
		_rowsVBox.ResetSize();
		BindVisibleRows();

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

	public void ShowTooltip(SynergyStatus status, Vector2 targetScreenPos, SynergyRowItem row = null)
	{
		if (ShopUI.Instance?.IsHoldingCard == true) return;
		if (_itemInteractionActive) return;
		if (_hoveredStatus == null || _hoveredStatus.Definition.Id != status.Definition.Id)
		{
			// Initial synergy description panel changed -> unpin and hide unit detail
			_unitDetailPinned = false;
			HideUnitDetail();
		}
        CancelTooltipClose();
        if (row != null) _hoveredRow = row;
        SyncTooltipMetrics();
		_hoveredStatus = status;
		var def = status.Definition;

		_tooltipHeaderName.Text = def.Name;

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
				tierLabel.CustomMinimumSize = new Vector2(TooltipWidth - 24, 0);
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

		var synergyUnits = SynergyTable.GetUnitsForSynergy(def.Id);
        foreach (UnitData unitData in synergyUnits)
		{
			string unitName = unitData.Name;
            int iconPx = Metrics.MiniUnitIconPx;
			int cost = unitData?.Cost ?? 1;
			string iconPath = unitData?.IconPath ?? "";

			var unitBox = new PanelContainer();
			unitBox.CustomMinimumSize = unitBox.CustomMaximumSize = new Vector2(iconPx + 4, iconPx + 4);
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
				CornerRadiusTopLeft = 0,
				CornerRadiusTopRight = 0,
				CornerRadiusBottomLeft = 0,
				CornerRadiusBottomRight = 0
			};
			unitBox.AddThemeStyleboxOverride("panel", boxStyle);

			var texRect = new TextureRect();
			texRect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
			texRect.StretchMode = TextureRect.StretchModeEnum.Scale;
			texRect.Material = null;
            texRect.TextureFilter = Control.TextureFilterEnum.Linear;
			texRect.CustomMinimumSize = texRect.CustomMaximumSize = new Vector2(iconPx, iconPx);
			texRect.MouseFilter = Control.MouseFilterEnum.Ignore;

			if (MoeChess.Common.ResourceCache.Exists(iconPath))
			{
				texRect.Texture = LeftSidebarLayout.GetCrispUnitIcon(unitData.IconPath, iconPx);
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

			// Show unit details immediately.
			string capturedUnitName = unitName;
			unitBox.MouseEntered += () => ShowUnitDetail(capturedUnitName);
            unitBox.MouseExited += () => { if (!_unitDetailPinned) HideUnitDetail(); };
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
		LeftSidebarLayout.FitTooltipPanel(_tooltipPanel, Metrics.TooltipWidth);
		var viewportSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
		float panelW = TooltipWidth;
		float panelH = _tooltipPanel.GetCombinedMinimumSize().Y;
		float posX = Mathf.Min(targetScreenPos.X, viewportSize.X - panelW - 20);
		float posY = Mathf.Clamp(targetScreenPos.Y, 20, Mathf.Max(20, viewportSize.Y - panelH - 20));
		_tooltipPanel.Position = new Vector2(Mathf.Round(posX), Mathf.Round(posY));
        ClampTooltipPanels();

		SyncTooltipInputState();
		CallDeferred(nameof(ClampTooltipPanels));
	}

    public void ShowUnitDetail(string unitName)
    {
        if (ShopUI.Instance?.IsHoldingCard == true || _itemInteractionActive) return;
        var unitData = UnitRegistry.Get(unitName) ?? GameDatabase.GetUnit(unitName);
        if (unitData == null) return;
        CancelTooltipClose();
        _detailUnitName = unitName;
        SyncTooltipMetrics();
        _unitDetailName.Text = unitData.Name;
        _unitDetailName.AddThemeColorOverride("font_color", Colors.White);
        var parts = new List<string>();
        foreach (var name in (unitData.Origins ?? Array.Empty<string>()).Concat(unitData.Traits ?? Array.Empty<string>()))
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            string displayName = SynergyTable.Get(name)?.Name ?? name;
            if (!string.IsNullOrWhiteSpace(displayName)) parts.Add(displayName);
        }
        _unitDetailTags.Text = string.Join(" | ", parts);
        _unitDetailTags.Visible = parts.Count > 0;
        _unitDetailPanel.Show();
        LeftSidebarLayout.FitTooltipPanel(_unitDetailPanel, Metrics.UnitTooltipWidth);
        PositionUnitDetailNearCursor();
        SetProcess(true);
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
		if (_shopInteractionActive) return;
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
		if (ShopUI.Instance?.IsHoldingCard == true) return;
		if (_itemInteractionActive) return;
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

    private void OnTooltipMouseExited() => BeginTooltipClose();
    public void BeginTooltipClose()
    {
        _pendingTooltipClose = true;
        _hoverCloseTimer = 0.14f;
        SetProcess(true);
    }
    public void CancelTooltipClose()
    {
        _pendingTooltipClose = false;
        SetProcess(_unitDetailPanel?.Visible == true && !_unitDetailPinned);
    }
    private void PositionUnitDetailNearCursor()
    {
        if (_unitDetailPanel == null || !_unitDetailPanel.Visible || !IsInsideTree() || GetViewport() == null) return;
        var view = GetViewport().GetVisibleRect().Size;
        var cursor = GetViewport().GetMousePosition();
        float w = _unitDetailPanel.Size.X;
        float h = _unitDetailPanel.Size.Y;
        float x = cursor.X + 16f;
        if (x + w > view.X - 8f) x = Mathf.Max(8f, cursor.X - w - 16f);
        float y = Mathf.Clamp(cursor.Y - h * 0.5f, 8f, Mathf.Max(8f, view.Y - h - 8f));
        _unitDetailPanel.Position = new Vector2(Mathf.Round(x), Mathf.Round(y));
    }
    public override void _Process(double delta)
    {
        if (_unitDetailPanel?.Visible == true && !_unitDetailPinned) PositionUnitDetailNearCursor();
        Vector2 pointer = _tooltipPanel.GetGlobalMousePosition();
        if (_pendingTooltipClose)
        {
            if (IsPointerOverTooltipOrRows(pointer)) _pendingTooltipClose = false;
            else
            {
                _hoverCloseTimer -= (float)delta;
                if (_hoverCloseTimer <= 0f)
                {
                    _pendingTooltipClose = false;
                    if (!_tooltipPinned && !_shopInteractionActive) HideTooltipNow();
                }
            }
        }
        SetProcess(_pendingTooltipClose || (_unitDetailPanel?.Visible == true && !_unitDetailPinned));
    }

	private bool IsPointerOverTooltipOrRows(Vector2 pointer = default)
	{
		if (pointer == default)
		{
			pointer = _tooltipPanel.GetGlobalMousePosition();
		}
		bool overTooltip = _tooltipPanel.Visible && _tooltipPanel.GetGlobalRect().HasPoint(pointer);
		if (overTooltip || IsPointerOverRows(pointer)) return true;
        static bool InBridge(Rect2 rowRect, Rect2 tipRect, Vector2 point)
        {
            float left = Mathf.Min(rowRect.End.X, tipRect.Position.X) - 2f;
            float right = Mathf.Max(rowRect.End.X, tipRect.Position.X) + 2f;
            float top = Mathf.Min(rowRect.Position.Y, tipRect.Position.Y) - 4f;
            float bottom = Mathf.Max(rowRect.End.Y, tipRect.End.Y) + 4f;
            return new Rect2(left, top, right - left, bottom - top).HasPoint(point);
        }
        if (_tooltipPanel.Visible && GodotObject.IsInstanceValid(_hoveredRow) && _hoveredRow.IsVisibleInTree()
            && InBridge(_hoveredRow.GetGlobalRect(), _tooltipPanel.GetGlobalRect(), pointer)) return true;
        return false;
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
        _hoveredRow = null;
        CancelTooltipClose();
		_tooltipPinned = false;
		_unitDetailPinned = false;
		_tooltipPanel.Visible = false;
		HideUnitDetail();
		SyncTooltipInputState();
	}

	public void SetItemInteraction(bool active)
	{
		if (_itemInteractionActive == active) return;
		_itemInteractionActive = active;
		if (!active) return;
		_tooltipPinned = false;
		_unitDetailPinned = false;
		HideTooltipNow();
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
        SyncLayout(LeftSidebarLayout.Compute(ui.GetViewport().GetVisibleRect().Size));
	}

	private void BuildRow()
	{
		// Compact square row.
		_rowStyle = new StyleBoxFlat
		{
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 5,
			ContentMarginTop = 3,
			ContentMarginRight = 5,
			ContentMarginBottom = 3
		};
		AddThemeStyleboxOverride("panel", _rowStyle);

		var hbox = new HBoxContainer();
		hbox.AddThemeConstantOverride("separation", 5);
		hbox.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		hbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		hbox.Alignment = BoxContainer.AlignmentMode.Begin;
		AddChild(hbox);

		// Shared sidebar icon baseline.
		_badgeContainer = new PanelContainer();
		_badgeContainer.CustomMinimumSize = new Vector2(34, 34);
		_badgeContainer.CustomMaximumSize = new Vector2(34, 34);
		_badgeContainer.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		_badgeContainer.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		_badgeContainer.ClipContents = true;
		_badgeStyle = new StyleBoxFlat
		{
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 2,
			ContentMarginTop = 2,
			ContentMarginRight = 2,
			ContentMarginBottom = 2
		};
		_badgeContainer.AddThemeStyleboxOverride("panel", _badgeStyle);

		_iconTexture = new TextureRect();
		ScaleAdaptiveRenderOptimizer.ApplyToUiIcon(_iconTexture, circularMask: false);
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
		_countLabel.CustomMinimumSize = new Vector2(14, 0);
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

		_nameLabel = new Label { TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = SizeFlags.ExpandFill };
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

    public void SyncLayout(SidebarMetrics m)
    {
        float innerWidth = m.SynergyWidth;
        CustomMinimumSize = CustomMaximumSize = Size = new Vector2(innerWidth, m.SynergyRowHeight);
        _badgeContainer.CustomMinimumSize = _badgeContainer.CustomMaximumSize = Vector2.One * m.IconSize;
        _iconTexture.CustomMinimumSize = _iconTexture.CustomMaximumSize = Vector2.One * (m.IconSize - 8f);
        _iconTexture.TextureFilter = Control.TextureFilterEnum.LinearWithMipmaps;
        _iconLabel.AddThemeFontSizeOverride("font_size", m.TooltipSmallFontSize);
        _countLabel.AddThemeFontSizeOverride("font_size", m.SynergyCountFontSize);
        _nameLabel.AddThemeFontSizeOverride("font_size", m.SynergyNameFontSize);
        _breakpointsLabel.AddThemeFontSizeOverride("normal_font_size", m.SynergyDetailFontSize);
        _breakpointsLabel.CustomMinimumSize = Vector2.Zero;
    }

	public void Bind(SynergyStatus status)
	{
		_status = status;
		var def = status.Definition;

		// Icon / Texture
		if (MoeChess.Common.ResourceCache.Exists(def.IconPath))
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
		_ui.CancelTooltipClose();
		if (_status != null)
		{
			var targetPos = new Vector2(Mathf.Round(GlobalPosition.X + Size.X + 8f), GlobalPosition.Y);
			_ui.ShowTooltip(_status, targetPos, this);
		}
	}

	public void OnHoverExit()
	{
		_ui.BeginTooltipClose();
	}

	private void OnRowGuiInput(InputEvent inputEvent)
	{
		if (ShopUI.Instance?.IsHoldingCard == true) return;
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
