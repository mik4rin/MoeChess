using System;
using Godot;

namespace MoeChess.Settings
{
	// Manages Graphics & Display settings, presets, and user://settings.cfg.
	public partial class SettingsManager : Node
	{
		public static SettingsManager Instance { get; private set; }

		private const string ConfigFilePath = "user://settings.cfg";
		private const string SectionName = "Graphics";

		public static readonly Vector2I InternalBaseResolution = new(1920, 1080);
		public const float MinRenderScale = 1.0f;
		public const float MaxRenderScale = 2.0f;
		public const float RenderScaleStep = 0.1f;
		private const float MaxViewportScale = 2.0f;

		private bool _viewportSizeConnected;
		private bool _hasAppliedDisplayState;
		private WindowModeSetting _appliedWindowMode;
		private Vector2I _appliedResolution;

		public GraphicsSettingsData Current { get; set; } = new();

		[Signal]
		public delegate void SettingsChangedEventHandler();

		public override void _EnterTree()
		{
			base._EnterTree();
			Instance = this;
		}

		public override void _Ready()
		{
			base._Ready();
			ConnectViewportResize();
			LoadSettings();
		}

		public override void _ExitTree()
		{
			var vp = GetViewport();
			if (_viewportSizeConnected && vp != null)
			{
				vp.SizeChanged -= OnViewportSizeChanged;
				_viewportSizeConnected = false;
			}
			base._ExitTree();
		}

		private void ConnectViewportResize()
		{
			if (_viewportSizeConnected) return;
			var vp = GetViewport();
			if (vp != null)
			{
				vp.SizeChanged += OnViewportSizeChanged;
				_viewportSizeConnected = true;
			}
		}

		private void OnViewportSizeChanged()
		{
			RefreshViewportRenderScale();
		}

		public static float NormalizeRenderScale(float scale)
		{
			float snapped = Mathf.Round(scale / RenderScaleStep) * RenderScaleStep;
			return Mathf.Clamp(snapped, MinRenderScale, MaxRenderScale);
		}

		private void ApplyInternalRenderScale(Viewport viewport)
		{
			float userScale = NormalizeRenderScale(Current.RenderScale);
			Vector2 outputSize = viewport switch
			{
				Window window => window.Size,
				SubViewport subViewport => subViewport.Size,
				_ => viewport.GetVisibleRect().Size
			};
			float viewportScale = userScale;
			if (outputSize.X > 0 && outputSize.Y > 0)
			{
				viewportScale *= Mathf.Max(InternalBaseResolution.X / outputSize.X, InternalBaseResolution.Y / outputSize.Y);
			}

			if (viewport is Window rootWindow)
			{
				// Use 1080p viewport base when native window exceeds 2x scale.
				bool useBaseViewport = viewportScale > MaxViewportScale;
				var mode = useBaseViewport ? Window.ContentScaleModeEnum.Viewport : Window.ContentScaleModeEnum.CanvasItems;
				if (rootWindow.ContentScaleMode != mode) rootWindow.ContentScaleMode = mode;
				if (useBaseViewport) viewportScale = userScale;
			}

			viewport.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
			viewport.Scaling3DScale = Mathf.Clamp(viewportScale, 0.1f, MaxViewportScale);
		}

		public void RefreshViewportRenderScale()
		{
			var viewport = GetViewport();
			if (viewport == null || Current == null) return;
			ApplyInternalRenderScale(viewport);
		}

		// Returns human-readable rendering backend information.
		public static string GetActiveRendererName()
		{
			try
			{
				string adapter = RenderingServer.GetVideoAdapterName();
				var rd = RenderingServer.GetRenderingDevice();
				string backend = rd != null ? "Forward+ (Vulkan / D3D12)" : "Compatibility (OpenGL)";
				return $"{backend} - {adapter}";
			}
			catch
			{
				return "Godot 4.x Forward+";
			}
		}

		// Checks if an option requires an application restart to take effect.
		public static bool RequiresRestart(string optionKey) => false;

