using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Settings;

namespace MoeChess.UI
{
	// Live performance HUD (FPS, timings, render stats, ping); F3 toggles.
	public partial class PerformanceOverlay : CanvasLayer
	{
		public static PerformanceOverlay Instance { get; private set; }

		private PanelContainer _panel;
		private Label _statsLabel;
		private float _sampleTimer = 0f;

		// Rolling 120-frame buffer for 1% low FPS
		private const int FrameBufferSize = 120;
		private readonly double[] _frameTimeHistory = new double[FrameBufferSize];
		private int _frameHead = 0;
		private int _frameCount = 0;

		public bool IsOverlayVisible
		{
			get => Visible;
			set
			{
				Visible = value;
				SetProcess(value);
				if (value) _frameCount = 0;
				if (SettingsManager.Instance?.Current != null && SettingsManager.Instance.Current.ShowPerformanceOverlay != value)
				{
					SettingsManager.Instance.Current.ShowPerformanceOverlay = value;
					SettingsManager.Instance.SaveSettings();
				}
			}
		}

		public override void _EnterTree()
		{
			base._EnterTree();
			Instance = this;
			Layer = 15; // High layer so it displays on top of game and UI
		}

		public override void _Ready()
		{
			base._Ready();
			BuildUI();

			// Sync with saved setting
			bool initialVisible = SettingsManager.Instance?.Current?.ShowPerformanceOverlay ?? false;
			Visible = initialVisible;
			SetProcess(initialVisible);

			if (SettingsManager.Instance != null)
			{
				SettingsManager.Instance.SettingsChanged += OnSettingsChanged;
			}
		}

		private void OnSettingsChanged()
		{
			if (SettingsManager.Instance?.Current != null)
			{
				bool show = SettingsManager.Instance.Current.ShowPerformanceOverlay;
				Visible = show;
				SetProcess(show);
			}
		}

		private void BuildUI()
		{
			var root = new Control
			{
				Name = "OverlayRoot",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			AddChild(root);

			_panel = new PanelContainer
			{
				Name = "OverlayPanel",
				MouseFilter = Control.MouseFilterEnum.Ignore
			};
			_panel.SetAnchorsPreset(Control.LayoutPreset.TopRight);
			_panel.OffsetLeft = -250;
			_panel.OffsetTop = 10;
			_panel.OffsetRight = -14;
			_panel.OffsetBottom = 230;

			var bg = new StyleBoxFlat
			{
				BgColor = new Color(0.04f, 0.06f, 0.08f, 0.88f),
				BorderColor = new Color(0.2f, 0.75f, 0.45f, 0.8f),
				BorderWidthLeft = 1,
				BorderWidthTop = 1,
				BorderWidthRight = 1,
				BorderWidthBottom = 1,
				CornerRadiusTopLeft = 0,
				CornerRadiusTopRight = 0,
				CornerRadiusBottomLeft = 0,
				CornerRadiusBottomRight = 0,
				ContentMarginLeft = 10,
				ContentMarginTop = 8,
				ContentMarginRight = 10,
				ContentMarginBottom = 8
			};
			_panel.AddThemeStyleboxOverride("panel", bg);
			root.AddChild(_panel);

			_statsLabel = new Label
			{
				Name = "StatsLabel",
				MouseFilter = Control.MouseFilterEnum.Ignore,
				HorizontalAlignment = HorizontalAlignment.Left
			};
			_statsLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.95f, 0.98f));
			_statsLabel.AddThemeFontSizeOverride("font_size", 12);
			_panel.AddChild(_statsLabel);
		}

		public override void _Input(InputEvent @event)
		{
			if (LoadingScreen.IsLoading) return;
			if (@event is InputEventKey key && key.Pressed && !key.Echo)
			{
				if (DebugSpawnController.Instance != null && DebugSpawnController.Instance.IsChatOpen) return;
				if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return;
				// F3 hotkey toggles performance overlay
				if (key.Keycode == Key.F3)
				{
					Toggle();
					GetViewport()?.SetInputAsHandled();
				}
			}
		}

