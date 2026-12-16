using Godot;

[GlobalClass]
public partial class UnitDragController : Node3D
{
    public const float InteractionRadius = 1.2f;
    public static UnitDragController Instance { get; private set; }

    [Export] public NodePath PlayerBenchPath { get; set; } = "../PlayerBench";
    [Export] public NodePath PlayerHexFieldPath { get; set; } = "../PlayerHexField";
    [Export] public NodePath EnemyHexFieldPath { get; set; } = "../EnemyHexField";
    [Export] public NodePath InspectCardPath { get; set; } = "../UnitInspectUI";

    private UnitBase _draggedUnit = null;
    public UnitBase DraggedUnit
    {
        get
        {
            if (_draggedUnit != null && (!GodotObject.IsInstanceValid(_draggedUnit) || _draggedUnit.IsQueuedForDeletion()))
            {
                _draggedUnit = null;
            }
            return _draggedUnit;
        }
        private set => _draggedUnit = value;
    }

    public bool IsDragging => DraggedUnit != null;

    public UnitBase HoveredUnit
    {
        get
        {
            if (_hoveredUnit != null && (!GodotObject.IsInstanceValid(_hoveredUnit) || _hoveredUnit.IsQueuedForDeletion()))
            {
                _hoveredUnit = null;
            }
            return _hoveredUnit;
        }
    }
    private UnitBase _hoveredUnit = null;
    private UnitBase _previewSwapUnit = null;
    private Vector3 _dragGrabOffset = Vector3.Zero;



    public void NotifyUnitFreed(UnitBase unit)
    {
        if (unit == null) return;
        if (_hoveredUnit == unit) _hoveredUnit = null;
        if (_draggedUnit == unit) ClearDragState(unit);
        if (_previewSwapUnit == unit) _previewSwapUnit = null;
    }

    public void ClearHoveredUnitForItemInteraction()
    {
        if (_hoveredUnit != null && GodotObject.IsInstanceValid(_hoveredUnit))
            _hoveredUnit.SetOutlineVisible(false);
        _hoveredUnit = null;
    }

    private Node _playerBench;
    private Node _playerHexField;
    private Node _enemyHexField;
    private UnitInspectCard _inspectCard;

    private CanvasLayer _dragOverlayLayer;
    private SubViewportContainer _dragViewportContainer;
    private SubViewport _dragSubViewport;
    private Camera3D _dragCamera;
    private DirectionalLight3D _cachedMainDirLight;
    private Environment _dragEnvironment;
    private WorldEnvironment _cachedWorldEnvNode;
    private const int DragOverlayCanvasLayer = 25; // Above HUD (8-15), below modals (30+)

    private Vector2 _lastDragMousePos = new Vector2(-99999f, -99999f);
    private Vector2 _pendingDragMousePos;
    private bool _hasPendingDragMouse;
    private Transform3D _lastDragCamTransform;
    private bool _dragUpdateForced;
    private bool _lastSellOverlayVisible;
    private bool _isDragOverlayActive;


    public int LocalPlayerId => PlayerManager.Instance?.LocalPlayerId ?? 1;

    public Node EffectivePlayerBench => GetActiveBenchForUnit(DraggedUnit ?? _hoveredUnit);

    public Node GetActiveBenchForUnit(UnitBase unit = null)
    {
        if (PlayerManager.Instance == null) return _playerBench;

        int localId = LocalPlayerId;
        int viewedBoardId = PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId);
        var viewedBoard = PlayerManager.Instance.GetBoard(viewedBoardId);
        if (viewedBoard == null) return _playerBench;

        if (unit != null && GodotObject.IsInstanceValid(unit))
        {
            var unitBoard = PlayerManager.Instance.GetBoard(unit.BoardId) ?? viewedBoard;
            if (unit.IsEnemyUnit || (unit.BoardId != localId && unit.OwningPlayerNumber == localId))
            {
                return unitBoard.EnemyBench ?? unitBoard.PlayerBench;
            }
            return unitBoard.PlayerBench;
        }

        if (DraggedUnit != null && GodotObject.IsInstanceValid(DraggedUnit))
        {
            var unitBoard = PlayerManager.Instance.GetBoard(DraggedUnit.BoardId) ?? viewedBoard;
            if (DraggedUnit.IsEnemyUnit || (DraggedUnit.BoardId != localId && DraggedUnit.OwningPlayerNumber == localId))
            {
                return unitBoard.EnemyBench ?? unitBoard.PlayerBench;
            }
            return unitBoard.PlayerBench;
        }

        var match = PlayerManager.Instance.GetMatchForPlayer(localId);
        if (PlayerManager.Instance.HasDeployedVisitorBench(localId) && match?.HostPlayerId == viewedBoardId)
        {
            return viewedBoard.EnemyBench ?? viewedBoard.PlayerBench;
        }