		public void ApplyPreset(GraphicsPreset preset)
		{
			if (preset == GraphicsPreset.Custom)
			{
				Current.Preset = GraphicsPreset.Custom;
				EmitSignal(SignalName.SettingsChanged);
				return;
			}

			var data = GetPresetData(preset);
			data.Preset = preset;
			// Preserve display, scale, and overlay choices across preset swaps
			data.WindowMode = Current.WindowMode;
			data.Resolution = Current.Resolution;
			data.RenderScale = NormalizeRenderScale(Current.RenderScale);
			data.ShowPerformanceOverlay = Current.ShowPerformanceOverlay;
			data.ShowCombatPathLines = Current.ShowCombatPathLines;
			data.SelectedBoardId = Current.SelectedBoardId;

			Current = data;
			ApplySettings(Current, save: true);
		}

		public void ApplyShadowPreset(GraphicsPreset preset)
		{
			var profile = GetPresetData(preset);
			var data = Current.Clone();

			data.ShadowMode = profile.ShadowMode;
			data.DirectionalShadowSize = profile.DirectionalShadowSize;
			data.SoftShadowQuality = profile.SoftShadowQuality;
			data.ShadowMaxDistance = profile.ShadowMaxDistance;

			data.Preset = GraphicsPreset.Custom;
			ApplySettings(data, save: true);
		}

		public int GetShadowMode() => (int)(Current?.ShadowMode ?? ShadowModeSetting.Dynamic);

		public void SetShadowMode(int mode, bool save = true)
		{
			var cur = (Current ?? new GraphicsSettingsData()).Clone();
			cur.ShadowMode = (ShadowModeSetting)Mathf.Clamp(mode, 0, 2);
			cur.Preset = GraphicsPreset.Custom;
			ApplySettings(cur, save: save);
		}

