using System;
using System.Collections.Generic;
using Godot;

// Movable, resizable in-game chat and log window (Enter to toggle).
public partial class DebugSpawnController : Node
{
	public static DebugSpawnController Instance { get; private set; }

	private Node _playerBench;
	private Node _player;
	private const int MaxBenchSlots = 10;

	// UI Controls
	private CanvasLayer _chatCanvas;
	private Control _backdrop;
	private PanelContainer _chatPanel;
	private ScrollContainer _scrollContainer;
	private VBoxContainer _messagesVBox;
	private LineEdit _inputField;
	private Control _resizeGrip;
	private Control _headerBar;

	// Drag & Resize state
	private bool _isDraggingWindow;
	private Vector2 _dragStartMouse;
	private Vector2 _dragStartWindowPos;

	private bool _isResizing;
	private Vector2 _resizeStartMouse;
	private Vector2 _resizeStartSize;

	public bool IsChatOpen => _chatPanel != null && _chatPanel.Visible;
	public PanelContainer ChatPanel => _chatPanel;
	public LineEdit InputField => _inputField;

	public override void _EnterTree()
	{
		base._EnterTree();
		Instance = this;
	}

	public override void _Ready()
	{
		_playerBench = GetParent()?.GetNodeOrNull("PlayerBench");
		_player = GetParent()?.GetNodeOrNull("Player");

		BuildChatUI();

		GameChatLog.MessageAdded += OnMessageLogged;
		GameChatLog.Log("[SYS] Chat ready. Press Enter to type.");
	}

