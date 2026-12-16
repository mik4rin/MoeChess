using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Godot;
using MoeChess.Common;

// Boot-time asset preloader and GPU shader/VFX warmer.
public partial class LoadingScreen : CanvasLayer
{
	public static bool IsLoading { get; private set; }
	private const int ScenesPerFrame = 4;
	private const int ResourcesPerFrame = 12;
	private const int EffectsPerBatch = 4;
	private const int WarmupFramesPerBatch = 2;
	private const int WarmupFallbackFrames = 8;

	private enum LoadStage
	{
		InitDatabase,
		CacheCoreScenes,
		CacheLooseResources,
		CacheShaders,
		PrewarmCoreAndPool,
		WarmShaders,
		WarmEffects,
		WarmCode,
		Done
	}

	private Label _statusLabel;
	private ProgressBar _progressBar;
	private Control _backdrop;
	private Control _canvasShaderWarmupHost;
	private Node3D _prewarmContainer;

	private AssetPreloadManifest _manifest;
	private LoadStage _stage = LoadStage.InitDatabase;
	private int _stageIndex;
	private int _warmupHoldFrames;
	private int _batchDrawFrame;
	private bool _batchPartial;
	private bool _defaultProjectileWarmed;
	private int _completedUnits;
	private int _totalUnits;
	private bool _finishing;
	private ManagedCodeWarmup _codeWarmup;

	private readonly List<Node> _activeEffectBatch = new();

	public override void _Ready()
	{
		IsLoading = true;
		ProcessPriority = int.MaxValue;
		Layer = 100;

		var dim = new ColorRect { Name = "Dim", Color = new Color(0.02f, 0.02f, 0.03f, 1.0f) };
		dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);

		var box = new VBoxContainer { Name = "CenterBox" };
		box.SetAnchorsPreset(Control.LayoutPreset.Center);
		box.GrowHorizontal = Control.GrowDirection.Both;
		box.GrowVertical = Control.GrowDirection.Both;