		public static GraphicsSettingsData GetPresetData(GraphicsPreset preset)
		{
			var data = new GraphicsSettingsData();
			switch (preset)
			{
				case GraphicsPreset.Low:
					data.VSync = DisplayServer.VSyncMode.Disabled;
					data.FpsCap = 60;
					data.UnlockFps = false;
					data.RenderScale = 1.0f;
					data.ScalingMode = ScalingModeSetting.Bilinear;
					data.Msaa3D = MsaaSetting.Off;
					data.UseTaa = false;
					data.UseFxaa = false;
					data.CharacterVfxQuality = CharacterVfxQualitySetting.Low;
					data.ShadowMode = ShadowModeSetting.Off;
					data.DirectionalShadowSize = 1024;
					data.SoftShadowQuality = SoftShadowQualitySetting.Hard;
					data.ShadowMaxDistance = 35.0f;
					data.AnisotropicFiltering = 4;
					data.GlowEnabled = false;
					data.SsaoEnabled = false;
					data.SsrEnabled = false;
					data.FogEnabled = false;
					data.FloatingCombatTextEnabled = true;
					data.OutlineEnabled = true;
					break;

				case GraphicsPreset.Medium:
					// Balanced: HD looks, lightweight Fixed blob shadows, high FPS
					data.VSync = DisplayServer.VSyncMode.Disabled;
					data.FpsCap = 0;
					data.UnlockFps = true;
					data.RenderScale = 1.0f;
					data.ScalingMode = ScalingModeSetting.Bilinear;
					data.Msaa3D = MsaaSetting.Msaa2x;
					data.UseTaa = false;
					data.UseFxaa = false;
					data.CharacterVfxQuality = CharacterVfxQualitySetting.Medium;
					data.ShadowMode = ShadowModeSetting.Fixed;
					data.DirectionalShadowSize = 2048;
					data.SoftShadowQuality = SoftShadowQualitySetting.SoftLow;
					data.ShadowMaxDistance = 45.0f;
					data.AnisotropicFiltering = 8;
					data.GlowEnabled = true;
					data.SsaoEnabled = false;
					data.SsrEnabled = false;
					data.FogEnabled = false;
					data.FloatingCombatTextEnabled = true;
					data.OutlineEnabled = true;
					break;

				case GraphicsPreset.High:
					data.VSync = DisplayServer.VSyncMode.Disabled;
					data.FpsCap = 0;
					data.UnlockFps = true;
					data.RenderScale = 1.0f;
					data.ScalingMode = ScalingModeSetting.Bilinear;
					data.Msaa3D = MsaaSetting.Msaa4x;
					data.UseTaa = false;
					data.UseFxaa = false;
					data.CharacterVfxQuality = CharacterVfxQualitySetting.High;
					data.ShadowMode = ShadowModeSetting.Dynamic;
					data.DirectionalShadowSize = 2048;
					data.SoftShadowQuality = SoftShadowQualitySetting.SoftMedium;
					data.ShadowMaxDistance = 45.0f;
					data.AnisotropicFiltering = 16;
					data.GlowEnabled = true;
					data.SsaoEnabled = true;
					data.SsrEnabled = false;
					data.FogEnabled = false;
					data.FloatingCombatTextEnabled = true;
					data.OutlineEnabled = true;
					break;

				case GraphicsPreset.Ultra:
					data.VSync = DisplayServer.VSyncMode.Disabled;
					data.FpsCap = 0;
					data.UnlockFps = true;
					data.RenderScale = 1.0f;
					data.ScalingMode = ScalingModeSetting.Bilinear;
					data.Msaa3D = MsaaSetting.Msaa4x;
					data.UseTaa = false;
					data.UseFxaa = false;
					data.CharacterVfxQuality = CharacterVfxQualitySetting.Ultra;
					data.ShadowMode = ShadowModeSetting.Dynamic;
					data.DirectionalShadowSize = 4096;
					data.SoftShadowQuality = SoftShadowQualitySetting.SoftMedium;
					data.ShadowMaxDistance = 45.0f;
					data.AnisotropicFiltering = 16;
					data.GlowEnabled = true;
					data.SsaoEnabled = true;
					data.SsrEnabled = false;
					data.FogEnabled = false;
					data.FloatingCombatTextEnabled = true;
					data.OutlineEnabled = true;
					break;

				case GraphicsPreset.Custom:
					break;
			}
			return data;
		}

		public void ResetToDefault()
		{
			var defaults = GetPresetData(GraphicsPreset.High);
			defaults.Preset = GraphicsPreset.High;
			defaults.Resolution = InternalBaseResolution;
			defaults.RenderScale = 1.0f;
			defaults.WindowMode = Current.WindowMode;
			defaults.ShowPerformanceOverlay = Current.ShowPerformanceOverlay;
			defaults.ShowCombatPathLines = Current.ShowCombatPathLines;
			defaults.SelectedBoardId = Current.SelectedBoardId;
			ApplySettings(defaults, save: true);
		}

		public void SetSelectedBoard(string boardId, bool save = true)
		{
			var def = MoeChess.Players.BoardRegistry.GetById(boardId);
			if (def == null) return;
			var cur = (Current ?? new GraphicsSettingsData()).Clone();
			cur.SelectedBoardId = def.Id;
			Current = cur;
			ApplySelectedBoardToLocalPlayer();
			if (save) SaveSettings();
			EmitSignal(SignalName.SettingsChanged);
		}

		private void ApplySelectedBoardToLocalPlayer()
		{
			if (Current == null || string.IsNullOrWhiteSpace(Current.SelectedBoardId)) return;
			var pm = PlayerManager.Instance;
			if (pm == null) return;
			var def = MoeChess.Players.BoardRegistry.GetById(Current.SelectedBoardId);
			if (def != null)
			{
				pm.SetPlayerBoard(pm.LocalPlayerId, def.ScenePath);
			}
		}

