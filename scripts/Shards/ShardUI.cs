using System;
using Godot;
using MoeChess.Network;
using MoeChess.Players;
using MoeChess.UI;

namespace MoeChess.Shards;

public partial class ShardUI : CanvasLayer
{
    public static ShardUI Instance { get; private set; }
    private HBoxContainer _hudRow;
    private PanelContainer _alignmentSlot;
    private TextureRect _alignmentIcon;
    private ColorRect _alignmentDivider;
    private CanvasLayer _overlayLayer;
    private PanelContainer _hudPanel, _tooltipPanel, _restorePanel;
    private Control _selectionRoot;
    private Label _tooltipName, _tooltipTier, _tooltipDescription, _tooltipStats;
    private ColorRect _tooltipStatsDivider;
    private ProgressBar _selectionTimerBar, _restoreTimerBar;
    private Button _hideButton, _restoreButton;
    private readonly PanelContainer[] _slots = new PanelContainer[ShardService.MaxShardSlots];
    private readonly TextureRect[] _slotIcons = new TextureRect[ShardService.MaxShardSlots];
    private readonly PanelContainer[] _cards = new PanelContainer[ShardService.OfferChoiceCount];
    private readonly Label[] _cardTiers = new Label[ShardService.OfferChoiceCount];
    private readonly Label[] _cardNames = new Label[ShardService.OfferChoiceCount];
    private readonly Label[] _cardDescriptions = new Label[ShardService.OfferChoiceCount];
    private readonly TextureRect[] _cardIcons = new TextureRect[ShardService.OfferChoiceCount];
    private readonly PanelContainer[] _iconFrames = new PanelContainer[ShardService.OfferChoiceCount];
    private readonly ColorRect[] _cardDividers = new ColorRect[ShardService.OfferChoiceCount];
    private readonly Button[] _rerollButtons = new Button[ShardService.OfferChoiceCount];
    private ShardOffer _activeOffer;
    private bool _isMinimized;
    private double _offerInitialRemaining;
    private ulong _offerReceivedMsec;
    private int _hoveredSlot = -1, _displayedPlayerId = -1, _telemetryRevision;
    private PlayerManager _players;
    private ShardService _service;
    private static readonly Color Gold = new(0.66f, 0.56f, 0.34f, 0.85f);

    public bool IsSelectionOverlayOpen => _activeOffer != null && !_isMinimized && _selectionRoot?.Visible == true;
    public bool BlocksItemPreview(Vector2 position) => IsSelectionOverlayOpen
        || (_hudPanel?.IsVisibleInTree() == true && _hudPanel.GetGlobalRect().HasPoint(position))
        || (_restorePanel?.IsVisibleInTree() == true && _restorePanel.GetGlobalRect().HasPoint(position));
    private static PlayerData GetDisplayedPlayer() => PlayerManager.Instance?.CurrentScoutedPlayer ?? PlayerManager.Instance?.LocalPlayer;

    public override void _Ready()
    {
        Instance = this;
        Layer = 9;
        BuildHud();
        _overlayLayer = new CanvasLayer { Layer = 28, Name = "ShardOverlayLayer" };
        AddChild(_overlayLayer);
        BuildTooltip();
        BuildSelection();
        _players = PlayerManager.Instance;
        _service = ShardService.Instance;
        if (_players != null)
        {
            _players.PlayersUpdated += RefreshHud;
            _players.PlayerScouted += OnPlayerScouted;
            _players.PlayerShardsUpdated += OnPlayerShardsUpdated;
        }
        if (_service != null) _service.LocalOfferChanged += ShowOffer;
        GetViewport().SizeChanged += SyncLayout;
        RefreshHud();
        ShowOffer(_players == null ? null : _service?.Capture(_players.LocalPlayerId));
        SyncLayout();
    }

    public override void _ExitTree()
    {
        if (_service != null) _service.LocalOfferChanged -= ShowOffer;
        if (_players != null)
        {
            _players.PlayersUpdated -= RefreshHud;
            _players.PlayerScouted -= OnPlayerScouted;
            _players.PlayerShardsUpdated -= OnPlayerShardsUpdated;
        }
        if (GetViewport() is { } viewport) viewport.SizeChanged -= SyncLayout;
        if (Instance == this) Instance = null;
    }