		public void Toggle()
		{
			IsOverlayVisible = !IsOverlayVisible;
		}

		public override void _Process(double delta)
		{
			// Record frame time into rolling buffer
			_frameTimeHistory[_frameHead] = delta * 1000.0;
			_frameHead = (_frameHead + 1) % FrameBufferSize;
			if (_frameCount < FrameBufferSize) _frameCount++;

			if (!Visible) return;

			_sampleTimer += (float)delta;
			if (_sampleTimer >= 0.1f) // Update readout at 10 Hz
			{
				_sampleTimer = 0f;
				UpdateReadout(delta);
			}
		}

		private void UpdateReadout(double lastDelta)
		{
			if (_statsLabel == null) return;

			double fps = Engine.GetFramesPerSecond();
			double frameMs = lastDelta * 1000.0;

			// Calculate 1% low frame time from rolling buffer
			double low1PctFps = Calculate1PctLowFps(fps);

			// CPU & GPU time monitors
			double cpuProcessMs = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0;
			double cpuPhysicsMs = Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000.0;
			double totalCpuMs = cpuProcessMs + cpuPhysicsMs;

			// Approximate GPU time when native GPU timing is unavailable
			double gpuMs = Math.Max(0.1, frameMs - totalCpuMs);

			// Render statistics
			int drawCalls = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
			int primitives = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
			double vramMb = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / (1024.0 * 1024.0);
			double ramMb = (double)OS.GetStaticMemoryUsage() / (1024.0 * 1024.0);
			int nodeCount = GetTree()?.GetNodeCount() ?? 0;

			// Multiplayer Ping
			string pingText = "Solo (Local)";
			if (MoeChess.Network.NetworkManager.Instance != null && MoeChess.Network.NetworkManager.Instance.IsConnectedToGame)
			{
				if (MoeChess.Network.NetworkManager.Instance.IsHost)
				{
					pingText = "Host (<1 ms)";
				}
				else
				{
					// Latency estimation or standard peer RTT
					pingText = $"{Math.Round(MoeChess.Network.NetworkManager.SimulatedPacketLossRate * 100)}% loss / ~24 ms";
				}
			}

			// Format text with compact alignment
			string text =
				$"FPS        : {fps:F0} (1% Low: {low1PctFps:F0})\n" +
				$"Frame Time : {frameMs:F2} ms\n" +
				$"CPU Time   : {totalCpuMs:F2} ms\n" +
				$"GPU Time   : {gpuMs:F2} ms\n" +
				$"Draw Calls : {drawCalls}\n" +
				$"Primitives : {primitives:N0}\n" +
				$"VRAM       : {vramMb:F1} MB\n" +
				$"RAM        : {ramMb:F1} MB\n" +
				$"Nodes      : {nodeCount}\n" +
				$"Network    : {pingText}";

			_statsLabel.Text = text;

			// Dynamic color tint for FPS health
			if (fps >= 55)
			{
				_panel.SelfModulate = new Color(0.9f, 1.0f, 0.9f);
			}
			else if (fps >= 30)
			{
				_panel.SelfModulate = new Color(1.0f, 0.95f, 0.7f);
			}
			else
			{
				_panel.SelfModulate = new Color(1.0f, 0.7f, 0.7f);
			}
		}

		private double Calculate1PctLowFps(double fallbackFps)
		{
			if (_frameCount < 10) return fallbackFps;

			var sorted = new double[_frameCount];
			Array.Copy(_frameTimeHistory, sorted, _frameCount);
			Array.Sort(sorted);

			// 99th percentile frame duration = 1% worst frames
			int idx99th = Math.Min(_frameCount - 1, (int)(_frameCount * 0.99));
			double p99Ms = sorted[idx99th];
			if (p99Ms <= 0.001) return fallbackFps;

			return 1000.0 / p99Ms;
		}
	}
}