		public void ApplySettings(GraphicsSettingsData data, bool save = true, bool applyDisplay = false)
		{
			if (data == null) return;
			data.RenderScale = NormalizeRenderScale(data.RenderScale);
			Current = data;

			var viewport = GetViewport();

			// 1. FPS & VSync
			DisplayServer.WindowSetVsyncMode(Current.VSync);
			Engine.MaxFps = Current.UnlockFps ? 0 : Current.FpsCap;

			// 2. Window mode & resolution (apply only on change to avoid flicker)
			bool displayChanged = applyDisplay || !_hasAppliedDisplayState
				|| _appliedWindowMode != Current.WindowMode
				|| (Current.WindowMode == WindowModeSetting.Windowed && _appliedResolution != Current.Resolution);
			if (displayChanged && viewport is Window window && !Engine.IsEmbeddedInEditor())
			{
				try
				{
					switch (Current.WindowMode)
					{
						case WindowModeSetting.Windowed:
							if (window.Mode != Window.ModeEnum.Windowed) window.Mode = Window.ModeEnum.Windowed;
							window.Borderless = false;
							if (Current.Resolution.X > 0 && Current.Resolution.Y > 0)
							{
								window.Size = Current.Resolution;
							}
							break;
						case WindowModeSetting.BorderlessFullscreen:
							if (window.Mode != Window.ModeEnum.Fullscreen) window.Mode = Window.ModeEnum.Fullscreen;
							break;
						case WindowModeSetting.ExclusiveFullscreen:
							if (window.Mode != Window.ModeEnum.ExclusiveFullscreen) window.Mode = Window.ModeEnum.ExclusiveFullscreen;
							break;
					}
					_hasAppliedDisplayState = true;
					_appliedWindowMode = Current.WindowMode;
					_appliedResolution = Current.Resolution;
				}
				catch (Exception ex)
				{
					GD.PrintErr($"[SettingsManager] Display mode change failed: {ex.Message}");
				}
			}

			// 3. Render scale (1080p baseline 100%-200%), AA, and material quality
			if (viewport != null)
			{
				ApplyViewportQualitySettings(viewport);
				CallDeferred(MethodName.RefreshViewportRenderScale);
			}

			// 4. Character & VFX material filtering, alpha AA, and LODs
			MaterialQualityManager.ApplyToSceneTree(GetTree(), Current.CharacterVfxQuality);

			// 5. Shadows & Lights
			ApplySceneLightingAndShadows();

			// 6. World Environment (Glow, SSAO, SSR, Fog)
			ApplySceneEnvironment();

			// 7. Units and Combat Settings
			FloatingCombatText.Enabled = Current.FloatingCombatTextEnabled;
			FloatingCombatText.TextOutlineSize = Current.OutlineEnabled ? CombatUiStyle.DamageOutlineSize : 0f;
			CombatDebugPathDrawer.Enabled = Current.ShowCombatPathLines;

			// 8. Arena Board Preference
			ApplySelectedBoardToLocalPlayer();

			if (save)
			{
				SaveSettings();
			}

			EmitSignal(SignalName.SettingsChanged);
		}

		public void ApplyViewportQualitySettings(Viewport viewport)
		{
			if (viewport == null || Current == null) return;

			ApplyInternalRenderScale(viewport);

			viewport.Msaa3D = Current.Msaa3D switch
			{
				MsaaSetting.Msaa2x => Viewport.Msaa.Msaa2X,
				MsaaSetting.Msaa4x => Viewport.Msaa.Msaa4X,
				MsaaSetting.Msaa8x => Viewport.Msaa.Msaa8X,
				_ => Viewport.Msaa.Disabled
			};
			viewport.Msaa2D = viewport is SubViewport ? Viewport.Msaa.Disabled : Viewport.Msaa.Msaa4X;
			viewport.UseTaa = Current.UseTaa;
			viewport.ScreenSpaceAA = Current.UseFxaa ? Viewport.ScreenSpaceAAEnum.Fxaa : Viewport.ScreenSpaceAAEnum.Disabled;
			viewport.UseDebanding = true;
			viewport.CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.LinearWithMipmaps;

			MaterialQualityManager.ApplyToViewport(viewport, Current.CharacterVfxQuality);
		}


