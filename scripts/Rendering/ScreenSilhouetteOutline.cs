using System.Collections.Generic;
using Godot;
using MoeChess.Settings;

// Screen-space outer silhouette renderer via an isolated Layer 19 mask.
public partial class ScreenSilhouetteOutline : CanvasLayer
{
	public const uint SilhouetteLayerBit = 1u << 18; // Visual Layer 19 (Layer 20 is DragSubViewport)
	private const string ShaderPath = "res://shaders/screen_silhouette_outline.gdshader";
	private const float MaskResolutionScale = 1f;
	private const float ReferenceCameraDistance = 27.5f;

	public static ScreenSilhouetteOutline Instance { get; private set; }

	private SubViewport _maskViewport;
	private Camera3D _maskCamera;
	private Environment _maskEnv;
	private TextureRect _outlineRect;
	private ShaderMaterial _outlineMat;

	private UnitBase _activeUnit;
	private readonly List<MeshInstance3D> _taggedMeshes = new();
	private Color _currentColor = new Color(1.0f, 0.84f, 0.18f, 1.0f);
	private float _currentWidthPx = 1.15f;
	private float _lastAppliedWidthPx = -1f;
	private bool _isDragPriority;
	private bool _aboveHudPriority;
	private const int DragOutlineCanvasLayer = 24; // Below drag overlay (25), above HUD

	public bool HasActiveTarget => _activeUnit != null && GodotObject.IsInstanceValid(_activeUnit);

	public static bool IsTarget(UnitBase unit) =>
		Instance != null && GodotObject.IsInstanceValid(Instance) && ReferenceEquals(Instance._activeUnit, unit);

	public static void Ensure(Node context = null)
	{
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;

		SceneTree tree = context?.GetTree() ?? Engine.GetMainLoop() as SceneTree;
		Node parent = tree?.CurrentScene ?? tree?.Root;
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;

		var existing = parent.GetNodeOrNull<ScreenSilhouetteOutline>("ScreenSilhouetteOutline");
		if (existing != null && GodotObject.IsInstanceValid(existing))
		{
			Instance = existing;
			return;
		}

		var node = new ScreenSilhouetteOutline { Name = "ScreenSilhouetteOutline" };
		Instance = node;
		if (parent.IsInsideTree())
		{
			parent.CallDeferred(Node.MethodName.AddChild, node);
		}
		else
		{
			parent.AddChild(node);
		}
	}