    private static StyleBoxFlat PanelStyle(Color background, Color border, int width = 1, int margin = 0) => new()
    {
        BgColor = background, BorderColor = border,
        BorderWidthLeft = width, BorderWidthRight = width, BorderWidthTop = width, BorderWidthBottom = width,
        ContentMarginLeft = margin, ContentMarginRight = margin, ContentMarginTop = margin, ContentMarginBottom = margin
    };
    private static Label TextLabel(int size, Color color, bool centered = false)
    {
        var label = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
    private static TextureRect Icon(float size) => new()
    {
        CustomMinimumSize = new Vector2(size, size), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore,
        SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
    };
    private static ColorRect Divider(Color color) => new()
    { Color = color, CustomMinimumSize = new Vector2(0, 1), MouseFilter = Control.MouseFilterEnum.Ignore };
    private static Button MakeButton(string text, Vector2 minimum)
    {
        var button = new Button { Text = text, CustomMinimumSize = minimum, FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        button.AddThemeStyleboxOverride("normal", PanelStyle(new Color(0.10f, 0.13f, 0.19f), Gold, 1, 4));
        button.AddThemeStyleboxOverride("hover", PanelStyle(new Color(0.18f, 0.19f, 0.22f), new Color(1f, 0.86f, 0.45f), 1, 4));
        button.AddThemeStyleboxOverride("pressed", PanelStyle(new Color(0.08f, 0.10f, 0.14f), Gold, 1, 4));
        button.AddThemeStyleboxOverride("disabled", PanelStyle(new Color(0.07f, 0.08f, 0.11f), new Color(0.3f, 0.3f, 0.32f), 1, 4));
        button.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.6f));
        button.AddThemeColorOverride("font_disabled_color", new Color(0.45f, 0.47f, 0.51f));
        return button;
    }
    private static ProgressBar TimerBar(float height)
    {
        var bar = new ProgressBar { CustomMinimumSize = new Vector2(0, height), ShowPercentage = false, Step = 0,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.AddThemeStyleboxOverride("background", PanelStyle(new Color(0.08f, 0.11f, 0.16f, 0.95f), Colors.Transparent, 0));
        bar.AddThemeStyleboxOverride("fill", PanelStyle(Colors.Cyan, Colors.Transparent, 0));
        return bar;
    }

    private void BuildHud()
    {
        var m = LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size);
        _hudPanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        AddChild(_hudPanel);
        _hudPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        _hudPanel.AddThemeStyleboxOverride("panel", LeftSidebarLayout.CreateSidebarPanelStyle((int)m.PanelPadding));
        var row = _hudRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        _hudRow.AddThemeConstantOverride("separation", m.ShardSlotGap);
        _hudPanel.AddChild(row);
        for (int i = 0; i < _slots.Length; i++)
        {
            int index = i;
            var slot = new PanelContainer { CustomMinimumSize = Vector2.One * m.IconSize, CustomMaximumSize = Vector2.One * m.IconSize, MouseFilter = Control.MouseFilterEnum.Stop };
            _slots[i] = slot;
            _slotIcons[i] = Icon(m.IconSize - 4f);
            row.AddChild(slot);
            slot.AddChild(_slotIcons[i]);
            slot.MouseEntered += () => ShowTooltip(index);
            slot.MouseExited += () => { if (_hoveredSlot == index) HideTooltip(); };
        }
        _alignmentDivider = new ColorRect { Color = LeftSidebarLayout.DividerColor, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddChild(_alignmentDivider);
        _alignmentSlot = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        _alignmentSlot.AddThemeStyleboxOverride("panel", PanelStyle(new Color(0.08f, 0.10f, 0.15f), new Color(0.76f, 0.64f, 0.36f, 0.72f)));
        _alignmentIcon = Icon(32);
        _alignmentIcon.Texture = ShardCatalog.GetAlignmentIcon();
        _alignmentSlot.AddChild(_alignmentIcon);
        row.AddChild(_alignmentSlot);
        _alignmentSlot.MouseEntered += () => ShowTooltip(3);
        _alignmentSlot.MouseExited += () => { if (_hoveredSlot == 3) HideTooltip(); };
    }

    public void SyncLayout()
    {
        if (_hudPanel == null || !IsInsideTree() || GetViewport() == null) return;
        var m = LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size);
        _hudPanel.Position = m.ShardRect.Position;
        _hudPanel.CustomMinimumSize = _hudPanel.CustomMaximumSize = _hudPanel.Size = m.ShardRect.Size;
        _hudPanel.AddThemeStyleboxOverride("panel", LeftSidebarLayout.CreateSidebarPanelStyle((int)m.PanelPadding));
        _hudRow.AddThemeConstantOverride("separation", m.ShardSlotGap);
        for (int i = 0; i < _slots.Length; i++)
        {
            _slots[i].CustomMinimumSize = _slots[i].CustomMaximumSize = Vector2.One * m.IconSize;
            _slotIcons[i].CustomMinimumSize = _slotIcons[i].CustomMaximumSize = Vector2.One * (m.IconSize - 4f);
        }
        _alignmentSlot.CustomMinimumSize = _alignmentSlot.CustomMaximumSize = Vector2.One * m.IconSize;
        _alignmentIcon.CustomMinimumSize = _alignmentIcon.CustomMaximumSize = Vector2.One * (m.IconSize - 4f);
        _alignmentDivider.CustomMinimumSize = new Vector2(1, m.IconSize - 6f);
        if (_tooltipPanel == null) return;
        float width = m.TooltipWidth - 24f;
        ((Control)_tooltipPanel.GetChild(0)).CustomMinimumSize = new Vector2(width, 0);
        Label[] labels = { _tooltipName, _tooltipTier, _tooltipDescription, _tooltipStats };
        int[] fonts = { m.TooltipTitleFontSize, m.TooltipSmallFontSize, m.TooltipBodyFontSize, m.TooltipBodyFontSize };
        for (int i = 0; i < labels.Length; i++)
        {
            labels[i].CustomMinimumSize = new Vector2(width, 0);
            labels[i].AddThemeFontSizeOverride("font_size", fonts[i]);
        }
        RefitAndPositionTooltip();
    }