		private void ApplySceneLightingAndShadows()
		{
			var root = GetTree()?.CurrentScene ?? GetParent();
			ArenaLightingController.ApplyLightingAndPostProcessing(root, Current);
			ShadowLightingManager.ApplyToSceneTree(GetTree(), Current.ShadowMode);
		}

		private void ApplySceneEnvironment()
		{
			// Environment (Glow & SSAO) is applied centrally by ArenaLightingController.
		}

		// Persistence (user://settings.cfg via ConfigFile)
		public void LoadSettings()
		{
			using var config = new ConfigFile();
			var err = config.Load(ConfigFilePath);
			if (err != Error.Ok)
			{
				// No settings saved yet; default to High (1920x1080 internal base)
				Current = GetPresetData(GraphicsPreset.High);
				Current.Preset = GraphicsPreset.High;
				ApplySettings(Current, save: false);
				return;
			}

			var d = new GraphicsSettingsData();

			d.Preset = (GraphicsPreset)(int)config.GetValue(SectionName, "preset", (int)GraphicsPreset.High);
			d.VSync = (DisplayServer.VSyncMode)(int)config.GetValue(SectionName, "vsync", (int)DisplayServer.VSyncMode.Disabled);
			d.FpsCap = (int)config.GetValue(SectionName, "fps_cap", 0);
			d.UnlockFps = (bool)config.GetValue(SectionName, "unlock_fps", true);

			d.WindowMode = (WindowModeSetting)(int)config.GetValue(SectionName, "window_mode", (int)WindowModeSetting.Windowed);
			int resW = (int)config.GetValue(SectionName, "res_w", InternalBaseResolution.X);
			int resH = (int)config.GetValue(SectionName, "res_h", InternalBaseResolution.Y);
			d.Resolution = new Vector2I(resW, resH);
			d.RenderScale = NormalizeRenderScale((float)config.GetValue(SectionName, "render_scale", 1.0f));
			d.ScalingMode = (ScalingModeSetting)(int)config.GetValue(SectionName, "scaling_mode", (int)ScalingModeSetting.Bilinear);

			d.Msaa3D = (MsaaSetting)(int)config.GetValue(SectionName, "msaa_3d", (int)MsaaSetting.Msaa4x);
			d.UseTaa = (bool)config.GetValue(SectionName, "use_taa", false);
			d.UseFxaa = (bool)config.GetValue(SectionName, "use_fxaa", d.Preset != GraphicsPreset.Low);

			CharacterVfxQualitySetting defaultCharVfx = d.Preset switch
			{
				GraphicsPreset.Low => CharacterVfxQualitySetting.Low,
				GraphicsPreset.Medium => CharacterVfxQualitySetting.Medium,
				GraphicsPreset.Ultra => CharacterVfxQualitySetting.Ultra,
				_ => CharacterVfxQualitySetting.High
			};
			d.CharacterVfxQuality = (CharacterVfxQualitySetting)(int)config.GetValue(SectionName, "character_vfx_quality", (int)defaultCharVfx);

			if (config.HasSectionKey(SectionName, "shadow_mode"))
			{
				int rawMode = (int)config.GetValue(SectionName, "shadow_mode", (int)ShadowModeSetting.Dynamic);
				d.ShadowMode = (ShadowModeSetting)Mathf.Clamp(rawMode, 0, 2);
			}
			else
			{
				bool legacyShadows = (bool)config.GetValue(SectionName, "shadows_enabled", true);
				d.ShadowMode = legacyShadows ? ShadowModeSetting.Dynamic : ShadowModeSetting.Off;
			}
			d.DirectionalShadowSize = (int)config.GetValue(SectionName, "shadow_size", 2048);
			d.SoftShadowQuality = (SoftShadowQualitySetting)(int)config.GetValue(SectionName, "soft_shadow_quality", (int)SoftShadowQualitySetting.SoftMedium);
			d.ShadowMaxDistance = (float)config.GetValue(SectionName, "shadow_max_distance", 45.0f);

			d.AnisotropicFiltering = (int)config.GetValue(SectionName, "anisotropic_filtering", 16);
			if (d.UseTaa) d.Msaa3D = MsaaSetting.Off;
			if (d.UseTaa || d.Msaa3D != MsaaSetting.Off) d.UseFxaa = false;

			d.GlowEnabled = (bool)config.GetValue(SectionName, "glow_enabled", true);
			d.SsaoEnabled = (bool)config.GetValue(SectionName, "ssao_enabled", true);
			d.SsrEnabled = (bool)config.GetValue(SectionName, "ssr_enabled", false);
			d.FogEnabled = (bool)config.GetValue(SectionName, "fog_enabled", false);
			d.FloatingCombatTextEnabled = (bool)config.GetValue(SectionName, "floating_combat_text_enabled", true);

			d.OutlineEnabled = (bool)config.GetValue(SectionName, "outline_enabled", true);

			d.ShowPerformanceOverlay = (bool)config.GetValue(SectionName, "show_performance_overlay", false);
			d.ShowCombatPathLines = (bool)config.GetValue(SectionName, "show_combat_path_lines", false);
			d.SelectedBoardId = (string)config.GetValue(SectionName, "selected_board_id", "");

			Current = d;
			ApplySettings(Current, save: false);
		}