        return viewedBoard.PlayerBench ?? _playerBench;
    }

    public Node EffectivePlayerHexField
    {
        get
        {
            if (PlayerManager.Instance == null) return _playerHexField;
            int localId = LocalPlayerId;
            int viewedBoardId = PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId);
            var board = PlayerManager.Instance.GetBoard(viewedBoardId);
            if (board == null) return _playerHexField;

            var match = PlayerManager.Instance.GetMatchForPlayer(localId);
            if (match != null && match.HostPlayerId == viewedBoardId && match.VisitorPlayerId == localId)
            {
                return board.EnemyHexField ?? _playerHexField;
            }
            return board.PlayerHexField ?? _playerHexField;
        }
    }

    public Node EffectiveEnemyHexField
    {
        get
        {
            if (PlayerManager.Instance == null) return _enemyHexField;
            int localId = LocalPlayerId;
            int viewedBoardId = PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId);
            var board = PlayerManager.Instance.GetBoard(viewedBoardId);
            if (board == null) return _enemyHexField;

            var match = PlayerManager.Instance.GetMatchForPlayer(localId);
            if (match != null && match.HostPlayerId == viewedBoardId && match.VisitorPlayerId == localId)
            {
                return board.PlayerHexField ?? _enemyHexField;
            }
            return board.EnemyHexField ?? _enemyHexField;
        }
    }

    public void SetBoardReferences(Node bench, Node hexField, Node enemyHexField)
    {
        if (bench != null) _playerBench = bench;
        if (hexField != null) _playerHexField = hexField;
        if (enemyHexField != null) _enemyHexField = enemyHexField;
    }

    // Pre-drag snapshot — captured before OnPickedUp sets CurrentState=Dragging
    private UnitState _preDragState;
    private Vector2I _preDragHex;
    private int _preDragSlot;
    public UnitState PreDragState => _preDragState;
    public Vector2I PreDragHex => _preDragHex;
    public int PreDragSlot => _preDragSlot;

    public override void _EnterTree()
    {
        base._EnterTree();
        Instance = this;
    }

    public override void _ExitTree()
    {
        if (MoeChess.Settings.SettingsManager.Instance != null)
        {
            MoeChess.Settings.SettingsManager.Instance.SettingsChanged -= SyncDragViewportQuality;
        }
        if (Instance == this) Instance = null;
        base._ExitTree();
    }

    public override void _Ready()
    {
        base._Ready();
        Instance = this;
        if (PlayerBenchPath != null)
            _playerBench = GetNodeOrNull(PlayerBenchPath) ?? GetParent()?.GetNodeOrNull("PlayerBench");
        if (PlayerHexFieldPath != null)
            _playerHexField = GetNodeOrNull(PlayerHexFieldPath) ?? GetParent()?.GetNodeOrNull("PlayerHexField");
        if (EnemyHexFieldPath != null)
            _enemyHexField = GetNodeOrNull(EnemyHexFieldPath) ?? GetParent()?.GetNodeOrNull("EnemyHexField");
        if (InspectCardPath != null)
            _inspectCard = GetNodeOrNull<UnitInspectCard>(InspectCardPath) ?? GetParent()?.GetNodeOrNull<UnitInspectCard>("UnitInspectUI");

        CallDeferred(MethodName.InitializeSceneUnits);
        SetupDragOverlay();
        SetProcess(false);
        SetProcessInput(false);
    }

    private void SetupDragOverlay()
    {
        _dragOverlayLayer = new CanvasLayer { Name = "UnitDragOverlayLayer", Layer = DragOverlayCanvasLayer, Visible = false };
        _dragViewportContainer = new SubViewportContainer
        {
            Name = "DragViewportContainer",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Stretch = true
        };
        _dragViewportContainer.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        _dragSubViewport = new SubViewport
        {
            Name = "DragSubViewport",
            Size = new Vector2I(64, 64),
            TransparentBg = true,
            HandleInputLocally = false,
            OwnWorld3D = false,
            Msaa3D = ResolveTargetMsaa3D(GetViewport()),
            PositionalShadowAtlasSize = 0,
            PositionalShadowAtlasQuad0 = SubViewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
            PositionalShadowAtlasQuad1 = SubViewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
            PositionalShadowAtlasQuad2 = SubViewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
            PositionalShadowAtlasQuad3 = SubViewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
            RenderTargetClearMode = SubViewport.ClearMode.Always,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };

        _dragCamera = new Camera3D
        {
            Name = "DragOverlayCamera",
            CullMask = 1u << 19 // Visual Layer 20 only
        };

        _dragSubViewport.AddChild(_dragCamera);
        _dragViewportContainer.AddChild(_dragSubViewport);
        _dragOverlayLayer.AddChild(_dragViewportContainer);
        AddChild(_dragOverlayLayer);

        SyncDragViewportQuality();
        if (MoeChess.Settings.SettingsManager.Instance != null)
        {
            MoeChess.Settings.SettingsManager.Instance.SettingsChanged += SyncDragViewportQuality;
        }
    }

    private void SyncDragViewportQuality()
    {
        if (_dragSubViewport == null || !GodotObject.IsInstanceValid(_dragSubViewport)) return;

        var mainVp = GetViewport();
        if (MoeChess.Settings.SettingsManager.Instance != null)
        {
            var cur = MoeChess.Settings.SettingsManager.Instance.Current;
            MaterialQualityManager.ApplyToViewport(_dragSubViewport, cur.CharacterVfxQuality);
        }
        else if (mainVp != null)
        {
            _dragSubViewport.AnisotropicFilteringLevel = mainVp.AnisotropicFilteringLevel;
            _dragSubViewport.TextureMipmapBias = mainVp.TextureMipmapBias;
            _dragSubViewport.MeshLodThreshold = mainVp.MeshLodThreshold;
        }

        // Match main viewport MSAA3D on the held unit without shadow-atlas overhead.
        _dragSubViewport.Msaa2D = Viewport.Msaa.Disabled;
        Viewport.Msaa targetMsaa = ResolveTargetMsaa3D(mainVp);
        if (_dragSubViewport.Msaa3D != targetMsaa) _dragSubViewport.Msaa3D = targetMsaa;
        _dragSubViewport.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        _dragSubViewport.Scaling3DScale = 1.0f;
        _dragSubViewport.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
        _dragSubViewport.UseTaa = false;
        _dragSubViewport.UseDebanding = false;
        _dragSubViewport.PositionalShadowAtlasSize = 0;
        _dragSubViewport.RenderTargetClearMode = SubViewport.ClearMode.Always;
    }

    private static Viewport.Msaa ResolveTargetMsaa3D(Viewport mainVp)
    {
        var settings = MoeChess.Settings.SettingsManager.Instance;
        if (settings?.Current != null)
        {
            return settings.Current.Msaa3D switch
            {
                MoeChess.Settings.MsaaSetting.Msaa2x => Viewport.Msaa.Msaa2X,
                MoeChess.Settings.MsaaSetting.Msaa4x => Viewport.Msaa.Msaa4X,
                MoeChess.Settings.MsaaSetting.Msaa8x => Viewport.Msaa.Msaa8X,
                _ => Viewport.Msaa.Disabled
            };
        }
        return mainVp?.Msaa3D ?? Viewport.Msaa.Disabled;
    }

    private void EnsureDragOverlayLighting(Camera3D mainCam)
    {
        if (_dragCamera == null) return;

        // Read live WorldEnvironment so board atmosphere swaps match
        Environment srcEnv = mainCam?.Environment;
        if (srcEnv == null)
        {
            if (_cachedWorldEnvNode == null || !GodotObject.IsInstanceValid(_cachedWorldEnvNode))
            {
                Node searchRoot = GetTree()?.CurrentScene ?? (Node)GetTree()?.Root;
                _cachedWorldEnvNode = searchRoot?.FindChild("WorldEnvironment", true, false) as WorldEnvironment;
            }
            srcEnv = _cachedWorldEnvNode?.Environment;
        }

        if (_dragEnvironment == null)
        {
            _dragEnvironment = new Environment
            {
                BackgroundMode = Environment.BGMode.ClearColor,
                BackgroundColor = new Color(0f, 0f, 0f, 0f),
                SsaoEnabled = false,
                SsilEnabled = false,
                SdfgiEnabled = false,
                GlowEnabled = false,
                FogEnabled = false,
                VolumetricFogEnabled = false
            };
        }

		if (srcEnv != null)
		{
			_dragEnvironment.Sky = srcEnv.Sky;
			_dragEnvironment.SkyCustomFov = srcEnv.SkyCustomFov;
			_dragEnvironment.SkyRotation = srcEnv.SkyRotation;

			// Preserve ambient and IBL reflections to match Layer 1 lighting
			var ambSrc = srcEnv.AmbientLightSource;
			if (ambSrc == Environment.AmbientSource.Bg)
			{
				ambSrc = (srcEnv.BackgroundMode == Environment.BGMode.Sky && srcEnv.Sky != null)
					? Environment.AmbientSource.Sky
					: Environment.AmbientSource.Color;
			}
			_dragEnvironment.AmbientLightSource = ambSrc;
			_dragEnvironment.AmbientLightColor = srcEnv.AmbientLightSource == Environment.AmbientSource.Bg && ambSrc == Environment.AmbientSource.Color
				? srcEnv.BackgroundColor
				: srcEnv.AmbientLightColor;
			_dragEnvironment.AmbientLightEnergy = srcEnv.AmbientLightEnergy;
			_dragEnvironment.AmbientLightSkyContribution = srcEnv.AmbientLightSkyContribution;

			var reflSrc = srcEnv.ReflectedLightSource;
			if (reflSrc == Environment.ReflectionSource.Bg)
			{
				reflSrc = (srcEnv.BackgroundMode == Environment.BGMode.Sky && srcEnv.Sky != null)
					? Environment.ReflectionSource.Sky
					: Environment.ReflectionSource.Disabled;
			}
			_dragEnvironment.ReflectedLightSource = reflSrc;

			_dragEnvironment.TonemapMode = srcEnv.TonemapMode;
			_dragEnvironment.TonemapExposure = srcEnv.TonemapExposure;
			_dragEnvironment.TonemapWhite = srcEnv.TonemapWhite;
			_dragEnvironment.AdjustmentEnabled = srcEnv.AdjustmentEnabled;
			_dragEnvironment.AdjustmentBrightness = srcEnv.AdjustmentBrightness;
			_dragEnvironment.AdjustmentContrast = srcEnv.AdjustmentContrast;
			_dragEnvironment.AdjustmentSaturation = srcEnv.AdjustmentSaturation;
		}
		_dragCamera.Environment = _dragEnvironment;

		if (_cachedMainDirLight == null || !GodotObject.IsInstanceValid(_cachedMainDirLight))
		{
			_cachedMainDirLight = FindMainDirectionalLight(GetTree()?.CurrentScene ?? (Node)GetTree()?.Root);
		}
		if (_cachedMainDirLight != null)
		{
			// Light Layer 20 identically to Layer 1 while excluding Layer 19.
			_cachedMainDirLight.LightCullMask = (_cachedMainDirLight.LightCullMask | (1u << 19)) & ~ScreenSilhouetteOutline.SilhouetteLayerBit;
		}
	}

	private DirectionalLight3D FindMainDirectionalLight(Node node)
	{
		if (node == null) return null;
		if (node is DirectionalLight3D dir) return dir;
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			var found = FindMainDirectionalLight(node.GetChild(i));
			if (found != null) return found;
		}
		return null;
	}

    private bool ShouldUseDragOverlay(Vector2 _screenPos)
    {
        // Elevate held units above in-game HUD with matching lighting.
        return DraggedUnit != null && GodotObject.IsInstanceValid(DraggedUnit);
    }

    private void SetDragOverlayActive(bool active)
    {
        _isDragOverlayActive = active;
        if (_dragOverlayLayer != null && GodotObject.IsInstanceValid(_dragOverlayLayer))
        {
            _dragOverlayLayer.Visible = active;
        }
        if (_dragSubViewport != null && GodotObject.IsInstanceValid(_dragSubViewport))
        {
            _dragSubViewport.RenderTargetUpdateMode = active
                ? SubViewport.UpdateMode.Always
                : SubViewport.UpdateMode.Disabled;
        }
        if (DraggedUnit != null && GodotObject.IsInstanceValid(DraggedUnit))
        {
            DraggedUnit.SetVisualLayers(active ? (1u << 19) : 1u);
        }
        ScreenSilhouetteOutline.SetOverlayPriority(active);
    }

    private void ResetDragSessionTracking()
    {
        SetDragOverlayActive(false);
        SetProcess(false);
        SetProcessInput(false);
        _hasPendingDragMouse = false;
        _dragUpdateForced = false;
        _lastDragMousePos = new Vector2(-99999f, -99999f);
        if (_lastSellOverlayVisible)
        {
            _lastSellOverlayVisible = false;
            MoeChess.UI.ShopUI.Instance?.HideSellOverlay();
        }
    }

    private void SyncDragCamera(Camera3D mainCam)
    {
        if (_dragCamera == null || mainCam == null || !GodotObject.IsInstanceValid(mainCam)) return;
        if (_dragSubViewport != null && _dragSubViewport.World3D == null)
        {
            _dragSubViewport.World3D = GetViewport()?.FindWorld3D();
        }
        _dragCamera.GlobalTransform = mainCam.GlobalTransform;
        _dragCamera.Fov = mainCam.Fov;
        _dragCamera.Near = mainCam.Near;
        _dragCamera.Far = mainCam.Far;
        _dragCamera.Projection = mainCam.Projection;
        _dragCamera.KeepAspect = mainCam.KeepAspect;
    }

    private void InitializeSceneUnits()
    {
        var parent = GetParent();
        if (parent == null) return;

        foreach (var child in parent.GetChildren())
        {
            if (child is UnitBase unit && unit.BenchSlotIndex < 0 && unit.HexCoord.X < 0)
            {
                // 1. Check if unit starts in bench area
                var benchNode = _playerBench as Node3D;
                if (benchNode != null && unit.GlobalPosition.Z >= benchNode.GlobalPosition.Z - 1.5f)
                {
                    int slot = (int)_playerBench.Call("get_slot_at_world_pos", unit.GlobalPosition);
                    if (slot >= 0)
                    {
                        unit.CurrentState = UnitState.Benched;
                        unit.BenchSlotIndex = slot;
                        unit.SetFacingSouth();
                        _playerBench.Call("bench_unit", slot, unit);
                        continue;
                    }
                }

                // 2. Check if unit starts in player hex field
                if (_playerHexField != null)
                {
                    Vector2I hex = (Vector2I)_playerHexField.Call("get_hex_at_world_pos", unit.GlobalPosition);
                    if (hex.X >= 0)
                    {
                        unit.CurrentState = UnitState.OnField;
                        unit.HexCoord = hex;
                        unit.SetFacingNorth();
                        _playerHexField.Call("place_unit", hex.X, hex.Y, unit);
                        continue;
                    }
                }
            }
        }
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (DraggedUnit != null)
        {
            var mainCam = GetViewport()?.GetCamera3D();
            bool camMoved = false;
            if (mainCam != null)
            {
                if (!mainCam.GlobalTransform.IsEqualApprox(_lastDragCamTransform))
                {
                    _lastDragCamTransform = mainCam.GlobalTransform;
                    camMoved = true;
                }
                if (_isDragOverlayActive)
                {
                    SyncDragCamera(mainCam);
                }
            }

            var vp = GetViewport();
            if (vp != null)
            {
                Vector2 mousePos = _hasPendingDragMouse ? _pendingDragMousePos : vp.GetMousePosition();
                bool mouseMoved = _hasPendingDragMouse || mousePos != _lastDragMousePos;
                if (_dragUpdateForced || mouseMoved || camMoved)
                {
                    _hasPendingDragMouse = false;
                    _dragUpdateForced = false;
                    _lastDragMousePos = mousePos;
                    UpdateDrag(mousePos);
                }
            }
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (MoeChess.UI.ShopUI.Instance?.IsHoldingCard == true && @event is InputEventMouse) return;
        base._Input(@event);

        if (ItemInventoryUI.Instance?.IsPointerDragging == true)
        {
            return;
        }

        if (DraggedUnit != null)
        {
            if (@event is InputEventMouseMotion mm)
            {
                _pendingDragMousePos = mm.Position;
                _hasPendingDragMouse = true;
            }
            else if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left && !mb.Pressed)
            {
                DropUnit(mb.Position);
                GetViewport().SetInputAsHandled();
            }
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (MoeChess.UI.ShopUI.Instance?.IsHoldingCard == true && @event is InputEventMouse) return;
        base._UnhandledInput(@event);
        if (ItemInventoryUI.Instance?.IsPointerDragging == true) return;
        if (LoadingScreen.IsLoading) return;
        if (MoeChess.Shards.ShardUI.Instance?.IsSelectionOverlayOpen == true) return;

        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    // If inspect card is opened, dismiss it without swallowing the unit pickup
                    if (_inspectCard != null && _inspectCard.IsCardVisible)
                    {
                        _inspectCard.HideCard();
                    }

                    if (TryPickUpUnit(mb.Position))
                    {
                        GetViewport().SetInputAsHandled();
                    }
                }
                else if (DraggedUnit != null)
                {
                    DropUnit(mb.Position);
                    GetViewport().SetInputAsHandled();
                }
            }
            else if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
            {
                if (ItemInventoryUI.Instance?.CancelSelection() == true)
                {
                    GetViewport().SetInputAsHandled();
                    return;
                }
                if (DraggedUnit == null)
                {
                    if (TryInspectUnit(mb.Position))
                    {
                        GetViewport().SetInputAsHandled();
                    }
                    else
                    {
                        // Right-clicked empty ground -> dismiss inspect card
                        _inspectCard?.HideCard();
                    }
                }
            }
        }
        else if (@event is InputEventMouseMotion mm)
        {
            if (DraggedUnit == null)
            {
                if (ItemInventoryUI.Instance?.SuppressUnitHover == true)
                {
                    ClearHoveredUnitForItemInteraction();
                    return;
                }
                var hoveredCtrl = GetViewport()?.GuiGetHoveredControl();
                if (hoveredCtrl != null && hoveredCtrl.MouseFilter != Control.MouseFilterEnum.Ignore)
                {
                    ClearHoveredUnitForItemInteraction();
                    return;
                }
                UpdateHover(mm.Position);
            }
        }
        else if (@event is InputEventKey key && key.Pressed && !key.Echo)
        {
            if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit)
                return;
            if (DebugSpawnController.Instance != null && DebugSpawnController.Instance.IsChatOpen)
                return;
            if (MoeChess.UI.GraphicsSettingsUI.Instance != null && MoeChess.UI.GraphicsSettingsUI.Instance.IsOpen)
                return;
            if (MoeChess.UI.PauseMenu.Instance != null && MoeChess.UI.PauseMenu.Instance.IsOpen)
                return;

            // Key E: Quick sell units
            if (key.Keycode == Key.E)
            {
                var unitToSell = DraggedUnit ?? _hoveredUnit;
                if (unitToSell != null && CanControlUnit(unitToSell))
                {
                    SellUnit(unitToSell);
                    GetViewport().SetInputAsHandled();
                    return;
                }
            }
            // Key SPACE: Return to owned board
            else if (key.Keycode == Key.Space)
            {
                if (PlayerManager.Instance != null)
                {
                    PlayerManager.Instance.ReturnHome(immediate: true);
                    GetViewport().SetInputAsHandled();
                    return;
                }
            }
            // Key F: Buy XP / Level Up
            else if (key.Keycode == Key.F)
            {
                if (MoeChess.UI.ShopUI.Instance != null)
                {
                    MoeChess.UI.ShopUI.Instance.TryBuyXp();
                    GetViewport().SetInputAsHandled();
                    return;
                }
            }
        }
    }

    public bool CanControlUnit(UnitBase unit)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats.IsDead || !unit.IsInteractable) return false;

        int localId = LocalPlayerId;
        if (PlayerManager.Instance?.IsSpectatingOnly(localId) == true) return false;
        // Players can only control their own units
        if (unit.OwningPlayerNumber != localId) return false;

        // Players can only control units on the board they are currently viewing
        int viewedBoardId = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId)
            : localId;
        if (unit.BoardId != viewedBoardId) return false;

        // On home board, enemy units (opponents/creeps) cannot be controlled
        if (unit.BoardId == localId && unit.IsEnemyUnit) return false;

        // Field units are locked during combat and prep countdown
        bool isOnField = unit.CurrentState == UnitState.OnField || (unit == DraggedUnit && _preDragState == UnitState.OnField);
        if (unit.CombatAI != null && unit.CombatAI.IsCombatActive) return false;
        if (CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsCombatLocked && isOnField) return false;
        if (PlayerManager.Instance != null && (PlayerManager.Instance.IsInCombatRound || PlayerManager.Instance.IsCombatActive || PlayerManager.Instance.IsPostCombatPhase) && isOnField) return false;

        // When visiting another player's board, only bench units can be controlled
        bool isBenched = unit.CurrentState == UnitState.Benched || (unit == DraggedUnit && _preDragState == UnitState.Benched);
        if (unit.BoardId != localId && !isBenched) return false;

        return true;
    }

	private bool CanInteractWithUnit(UnitBase unit) =>
		unit != null && GodotObject.IsInstanceValid(unit) && unit.IsInteractable && ItemAnvilDefinition.CanInteract(unit, LocalPlayerId);

	public UnitBase FindUnitAtScreen(Vector2 screenPosition, bool requireControllable)
	{
		var camera = GetViewport().GetCamera3D();
		if (camera == null) return null;
		var origin = camera.ProjectRayOrigin(screenPosition);
		var normal = camera.ProjectRayNormal(screenPosition);
		var unit = UnitPointerPicker.RaycastUnit(GetWorld3D(), origin, normal, 100f, 4);
		if (unit != null && unit != DraggedUnit && CanInteractWithUnit(unit) && unit.Stats?.IsDead == false
			&& unit.IsVisibleInTree() && (!requireControllable || CanControlUnit(unit)))
			return unit;
		return FindUnitUnderRay(origin, normal, requireControllable);
	}

	public bool IsUnitUnderPointer(Vector2 screenPosition) => FindUnitAtScreen(screenPosition, false) != null;

	public UnitBase FindUnitUnderRay(Vector3 rayOrigin, Vector3 rayNormal, bool requireControllable) =>
		UnitPointerPicker.FindUnitUnderRay(rayOrigin, rayNormal, InteractionRadius, DraggedUnit,
			unit => CanInteractWithUnit(unit) && (!requireControllable || CanControlUnit(unit)));

	public bool TryPickUpUnit(Vector2 screenPos)
	{
		var camera = GetViewport().GetCamera3D();
		if (camera == null) return false;

		var rayOrigin = camera.ProjectRayOrigin(screenPos);
		var rayNormal = camera.ProjectRayNormal(screenPos);
		var unitToDrag = UnitPointerPicker.RaycastUnit(GetWorld3D(), rayOrigin, rayNormal, 500f, 63);
		if (unitToDrag != null && CanControlUnit(unitToDrag))
		{
			StartDragging(unitToDrag, screenPos);
			UpdateDrag(screenPos);
			return true;
		}

		// 2. 3D ray-cylinder test against unit mesh bounds
		var meshUnit = FindUnitUnderRay(rayOrigin, rayNormal, true);
		if (meshUnit != null && CanControlUnit(meshUnit))
		{
			StartDragging(meshUnit, screenPos);
			UpdateDrag(screenPos);
			return true;
		}

		return false;
	}

    public bool TryInspectUnit(Vector2 screenPos)
    {
        var camera = GetViewport().GetCamera3D();
        if (camera == null) return false;

        var rayOrigin = camera.ProjectRayOrigin(screenPos);
        var rayNormal = camera.ProjectRayNormal(screenPos);
        var targetUnit = UnitPointerPicker.RaycastUnit(GetWorld3D(), rayOrigin, rayNormal, 100f, 4);
        if (CanInteractWithUnit(targetUnit))
        {
            targetUnit.Inspect();
            ShowInspectUI(targetUnit);
            return true;
        }

        var rayUnit = FindUnitUnderRay(rayOrigin, rayNormal, false);
        if (CanInteractWithUnit(rayUnit))
        {
            rayUnit.Inspect();
            ShowInspectUI(rayUnit);
            return true;
        }

        return false;
    }

    public void ShowInspectUI(UnitBase unit)
    {
        if (_inspectCard == null || !GodotObject.IsInstanceValid(_inspectCard))
        {
            _inspectCard = GetTree().Root.FindChild("UnitInspectUI", true, false) as UnitInspectCard;
            if (_inspectCard == null)
            {
                var cardScene = GD.Load<PackedScene>("res://scenes/ui/unit_inspect_card.tscn");
                if (cardScene != null)
                {
                    _inspectCard = cardScene.Instantiate<UnitInspectCard>();
                    GetTree().Root.AddChild(_inspectCard);
                }
            }
        }

        _inspectCard?.DisplayUnit(unit);
    }

    public void StartDragging(UnitBase unit)
    {
        StartDragging(unit, Vector2.Zero, false);
    }

    public void StartDragging(UnitBase unit, Vector2 screenPos)
    {
        StartDragging(unit, screenPos, true);
    }

    private void StartDragging(UnitBase unit, Vector2 screenPos, bool hasScreenPos)
    {
        if (unit == null || !CanControlUnit(unit)) return;

        if (_hoveredUnit != null && _hoveredUnit != unit && GodotObject.IsInstanceValid(_hoveredUnit))
        {
            _hoveredUnit.SetOutlineVisible(false);
        }
        _hoveredUnit = null;

        DraggedUnit = unit;

        _dragGrabOffset = Vector3.Zero;
        if (hasScreenPos)
        {
            var camera = GetViewport().GetCamera3D();
            if (camera != null)
            {
                var rayOrigin = camera.ProjectRayOrigin(screenPos);
                var rayNormal = camera.ProjectRayNormal(screenPos);
                float liftHeight = unit.DragHeightOffset;
                var dragPlane = new Plane(Vector3.Up, liftHeight);
                var hit = dragPlane.IntersectsRay(rayOrigin, rayNormal);
                if (hit.HasValue)
                {
                    _dragGrabOffset = new Vector3(unit.GlobalPosition.X - hit.Value.X, 0f, unit.GlobalPosition.Z - hit.Value.Z);
                }
            }
        }

        // Snapshot BEFORE OnPickedUp changes CurrentState to Dragging
        _preDragState = unit.CurrentState;
        _preDragHex   = unit.HexCoord;
        _preDragSlot  = unit.BenchSlotIndex;

        DraggedUnit.OnPickedUp();

        // Free old slot using pre-drag snapshot (CurrentState is now Dragging)
        if (_preDragState == UnitState.Benched && _preDragSlot >= 0 && EffectivePlayerBench != null)
        {
            EffectivePlayerBench.Call("unbench_unit", _preDragSlot);
        }
        else if (_preDragState == UnitState.OnField && _preDragHex.X >= 0 && EffectivePlayerHexField != null)
        {
            EffectivePlayerHexField.Call("unplace_unit", _preDragHex.X, _preDragHex.Y);
        }

        // Disable camera LMB drag pan while holding a unit
        var cameraNode = GetViewport().GetCamera3D();
        if (cameraNode != null && cameraNode.HasMethod("set_lmb_pan_enabled"))
        {
            cameraNode.Call("set_lmb_pan_enabled", false);
        }

        // Tell Bench to light up all 10 square borders
        if (EffectivePlayerBench != null && EffectivePlayerBench.HasMethod("set_unit_drag_active"))
        {
            EffectivePlayerBench.Call("set_unit_drag_active", true);
        }

        // Tell Player HexField to light up all 4x9 hex borders only if not in combat
        bool isCombatOngoing = GameActions.IsCombatOngoing();
        if (!isCombatOngoing && EffectivePlayerHexField != null && EffectivePlayerHexField.HasMethod("set_unit_drag_active"))
        {
            EffectivePlayerHexField.Call("set_unit_drag_active", true);
        }


        // Prepare drag overlay lighting and camera sync
        var mainCam = GetViewport()?.GetCamera3D();
        if (mainCam != null)
        {
            mainCam.CullMask &= ~(ScreenSilhouetteOutline.SilhouetteLayerBit | (1u << 19));
            EnsureDragOverlayLighting(mainCam);
            SyncDragCamera(mainCam);
            _lastDragCamTransform = mainCam.GlobalTransform;
        }
        SyncDragViewportQuality();
        _dragUpdateForced = true;
        _lastSellOverlayVisible = false;
        SetProcess(true);
        SetProcessInput(true);
        SetDragOverlayActive(true);
    }

    private void UpdateDrag(Vector2 screenPos)
    {
        var camera = GetViewport().GetCamera3D();
        if (camera == null) return;

        bool needOverlay = ShouldUseDragOverlay(screenPos);
        if (needOverlay != _isDragOverlayActive)
        {
            if (needOverlay) SyncDragCamera(camera);
            SetDragOverlayActive(needOverlay);
        }

        var rayOrigin = camera.ProjectRayOrigin(screenPos);
        var rayNormal = camera.ProjectRayNormal(screenPos);

        // Intersect with plane at unit drag lift height, preserving grab offset
        float liftHeight = DraggedUnit.DragHeightOffset;
        var dragPlane = new Plane(Vector3.Up, liftHeight);
        var hit = dragPlane.IntersectsRay(rayOrigin, rayNormal);
        if (hit.HasValue)
        {
            var hitPos = hit.Value + _dragGrabOffset;
            DraggedUnit.OnDragging(hitPos);
            bool isCombatOngoing = GameActions.IsCombatOngoing();

            var groundPos = new Vector3(hitPos.X, 0f, hitPos.Z);

            // Notify Shop UI when hover state changes while dragging
            if (MoeChess.UI.ShopUI.Instance != null && MoeChess.UI.ShopUI.Instance.IsOpen)
            {
                bool overShop = MoeChess.UI.ShopUI.Instance.IsPointInsideShop(screenPos);
                if (overShop != _lastSellOverlayVisible)
                {
                    _lastSellOverlayVisible = overShop;
                    if (overShop) MoeChess.UI.ShopUI.Instance.ShowSellOverlay(DraggedUnit);
                    else MoeChess.UI.ShopUI.Instance.HideSellOverlay();
                }
            }

            // Check if hovering over bench
            if (EffectivePlayerBench != null)
            {
                int slotIdx = (int)EffectivePlayerBench.Call("get_slot_at_world_pos", groundPos);
                EffectivePlayerBench.Call("set_hovered_slot", slotIdx);
            }

            // Check if hovering over player hex field
            if (EffectivePlayerHexField != null)
            {
                if (!isCombatOngoing)
                {
                    Vector2I hex = (Vector2I)EffectivePlayerHexField.Call("get_hex_at_world_pos", groundPos);
                    EffectivePlayerHexField.Call("set_hovered_hex", hex.X, hex.Y);

                    // Track swap occupant without changing DraggedUnit outline
                    UnitBase targetOcc = null;
                    if (hex.X >= 0)
                    {
                        targetOcc = EffectivePlayerHexField.Call("get_unit_at_hex", hex.X, hex.Y).AsGodotObject() as UnitBase;
                    }
                    _previewSwapUnit = (targetOcc != null && targetOcc != DraggedUnit && GodotObject.IsInstanceValid(targetOcc))
                        ? targetOcc
                        : null;
                }
                else
                {
                    EffectivePlayerHexField.Call("set_hovered_hex", -1, -1);
                }
            }
        }
    }

    public void DropUnit(Vector2 screenPos)
    {
        // 0. If released over Shop UI, sell the unit immediately
        if (MoeChess.UI.ShopUI.Instance != null && MoeChess.UI.ShopUI.Instance.IsOpen && MoeChess.UI.ShopUI.Instance.IsPointInsideShop(screenPos))
        {
            MoeChess.UI.ShopUI.Instance.HideSellOverlay();
            var unitToSell = DraggedUnit;
            if (!SellUnit(unitToSell)) CompleteDragToPlacement(unitToSell);
            return;
        }

        var camera = GetViewport().GetCamera3D();
        var groundPlane = new Plane(Vector3.Up, 0f);
        Vector3 dropPos = DraggedUnit.GlobalPosition;

        if (camera != null)
        {
            var rayOrigin = camera.ProjectRayOrigin(screenPos);
            var rayNormal = camera.ProjectRayNormal(screenPos);
            var hit = groundPlane.IntersectsRay(rayOrigin, rayNormal);
            if (hit.HasValue)
            {
                dropPos = hit.Value + _dragGrabOffset;
            }
        }

        bool droppedOnBench = false;
        int targetSlot = -1;
        Vector2I targetHex = new Vector2I(-1, -1);
        Vector3 targetPos = dropPos;

        int localId = LocalPlayerId;
        int viewedBoardId = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId)
            : localId;

        bool isCombatOngoing = GameActions.IsCombatOngoing();
        bool isVisiting = viewedBoardId != localId;

        var activeBench = EffectivePlayerBench;
        var benchNode = activeBench as Node3D;

        // 1. Determine if dropped near the Bench
        if (benchNode != null)
        {
            Vector3 localBenchPos = benchNode.ToLocal(dropPos);
            // Bench is 10 slots along X, slot depth ~2.2 along Z
            if (Mathf.Abs(localBenchPos.Z) <= 2.2f)
            {
                int slot = (int)activeBench.Call("get_slot_at_world_pos", dropPos);
                if (slot < 0)
                {
                    slot = (int)activeBench.Call("get_closest_slot", dropPos);
                }

                if (slot >= 0)
                {
                    droppedOnBench = true;
                    targetSlot = slot;
                    targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);

                    // Check if target bench slot already has a unit — swap if so
                    var benchOccupant = activeBench.Call("get_unit_at_slot", targetSlot).AsGodotObject() as UnitBase;
                    if (_preDragState == UnitState.OnField && ItemAnvilDefinition.IsAnvil(benchOccupant))
                    {
                        CompleteDragToPlacement(DraggedUnit);
                        return;
                    }
                    if (benchOccupant != null && benchOccupant != DraggedUnit)
                    {
                        // Use pre-drag snapshot (CurrentState is Dragging now)
                        if (_preDragState == UnitState.OnField && _preDragHex.X >= 0 && EffectivePlayerHexField != null)
                        {
                            var oldPos = (Vector3)EffectivePlayerHexField.Call("get_hex_global_position", _preDragHex.X, _preDragHex.Y);
                            activeBench.Call("unbench_unit", targetSlot);
                            EffectivePlayerHexField.Call("place_unit", _preDragHex.X, _preDragHex.Y, benchOccupant);
                            benchOccupant.HexCoord = _preDragHex;
                            benchOccupant.BenchSlotIndex = -1;
                            benchOccupant.OnDropped(oldPos, false, -1);
                        }
                        else if (_preDragState == UnitState.Benched && _preDragSlot >= 0)
                        {
                            var oldPos = (Vector3)activeBench.Call("get_slot_global_position", _preDragSlot);
                            activeBench.Call("unbench_unit", targetSlot);
                            activeBench.Call("bench_unit", _preDragSlot, benchOccupant);
                            benchOccupant.BenchSlotIndex = _preDragSlot;
                            benchOccupant.OnDropped(oldPos, true, _preDragSlot);
                        }
                    }

                    bool benched = (bool)activeBench.Call("bench_unit", targetSlot, DraggedUnit);
                    if (!benched)
                    {
                        int freeSlot = (int)activeBench.Call("get_first_empty_slot");
                        if (freeSlot >= 0)
                        {
                            targetSlot = freeSlot;
                            targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                            activeBench.Call("bench_unit", targetSlot, DraggedUnit);
                        }
                    }
                    DraggedUnit.HexCoord = new Vector2I(-1, -1);
                }
            }
        }

        // 2. If not dropped on bench
        if (!droppedOnBench)
        {
            if (isCombatOngoing || isVisiting)
            {
                // Cannot place on hexes during combat or visiting; return to bench.
                int benchSlot = _preDragSlot;
                if (benchSlot < 0 && activeBench != null)
                {
                    benchSlot = (int)activeBench.Call("get_first_empty_slot");
                }
                if (benchSlot >= 0 && activeBench != null)
                {
                    droppedOnBench = true;
                    targetSlot = benchSlot;
                    targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                    activeBench.Call("bench_unit", targetSlot, DraggedUnit);
                    DraggedUnit.HexCoord = new Vector2I(-1, -1);
                }
            }
            else
            {
                // Preparation phase on home board: check enemy territory
                Vector3 bCenter = PlayerManager.GetBoardCenter(viewedBoardId);
                bool isEnemyTerritory = dropPos.Z < (bCenter.Z - 0.2f);
                if (EffectiveEnemyHexField != null)
                {
                    Vector2I enemyHex = (Vector2I)EffectiveEnemyHexField.Call("get_hex_at_world_pos", dropPos);
                    if (enemyHex.X >= 0) isEnemyTerritory = true;
                }

                if (isEnemyTerritory)
                {
                    // Reject drop on enemy hexes! Revert back to original position
                    if (_preDragState == UnitState.Benched && _preDragSlot >= 0 && activeBench != null)
                    {
                        droppedOnBench = true;
                        targetSlot = _preDragSlot;
                        targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                        activeBench.Call("bench_unit", targetSlot, DraggedUnit);
                        DraggedUnit.HexCoord = new Vector2I(-1, -1);
                    }
                    else if (_preDragState == UnitState.OnField && _preDragHex.X >= 0 && EffectivePlayerHexField != null)
                    {
                        targetHex = _preDragHex;
                        targetPos = (Vector3)EffectivePlayerHexField.Call("get_hex_global_position", _preDragHex.X, _preDragHex.Y);
                        EffectivePlayerHexField.Call("place_unit", _preDragHex.X, _preDragHex.Y, DraggedUnit);
                        DraggedUnit.HexCoord = targetHex;
                    }
                    else if (activeBench != null)
                    {
                        int openSlot = (int)activeBench.Call("get_first_empty_slot");
                        if (openSlot >= 0)
                        {
                            droppedOnBench = true;
                            targetSlot = openSlot;
                            targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                            activeBench.Call("bench_unit", targetSlot, DraggedUnit);
                            DraggedUnit.HexCoord = new Vector2I(-1, -1);
                        }
                    }
                }
                else if (EffectivePlayerHexField != null)
                {
                    if (ItemAnvilDefinition.IsAnvil(DraggedUnit))
                    {
                        CompleteDragToPlacement(DraggedUnit);
                        return;
                    }
                    Vector2I hex = (Vector2I)EffectivePlayerHexField.Call("get_hex_at_world_pos", dropPos);
                    if (hex.X < 0)
                    {
                        hex = (Vector2I)EffectivePlayerHexField.Call("get_closest_hex", dropPos);
                    }

                    if (hex.X >= 0)
                    {
                        targetHex = hex;
                        targetPos = (Vector3)EffectivePlayerHexField.Call("get_hex_global_position", hex.X, hex.Y);

                        // Check if target hex is already occupied — swap if so
                        var occupant = EffectivePlayerHexField.Call("get_unit_at_hex", hex.X, hex.Y).AsGodotObject() as UnitBase;
                        if (occupant != null && occupant != DraggedUnit)
                        {
                            // Use pre-drag snapshot (CurrentState is Dragging now, not original state)
                            if (_preDragState == UnitState.OnField && _preDragHex.X >= 0)
                            {
                                var oldPos = (Vector3)EffectivePlayerHexField.Call("get_hex_global_position", _preDragHex.X, _preDragHex.Y);
                                EffectivePlayerHexField.Call("unplace_unit", hex.X, hex.Y);
                                EffectivePlayerHexField.Call("place_unit", _preDragHex.X, _preDragHex.Y, occupant);
                                occupant.HexCoord = _preDragHex;
                                occupant.OnDropped(oldPos, false, -1);
                            }
                            else if (_preDragState == UnitState.Benched && _preDragSlot >= 0 && activeBench != null)
                            {
                                var oldPos = (Vector3)activeBench.Call("get_slot_global_position", _preDragSlot);
                                EffectivePlayerHexField.Call("unplace_unit", hex.X, hex.Y);
                                activeBench.Call("bench_unit", _preDragSlot, occupant);
                                occupant.BenchSlotIndex = _preDragSlot;
                                occupant.HexCoord = new Vector2I(-1, -1);
                                occupant.OnDropped(oldPos, true, _preDragSlot);
                            }
                        }
                        else if (occupant == null && _preDragState == UnitState.Benched)
                        {
                            var pLocal = PlayerManager.Instance?.GetPlayer(localId);
                            if (pLocal != null && GetFieldedUnitCount(localId) >= pLocal.MaxFieldUnits)
                            {
                                GameChatLog.TeamCap(pLocal.MaxFieldUnits, pLocal.MaxFieldUnits);
                                droppedOnBench = true;
                                targetSlot = _preDragSlot >= 0 ? _preDragSlot : (int)activeBench.Call("get_first_empty_slot");
                                targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                                activeBench.Call("bench_unit", targetSlot, DraggedUnit);
                                DraggedUnit.HexCoord = new Vector2I(-1, -1);
                            }
                        }

                        if (!droppedOnBench)
                        {
                            bool placed = (bool)EffectivePlayerHexField.Call("place_unit", hex.X, hex.Y, DraggedUnit);
                            if (!placed)
                            {
                                Vector2I freeHex = FindClosestFreePlayerHex(dropPos);
                                if (freeHex.X >= 0)
                                {
                                    targetHex = freeHex;
                                    targetPos = (Vector3)EffectivePlayerHexField.Call("get_hex_global_position", freeHex.X, freeHex.Y);
                                    EffectivePlayerHexField.Call("place_unit", freeHex.X, freeHex.Y, DraggedUnit);
                                    DraggedUnit.HexCoord = targetHex;
                                }
                                else if (activeBench != null)
                                {
                                    int freeSlot = (int)activeBench.Call("get_first_empty_slot");
                                    if (freeSlot >= 0)
                                    {
                                        droppedOnBench = true;
                                        targetSlot = freeSlot;
                                        targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                                        activeBench.Call("bench_unit", targetSlot, DraggedUnit);
                                        DraggedUnit.HexCoord = new Vector2I(-1, -1);
                                    }
                                }
                            }
                            else
                            {
                                DraggedUnit.HexCoord = targetHex;
                            }
                        }
                    }
                }
            }
        }

        if (_previewSwapUnit != null && GodotObject.IsInstanceValid(_previewSwapUnit))
        {
            _previewSwapUnit.SetOutlineVisible(false);
            _previewSwapUnit = null;
        }

        // Complete drop, update facing, and play snap bounce
        var droppedUnit = DraggedUnit;
        ResetDragSessionTracking();
        if (droppedUnit != null && GodotObject.IsInstanceValid(droppedUnit))
        {
            droppedUnit.SetVisualLayers(1u);
        }
        droppedUnit.OnDropped(targetPos, droppedOnBench, targetSlot);
        DraggedUnit = null;
        UpdateHover(screenPos);

        // Re-enable camera LMB drag panning
        if (camera != null && camera.HasMethod("set_lmb_pan_enabled"))
        {
            camera.Call("set_lmb_pan_enabled", true);
        }

        // Reset bench and hex field highlights (return to unlit 30% resting opacity)
        if (activeBench != null && activeBench.HasMethod("set_unit_drag_active"))
        {
            activeBench.Call("set_unit_drag_active", false);
        }
        if (EffectivePlayerHexField != null && EffectivePlayerHexField.HasMethod("set_unit_drag_active"))
        {
            EffectivePlayerHexField.Call("set_unit_drag_active", false);
        }


        // Check unit leveling up system (3 copies of same unit & star combine)
        UnitLevelManager.CheckAndCombine(GetTree().CurrentScene ?? (Node)GetTree().Root, localId);
        GameActions.NotifyBoardStateChanged(localId);
    }

    public void CompleteDragToPlacement(UnitBase unit)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return;

        var activeBench = EffectivePlayerBench;
        Vector3 targetPos = unit.GlobalPosition;
        bool droppedOnBench = false;
        int targetSlot = -1;

        if (_preDragState == UnitState.Benched && _preDragSlot >= 0 && activeBench != null)
        {
            droppedOnBench = true;
            targetSlot = _preDragSlot;
            targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
            activeBench.Call("bench_unit", targetSlot, unit);
            unit.HexCoord = new Vector2I(-1, -1);
        }
        else if (_preDragState == UnitState.OnField && _preDragHex.X >= 0 && EffectivePlayerHexField != null)
        {
            targetPos = (Vector3)EffectivePlayerHexField.Call("get_hex_global_position", _preDragHex.X, _preDragHex.Y);
            EffectivePlayerHexField.Call("place_unit", _preDragHex.X, _preDragHex.Y, unit);
            unit.HexCoord = _preDragHex;
        }
        else if (activeBench != null)
        {
            int openSlot = (int)activeBench.Call("get_first_empty_slot");
            if (openSlot >= 0)
            {
                droppedOnBench = true;
                targetSlot = openSlot;
                targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                activeBench.Call("bench_unit", targetSlot, unit);
                unit.HexCoord = new Vector2I(-1, -1);
            }
        }

        if (_previewSwapUnit != null && GodotObject.IsInstanceValid(_previewSwapUnit))
        {
            _previewSwapUnit.SetOutlineVisible(false);
            _previewSwapUnit = null;
        }

        ResetDragSessionTracking();

        unit.SetVisualLayers(1u);
        unit.SetHeldLayerPriority(false);
        unit.SetOutlineVisible(false);
        unit.OnDropped(targetPos, droppedOnBench, targetSlot);

        if (DraggedUnit == unit)
        {
            DraggedUnit = null;
        }

        var camera = GetViewport()?.GetCamera3D();
        if (camera != null && camera.HasMethod("set_lmb_pan_enabled"))
        {
            camera.Call("set_lmb_pan_enabled", true);
        }

        if (activeBench != null && activeBench.HasMethod("set_unit_drag_active"))
        {
            activeBench.Call("set_unit_drag_active", false);
        }
        if (EffectivePlayerHexField != null && EffectivePlayerHexField.HasMethod("set_unit_drag_active"))
        {
            EffectivePlayerHexField.Call("set_unit_drag_active", false);
        }

    }

    public void ReleaseDraggedUnit(UnitBase unit)
    {
        if (DraggedUnit == unit || unit == null)
        {
            ResetDragSessionTracking();
            if (unit != null && GodotObject.IsInstanceValid(unit))
            {
                unit.SetVisualLayers(1u);
                unit.SetHeldLayerPriority(false);
                unit.SetOutlineVisible(false);
            }
            DraggedUnit = null;
            var activeBench = EffectivePlayerBench;
            if (activeBench != null && activeBench.HasMethod("set_unit_drag_active"))
                activeBench.Call("set_unit_drag_active", false);
            if (EffectivePlayerHexField != null && EffectivePlayerHexField.HasMethod("set_unit_drag_active"))
                EffectivePlayerHexField.Call("set_unit_drag_active", false);
            var cam = GetViewport()?.GetCamera3D();
            if (cam != null && cam.HasMethod("set_lmb_pan_enabled")) cam.Call("set_lmb_pan_enabled", true);
        }
    }

    // Safely cancels active drag, returning the unit back to its original slot/hex.
    public void CancelDrag()
    {
        MoeChess.UI.ShopUI.Instance?.HideSellOverlay();

        if (DraggedUnit == null || !GodotObject.IsInstanceValid(DraggedUnit))
        {
            DraggedUnit = null;
            return;
        }

        var unit = DraggedUnit;
        var activeBench = EffectivePlayerBench;
        Vector3 targetPos = unit.GlobalPosition;
        bool droppedOnBench = false;
        int targetSlot = -1;

        bool restored = false;
        if (_preDragState == UnitState.Benched && activeBench != null)
        {
            targetSlot = _preDragSlot;
            bool ok = targetSlot >= 0 && (bool)activeBench.Call("bench_unit", targetSlot, unit);
            if (!ok)
            {
                int openSlot = (int)activeBench.Call("get_first_empty_slot");
                if (openSlot >= 0)
                {
                    targetSlot = openSlot;
                    ok = (bool)activeBench.Call("bench_unit", targetSlot, unit);
                }
            }
            if (ok)
            {
                restored = true;
                droppedOnBench = true;
                targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                unit.HexCoord = new Vector2I(-1, -1);
            }
        }
        else if (_preDragState == UnitState.OnField && _preDragHex.X >= 0 && EffectivePlayerHexField != null)
        {
            bool placed = (bool)EffectivePlayerHexField.Call("place_unit", _preDragHex.X, _preDragHex.Y, unit);
            if (placed)
            {
                restored = true;
                targetPos = (Vector3)EffectivePlayerHexField.Call("get_hex_global_position", _preDragHex.X, _preDragHex.Y);
                unit.HexCoord = _preDragHex;
            }
        }
        if (!restored && _preDragState != UnitState.Benched && activeBench != null)
        {
            int openSlot = (int)activeBench.Call("get_first_empty_slot");
            if (openSlot >= 0 && (bool)activeBench.Call("bench_unit", openSlot, unit))
            {
                droppedOnBench = true;
                targetSlot = openSlot;
                targetPos = (Vector3)activeBench.Call("get_slot_global_position", targetSlot);
                unit.HexCoord = new Vector2I(-1, -1);
            }
        }

        if (_previewSwapUnit != null && GodotObject.IsInstanceValid(_previewSwapUnit))
        {
            _previewSwapUnit.SetOutlineVisible(false);
            _previewSwapUnit = null;
        }

        ResetDragSessionTracking();
        if (unit != null && GodotObject.IsInstanceValid(unit))
        {
            unit.SetVisualLayers(1u);
        }

        unit.OnDropped(targetPos, droppedOnBench, targetSlot);
        unit.CancelSnapTween();
        unit.GlobalPosition = targetPos;
        unit.RestingPosition = targetPos;
        DraggedUnit = null;

        var camera = GetViewport()?.GetCamera3D();
        if (camera != null && camera.HasMethod("set_lmb_pan_enabled"))
        {
            camera.Call("set_lmb_pan_enabled", true);
        }

        if (activeBench != null && activeBench.HasMethod("set_unit_drag_active"))
        {
            activeBench.Call("set_unit_drag_active", false);
        }
        if (EffectivePlayerHexField != null && EffectivePlayerHexField.HasMethod("set_unit_drag_active"))
        {
            EffectivePlayerHexField.Call("set_unit_drag_active", false);
        }

        int localId = LocalPlayerId;
        GameActions.NotifyBoardStateChanged(localId);
    }

    private void UpdateHover(Vector2 screenPos)
    {
        if (DraggedUnit != null) return;
        if (ItemInventoryUI.Instance?.SuppressUnitHover == true)
        {
            ClearHoveredUnitForItemInteraction();
            return;
        }
        var camera = GetViewport().GetCamera3D();
        if (camera == null) return;

        var rayOrigin = camera.ProjectRayOrigin(screenPos);
        var rayNormal = camera.ProjectRayNormal(screenPos);
        var spaceState = GetWorld3D().DirectSpaceState;

        var query = PhysicsRayQueryParameters3D.Create(rayOrigin, rayOrigin + rayNormal * 100f);
        query.CollideWithBodies = true;
        query.CollideWithAreas = true;
        query.CollisionMask = 4; // unit layer only

        var result = spaceState.IntersectRay(query);
        UnitBase hitUnit = null;
        if (result.Count > 0)
        {
            var collider = result["collider"].AsGodotObject();
            hitUnit = UnitPointerPicker.ResolveUnitFromCollider(collider);
        }

        if (hitUnit != null && !CanControlUnit(hitUnit))
        {
            hitUnit = null;
        }

        if (hitUnit == null)
        {
            hitUnit = FindUnitUnderRay(rayOrigin, rayNormal, true);
        }

        if (hitUnit != _hoveredUnit)
        {
            if (_hoveredUnit != null && GodotObject.IsInstanceValid(_hoveredUnit))
            {
                _hoveredUnit.SetOutlineVisible(false);
            }
            _hoveredUnit = hitUnit;
            if (_hoveredUnit != null && GodotObject.IsInstanceValid(_hoveredUnit))
            {
                _hoveredUnit.SetOutlineVisible(true);
            }
        }
    }

    private Vector2I FindClosestFreePlayerHex(Vector3 worldPos)
    {
        var hexField = EffectivePlayerHexField;
        if (hexField == null) return new Vector2I(-1, -1);
        var allUnits = UnitBase.AllUnits;

        Vector2I bestHex = new Vector2I(-1, -1);
        float bestDistSq = float.MaxValue;

        for (int r = 0; r < 4; r++)
        {
            for (int c = 0; c < 9; c++)
            {
                var occ = hexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
                if (occ != null && GodotObject.IsInstanceValid(occ) && occ != DraggedUnit && !occ.Stats.IsDead && !occ.IsQueuedForDeletion())
                    continue;

                Vector3 hexWorldPos = (Vector3)hexField.Call("get_hex_global_position", r, c);
                bool physicallyOccupied = false;
                foreach (var u in allUnits)
                {
                    if (u == null || !GodotObject.IsInstanceValid(u) || u == DraggedUnit || u.Stats.IsDead || u.IsQueuedForDeletion()) continue;
                    if (u.CurrentState == UnitState.Dragging) continue;

                    float dSq = (new Vector2(u.GlobalPosition.X - hexWorldPos.X, u.GlobalPosition.Z - hexWorldPos.Z)).LengthSquared();
                    if (dSq < 1.35f * 1.35f)
                    {
                        physicallyOccupied = true;
                        break;
                    }
                }
                if (physicallyOccupied) continue;

                float distSq = (new Vector2(hexWorldPos.X - worldPos.X, hexWorldPos.Z - worldPos.Z)).LengthSquared();
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestHex = new Vector2I(r, c);
                }
            }
        }
        return bestHex;
    }

    private void CollectAllUnits(Node node, System.Collections.Generic.List<UnitBase> list)
    {
        UnitBase.FindUnitsInTree(node, list);
    }

    public void ClearDragState(UnitBase unit = null)
    {
        if (unit != null && DraggedUnit != unit) return;

        ResetDragSessionTracking();
        if (DraggedUnit != null && GodotObject.IsInstanceValid(DraggedUnit))
        {
            DraggedUnit.IsBeingDragged = false;
            if (DraggedUnit.Collider != null) DraggedUnit.Collider.Disabled = false;
            DraggedUnit.SetVisualLayers(1u);
        }
        DraggedUnit = null;

        var activeBench = EffectivePlayerBench;
        if (activeBench != null) activeBench.Call("set_unit_drag_active", false);
        if (EffectivePlayerHexField != null) EffectivePlayerHexField.Call("set_unit_drag_active", false);
        var cam = GetViewport()?.GetCamera3D();
        if (cam != null && cam.HasMethod("set_lmb_pan_enabled")) cam.Call("set_lmb_pan_enabled", true);
    }

    public bool SellUnit(UnitBase unit)
    {
        if (unit == null || !CanControlUnit(unit)) return false;
        if (!GameActions.SellUnit(unit)) return false;
        if (_hoveredUnit == unit) _hoveredUnit = null;
        if (_previewSwapUnit == unit) _previewSwapUnit = null;
        return true;
    }

    public void QuickToggleBenchField(UnitBase unit)
    {
        if (unit == null || ItemAnvilDefinition.IsAnvil(unit) || !CanControlUnit(unit)) return;

        bool isCombatOngoing = GameActions.IsCombatOngoing();

        int localId = LocalPlayerId;
        int viewedBoardId = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId)
            : localId;
        bool isVisiting = viewedBoardId != localId;

        if (unit.CurrentState == UnitState.Benched)
        {
            if (isCombatOngoing || isVisiting)
            {
                GameChatLog.CombatLocked();
                return;
            }

            Vector2I freeHex = FindFirstFreePlayerHex();
            if (freeHex.X >= 0)
            {
                if (!GameActions.DeployUnitToHex(unit, freeHex, enforceCap: true))
                {
                    var pLocal = PlayerManager.Instance?.GetPlayer(localId);
                    GameChatLog.TeamCap(pLocal?.MaxFieldUnits ?? 0, pLocal?.MaxFieldUnits ?? 0);
                }
            }
        }
        else if (unit.CurrentState == UnitState.OnField)
        {
            if (isCombatOngoing)
            {
                GameChatLog.CombatLocked();
                return;
            }

            if (!GameActions.RecallUnitToBench(unit))
            {
                GameChatLog.BenchFull();
            }
        }
    }

    public int GetFieldedUnitCount(int playerId = 0)
    {
        if (playerId <= 0) playerId = LocalPlayerId;
        int count = 0;
        if (EffectivePlayerHexField != null)
        {
            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 9; c++)
                {
                    var u = EffectivePlayerHexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
                    if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && !u.IsQueuedForDeletion() && u.OwningPlayerNumber == playerId)
                    {
                        count++;
                    }
                }
            }
        }
        return count;
    }

    private Vector2I FindFirstFreePlayerHex()
    {
        if (EffectivePlayerHexField == null) return new Vector2I(-1, -1);
        for (int r = 3; r >= 0; r--)
        {
            for (int c = 0; c < 9; c++)
            {
                var occ = EffectivePlayerHexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
                if (occ == null || !GodotObject.IsInstanceValid(occ) || occ.Stats.IsDead)
                {
                    return new Vector2I(r, c);
                }
            }
        }
        return new Vector2I(-1, -1);
    }
}