	public override void _ExitTree()
	{
		GameChatLog.MessageAdded -= OnMessageLogged;
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	public override void _Input(InputEvent @event)
	{
		if (LoadingScreen.IsLoading) return;
		if (@event is not InputEventKey key || !key.Pressed || key.Echo)
			return;

		// Modal menus or other text fields block chat open
		if (!IsChatOpen && (IsMenuOpen() || GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit))
			return;

		// Enter opens or closes chat
		if (key.Keycode == Key.Enter || key.Keycode == Key.KpEnter)
		{
			if (!IsChatOpen)
			{
				OpenChat();
				GetViewport()?.SetInputAsHandled();
			}
			else if (!_inputField.HasFocus())
			{
				if (string.IsNullOrWhiteSpace(_inputField.Text))
				{
					CloseChat();
				}
				else
				{
					_inputField.GrabFocus();
				}
				GetViewport()?.SetInputAsHandled();
			}
		}
		else if (key.Keycode == Key.Escape && IsChatOpen)
		{
			CloseChat();
			GetViewport()?.SetInputAsHandled();
		}
	}

	private static bool IsMenuOpen()
	{
		return (MoeChess.UI.GraphicsSettingsUI.Instance != null && MoeChess.UI.GraphicsSettingsUI.Instance.IsOpen)
			|| (MoeChess.UI.PauseMenu.Instance != null && MoeChess.UI.PauseMenu.Instance.IsOpen);
	}

	private void BuildChatUI()
	{
		// Render on top of everything else (Layer 105)
		_chatCanvas = new CanvasLayer { Layer = 105, Name = "ChatLayer" };
		_chatCanvas.ProcessMode = ProcessModeEnum.Always;
		AddChild(_chatCanvas);

		// Transparent backdrop catches outside clicks to close chat
		_backdrop = new Control
		{
			Name = "ChatBackdrop",
			MouseFilter = Control.MouseFilterEnum.Stop,
			Visible = false
		};
		_backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_backdrop.GuiInput += (@event) =>
		{
			if (@event is InputEventMouseButton mb && mb.Pressed)
			{
				CloseChat();
				GetViewport()?.SetInputAsHandled();
			}
		};
		_chatCanvas.AddChild(_backdrop);

		// Chat Window Panel
		_chatPanel = new PanelContainer
		{
			Name = "ChatPanel",
			MouseFilter = Control.MouseFilterEnum.Stop,
			Visible = false,
			CustomMinimumSize = new Vector2(420, 260)
		};

		var panelStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.06f, 0.08f, 0.12f, 0.94f),
			BorderColor = new Color(0.78f, 0.65f, 0.25f, 0.90f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 10,
			ContentMarginTop = 8,
			ContentMarginRight = 10,
			ContentMarginBottom = 8
		};
		_chatPanel.AddThemeStyleboxOverride("panel", panelStyle);

		var mainVBox = new VBoxContainer();
		mainVBox.AddThemeConstantOverride("separation", 6);
		mainVBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		mainVBox.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
		_chatPanel.AddChild(mainVBox);

		// 1. Header Bar (Drag to Move)
		_headerBar = new PanelContainer();
		var headerStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.10f, 0.13f, 0.18f, 0.95f),
			BorderColor = new Color(0.48f, 0.38f, 0.18f, 0.70f),
			BorderWidthBottom = 1,
			ContentMarginLeft = 8,
			ContentMarginTop = 4,
			ContentMarginRight = 6,
			ContentMarginBottom = 4
		};
		_headerBar.AddThemeStyleboxOverride("panel", headerStyle);
		_headerBar.MouseDefaultCursorShape = Control.CursorShape.Move;

		var headerHBox = new HBoxContainer();
		headerHBox.AddThemeConstantOverride("separation", 8);

		var titleLabel = new Label
		{
			Text = "CHAT / LOG",
			AutowrapMode = TextServer.AutowrapMode.Off
		};
		titleLabel.AddThemeFontSizeOverride("font_size", 13);
		titleLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.82f, 0.45f));
		headerHBox.AddChild(titleLabel);

		var hintLabel = new Label
		{
			Text = "[Enter: Send/Close | Esc: Close]",
			AutowrapMode = TextServer.AutowrapMode.Off
		};
		hintLabel.AddThemeFontSizeOverride("font_size", 11);
		hintLabel.AddThemeColorOverride("font_color", new Color(0.60f, 0.65f, 0.75f));
		headerHBox.AddChild(hintLabel);

		var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		headerHBox.AddChild(spacer);

		var btnClose = new Button
		{
			Text = "✕",
			Flat = true,
			FocusMode = Control.FocusModeEnum.None
		};
		btnClose.AddThemeFontSizeOverride("font_size", 12);
		btnClose.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.80f));
		btnClose.Pressed += CloseChat;
		headerHBox.AddChild(btnClose);

		_headerBar.AddChild(headerHBox);
		_headerBar.GuiInput += OnHeaderGuiInput;
		mainVBox.AddChild(_headerBar);

		// 2. Scrollable Messages Container
		_scrollContainer = new ScrollContainer
		{
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
			VerticalScrollMode = ScrollContainer.ScrollMode.Auto
		};
		mainVBox.AddChild(_scrollContainer);

		_messagesVBox = new VBoxContainer();
		_messagesVBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		_messagesVBox.AddThemeConstantOverride("separation", 2);
		_scrollContainer.AddChild(_messagesVBox);

		// 3. Bottom Row: Input + Resize Grip
		var bottomHBox = new HBoxContainer();
		bottomHBox.AddThemeConstantOverride("separation", 6);

		var promptLabel = new Label
		{
			Text = ">",
			AutowrapMode = TextServer.AutowrapMode.Off
		};
		promptLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.82f, 0.45f));
		promptLabel.AddThemeFontSizeOverride("font_size", 14);
		bottomHBox.AddChild(promptLabel);

		_inputField = new LineEdit
		{
			PlaceholderText = "Type a message...",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		_inputField.AddThemeFontSizeOverride("font_size", 13);
		_inputField.TextSubmitted += OnCommandSubmitted;

		var inputStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.03f, 0.04f, 0.06f, 0.95f),
			BorderColor = new Color(0.48f, 0.38f, 0.18f, 0.80f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			ContentMarginLeft = 6,
			ContentMarginTop = 3,
			ContentMarginRight = 6,
			ContentMarginBottom = 3
		};
		_inputField.AddThemeStyleboxOverride("normal", inputStyle);
		bottomHBox.AddChild(_inputField);

		// Corner resize grip
		_resizeGrip = new Control
		{
			CustomMinimumSize = new Vector2(16, 16),
			MouseDefaultCursorShape = Control.CursorShape.Fdiagsize
		};
		_resizeGrip.Draw += () =>
		{
			Color c = new Color(0.78f, 0.65f, 0.25f, 0.60f);
			_resizeGrip.DrawLine(new Vector2(14, 6), new Vector2(6, 14), c, 1.5f);
			_resizeGrip.DrawLine(new Vector2(14, 10), new Vector2(10, 14), c, 1.5f);
		};
		_resizeGrip.GuiInput += OnResizeGuiInput;
		bottomHBox.AddChild(_resizeGrip);

		mainVBox.AddChild(bottomHBox);

		_chatCanvas.AddChild(_chatPanel);

		// Populate any pre-existing messages
		foreach (var msg in GameChatLog.History)
		{
			AppendMessageLabel(msg);
		}

		SetDefaultPosition();
	}

	private void SetDefaultPosition()
	{
		if (_chatPanel == null) return;
		var vpSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
		float panelW = 420f;
		float panelH = 260f;
		float posX = Mathf.Max(0, vpSize.X - panelW - 25);
		float posY = Mathf.Max(0, vpSize.Y - panelH - 25);

		_chatPanel.Position = new Vector2(posX, posY);
		_chatPanel.Size = new Vector2(panelW, panelH);
	}

	private void OnHeaderGuiInput(InputEvent @event)
	{
		if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
		{
			if (mb.Pressed)
			{
				_isDraggingWindow = true;
				_dragStartMouse = mb.GlobalPosition;
				_dragStartWindowPos = _chatPanel.Position;
			}
			else
			{
				_isDraggingWindow = false;
			}
		}
		else if (@event is InputEventMouseMotion mm && _isDraggingWindow)
		{
			var vpSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
			Vector2 newPos = _dragStartWindowPos + (mm.GlobalPosition - _dragStartMouse);
			newPos.X = Mathf.Clamp(newPos.X, 0, Mathf.Max(0, vpSize.X - _chatPanel.Size.X));
			newPos.Y = Mathf.Clamp(newPos.Y, 0, Mathf.Max(0, vpSize.Y - _chatPanel.Size.Y));
			_chatPanel.Position = newPos;
		}
	}

	private void OnResizeGuiInput(InputEvent @event)
	{
		if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
		{
			if (mb.Pressed)
			{
				_isResizing = true;
				_resizeStartMouse = mb.GlobalPosition;
				_resizeStartSize = _chatPanel.Size;
			}
			else
			{
				_isResizing = false;
			}
		}
		else if (@event is InputEventMouseMotion mm && _isResizing)
		{
			Vector2 delta = mm.GlobalPosition - _resizeStartMouse;
			Vector2 newSize = new Vector2(
				Mathf.Clamp(_resizeStartSize.X + delta.X, 320, 800),
				Mathf.Clamp(_resizeStartSize.Y + delta.Y, 180, 600)
			);
			_chatPanel.CustomMinimumSize = newSize;
			_chatPanel.Size = newSize;
		}
	}

	public void OpenChat()
	{
		_backdrop.Visible = true;
		_chatPanel.Visible = true;
		_inputField.Text = "";
		_inputField.GrabFocus();
		Callable.From(() =>
		{
			if (IsChatOpen)
			{
				_inputField?.GrabFocus();
				ScrollToBottom();
			}
		}).CallDeferred();
	}

	public void CloseChat()
	{
		_isDraggingWindow = false;
		_isResizing = false;
		_backdrop.Visible = false;
		_chatPanel.Visible = false;
		_inputField.ReleaseFocus();
	}

	private void OnCommandSubmitted(string text)
	{
		string trimmed = text.Trim();
		if (!string.IsNullOrEmpty(trimmed))
		{
			GameChatLog.Log($"[You]: {trimmed}");
			_inputField.Text = "";
			_inputField.GrabFocus();
			ScrollToBottom();
		}
		else
		{
			// Empty enter press closes chat
			CloseChat();
		}
	}

	private void OnMessageLogged(string msg)
	{
		AppendMessageLabel(msg);
		ScrollToBottom();
	}

	private void AppendMessageLabel(string msg)
	{
		if (_messagesVBox == null) return;

		var lbl = new Label
		{
			Text = msg,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		lbl.AddThemeFontSizeOverride("font_size", 13);

		if (msg.StartsWith("[WIN]") || msg.StartsWith("[VICTORY]") || msg.StartsWith("[OK]"))
			lbl.AddThemeColorOverride("font_color", new Color(0.40f, 0.90f, 0.45f));
		else if (msg.StartsWith("[LOSS]") || msg.StartsWith("[DEFEAT]") || msg.StartsWith("[ERR]"))
			lbl.AddThemeColorOverride("font_color", new Color(0.95f, 0.35f, 0.35f));
		else if (msg.StartsWith("[SHOP]"))
			lbl.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.40f));
		else if (msg.StartsWith("[XP]"))
			lbl.AddThemeColorOverride("font_color", new Color(0.40f, 0.80f, 0.95f));
		else if (msg.StartsWith("[CAP]") || msg.StartsWith("[BENCH]"))
			lbl.AddThemeColorOverride("font_color", new Color(0.95f, 0.65f, 0.30f));
		else if (msg.StartsWith("[You]"))
			lbl.AddThemeColorOverride("font_color", new Color(1.0f, 0.95f, 0.60f));
		else
			lbl.AddThemeColorOverride("font_color", new Color(0.82f, 0.85f, 0.90f));

		_messagesVBox.AddChild(lbl);

		// Keep messages at max 50 in display
		while (_messagesVBox.GetChildCount() > 50)
		{
			var old = _messagesVBox.GetChild(0);
			_messagesVBox.RemoveChild(old);
			old.QueueFree();
		}
	}

	private void ScrollToBottom()
	{
		Callable.From(() =>
		{
			if (_scrollContainer != null && GodotObject.IsInstanceValid(_scrollContainer))
			{
				var vbar = _scrollContainer.GetVScrollBar();
				if (vbar != null)
				{
					_scrollContainer.ScrollVertical = (int)vbar.MaxValue;
				}
			}
		}).CallDeferred();
	}

	public void AddDebugMessage(string msg)
	{
		GameChatLog.Log(msg);
	}

	// Helper spawning methods maintained for backwards compatibility
	public bool SpawnUnitOnBench(int unitId)
	{
		return SpawnUnitsOnBench(unitId, 1) > 0;
	}

	public int SpawnUnitsOnBench(int unitId, int count)
	{
		if (count <= 0) return 0;
		var unitData = GameDatabase.GetUnitById(unitId);
		if (unitData == null || string.IsNullOrEmpty(unitData.ScenePath)) return 0;

		if (_playerBench == null)
		{
			_playerBench = GetParent()?.GetNodeOrNull("PlayerBench");
			if (_playerBench == null) return 0;
		}

		int controllingPlayerNum = GetControllingPlayerNumber();
		int spawnedCount = 0;

		for (int i = 0; i < count; i++)
		{
			if (TrySpawnSingleUnit(unitData, controllingPlayerNum, out _))
				spawnedCount++;
			else
				break;
		}

		if (spawnedCount > 0)
			GameChatLog.Log($"[SPAWN] +{spawnedCount}x {unitData.Name}");
		else
			GameChatLog.BenchFull();

		return spawnedCount;
	}

	private bool TrySpawnSingleUnit(UnitData unitData, int controllingPlayerNum, out int slot)
	{
		slot = FindEmptySlot();
		if (slot < 0) return false;

		var scene = MoeChess.Common.ResourceCache.GetScene(unitData.ScenePath);
		if (scene == null) return false;

		var unit = scene.Instantiate<UnitBase>();
		if (unit == null) return false;

		unit.UnitName = unitData.Name;
		unit.Cost = unitData.Cost;
		unit.OwningPlayerNumber = controllingPlayerNum;
		unit.OwningPlayerName = $"Player {controllingPlayerNum}";
		unit.IsEnemyUnit = false;
		unit.BoardId = controllingPlayerNum;

		var board = PlayerManager.Instance?.GetBoard(controllingPlayerNum);
		if (board?.UnitsContainer != null) board.UnitsContainer.AddChild(unit);
		else GetParent().AddChild(unit);

		var slotPos = (Vector3)_playerBench.Call("get_slot_global_position", slot);
		if (unit.IsInsideTree())
			unit.GlobalPosition = slotPos;
		else
			unit.Position = slotPos;

		unit.CurrentState = UnitState.Benched;
		unit.BenchSlotIndex = slot;
		unit.RestingPosition = slotPos;
		unit.SetFacingSouth();
		_playerBench.Call("bench_unit", slot, unit);

		UnitLevelManager.CheckAndCombine(GetParent(), controllingPlayerNum);
		return true;
	}

	private int GetControllingPlayerNumber()
	{
		if (_player == null || !GodotObject.IsInstanceValid(_player))
			_player = PlayerManager.Instance?.LocalPlayerAvatar ?? GetParent()?.GetNodeOrNull("Player");

		if (_player != null && GodotObject.IsInstanceValid(_player))
		{
			var val = _player.Get("player_number");
			if (val.VariantType == Variant.Type.Int)
			{
				return (int)val;
			}
		}
		return 1;
	}

	private int FindEmptySlot()
	{
		if (_playerBench == null) return -1;
		var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
		var allUnits = new List<UnitBase>();
		FindUnitsRecursive(sceneRoot, allUnits);

		for (int i = 0; i < MaxBenchSlots; i++)
		{
			var occupant = _playerBench.Call("get_unit_at_slot", i).AsGodotObject();
			if (occupant != null && GodotObject.IsInstanceValid(occupant))
				continue;

			Vector3 slotPos = (Vector3)_playerBench.Call("get_slot_global_position", i);
			bool physicallyOccupied = false;
			foreach (var u in allUnits)
			{
				if (u == null || !GodotObject.IsInstanceValid(u) || u.Stats.IsDead || u.IsQueuedForDeletion()) continue;
				if (u.CurrentState == UnitState.Dragging) continue;

				float dSq = (new Vector2(u.GlobalPosition.X - slotPos.X, u.GlobalPosition.Z - slotPos.Z)).LengthSquared();
				if (dSq < 0.9f * 0.9f)
				{
					physicallyOccupied = true;
					break;
				}
			}
			if (!physicallyOccupied)
				return i;
		}
		return -1;
	}

	private void FindUnitsRecursive(Node node, List<UnitBase> list)
	{
		UnitBase.FindUnitsInTree(node, list);
	}
}