		public void SaveSettings()
		{
			using var config = new ConfigFile();
			config.Load(ConfigFilePath);

			config.SetValue(SectionName, "preset", (int)Current.Preset);
			config.SetValue(SectionName, "vsync", (int)Current.VSync);
			config.SetValue(SectionName, "fps_cap", Current.FpsCap);
			config.SetValue(SectionName, "unlock_fps", Current.UnlockFps);

			config.SetValue(SectionName, "window_mode", (int)Current.WindowMode);
			config.SetValue(SectionName, "res_w", Current.Resolution.X);
			config.SetValue(SectionName, "res_h", Current.Resolution.Y);
			config.SetValue(SectionName, "render_scale", NormalizeRenderScale(Current.RenderScale));
			config.SetValue(SectionName, "scaling_mode", (int)Current.ScalingMode);

			config.SetValue(SectionName, "msaa_3d", (int)Current.Msaa3D);
			config.SetValue(SectionName, "use_taa", Current.UseTaa);
			config.SetValue(SectionName, "use_fxaa", Current.UseFxaa);
			config.SetValue(SectionName, "character_vfx_quality", (int)Current.CharacterVfxQuality);

			config.SetValue(SectionName, "shadow_mode", (int)Current.ShadowMode);
			config.SetValue(SectionName, "shadows_enabled", Current.ShadowsEnabled);
			config.SetValue(SectionName, "shadow_size", Current.DirectionalShadowSize);
			config.SetValue(SectionName, "soft_shadow_quality", (int)Current.SoftShadowQuality);
			config.SetValue(SectionName, "shadow_max_distance", Current.ShadowMaxDistance);

			config.SetValue(SectionName, "anisotropic_filtering", Current.AnisotropicFiltering);
			if (config.HasSectionKey(SectionName, "texture_filter"))
				config.EraseSectionKey(SectionName, "texture_filter");

			config.SetValue(SectionName, "glow_enabled", Current.GlowEnabled);
			config.SetValue(SectionName, "ssao_enabled", Current.SsaoEnabled);
			config.SetValue(SectionName, "ssr_enabled", Current.SsrEnabled);
			config.SetValue(SectionName, "fog_enabled", Current.FogEnabled);
			config.SetValue(SectionName, "floating_combat_text_enabled", Current.FloatingCombatTextEnabled);

			config.SetValue(SectionName, "outline_enabled", Current.OutlineEnabled);

			config.SetValue(SectionName, "show_performance_overlay", Current.ShowPerformanceOverlay);
			config.SetValue(SectionName, "show_combat_path_lines", Current.ShowCombatPathLines);
			config.SetValue(SectionName, "selected_board_id", Current.SelectedBoardId ?? "");

			config.Save(ConfigFilePath);
		}
	}
}