    private void RefitAndPositionTooltip()
    {
        if (_tooltipPanel?.Visible != true) return;
        var m = LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size);
        LeftSidebarLayout.FitTooltipPanel(_tooltipPanel, m.TooltipWidth);
        PositionTooltip();
    }

    private void BuildTooltip()
    {
        _tooltipPanel = new PanelContainer { ZIndex = 10, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(LeftSidebarLayout.Compute(GetViewport().GetVisibleRect().Size).TooltipWidth, 0) };
        _overlayLayer.AddChild(_tooltipPanel);
        _tooltipPanel.AddThemeStyleboxOverride("panel", LeftSidebarLayout.CreateTooltipStyle(_tooltipPanel));
        var box = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkBegin, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 6);
        _tooltipPanel.AddChild(box);
        _tooltipName = TextLabel(16, Colors.White);
        _tooltipTier = TextLabel(12, Colors.White);
        _tooltipDescription = TextLabel(13, new Color(0.88f, 0.90f, 0.94f));
        _tooltipStats = TextLabel(13, new Color(1f, 0.86f, 0.45f));
        _tooltipStatsDivider = Divider(new Color(0.72f, 0.62f, 0.42f, 0.45f));
        box.AddChild(_tooltipName); box.AddChild(_tooltipTier);
        box.AddChild(Divider(_tooltipStatsDivider.Color)); box.AddChild(_tooltipDescription);
        box.AddChild(_tooltipStatsDivider); box.AddChild(_tooltipStats);
    }

    private void OnPlayerScouted(int id, string name) => RefreshHud();
    private void OnPlayerShardsUpdated(int id) { if (GetDisplayedPlayer()?.Id == id) RefreshHud(); }
    private void RefreshHud()
    {
        var player = GetDisplayedPlayer();
        if (_displayedPlayerId != (player?.Id ?? -1)) HideTooltip();
        _displayedPlayerId = player?.Id ?? -1;
        _hudPanel.Visible = player != null;
        for (int i = 0; i < _slots.Length; i++)
        {
            var inst = player != null && i < player.Shards.Count ? player.Shards[i] : null;
            _slotIcons[i].Texture = ShardCatalog.GetIcon(inst?.ShardId);
            _slots[i].MouseDefaultCursorShape = inst?.Definition != null ? Control.CursorShape.PointingHand : Control.CursorShape.Arrow;
            StyleSlot(i, i == _hoveredSlot);
        }
        if (_hoveredSlot >= 0) ShowTooltip(_hoveredSlot);
        SyncLayout();
    }
    private ShardInstance HoverInstance(int index)
    {
        var player = GetDisplayedPlayer();
        return player != null && index >= 0 && index < player.Shards.Count ? player.Shards[index] : null;
    }
    private void StyleSlot(int index, bool hovered)
    {
        var def = HoverInstance(index)?.Definition;
        _slots[index].AddThemeStyleboxOverride("panel", def == null
            ? PanelStyle(new Color(0.03f, 0.04f, 0.06f, 0.45f), new Color(0.66f, 0.56f, 0.34f, 0.42f))
            : PanelStyle(hovered ? new Color(0.13f, 0.16f, 0.23f, 0.98f) : new Color(0.08f, 0.10f, 0.15f, 0.96f), ShardCatalog.GetTierColor(def.Tier), 2));
    }
    private void ShowTooltip(int index)
    {
        var instance = HoverInstance(index);
        var def = instance?.Definition;
        if ((def == null && index != 3) || IsSelectionOverlayOpen) { HideTooltip(); return; }
        if (_hoveredSlot >= 0 && _hoveredSlot < _slots.Length && _hoveredSlot != index) StyleSlot(_hoveredSlot, false);
        _hoveredSlot = index;
        if (index == 3)
        {
            _tooltipName.Text = "Shard Alignments";
            _tooltipTier.Text = "Shard Synergy";
            _tooltipTier.AddThemeColorOverride("font_color", new Color(0.86f, 0.76f, 0.48f));
            _tooltipDescription.Text = "Acquire matching Shards to unlock bonus Shard Alignment effects.";
            _tooltipStats.Visible = _tooltipStatsDivider.Visible = false;
        }
        else
        {
        StyleSlot(index, true);
        _tooltipName.Text = def.Name;
        _tooltipTier.Text = ShardCatalog.GetTierDisplayName(def.Tier);
        _tooltipTier.AddThemeColorOverride("font_color", ShardCatalog.GetTierColor(def.Tier));
        _tooltipDescription.Text = def.Description;
        _tooltipStats.Text = instance.FormatTrackedStats();
        _tooltipStats.Visible = _tooltipStatsDivider.Visible = !string.IsNullOrEmpty(_tooltipStats.Text);
        }
        _telemetryRevision = _service?.TelemetryRevision ?? 0;
        _tooltipPanel.Visible = true;
        SyncLayout();
        RefitAndPositionTooltip();
        CallDeferred(nameof(RefitAndPositionTooltip));
        SetProcess(true);
    }
    private void PositionTooltip()
    {
        if (_hoveredSlot < 0 || _tooltipPanel == null || !_tooltipPanel.Visible || !IsInsideTree() || GetViewport() == null) return;
        var rect = (_hoveredSlot == 3 ? _alignmentSlot : _slots[_hoveredSlot]).GetGlobalRect();
        var viewport = GetViewport().GetVisibleRect().Size;
        _tooltipPanel.Position = new Vector2(Mathf.Clamp(rect.End.X + 8, 8, Mathf.Max(8, viewport.X - _tooltipPanel.Size.X - 8)),
            Mathf.Clamp(rect.GetCenter().Y - _tooltipPanel.Size.Y / 2, 8, Mathf.Max(8, viewport.Y - _tooltipPanel.Size.Y - 8)));
        _tooltipPanel.Position = _tooltipPanel.Position.Round();
    }
    private void HideTooltip()
    {
        int old = _hoveredSlot;
        _hoveredSlot = -1;
        if (_tooltipPanel != null) _tooltipPanel.Visible = false;
        if (old >= 0 && old < _slots.Length) StyleSlot(old, false);
        SetProcess(_activeOffer != null);
    }

    private void BuildSelection()
    {
        _selectionRoot = new Control { ZIndex = 20, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _overlayLayer.AddChild(_selectionRoot);
        _selectionRoot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var scrim = new ColorRect { Color = new Color(0.02f, 0.03f, 0.06f, 0.56f), MouseFilter = Control.MouseFilterEnum.Stop };
        _selectionRoot.AddChild(scrim);
        scrim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _selectionRoot.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var outer = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        outer.AddThemeConstantOverride("separation", 14);
        center.AddChild(outer);
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", PanelStyle(new Color(0.06f, 0.07f, 0.10f, 0.97f), new Color(0.78f, 0.66f, 0.38f, 0.92f), 2, 22));
        outer.AddChild(panel);
        var inner = new VBoxContainer(); inner.AddThemeConstantOverride("separation", 14); panel.AddChild(inner);
        var title = TextLabel(24, new Color(1f, 0.88f, 0.45f), true); title.Text = "Select a Shard"; inner.AddChild(title);
        _selectionTimerBar = TimerBar(8); inner.AddChild(_selectionTimerBar);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center }; row.AddThemeConstantOverride("separation", 20); inner.AddChild(row);
        for (int i = 0; i < _cards.Length; i++)
        {
            int index = i;
            var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 10); row.AddChild(column);
            var card = new PanelContainer { CustomMinimumSize = new Vector2(256, 316), CustomMaximumSize = new Vector2(256, 360), MouseFilter = Control.MouseFilterEnum.Stop, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
            _cards[i] = card; column.AddChild(card);
            var contents = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }; contents.AddThemeConstantOverride("separation", 10); card.AddChild(contents);
            _cardTiers[i] = TextLabel(12, Colors.White, true); contents.AddChild(_cardTiers[i]);
            var frame = new PanelContainer { CustomMinimumSize = new Vector2(76, 76), CustomMaximumSize = new Vector2(76, 76), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
            _iconFrames[i] = frame; contents.AddChild(frame); _cardIcons[i] = Icon(68); frame.AddChild(_cardIcons[i]);
            _cardNames[i] = TextLabel(18, Colors.White, true); contents.AddChild(_cardNames[i]);
            _cardDividers[i] = Divider(Colors.White); contents.AddChild(_cardDividers[i]);
            _cardDescriptions[i] = TextLabel(13, new Color(0.86f, 0.89f, 0.95f), true); _cardDescriptions[i].SizeFlagsVertical = Control.SizeFlags.ExpandFill; contents.AddChild(_cardDescriptions[i]);
            card.MouseEntered += () => StyleCard(index, true);
            card.MouseExited += () => StyleCard(index, false);
            card.GuiInput += input => { if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) { card.AcceptEvent(); SelectShard(index); } };
            _rerollButtons[i] = MakeButton("", new Vector2(256, 36)); column.AddChild(_rerollButtons[i]);
            _rerollButtons[i].Pressed += () => RerollShard(index);
        }
        _hideButton = MakeButton("▼  Hide to Scout", new Vector2(220, 38)); _hideButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        outer.AddChild(_hideButton); _hideButton.Pressed += () => { _isMinimized = true; ApplySelectionVisibility(); };
        _restorePanel = new PanelContainer { ZIndex = 20, Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _overlayLayer.AddChild(_restorePanel);
        _restorePanel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _restorePanel.OffsetLeft = -130; _restorePanel.OffsetRight = 130; _restorePanel.OffsetTop = -266; _restorePanel.OffsetBottom = -216;
        _restorePanel.AddThemeStyleboxOverride("panel", PanelStyle(new Color(0.06f, 0.07f, 0.10f, 0.97f), Gold, 1, 6));
        var restore = new VBoxContainer(); restore.AddThemeConstantOverride("separation", 4); _restorePanel.AddChild(restore);
        _restoreButton = MakeButton("▲  Show Shards", new Vector2(0, 30)); _restoreButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; restore.AddChild(_restoreButton);
        _restoreButton.Pressed += () => { _isMinimized = false; ApplySelectionVisibility(); };
        _restoreTimerBar = TimerBar(5); restore.AddChild(_restoreTimerBar);
    }
    private void StyleCard(int index, bool hovered)
    {
        var def = _activeOffer != null && index < _activeOffer.Choices.Length ? ShardCatalog.Get(_activeOffer.Choices[index]) : null;
        var tier = def == null ? Gold : ShardCatalog.GetTierColor(def.Tier);
        _cards[index].AddThemeStyleboxOverride("panel", PanelStyle(hovered ? new Color(0.13f, 0.16f, 0.23f) : new Color(0.08f, 0.10f, 0.15f), hovered ? tier.Lightened(0.25f) : tier, 2, 16));
    }
    private void ShowOffer(ShardOffer offer)
    {
        if (offer?.Choices == null || offer.Choices.Length == 0)
        {
            _activeOffer = null; _isMinimized = false;
            ApplySelectionVisibility(); SetProcess(_tooltipPanel.Visible); return;
        }
        if (_activeOffer?.Token != offer.Token) _isMinimized = false;
        _activeOffer = offer;
        _offerInitialRemaining = Math.Clamp(offer.RemainingSeconds, 0.0, Math.Max(1.0, offer.TotalSeconds));
        _offerReceivedMsec = Time.GetTicksMsec();
        for (int i = 0; i < _cards.Length; i++)
        {
            var def = i < offer.Choices.Length ? ShardCatalog.Get(offer.Choices[i]) : null;
            _cards[i].GetParent<Control>().Visible = def != null;
            if (def == null) continue;
            var color = ShardCatalog.GetTierColor(def.Tier);
            _cardTiers[i].Text = ShardCatalog.GetTierDisplayName(def.Tier); _cardTiers[i].AddThemeColorOverride("font_color", color);
            _cardNames[i].Text = def.Name; _cardDescriptions[i].Text = def.Description; _cardIcons[i].Texture = ShardCatalog.GetIcon(def.Id);
            _cardDividers[i].Color = color;
            _iconFrames[i].AddThemeStyleboxOverride("panel", PanelStyle(new Color(0.04f, 0.05f, 0.08f), color, 2, 4));
            StyleCard(i, false);
            int rerolls = i < offer.RerollsRemaining.Length ? offer.RerollsRemaining[i] : 0;
            _rerollButtons[i].Text = rerolls > 0 ? $"Reroll ({rerolls})" : "No Rerolls"; _rerollButtons[i].Disabled = rerolls <= 0;
        }
        ApplySelectionVisibility(); UpdateTimerBars(); SetProcess(true);
    }
    private void ApplySelectionVisibility()
    {
        _selectionRoot.Visible = _activeOffer != null && !_isMinimized;
        _restorePanel.Visible = _activeOffer != null && _isMinimized;
        if (IsSelectionOverlayOpen) HideTooltip();
    }
    private void SelectShard(int index)
    {
        if (_activeOffer == null || index >= _activeOffer.Choices.Length) return;
        if (NetworkManager.Instance != null) NetworkManager.Instance.RequestShardChoice(_activeOffer.Token, _activeOffer.Choices[index]);
        else _service?.Choose((_players ?? PlayerManager.Instance)?.LocalPlayerId ?? 1, _activeOffer.Token, _activeOffer.Choices[index]);
    }
    private void RerollShard(int index)
    {
        if (_activeOffer == null || index >= _activeOffer.RerollsRemaining.Length || _activeOffer.RerollsRemaining[index] <= 0) return;
        if (NetworkManager.Instance != null) NetworkManager.Instance.RequestShardReroll(_activeOffer.Token, index);
        else _service?.RerollSlot((_players ?? PlayerManager.Instance)?.LocalPlayerId ?? 1, _activeOffer.Token, index);
    }
    private void UpdateTimerBars()
    {
        if (_activeOffer == null) return;
        double remaining = Math.Max(0, _offerInitialRemaining - (Time.GetTicksMsec() - _offerReceivedMsec) / 1000.0);
        double total = Math.Max(0.001, _activeOffer.TotalSeconds);
        double ratio = remaining / total;
        var color = ratio > 0.5 ? new Color(0.25f, 0.85f, 0.95f) : ratio >= 0.25 ? new Color(1f, 0.72f, 0.22f) : new Color(0.95f, 0.25f, 0.22f);
        UpdateTimerBar(_selectionTimerBar, total, remaining, color);
        UpdateTimerBar(_restoreTimerBar, total, remaining, color);
    }
    private static void UpdateTimerBar(ProgressBar bar, double total, double remaining, Color color)
    {
        bar.MaxValue = total;
        bar.Value = remaining;
        ((StyleBoxFlat)bar.GetThemeStylebox("fill")).BgColor = color;
    }
    public override void _Process(double delta)
    {
        if (_activeOffer != null) UpdateTimerBars();
        if (_tooltipPanel.Visible && _telemetryRevision != (_service?.TelemetryRevision ?? 0)) ShowTooltip(_hoveredSlot);
        SetProcess(_activeOffer != null || _tooltipPanel.Visible);
    }
}