		var title = new Label
		{
			Text = "MOECHESS",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		title.AddThemeFontSizeOverride("font_size", 34);
		box.AddChild(title);

		_statusLabel = new Label
		{
			Text = "Scanning assets...",
			HorizontalAlignment = HorizontalAlignment.Center
		};
		_statusLabel.AddThemeFontSizeOverride("font_size", 20);
		box.AddChild(_statusLabel);

		_progressBar = new ProgressBar
		{
			CustomMinimumSize = new Vector2(360, 18),
			MinValue = 0,
			MaxValue = 100,
			Value = 0,
			ShowPercentage = false
		};
		box.AddChild(_progressBar);

		// Hidden host under backdrop so 2D canvas_item shaders compile PSOs.
		_canvasShaderWarmupHost = new Control
		{
			Name = "CanvasShaderWarmupHost",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		AddChild(_canvasShaderWarmupHost);

		_backdrop = new Control { Name = "Backdrop" };
		_backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_backdrop.MouseFilter = Control.MouseFilterEnum.Stop;
		_backdrop.AddChild(dim);
		_backdrop.AddChild(box);
		AddChild(_backdrop);

		_manifest = DynamicAssetCatalog.BuildManifest();
		VFX.PrepareCustomSceneLookup(_manifest.EffectScenes);
		_totalUnits = Math.Max(1,
			1
			+ _manifest.CoreScenes.Length
			+ _manifest.LooseResources.Length
			+ _manifest.Shaders.Length
			+ 3 // PrewarmCoreAndPool + WarmShaders + WarmCode
			+ _manifest.EffectScenes.Length);

		UpdateProgress("Initializing...");
	}

	public override void _Process(double delta)
	{
		if (_finishing) return;

		switch (_stage)
		{
			case LoadStage.InitDatabase:
				GameDatabase.Initialize();
				_completedUnits++;
				AdvanceStage(LoadStage.CacheCoreScenes);
				UpdateProgress("Caching scenes...");
				break;

			case LoadStage.CacheCoreScenes:
				ProcessCacheBatch(_manifest.CoreScenes, ScenesPerFrame, isScene: true);
				if (_stageIndex >= _manifest.CoreScenes.Length)
				{
					AdvanceStage(LoadStage.CacheLooseResources);
					UpdateProgress("Caching materials & textures...");
				}
				else
				{
					UpdateProgress("Caching scenes...");
				}
				break;

			case LoadStage.CacheLooseResources:
				ProcessCacheBatch(_manifest.LooseResources, ResourcesPerFrame, isScene: false);
				if (_stageIndex >= _manifest.LooseResources.Length)
				{
					AdvanceStage(LoadStage.CacheShaders);
					UpdateProgress("Loading shaders...");
				}
				else
				{
					UpdateProgress("Caching materials & textures...");
				}
				break;

			case LoadStage.CacheShaders:
				ProcessCacheBatch(_manifest.Shaders, ResourcesPerFrame, isScene: false);
				if (_stageIndex >= _manifest.Shaders.Length)
				{
					AdvanceStage(LoadStage.PrewarmCoreAndPool);
					UpdateProgress("Pre-warming units, avatars & pools...");
				}
				else
				{
					UpdateProgress("Loading shaders...");
				}
				break;

			case LoadStage.PrewarmCoreAndPool:
				if (_warmupHoldFrames == 0)
				{
					PrewarmCoreScenesAndPool();
					_warmupHoldFrames = 1;
				}
				else if (_warmupHoldFrames < WarmupFramesPerBatch)
				{
					_warmupHoldFrames++;
				}
				else
				{
					_completedUnits++;
					AdvanceStage(LoadStage.WarmShaders);
					UpdateProgress("Compiling GPU shader pipelines...");
				}
				break;

			case LoadStage.WarmShaders:
				if (_warmupHoldFrames == 0)
				{
					WarmStandaloneShaders();
					_warmupHoldFrames = 1;
				}
				else if (_warmupHoldFrames < WarmupFramesPerBatch)
				{
					_warmupHoldFrames++;
				}
				else
				{
					_completedUnits++;
					AdvanceStage(LoadStage.WarmEffects);
					UpdateProgress("Pre-warming VFX & GPU particles...");
				}
				break;

			case LoadStage.WarmEffects:
				StepWarmEffects();
				break;

			case LoadStage.Done:
				BeginFadeOut();
				break;

			case LoadStage.WarmCode:
				if (_codeWarmup == null)
				{
					CleanupPrewarm();
					_codeWarmup = new ManagedCodeWarmup();
					UpdateProgress("Preparing combat code...");
				}
				if (!_codeWarmup.Step()) break;
				if (_warmupHoldFrames == 0)
				{
					new AbilityInstance().Free();
					new CombatProjectile().Free();
					ItemCatalog.PrewarmIcons();
				}
				if (_warmupHoldFrames++ < WarmupFramesPerBatch) break;
				// Release startup temporaries before combat starts allocating.
				GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
				_completedUnits++;
				AdvanceStage(LoadStage.Done);
				break;
		}
	}

	private void AdvanceStage(LoadStage next)
	{
		_stage = next;
		_stageIndex = 0;
		_warmupHoldFrames = 0;
	}

	private void ProcessCacheBatch(string[] paths, int batchSize, bool isScene)
	{
		int end = Math.Min(paths.Length, _stageIndex + batchSize);
		for (int i = _stageIndex; i < end; i++)
		{
			string path = paths[i];
			if (isScene)
			{
				ResourceCache.GetScene(path);
			}
			else
			{
				ResourceCache.GetResource(path);
			}
		}
		_completedUnits += (end - _stageIndex);
		_stageIndex = end;
	}

	private void EnsurePrewarmContainer()
	{
		if (_prewarmContainer != null && GodotObject.IsInstanceValid(_prewarmContainer)) return;

		var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
		if (sceneRoot == null) return;

		Vector3 prewarmPos = new Vector3(0, 5, 10);
		var cam = GetViewport()?.GetCamera3D();
		if (cam != null && GodotObject.IsInstanceValid(cam))
		{
			prewarmPos = cam.GlobalPosition - cam.GlobalTransform.Basis.Z * 8f;
		}

		_prewarmContainer = new Node3D
		{
			Name = "PrewarmContainer",
			Position = prewarmPos
		};
		sceneRoot.AddChild(_prewarmContainer);
	}

	private void PrewarmCoreScenesAndPool()
	{
		if (!(MoeChess.Network.NetworkManager.Instance?.IsConnectedToGame ?? false))
		{
			_ = PathLearningDatabase.Instance;
		}
		EnsurePrewarmContainer();
		if (_prewarmContainer == null) return;

		var quality = MaterialQualityManager.GetCurrentQuality();

		foreach (var path in _manifest.CoreScenes)
		{
			// Skip UI CanvasLayer singletons during prewarm.
			if (path.StartsWith("res://scenes/ui/", StringComparison.OrdinalIgnoreCase)) continue;

			try
			{
				var scene = ResourceCache.GetScene(path);
				if (scene == null) continue;
				var inst = scene.Instantiate();
				if (inst is Node3D n3d)
				{
					_prewarmContainer.AddChild(n3d);
					if (inst is UnitBase u)
					{
						u.CurrentState = UnitState.Benched;
						if (u.Collider != null) u.Collider.Disabled = true;
					}
					MaterialQualityManager.ApplyToNode(n3d, quality, isCharacter: true);
					VFX.ForceGpuWarmupState(n3d, allowParticleMutation: false);
				}
				else
				{
					inst?.QueueFree();
				}
			}
			catch { }
		}

		VFX.PrewarmPool(_prewarmContainer);
	}

	private void WarmStandaloneShaders()
	{
		EnsurePrewarmContainer();
		if (_prewarmContainer == null) return;

		var quadMesh = new QuadMesh { Size = new Vector2(0.15f, 0.15f) };
		int spatialIdx = 0;

		for (int i = 0; i < _manifest.Shaders.Length; i++)
		{
			if (ResourceCache.GetResource(_manifest.Shaders[i]) is not Shader shader) continue;
			string code = shader.Code ?? "";
			if (code.Contains("shader_type particles", StringComparison.Ordinal)) continue;

			try
			{
				if (code.Contains("shader_type spatial", StringComparison.Ordinal))
				{
					var mat = new ShaderMaterial { Shader = shader };
					var mi = new MeshInstance3D
					{
						Mesh = quadMesh,
						MaterialOverride = mat,
						CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
						ExtraCullMargin = 100f,
						Position = new Vector3((spatialIdx % 10 - 5) * 0.18f, (spatialIdx / 10) * 0.18f, 0f)
					};
					_prewarmContainer.AddChild(mi);
					spatialIdx++;
				}
				else if (code.Contains("shader_type canvas_item", StringComparison.Ordinal) && _canvasShaderWarmupHost != null)
				{
					var rect = new ColorRect
					{
						Size = new Vector2(8, 8),
						Material = new ShaderMaterial { Shader = shader },
						MouseFilter = Control.MouseFilterEnum.Ignore
					};
					_canvasShaderWarmupHost.AddChild(rect);
				}
			}
			catch { }
		}
	}

	private void StepWarmEffects()
	{
		EnsurePrewarmContainer();
		if (_prewarmContainer == null)
		{
			AdvanceStage(LoadStage.WarmCode);
			return;
		}

		if (_activeEffectBatch.Count > 0)
		{
			_warmupHoldFrames++;
			if (Engine.GetFramesDrawn() <= _batchDrawFrame && _warmupHoldFrames < WarmupFallbackFrames) return;
			if (!_batchPartial)
			{
				foreach (Node node in _activeEffectBatch) VFX.SetWarmupTransparency(node, 0.5f);
				_batchPartial = true;
				_batchDrawFrame = Engine.GetFramesDrawn();
				_warmupHoldFrames = 0;
				return;
			}
			FreeActiveEffectBatch();
		}
		if (!_defaultProjectileWarmed)
		{
			_defaultProjectileWarmed = true;
			var visual = new Node3D();
			_prewarmContainer.AddChild(visual);
			CombatProjectile.BuildDefaultVisual(visual, Vector3.One);
			_activeEffectBatch.Add(visual);
			_batchDrawFrame = Engine.GetFramesDrawn();
			_batchPartial = false;
			return;
		}

		if (_stageIndex >= _manifest.EffectScenes.Length)
		{
			AdvanceStage(LoadStage.WarmCode);
			return;
		}

		int end = Math.Min(_manifest.EffectScenes.Length, _stageIndex + EffectsPerBatch);
		for (int i = _stageIndex; i < end; i++)
		{
			Node warmed = VFX.WarmEffectScene(_prewarmContainer, _manifest.EffectScenes[i]);
			if (warmed != null)
			{
				_activeEffectBatch.Add(warmed);
			}
		}

		_completedUnits += (end - _stageIndex);
		_stageIndex = end;
		_warmupHoldFrames = 0;
		_batchDrawFrame = Engine.GetFramesDrawn();
		_batchPartial = false;
		UpdateProgress("Pre-warming VFX & GPU particles...");

		if (_activeEffectBatch.Count == 0 && _stageIndex >= _manifest.EffectScenes.Length)
		{
			AdvanceStage(LoadStage.WarmCode);
		}
	}

	private void FreeActiveEffectBatch()
	{
		for (int i = 0; i < _activeEffectBatch.Count; i++)
		{
			Node n = _activeEffectBatch[i];
			if (n != null && GodotObject.IsInstanceValid(n))
			{
				n.QueueFree();
			}
		}
		_activeEffectBatch.Clear();
		_warmupHoldFrames = 0;
	}

	private void CleanupPrewarm()
	{
		FreeActiveEffectBatch();
		VFX.FinalizePrewarm();
		if (_prewarmContainer != null && GodotObject.IsInstanceValid(_prewarmContainer))
		{
			_prewarmContainer.QueueFree();
			_prewarmContainer = null;
		}
		if (_canvasShaderWarmupHost != null && GodotObject.IsInstanceValid(_canvasShaderWarmupHost))
		{
			_canvasShaderWarmupHost.QueueFree();
			_canvasShaderWarmupHost = null;
		}
	}

	private void UpdateProgress(string stageText)
	{
		float pct = Mathf.Clamp((float)_completedUnits / _totalUnits * 100f, 0f, 100f);
		_progressBar.Value = pct;
		_statusLabel.Text = $"{stageText} ({Mathf.RoundToInt(pct)}%)";
	}

	private void BeginFadeOut()
	{
		IsLoading = false;
		_finishing = true;
		SetProcess(false);

		var tween = CreateTween();
		if (tween != null && tween.IsValid())
		{
			tween.TweenProperty(_backdrop, "modulate:a", 0.0f, 0.35f);
			tween.TweenCallback(Callable.From(QueueFree));
		}
		else
		{
			QueueFree();
		}
	}

	public override void _ExitTree()
	{
		IsLoading = false;
		base._ExitTree();
	}
}


namespace MoeChess.Common
{
	// Thread-safe strong cache for PackedScenes and loose resources.
	public static class ResourceCache
	{
		private static readonly ConcurrentDictionary<string, PackedScene> _packedSceneCache = new(StringComparer.OrdinalIgnoreCase);
		private static readonly ConcurrentDictionary<string, Resource> _resourceCache = new(StringComparer.OrdinalIgnoreCase);

		internal static bool IsResourcePath(string path) =>
			!string.IsNullOrWhiteSpace(path) && !path.TrimEnd().EndsWith("/", StringComparison.Ordinal);

		internal static bool Exists(string path) =>
			IsResourcePath(path) && ResourceLoader.Exists(path);

		public static PackedScene GetScene(string path)
		{
			if (!IsResourcePath(path)) return null;

			if (_packedSceneCache.TryGetValue(path, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
			{
				return cached;
			}

			if (ResourceLoader.Exists(path))
			{
				var loaded = GD.Load<PackedScene>(path);
				if (loaded != null)
				{
					_packedSceneCache[path] = loaded;
				}
				return loaded;
			}

			return null;
		}

		public static Resource GetResource(string path)
		{
			if (!IsResourcePath(path)) return null;

			if (_resourceCache.TryGetValue(path, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
			{
				return cached;
			}

			if (ResourceLoader.Exists(path))
			{
				var loaded = GD.Load<Resource>(path);
				if (loaded != null)
				{
					_resourceCache[path] = loaded;
				}
				return loaded;
			}

			return null;
		}

		public static void Clear()
		{
			_packedSceneCache.Clear();
			_resourceCache.Clear();
		}
	}
}