namespace MoeChess.Settings
{
	public enum GraphicsPreset
	{
		Low = 0,
		Medium = 1,
		High = 2,
		Ultra = 3,
		Custom = 4
	}

	public enum WindowModeSetting
	{
		Windowed = 0,
		BorderlessFullscreen = 1,
		ExclusiveFullscreen = 2
	}

	public enum ScalingModeSetting
	{
		Bilinear = 0,
		FSR = 1,
		FSR2 = 2
	}

	public enum MsaaSetting
	{
		Off = 0,
		Msaa2x = 1,
		Msaa4x = 2,
		Msaa8x = 3
	}

	public enum CharacterVfxQualitySetting
	{
		Low = 0,
		Medium = 1,
		High = 2,
		Ultra = 3
	}

	public enum SoftShadowQualitySetting
	{
		Hard = 0,
		SoftLow = 1,
		SoftMedium = 2,
		SoftUltra = 3
	}

	public enum ShadowModeSetting
	{
		Off = 0,
		Fixed = 1,
		Dynamic = 2
	}

	public class GraphicsSettingsData
	{
		// Preset
		public GraphicsPreset Preset { get; set; } = GraphicsPreset.High;

		// FPS
		public DisplayServer.VSyncMode VSync { get; set; } = DisplayServer.VSyncMode.Disabled;
		public int FpsCap { get; set; } = 0; // 0 = Unlimited
		public bool UnlockFps { get; set; } = true;

		// Display
		public WindowModeSetting WindowMode { get; set; } = WindowModeSetting.Windowed;
		public Vector2I Resolution { get; set; } = new Vector2I(1920, 1080);
		public float RenderScale { get; set; } = 1.0f; // 1.00 - 2.00 (10% steps)
		public ScalingModeSetting ScalingMode { get; set; } = ScalingModeSetting.Bilinear;

		// Anti-Aliasing & Material Quality
		public MsaaSetting Msaa3D { get; set; } = MsaaSetting.Msaa4x;
		public bool UseTaa { get; set; } = false;
		public bool UseFxaa { get; set; } = false;
		public CharacterVfxQualitySetting CharacterVfxQuality { get; set; } = CharacterVfxQualitySetting.High;

		// Shadows
		public ShadowModeSetting ShadowMode { get; set; } = ShadowModeSetting.Dynamic;
		public bool ShadowsEnabled
		{
			get => ShadowMode != ShadowModeSetting.Off;
			set => ShadowMode = value ? ShadowModeSetting.Dynamic : ShadowModeSetting.Off;
		}
		public int DirectionalShadowSize { get; set; } = 2048;
		public SoftShadowQualitySetting SoftShadowQuality { get; set; } = SoftShadowQualitySetting.SoftMedium;
		public float ShadowMaxDistance { get; set; } = 45.0f;

		// Textures
		public int AnisotropicFiltering { get; set; } = 16; // 0, 2, 4, 8, 16

		// Effects & Post-Processing
		public bool GlowEnabled { get; set; } = true;
		public bool SsaoEnabled { get; set; } = true;
		public bool SsrEnabled { get; set; } = false;
		public bool FogEnabled { get; set; } = false;
		public bool FloatingCombatTextEnabled { get; set; } = true;

		// Units
		public bool OutlineEnabled { get; set; } = true;

		// Overlay
		public bool ShowPerformanceOverlay { get; set; } = false;
		public bool ShowCombatPathLines { get; set; } = false;

		// Arena board preference (empty uses PlayerData default)
		public string SelectedBoardId { get; set; } = "";

		public GraphicsSettingsData Clone()
		{
			return (GraphicsSettingsData)this.MemberwiseClone();
		}
	}
}