	public static void SetTarget(UnitBase unit, Color color, float widthPx, bool isDragged)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion())
		{
			ClearAll();
			return;
		}

		Ensure(unit);
		if (Instance == null || !GodotObject.IsInstanceValid(Instance)) return;
		Instance.ApplyTarget(unit, color, widthPx, isDragged);
	}

	public static void ClearTarget(UnitBase unit)
	{
		if (Instance == null || !GodotObject.IsInstanceValid(Instance)) return;
		if (unit == null || ReferenceEquals(Instance._activeUnit, unit))
		{
			Instance.ClearInternal();
		}
	}

	public static void SetOverlayPriority(bool aboveHud)
	{
		if (Instance == null || !GodotObject.IsInstanceValid(Instance)) return;
		Instance._aboveHudPriority = aboveHud;
		Instance.Layer = aboveHud ? DragOutlineCanvasLayer : 1;
	}

	public static void ClearAll()
	{
		if (Instance == null || !GodotObject.IsInstanceValid(Instance)) return;
		Instance.ClearInternal();
	}

	public override void _Ready()
	{
		Instance = this;
		Layer = 1; // Above 3D world, below HUD (raised during drag)
		ProcessPriority = 100; // Sync mask camera after Camera3D and drag move
		Visible = false;
		SetProcess(false);

		_maskEnv = new Environment
		{
			BackgroundMode = Environment.BGMode.ClearColor,
			BackgroundColor = new Color(0f, 0f, 0f, 0f),
			AmbientLightSource = Environment.AmbientSource.Color,
			AmbientLightColor = Colors.White,
			AmbientLightEnergy = 1.0f,
			ReflectedLightSource = Environment.ReflectionSource.Disabled,
			TonemapMode = Environment.ToneMapper.Linear,
			SsaoEnabled = false,
			SsilEnabled = false,
			SdfgiEnabled = false,
			GlowEnabled = false,
			FogEnabled = false,
			VolumetricFogEnabled = false,
			AdjustmentEnabled = false
		};

		_maskViewport = new SubViewport
		{
			Name = "SilhouetteMaskViewport",
			Size = new Vector2I(64, 64),
			TransparentBg = true,
			HandleInputLocally = false,
			OwnWorld3D = false,
			Msaa2D = Viewport.Msaa.Disabled,
			Msaa3D = ResolveMaskMsaa3D(GetViewport()),
			ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled,
			UseTaa = false,
			UseDebanding = false,
			Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear,
			Scaling3DScale = 1.0f,
			PositionalShadowAtlasSize = 0,
			PositionalShadowAtlasQuad0 = SubViewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
			PositionalShadowAtlasQuad1 = SubViewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
			PositionalShadowAtlasQuad2 = SubViewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
			PositionalShadowAtlasQuad3 = SubViewport.PositionalShadowAtlasQuadrantSubdiv.Disabled,
			RenderTargetClearMode = SubViewport.ClearMode.Always,
			RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
		};

		_maskCamera = new Camera3D
		{
			Name = "SilhouetteMaskCamera",
			CullMask = SilhouetteLayerBit,
			Environment = _maskEnv
		};
		_maskViewport.AddChild(_maskCamera);
		AddChild(_maskViewport);

		var shader = ResourceLoader.Load<Shader>(ShaderPath);
		_outlineMat = new ShaderMaterial { Shader = shader };
		_outlineMat.SetShaderParameter("outline_color", _currentColor);
		_outlineMat.SetShaderParameter("outline_width_px", _currentWidthPx * MaskResolutionScale);
		_outlineMat.SetShaderParameter("alpha_threshold", 0.08f);

		_outlineRect = new TextureRect
		{
			Name = "SilhouetteOutlineRect",
			Texture = _maskViewport.GetTexture(),
			Material = _outlineMat,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.Scale,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_outlineRect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		AddChild(_outlineRect);

		ExcludeMaskLayerFromMainLight();
		if (SettingsManager.Instance != null) SettingsManager.Instance.SettingsChanged += SyncMaskQuality;

		if (_activeUnit != null && GodotObject.IsInstanceValid(_activeUnit))
		{
			ApplyTarget(_activeUnit, _currentColor, _currentWidthPx, _isDragPriority);
		}
	}

	private void ExcludeMaskLayerFromMainLight()
	{
		var root = GetTree()?.CurrentScene ?? GetParent();
		var dirLight = root?.FindChild("DirectionalLight3D", true, false) as DirectionalLight3D;
		if (dirLight != null && GodotObject.IsInstanceValid(dirLight))
		{
			dirLight.LightCullMask &= ~SilhouetteLayerBit;
		}
		var mainCam = GetViewport()?.GetCamera3D();
		if (mainCam != null && GodotObject.IsInstanceValid(mainCam))
		{
			mainCam.CullMask &= ~SilhouetteLayerBit;
		}
	}

	private void ApplyTarget(UnitBase unit, Color color, float widthPx, bool isDragged)
	{
		// Don't let hovering another unit steal outline during a drag
		if (_activeUnit != null && GodotObject.IsInstanceValid(_activeUnit) && _isDragPriority && !isDragged && !ReferenceEquals(_activeUnit, unit))
		{
			return;
		}

		if (!ReferenceEquals(_activeUnit, unit))
		{
			UntagPreviousMeshes();
			_activeUnit = unit;
		}

		_currentColor = color;
		_currentWidthPx = Mathf.Clamp(widthPx, 0.1f, 6.0f);
		_lastAppliedWidthPx = -1f;
		_isDragPriority = isDragged;
		if (!isDragged)
		{
			_aboveHudPriority = false;
		}

		if (_outlineMat != null)
		{
			_outlineMat.SetShaderParameter("outline_color", _currentColor);
		}

		// Raise above in-game HUD while dragging (below modals)
		Layer = (isDragged && _aboveHudPriority) ? DragOutlineCanvasLayer : 1;

		TagUnitMeshes(unit);

		if (_maskViewport != null && GodotObject.IsInstanceValid(_maskViewport))
		{
			SyncMaskQuality();
			SyncViewportAndCamera();
			_maskViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
		}
		Visible = true;
		SetProcess(true);
	}

	private void TagUnitMeshes(UnitBase unit)
	{
		UntagPreviousMeshes();
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;

		var meshes = unit.CachedMeshInstances;
		for (int i = 0; i < meshes.Count; i++)
		{
			var mesh = meshes[i];
			if (mesh == null || !GodotObject.IsInstanceValid(mesh) || mesh.Mesh == null) continue;
			string name = mesh.Name.ToString().ToLowerInvariant();
			if (name == "strongestunitglowcircle" || name == "basering" || SpecialEffect.IsDebugHitboxNode(mesh)) continue;
			mesh.Layers |= SilhouetteLayerBit;
			_taggedMeshes.Add(mesh);
		}
	}

	private void UntagPreviousMeshes()
	{
		for (int i = 0; i < _taggedMeshes.Count; i++)
		{
			var mesh = _taggedMeshes[i];
			if (mesh != null && GodotObject.IsInstanceValid(mesh))
			{
				mesh.Layers &= ~SilhouetteLayerBit;
			}
		}
		_taggedMeshes.Clear();
	}

	private void ClearInternal()
	{
		UntagPreviousMeshes();
		_activeUnit = null;
		_isDragPriority = false;
		_aboveHudPriority = false;
		Layer = 1;
		if (_maskViewport != null && GodotObject.IsInstanceValid(_maskViewport))
		{
			_maskViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
		}
		Visible = false;
		SetProcess(false);
	}

	private static Viewport.Msaa ResolveMaskMsaa3D(Viewport mainVp)
	{
		var settings = SettingsManager.Instance?.Current;
		if (settings != null)
		{
			return settings.Msaa3D switch
			{
				MsaaSetting.Msaa2x => Viewport.Msaa.Msaa2X,
				MsaaSetting.Msaa4x => Viewport.Msaa.Msaa4X,
				MsaaSetting.Msaa8x => Viewport.Msaa.Msaa8X,
				_ => Viewport.Msaa.Disabled
			};
		}
		return GodotObject.IsInstanceValid(mainVp) ? mainVp.Msaa3D : Viewport.Msaa.Disabled;
	}

	private void SyncMaskQuality()
	{
		if (!GodotObject.IsInstanceValid(_maskViewport)) return;
		Viewport.Msaa target = ResolveMaskMsaa3D(GetViewport());
		if (_maskViewport.Msaa3D != target) _maskViewport.Msaa3D = target;
	}

	private void SyncViewportAndCamera()
	{
		var mainVp = GetViewport();
		if (mainVp == null || _maskViewport == null || _maskCamera == null) return;

		if (_maskViewport.World3D == null)
		{
			_maskViewport.World3D = mainVp.FindWorld3D();
		}

		Vector2 visSize = mainVp.GetVisibleRect().Size;
		Vector2I targetSize = new Vector2I(
			Mathf.Max(64, Mathf.RoundToInt(visSize.X * MaskResolutionScale)),
			Mathf.Max(64, Mathf.RoundToInt(visSize.Y * MaskResolutionScale)));
		if (_maskViewport.Size != targetSize)
		{
			_maskViewport.Size = targetSize;
		}

		var mainCam = mainVp.GetCamera3D();
		if (mainCam != null && GodotObject.IsInstanceValid(mainCam))
		{
			if (GodotObject.IsInstanceValid(_activeUnit) && _outlineMat != null)
			{
				float distance = mainCam.GlobalPosition.DistanceTo(_activeUnit.GlobalPosition);
				float zoomScale = Mathf.Clamp(Mathf.Sqrt(ReferenceCameraDistance / Mathf.Max(3.5f, distance)), 0.8f, 2f);
				float effectiveWidth = Mathf.Clamp(_currentWidthPx * zoomScale * MaskResolutionScale, 0.25f, 6f);
				if (Mathf.Abs(_lastAppliedWidthPx - effectiveWidth) > 0.005f)
				{
					_outlineMat.SetShaderParameter("outline_width_px", effectiveWidth);
					_lastAppliedWidthPx = effectiveWidth;
				}
			}
			if ((mainCam.CullMask & SilhouetteLayerBit) != 0)
			{
				mainCam.CullMask &= ~SilhouetteLayerBit;
			}
			_maskCamera.GlobalTransform = mainCam.GlobalTransform;
			_maskCamera.Fov = mainCam.Fov;
			_maskCamera.Near = mainCam.Near;
			_maskCamera.Far = mainCam.Far;
			_maskCamera.Projection = mainCam.Projection;
			_maskCamera.KeepAspect = mainCam.KeepAspect;
		}
	}

	public override void _Process(double delta)
	{
		if (_activeUnit == null || !GodotObject.IsInstanceValid(_activeUnit) || _activeUnit.IsQueuedForDeletion()
			|| !_activeUnit.IsVisibleInTree() || _activeUnit.CurrentPovTier == PovVisibilityTier.Culled
			|| _activeUnit.VisualModel == null || !_activeUnit.VisualModel.Visible)
		{
			ClearInternal();
			return;
		}

		SyncViewportAndCamera();
	}

	public override void _ExitTree()
	{
		if (SettingsManager.Instance != null) SettingsManager.Instance.SettingsChanged -= SyncMaskQuality;
		ClearInternal();
		if (Instance == this) Instance = null;
		base._ExitTree();
	}
}
