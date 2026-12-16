using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Common;
using Environment = Godot.Environment;

namespace MoeChess.DevTools;

public partial class VfxViewerController : Node3D
{
    private enum ViewerTab { Vfx, Units }
    private enum PreviewMode { Auto, Static, Beam, ProjectileLoop }

    private const string SettingsPath = "user://vfx_viewer_settings.cfg";
    private const string SettingsSection = "viewer";
    private const string AllCategories = "All Categories";
    private const string NoReference = "None";
    private const string SilhouetteReference = "Silhouette (1.8m)";

    private sealed record Clip(AnimationPlayer Player, StringName Name, Animation Animation);
    private static readonly string[] BirthNames = { "birth", "spawn", "start", "intro" };
    private static readonly string[] DeathNames = { "death", "die", "decay", "end", "fade" };
    private static readonly (string Name, float Yaw, float Pitch, float Distance)[] CameraPresets =
    {
        ("Arena", 0, -45, 7.5f), ("Front", 0, -10, 4.8f), ("Side", 90, -10, 4.8f),
        ("Back", 180, -10, 4.8f), ("Top", 0, -86, 7.5f), ("Bottom", 0, 82, 6.5f),
        ("Reset", 0, -28, 5.5f)
    };
    private static readonly Color[] Backgrounds =
    {
        new(0.08f, 0.09f, 0.12f), new(0.32f, 0.33f, 0.36f), new(0.79f, 0.81f, 0.85f), Colors.Black
    };

    private readonly List<AnimationPlayer> _animPlayers = new();
    private readonly List<GpuParticles3D> _gpuParticles = new();
    private readonly List<CpuParticles3D> _cpuParticles = new();
    private readonly List<MeshInstance3D> _meshes = new();
    private readonly List<Node> _scriptNodes = new();
    private readonly List<Clip> _clips = new();
    private readonly Dictionary<AnimationPlayer, Clip> _playingClips = new();
    private readonly Dictionary<Node, (bool Idle, bool Physics)> _pausedScripts = new();
    private readonly List<SpecialEffect> _timedEffects = new();
    private readonly List<Timer> _pausedTimers = new();

    private List<ViewerEntry> _vfxCatalog, _unitCatalog, _referenceEntries;
    private readonly List<ViewerEntry> _filteredCatalog = new();
    private ViewerTab _tab;
    private PreviewMode _previewMode, _effectiveMode;
    private ViewerEntry _entry;
    private Node3D _activeNode, _referenceNode;
    private bool _previewingWeaponTrail;
    private bool _isCombatProjectile;
    private bool _hasOneShotReplay;
    private int _entryIndex;
    private readonly int[] _stateIndices = new int[7];
    private readonly (string Category, string Search, string EntryPath)[] _browserStates =
    {
        (AllCategories, "", ""), (AllCategories, "", "")
    };
    private bool _loadingSettings = true;
    private int _referenceIndex, _backgroundIndex;
    private bool _gridVisible = true, _glowEnabled = true, _dirLightVisible = true;
    private Clip _currentClip;
    private bool _paused, _loopAnimations = true, _emitParticles = true, _ending;
    private bool _previousHitboxSetting;
    private float _playbackSpeed = 1, _projectileSpeed = 8, _span = 4;
    private float _projectileDistance, _arrivalTime;
    private float _oneShotReplayTimer, _oneShotReplayInterval;
    private Vector3 _launchSource, _launchTarget;
    private float _vfxScale = 1, _heightY, _vfxYawDeg, _vfxPitchDeg, _autoYaw, _spawnFactor = 1;
    private Tween _lifecycleTween;
    private bool _autoRotate, _turntable;
    private int _unitStarLevel = 1;
    private bool _unitOutlineVisible = true, _unitHealthBarVisible;

    private WorldEnvironment _worldEnv;
    private DirectionalLight3D _dirLight;
    private Node3D _vfxHolder, _refHolder, _silhouetteRef;
    private MeshInstance3D _gridNode, _sourceMarker, _targetMarker;
    private Camera3D _camera;
    private float _camYaw, _camPitch = -28, _camDistance = 5.5f, _zoomTarget = 5.5f;
    private Vector3 _camTarget = new(0, 0.9f, 0);
    private MouseButton _dragButton;
    private bool _panning;

    private Control _hud, _vfxControls, _unitControls, _vfxStates, _unitStates;
    private Button _showHud, _pauseButton, _vfxTab, _unitsTab;
    private LineEdit _searchBox;
    private OptionButton _category, _referenceOption;
    private ItemList _entryList, _animationList;
    private Label _entryCount, _info, _time, _animationHeader;
    private HSlider _timeline, _scaleSlider, _heightSlider, _yawSlider, _pitchSlider;
    private CheckBox _autoRotateToggle;
    private bool _scrubbing, _resumeAfterScrub;

    private Vector3 StudioCenter => new(0, _heightY, 0);
    private Basis PreviewRotation => Basis.FromEuler(new Vector3(
        Mathf.DegToRad(_vfxPitchDeg), Mathf.DegToRad(_vfxYawDeg + _autoYaw), 0));
    private Vector3 PathCenter => StudioCenter + Vector3.Up * 0.9f;
    private Vector3 Source => PathCenter - PreviewRotation * Vector3.Right * (_span * 0.5f);
    private Vector3 Target => PathCenter + PreviewRotation * Vector3.Right * (_span * 0.5f);

    public override void _Ready()
    {
        ProcessPriority = 1;
        PovRenderOptimizer.NotifyViewedBoardChanged(1);
        _previousHitboxSetting = VFX.DebugDrawHitboxes;
        BuildStage();
        _vfxCatalog = DebugViewerCatalog.BuildVfxCatalog();
        _unitCatalog = DebugViewerCatalog.BuildUnitCatalog();
        _referenceEntries = _unitCatalog.Where(entry => entry.Kind == ViewerEntryKind.UnitScene).ToList();
        LoadSettings();
        BuildHud();
        _referenceOption.Select(_referenceIndex);
        SelectReference(_referenceIndex);
        ShowTab(_tab, restoreSavedFilter: true);
        _loadingSettings = false;
    }

    public override void _ExitTree()
    {
        SaveSettings();
        VFX.DebugDrawHitboxes = _previousHitboxSetting;
    }

    private void LoadSettings()
    {
        var config = new ConfigFile();
        if (config.Load(SettingsPath) != Error.Ok) return;

        Variant Read(string key, Variant fallback) => config.GetValue(SettingsSection, key, fallback);

        float Number(string key, float fallback, float min, float max)
        {
            var value = Read(key, fallback);
            float number = value.VariantType is Variant.Type.Int or Variant.Type.Float ? value.AsSingle() : fallback;
            return float.IsFinite(number) ? Mathf.Clamp(number, min, max) : fallback;
        }

        bool Flag(string key, bool fallback)
        {
            var value = Read(key, fallback);
            return value.VariantType == Variant.Type.Bool ? value.AsBool() : fallback;
        }

        string Text(string key, string fallback)
        {
            var value = Read(key, fallback);
            return value.VariantType == Variant.Type.String ? value.AsString() : fallback;
        }

        _tab = (ViewerTab)(int)Number("tab", 0, 0, 1);
        _browserStates[(int)ViewerTab.Vfx] = (Text("vfx_category", AllCategories), Text("vfx_search", ""), Text("vfx_entry_path", ""));
        _browserStates[(int)ViewerTab.Units] = (Text("unit_category", AllCategories), Text("unit_search", ""), Text("unit_entry_path", ""));
        _loopAnimations = Flag("loop_animations", _loopAnimations);
        _playbackSpeed = Number("playback_speed", _playbackSpeed, 0.1f, 3);
        _unitStarLevel = (int)Number("unit_star_level", _unitStarLevel, 1, 3);
        _unitOutlineVisible = Flag("unit_outline", _unitOutlineVisible);
        _unitHealthBarVisible = Flag("unit_health_bar", _unitHealthBarVisible);
        _emitParticles = Flag("emit_particles", _emitParticles);
        VFX.DebugDrawHitboxes = Flag("hitbox_wireframe", _previousHitboxSetting);
        _previewMode = (PreviewMode)(int)Number("preview_mode", 0, 0, 3);
        _span = Number("span", _span, 2, 14);
        _projectileSpeed = Number("projectile_speed", _projectileSpeed, 2, 25);
        string reference = Text("reference_model", NoReference);
        int referenceEntry = _referenceEntries.FindIndex(entry => entry.ResourcePath == reference);
        _referenceIndex = reference == SilhouetteReference ? 1 : referenceEntry >= 0 ? referenceEntry + 2 : 0;
        _vfxScale = Number("scale", _vfxScale, 0.25f, 4);
        _heightY = Number("height_y", _heightY, 0, 3);
        _vfxYawDeg = Number("yaw_deg", _vfxYawDeg, 0, 360);
        _vfxPitchDeg = Number("pitch_deg", _vfxPitchDeg, -90, 90);
        _autoRotate = Flag("auto_rotate", _autoRotate);
        _backgroundIndex = (int)Number("background_index", 0, 0, Backgrounds.Length - 1);
        _gridVisible = Flag("grid_visible", _gridVisible);
        _glowEnabled = Flag("glow_enabled", _glowEnabled);
        _dirLightVisible = Flag("dir_light_visible", _dirLightVisible);
        _turntable = Flag("turntable", _turntable);
        _camYaw = Number("cam_yaw", _camYaw, 0, 360);
        _camPitch = Number("cam_pitch", _camPitch, -88, 88);
        _zoomTarget = _camDistance = Number("cam_distance", _camDistance, 0.8f, 35);
        var target = Read("cam_target", _camTarget);
        if (target.VariantType == Variant.Type.Vector3 && target.AsVector3().IsFinite())
        {
            var limit = Vector3.One * 10000;
            _camTarget = target.AsVector3().Clamp(-limit, limit);
        }

        _worldEnv.Environment.BackgroundColor = Backgrounds[_backgroundIndex];
        _worldEnv.Environment.GlowEnabled = _glowEnabled;
        _gridNode.Visible = _gridVisible;
        _dirLight.Visible = _dirLightVisible;
        UpdateCamera();
    }

    private void RememberBrowserState()
    {
        _browserStates[(int)_tab] = (
            _category.GetItemText(_category.Selected), _searchBox.Text, _entry?.ResourcePath ?? "");
    }

    private void SaveSettings()
    {
        if (_loadingSettings) return;

        var config = new ConfigFile();
        void Write(string key, Variant value) => config.SetValue(SettingsSection, key, value);
        void WriteBrowser(string prefix, ViewerTab tab)
        {
            var (category, search, entryPath) = _browserStates[(int)tab];
            Write(prefix + "_category", category);
            Write(prefix + "_search", search);
            Write(prefix + "_entry_path", entryPath);
        }

        Write("tab", (int)_tab);
        WriteBrowser("vfx", ViewerTab.Vfx);
        WriteBrowser("unit", ViewerTab.Units);
        Write("loop_animations", _loopAnimations);
        Write("playback_speed", _playbackSpeed);
        Write("unit_star_level", _unitStarLevel);
        Write("unit_outline", _unitOutlineVisible);
        Write("unit_health_bar", _unitHealthBarVisible);
        Write("emit_particles", _emitParticles);
        Write("hitbox_wireframe", VFX.DebugDrawHitboxes);
        Write("preview_mode", (int)_previewMode);
        Write("span", _span);
        Write("projectile_speed", _projectileSpeed);
        Write("reference_model", _referenceIndex switch
        {
            0 => NoReference,
            1 => SilhouetteReference,
            _ => _referenceEntries[_referenceIndex - 2].ResourcePath
        });
        Write("scale", _vfxScale);
        Write("height_y", _heightY);
        Write("yaw_deg", _vfxYawDeg);
        Write("pitch_deg", _vfxPitchDeg);
        Write("auto_rotate", _autoRotate);
        Write("background_index", _backgroundIndex);
        Write("grid_visible", _gridVisible);
        Write("glow_enabled", _glowEnabled);
        Write("dir_light_visible", _dirLightVisible);
        Write("turntable", _turntable);
        Write("cam_yaw", _camYaw);
        Write("cam_pitch", _camPitch);
        Write("cam_distance", _zoomTarget);
        Write("cam_target", _camTarget);
        var error = config.Save(SettingsPath);
        if (error != Error.Ok)
            GD.PushWarning($"Could not save viewer settings ({error}).");
    }

    private void BuildStage()
    {
        _worldEnv = new WorldEnvironment
        {
            Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Color, BackgroundColor = Backgrounds[0],
                AmbientLightSource = Environment.AmbientSource.Color, AmbientLightColor = Colors.White,
                AmbientLightEnergy = 0.55f, GlowEnabled = true, GlowIntensity = 0.45f, GlowStrength = 0.85f
            }
        };
        AddChild(_worldEnv);
        _dirLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-45, 35, 0), LightEnergy = 1, ShadowEnabled = true
        };
        AddChild(_dirLight);
        _vfxHolder = new Node3D { Name = "Preview" };
        _vfxHolder.SetMeta("debug_vfx_preview", true);
        _refHolder = new Node3D { Name = "Reference" };
        AddChild(_vfxHolder);
        AddChild(_refHolder);
        _gridNode = BuildGrid();
        AddChild(_gridNode);

        _silhouetteRef = new Node3D { Visible = false };
        _refHolder.AddChild(_silhouetteRef);
        var silhouetteMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.62f, 0.76f, 0.93f, 0.32f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        };
        _silhouetteRef.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.25f, Height = 1.44f },
            Position = Vector3.Up * 0.72f, MaterialOverride = silhouetteMaterial
        });
        var head = MakeSphere(0.18f, silhouetteMaterial);
        head.Position = Vector3.Up * 1.62f;
        _silhouetteRef.AddChild(head);

        _sourceMarker = MakeMarker(Colors.Cyan);
        _targetMarker = MakeMarker(Colors.Tomato);
        AddChild(_sourceMarker);
        AddChild(_targetMarker);
        _camera = new Camera3D { Fov = 48, Far = 200, Current = true };
        AddChild(_camera);
        UpdateCamera();
    }

    private static MeshInstance3D MakeSphere(float radius, Material material) => new()
    {
        Mesh = new SphereMesh { Radius = radius, Height = radius * 2 },
        MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
    };

    private static MeshInstance3D MakeMarker(Color color)
    {
        var marker = MakeSphere(0.065f, new StandardMaterial3D
        {
            AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        });
        marker.Visible = false;
        return marker;
    }

    private static MeshInstance3D BuildGrid()
    {
        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        void Line(Vector3 start, Vector3 end, Color color)
        {
            mesh.SurfaceSetColor(color);
            mesh.SurfaceAddVertex(start);
            mesh.SurfaceSetColor(color);
            mesh.SurfaceAddVertex(end);
        }
        for (int i = -6; i <= 6; i++)
        {
            var color = new Color(0.27f, 0.30f, 0.36f);
            Line(new Vector3(i, -0.005f, -6), new Vector3(i, -0.005f, 6), color);
            Line(new Vector3(-6, -0.005f, i), new Vector3(6, -0.005f, i), color);
        }
        for (int i = 0; i < 6; i++)
        {
            Vector3 start = (Vector3.Right * 1.15f).Rotated(Vector3.Up, i * Mathf.Tau / 6);
            Vector3 end = (Vector3.Right * 1.15f).Rotated(Vector3.Up, (i + 1) * Mathf.Tau / 6);
            Line(start, end, new Color(0.70f, 0.77f, 0.85f));
        }
        Line(Vector3.Zero, Vector3.Right, Colors.Red);
        Line(Vector3.Zero, Vector3.Up, Colors.Green);
        Line(Vector3.Zero, Vector3.Back, Colors.Blue);
        mesh.SurfaceEnd();
        return new MeshInstance3D
        {
            Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true
            }
        };
    }

    public override void _Input(InputEvent input)
    {
        if (input is InputEventKey { Pressed: true, Keycode: Key.Escape } && _searchBox.HasFocus())
        {
            _searchBox.ReleaseFocus();
            GetViewport().SetInputAsHandled();
        }
        if (input is InputEventMouseButton button && !button.Pressed && button.ButtonIndex == _dragButton)
        {
            _dragButton = MouseButton.None;
            SaveSettings();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseButton button && button.Pressed)
        {
            switch (button.ButtonIndex)
            {
                case MouseButton.Left:
                case MouseButton.Right:
                case MouseButton.Middle:
                    GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
                    _dragButton = button.ButtonIndex;
                    _panning = _dragButton == MouseButton.Middle || (_dragButton == MouseButton.Left && button.ShiftPressed);
                    break;
                case MouseButton.WheelUp: _zoomTarget = Mathf.Clamp(_zoomTarget / 1.15f, 0.8f, 35f); break;
                case MouseButton.WheelDown: _zoomTarget = Mathf.Clamp(_zoomTarget * 1.15f, 0.8f, 35f); break;
                default: return;
            }
            if (button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
                SaveSettings();
        }
        else if (input is InputEventMouseMotion motion && _dragButton != MouseButton.None)
        {
            if (_panning)
            {
                Basis axes = _camera.GlobalBasis;
                _camTarget += (-axes.X * motion.Relative.X + axes.Y * motion.Relative.Y) * (_camDistance * 0.0018f);
            }
            else
            {
                _camYaw = Mathf.PosMod(_camYaw - motion.Relative.X * 0.35f, 360);
                _camPitch = Mathf.Clamp(_camPitch - motion.Relative.Y * 0.35f, -88, 88);
            }
            UpdateCamera();
        }
        else if (input is InputEventKey { Pressed: true, Echo: false } key
            && GetViewport().GuiGetFocusOwner() is not LineEdit)
        {
            switch (key.Keycode)
            {
                case Key.Space: SpawnPreview(); break;
                case Key.P: SetPaused(!_paused); break;
                case Key.Bracketleft: SelectFilteredEntry(_entryIndex - 1); break;
                case Key.Bracketright: SelectFilteredEntry(_entryIndex + 1); break;
                case >= Key.Key1 and <= Key.Key6: SetCameraPreset((int)(key.Keycode - Key.Key1)); break;
                case Key.R: SetCameraPreset(6); break;
                case Key.H: SetHudVisible(!_hud.Visible); break;
                default: return;
            }
        }
        else return;
        GetViewport().SetInputAsHandled();
    }

    private void SetCameraPreset(int index)
    {
        (_, _camYaw, _camPitch, _camDistance) = CameraPresets[index];
        _zoomTarget = _camDistance;
        _camTarget = new Vector3(0, 0.9f, 0);
        UpdateCamera();
        SaveSettings();
    }

    private void UpdateCamera()
    {
        var orbit = Basis.FromEuler(new Vector3(Mathf.DegToRad(_camPitch), Mathf.DegToRad(_camYaw), 0));
        _camera.Position = _camTarget + orbit * Vector3.Back * _camDistance;
        _camera.LookAt(ToGlobal(_camTarget), GlobalBasis.Y);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _camDistance = Mathf.Lerp(_camDistance, _zoomTarget, 1 - Mathf.Exp(-14 * dt));
        if (_turntable)
            _camYaw = Mathf.PosMod(_camYaw + 28 * dt, 360);
        UpdateCamera();

        if (!_paused)
        {
            if (_autoRotate && !_ending)
            {
                _autoYaw = Mathf.PosMod(_autoYaw + 45 * dt, 360);
                UpdateTransform();
            }
            foreach (var effect in _timedEffects)
            {
                if (!_ending && IsInstanceValid(effect) && !effect.IsQueuedForDeletion() && !effect.IsFinished)
                    effect._Process(dt * _playbackSpeed);
            }
            AdvanceProjectile(dt);
            AdvanceOneShotReplay(dt);
        }

        SyncWeaponTrailPreview();
        if (!_scrubbing)
            UpdateTimeline();
    }

    private void ShowTab(ViewerTab tab, bool restoreSavedFilter = false)
    {
        if (!restoreSavedFilter)
        {
            if (_tab == tab) return;
            RememberBrowserState();
        }

        _tab = tab;
        bool vfx = tab == ViewerTab.Vfx;
        _vfxTab.SetPressedNoSignal(vfx);
        _unitsTab.SetPressedNoSignal(!vfx);
        var (savedCategory, search, entryPath) = _browserStates[(int)tab];
        _vfxControls.Visible = _vfxStates.Visible = vfx;
        _unitControls.Visible = _unitStates.Visible = !vfx;
        _refHolder.Visible = vfx;
        if (_searchBox.HasFocus()) _searchBox.ReleaseFocus();
        _searchBox.Text = search;
        _category.Clear();
        _category.AddItem(AllCategories);
        int selectedCategory = 0;
        foreach (string category in CurrentCatalog.Select(entry => entry.Category).Distinct()
                     .OrderBy(category => category, StringComparer.OrdinalIgnoreCase))
        {
            _category.AddItem(category);
            if (category == savedCategory) selectedCategory = _category.ItemCount - 1;
        }
        _category.Select(selectedCategory);
        _entry = null;
        ApplyFilter(entryPath);
    }

    private List<ViewerEntry> CurrentCatalog => _tab == ViewerTab.Vfx ? _vfxCatalog : _unitCatalog;

    private void ApplyFilter(string entryPath = null)
    {
        bool allCategories = _category.Selected == 0;
        string category = _category.GetItemText(_category.Selected);
        string search = _searchBox.Text;
        _filteredCatalog.Clear();
        _entryList.Clear();
        foreach (var entry in CurrentCatalog)
        {
            if (!allCategories && entry.Category != category) continue;
            if (!Contains(entry.Name, search) && !Contains(entry.Category, search)
                && !Contains(entry.ResourcePath, search)) continue;

            _filteredCatalog.Add(entry);
            int index = _entryList.AddItem(allCategories ? $"[{entry.Category}] {entry.Name}" : entry.Name);
            _entryList.SetItemTooltip(index, entry.ResourcePath);
        }

        if (_filteredCatalog.Count == 0)
        {
            _entryIndex = -1;
            _entry = null;
            ClearPreview();
            UpdateMarkers();
            _info.Text = "No matching entries";
            _entryCount.Text = "0 / 0";
        }
        else
        {
            int index = entryPath == null ? _filteredCatalog.IndexOf(_entry)
                : _filteredCatalog.FindIndex(entry => entry.ResourcePath == entryPath);
            SelectFilteredEntry(Math.Max(0, index), saveSettings: false);
        }
        RememberBrowserState();
        SaveSettings();
    }

    private void SelectFilteredEntry(int index, bool saveSettings = true)
    {
        int count = _filteredCatalog.Count;
        if (count == 0) return;

        _entryIndex = (index % count + count) % count;
        _entryList.Select(_entryIndex);
        _entryList.EnsureCurrentIsVisible();
        _entryCount.Text = $"{_entryIndex + 1} / {count}";
        var entry = _filteredCatalog[_entryIndex];
        if (_entry != entry)
        {
            _entry = entry;
            SpawnPreview();
        }
        if (saveSettings)
        {
            RememberBrowserState();
            SaveSettings();
        }
    }

    private PreviewMode ResolvePreviewMode(ViewerEntry entry)
    {
        if (_tab != ViewerTab.Vfx || entry == null) return PreviewMode.Static;
        if (_previewMode != PreviewMode.Auto) return _previewMode;
        string key = $"{entry.Category}/{entry.Name}/{entry.ResourcePath}";
        if (Contains(key, "beam")) return PreviewMode.Beam;
        return Contains(key, "projectile") || Contains(key, "star_trail") || Contains(key, "StarTrailEffect")
            ? PreviewMode.ProjectileLoop : PreviewMode.Static;
    }

    private static bool Contains(string value, string part) =>
        value.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static Node3D InstantiateScene(string path)
    {
        var node = ResourceLoader.Load<PackedScene>(path)?.Instantiate();
        if (node is Node3D spatial) return spatial;
        node?.Free();
        return null;
    }

    private static bool HasProperty(Node node, StringName name) =>
        IsInstanceValid(node) && node.Get(name).VariantType != Variant.Type.Nil;

    private static bool IsCombatProjectile(Node node) =>
        IsInstanceValid(node) && node.HasMethod("launch") && node.HasNode("Body") && HasProperty(node, "travel_speed");

    private static bool IsPortal(Node node) =>
        IsInstanceValid(node) && node.HasMethod("open") && node.HasMethod("is_open") && HasProperty(node, "autostart");

    private static bool IsStylizedProjectile(Node node) =>
        IsInstanceValid(node) && HasProperty(node, "fly_on_ready");

    private static bool IsAudioFireEffect(Node node) =>
        IsInstanceValid(node) && HasProperty(node, "audio_playing") && HasProperty(node, "animate_volume");

    private static bool IsFireRain(Node node) =>
        IsInstanceValid(node) && HasProperty(node, "preview_in_editor") && node.HasMethod("replay") && HasProperty(node, "loop");

    private void PreparePreviewNode(Node root, bool postAdd = false)
    {
        foreach (Node node in Descendants(root))
        {
            if (node is GpuParticles3D or CpuParticles3D || node.GetScript().VariantType == Variant.Type.Nil)
                continue;

            if (HasProperty(node, "auto_free")) node.Set("auto_free", false);
            if (HasProperty(node, "free_when_finished")) node.Set("free_when_finished", false);
            if (HasProperty(node, "free_when_closed")) node.Set("free_when_closed", false);
            if (HasProperty(node, "one_shot")) node.Set("one_shot", false);
            if (node.GetParent() is Node parent && IsCombatProjectile(parent))
            {
                if (HasProperty(node, "autostart")) node.Set("autostart", false);
                continue;
            }

            if (IsPortal(node))
            {
                node.Set("autostart", true);
                if (postAdd && !node.Call("is_open").AsBool()) node.Call("open");
            }
            else if (IsCombatProjectile(node))
            {
                node.Set("autostart", false);
                node.Set("loop", false);
                node.Set("travel_speed", _projectileSpeed);
                node.Set("effect_scale", Mathf.Max(0.001f, _vfxScale * _spawnFactor));
            }
            else if (IsStylizedProjectile(node))
            {
                node.Set("fly_on_ready", false);
                if (HasProperty(node, "autoplay")) node.Set("autoplay", true);
            }
            else
            {
                if (HasProperty(node, "autostart")) node.Set("autostart", true);
                if (HasProperty(node, "auto_raycast")) node.Set("auto_raycast", false);
                if (!IsAudioFireEffect(node) && HasProperty(node, "autoplay")) node.Set("autoplay", true);
                if (HasProperty(node, "loop"))
                {
                    node.Set("loop", IsFireRain(node) || _loopAnimations);
                    if (HasProperty(node, "loop_delay")) node.Set("loop_delay", 0.45f);
                    if (HasProperty(node, "loop_interval")) node.Set("loop_interval", 0.75f);
                }
                if (HasProperty(node, "repeat"))
                {
                    node.Set("repeat", _loopAnimations);
                    if (HasProperty(node, "repeat_delay")) node.Set("repeat_delay", 0.5f);
                }
            }
        }
    }

    private void SpawnPreview(bool projectileRepeat = false)
    {
        ClearPreview();
        _effectiveMode = ResolvePreviewMode(_entry);
        Array.Clear(_stateIndices);
        UpdateMarkers();
        if (_entry == null)
        {
            _info.Text = "No matching entries";
            return;
        }

        _activeNode = _entry.ProceduralFactory?.Invoke();
        if (_activeNode == null)
        {
            _activeNode = _effectiveMode == PreviewMode.Beam
                ? new SceneBeamEffect
                {
                    ScenePath = _entry.ResourcePath,
                    SceneConfigurator = visual => PreparePreviewNode(visual, postAdd: true)
                }
                : InstantiateScene(_entry.ResourcePath);
        }
        if (_activeNode == null)
        {
            _info.Text = $"Could not instantiate {_entry.ResourcePath} as a 3D scene";
            return;
        }

        _vfxHolder.Position = Vector3.Zero;
        _vfxHolder.Basis = Basis.Identity;
        _activeNode.SetMeta("debug_vfx_preview", true);
        if (_activeNode is SpecialEffect effect)
        {
            ConfigureEffect(effect);
            _vfxHolder.AddChild(effect);
            effect.AutoFreeOnEnd = false;
            if (effect is SceneBeamEffect) effect.Duration = 0;
            effect.SyncPovVisibility();
            effect.ApplyPovTier(PovVisibilityTier.Full, force: true);
            effect.Visible = true;
            if (effect is StarExplodeEffect star)
                star.Trigger();
        }
        else if (_tab == ViewerTab.Units)
        {
            UpdateTransform();
            AttachModel(_activeNode, _vfxHolder);
            if (_entry.Kind == ViewerEntryKind.AvatarScene && _activeNode.HasMethod("_setup_animation"))
                PlayerAvatarRegistry.ApplyToAvatar(_activeNode, PlayerAvatarRegistry.GetByScene(_entry.ResourcePath));
        }
        else
        {
            _isCombatProjectile = IsCombatProjectile(_activeNode);
            PreparePreviewNode(_activeNode, postAdd: false);
            UpdateTransform();
            if (_effectiveMode == PreviewMode.ProjectileLoop && !_isCombatProjectile && !IsStylizedProjectile(_activeNode))
                SceneProjectileEffect.DisableIndependentMotion(_activeNode);
            _vfxHolder.AddChild(_activeNode);
            if (_isCombatProjectile)
            {
                if (_effectiveMode == PreviewMode.ProjectileLoop)
                    _activeNode.Call("launch", ToGlobal(Source), ToGlobal(Target));
                else if (_activeNode.GetNodeOrNull<Node3D>("Body") is { } body)
                {
                    body.TopLevel = false;
                    body.Position = Vector3.Zero;
                    if (HasProperty(body, "loop")) body.Set("loop", true);
                    if (HasProperty(body, "free_when_finished")) body.Set("free_when_finished", false);
                    if (body.HasMethod("play")) body.Call("play");
                }
            }
            else if (IsPortal(_activeNode) && !_activeNode.Call("is_open").AsBool())
            {
                _activeNode.Call("open");
            }
            else if (HasProperty(_activeNode, "auto_raycast") && _activeNode.HasMethod("play"))
            {
                if (HasProperty(_activeNode, "max_length")) _activeNode.Set("max_length", _span);
                _activeNode.Call("play");
            }
        }
        UpdateTransform();
        ConfigureWeaponTrailPreview();
        InspectPreview();
        if (!_emitParticles) SetEmission(false);
        else if (_tab == ViewerTab.Vfx && _animPlayers.Count == 0 && !_isCombatProjectile
            && _gpuParticles.Count + _cpuParticles.Count > 0)
        {
            bool anyEmitting = _gpuParticles.Any(p => IsInstanceValid(p) && p.Emitting)
                || _cpuParticles.Any(p => IsInstanceValid(p) && p.Emitting);
            bool hasPlayScript = _scriptNodes.Any(n => IsInstanceValid(n) && n.HasMethod("play"));
            if (!anyEmitting && !hasPlayScript) RestartParticles();
        }
        ConfigureOneShotReplay();
        if (_tab == ViewerTab.Units)
        {
            ApplyUnitOptions();
            PlayUnitState(0);
        }
        ApplyPlayback();
        _info.Text = $"{_entry.Name}\n{_entry.Category}\n{_entry.ResourcePath}\n"
            + $"Anims {_clips.Count}   GPU {_gpuParticles.Count}   CPU {_cpuParticles.Count}   Meshes {_meshes.Count}";
    }

    private void ClearPreview()
    {
        _lifecycleTween?.Kill();
        _lifecycleTween = null;
        if (IsInstanceValid(_activeNode))
        {
            _activeNode.Visible = false;
            _activeNode.ProcessMode = ProcessModeEnum.Disabled;
            _activeNode.QueueFree();
        }
        _activeNode = null;
        if (_previewingWeaponTrail && _referenceNode is UnitBase reference && IsInstanceValid(reference))
            reference.PlayStand();
        _previewingWeaponTrail = false;
        _isCombatProjectile = false;
        _hasOneShotReplay = false;
        _oneShotReplayTimer = _oneShotReplayInterval = 0;
        _currentClip = null;
        _playingClips.Clear();
        _clips.Clear();
        UpdateAnimationList();
        _animPlayers.Clear();
        _gpuParticles.Clear();
        _cpuParticles.Clear();
        _meshes.Clear();
        _scriptNodes.Clear();
        _timedEffects.Clear();
        _pausedScripts.Clear();
        _pausedTimers.Clear();
        _spawnFactor = 1;
        _projectileDistance = _arrivalTime = 0;
        _ending = false;
        UpdateTimeline();
    }

    private void ConfigureEffect(SpecialEffect effect)
    {
        effect.PreviewBoardId = 1;
        effect.NoDuration = true;
        effect.AutoFreeOnEnd = false;
        effect.FollowTarget = false;
        effect.EndOnTargetDeath = false;
        effect.BaseScale = Vector3.One * _vfxScale;
        effect.Position = StudioCenter;

        if (effect is BeamEffect3D beam)
        {
            beam.SourcePos = _effectiveMode == PreviewMode.Beam ? Source : StudioCenter;
            beam.TargetPos = _effectiveMode == PreviewMode.Beam ? Target : StudioCenter + PreviewRotation * Vector3.Right;
            beam.Position = beam.SourcePos;
        }
        if (effect is ProjectileEffect projectile)
        {
            bool moving = _effectiveMode == PreviewMode.ProjectileLoop;
            projectile.StartPos = moving ? Source : StudioCenter;
            projectile.TargetPos = moving ? Target : StudioCenter + PreviewRotation * Vector3.Right;
            _launchSource = projectile.StartPos;
            _launchTarget = projectile.TargetPos;
            projectile.Position = projectile.StartPos;
            projectile.TargetLocked = false;
            projectile.ProjectileSpeed = _projectileSpeed;
        }
    }

    private static void AttachModel(Node3D node, Node3D holder)
    {
        if (node is UnitBase unit)
        {
            unit.BoardId = 1;
            unit.CurrentState = UnitState.Benched;
            unit.IsInteractable = false;
        }
        else if (node.GetPropertyList().Any(property => property["name"].AsString() == "controllable"))
        {
            node.Set("controllable", false);
        }

        holder.AddChild(node);
        node.SetPhysicsProcess(false);
        node.SetProcess(false);
        node.SetProcessInput(false);
        node.SetProcessUnhandledInput(false);
        node.SetProcessUnhandledKeyInput(false);

        if (node is UnitBase character)
        {
            if (character.CombatAI != null)
            {
                character.CombatAI.IsCombatActive = false;
                character.CombatAI.SetProcess(false);
                character.CombatAI.SetPhysicsProcess(false);
            }
            character.ApplyPovTier(PovVisibilityTier.Full, force: true);
        }
    }

    private void ApplyUnitOptions()
    {
        if (_activeNode is not UnitBase unit) return;
        if (unit.GetStarLevel() != _unitStarLevel)
            unit.SetStarLevel(_unitStarLevel);
        unit.EnableOutline = _unitOutlineVisible;
        unit.SetOutlineVisible(_unitOutlineVisible);
        if (unit.HealthBar3D is { } bar)
        {
            bar.PreviewVisible = _unitHealthBarVisible;
            bar.UpdateBars();
            bar.Visible = _unitHealthBarVisible;
        }
    }

    private void SelectReference(int index)
    {
        _referenceIndex = index;
        if (IsInstanceValid(_referenceNode))
        {
            _referenceNode.Visible = false;
            _referenceNode.QueueFree();
        }
        _referenceNode = null;
        _silhouetteRef.Visible = index == 1;
        if (index >= 2)
        {
            _referenceNode = InstantiateScene(_referenceEntries[index - 2].ResourcePath);
            if (_referenceNode != null)
                AttachModel(_referenceNode, _refHolder);
        }
        UpdateMarkers();
        if (_previewingWeaponTrail) SpawnPreview();
    }

    private void ConfigureWeaponTrailPreview()
    {
        UnitBase reference = _referenceNode as UnitBase;
        bool attached = IsInstanceValid(reference) && reference.IsInsideTree();
        foreach (Node node in Descendants(_activeNode))
        {
            var properties = node.GetPropertyList();
            if (!properties.Any(property => property["name"].AsString() == "preview_swing")
                || !properties.Any(property => property["name"].AsString() == "base_offset")) continue;

            _previewingWeaponTrail = true;
            node.Set("preview_swing", !attached);
            if (node.HasMethod("clear")) node.Call("clear");
        }

        if (_previewingWeaponTrail && attached)
        {
            reference.PlayAttack(0, loop: true);
            SyncWeaponTrailPreview();
        }
    }

    private void SyncWeaponTrailPreview()
    {
        if (!_previewingWeaponTrail || !IsInstanceValid(_activeNode)
            || _referenceNode is not UnitBase reference || !IsInstanceValid(reference) || !reference.IsInsideTree()) return;

        Transform3D attachment = reference.GetAttachmentWorldTransform("weapon");
        float scale = Mathf.Max(0.001f, _vfxScale * _spawnFactor);
        _activeNode.GlobalTransform = new Transform3D(
            attachment.Basis.Orthonormalized().Scaled(Vector3.One * scale), attachment.Origin);
    }

    private void UpdateMarkers()
    {
        bool spanning = _tab == ViewerTab.Vfx && _entry != null
            && _effectiveMode is PreviewMode.Beam or PreviewMode.ProjectileLoop;
        _sourceMarker.Visible = _targetMarker.Visible = spanning;
        _sourceMarker.Position = Source;
        _targetMarker.Position = Target;
        _refHolder.Position = spanning ? Target - Vector3.Up * 0.9f : Vector3.Zero;
    }

    private void UpdateTransform()
    {
        UpdateMarkers();
        if (!IsInstanceValid(_activeNode)) return;
        float scale = Mathf.Max(0.001f, _vfxScale * _spawnFactor);
        if (_activeNode is SpecialEffect effect)
        {
            if (!Mathf.IsEqualApprox(effect.BaseScale.X, scale) || !Mathf.IsEqualApprox(effect.Scale.X, scale))
            {
                effect.BaseScale = Vector3.One * scale;
                effect.Scale = Vector3.One * scale;
            }
            if (effect is BeamEffect3D beam)
            {
                beam.SourcePos = _effectiveMode == PreviewMode.Beam ? Source : StudioCenter;
                beam.TargetPos = _effectiveMode == PreviewMode.Beam ? Target : StudioCenter + PreviewRotation * Vector3.Right;
                beam.Position = beam.SourcePos;
                if (beam is SceneBeamEffect sceneBeam) sceneBeam.UpdateBeamAim();
            }
            else if (_effectiveMode == PreviewMode.ProjectileLoop)
            {
                effect.Position = Source.Lerp(Target, Mathf.Min(_projectileDistance / _span, 1));
                effect.ApplyFacingDirection(Target - Source);
            }
            else if (_effectiveMode == PreviewMode.Beam)
            {
                effect.Position = Source;
                effect.ApplyFacingDirection(Target - Source);
            }
            else
            {
                effect.Position = StudioCenter;
                effect.SetVFXRotation(new Vector3(_vfxPitchDeg, _vfxYawDeg + _autoYaw, 0));
            }
        }
        else if (_isCombatProjectile)
        {
            if (_effectiveMode == PreviewMode.ProjectileLoop)
            {
                _activeNode.Set("effect_scale", scale);
                _vfxHolder.Position = Vector3.Zero;
                _vfxHolder.Basis = Basis.Identity;
            }
            else
            {
                _activeNode.Set("effect_scale", 1f);
                if (_activeNode.GetNodeOrNull<Node3D>("Body") is { } body && HasProperty(body, "effect_scale"))
                    body.Set("effect_scale", 1f);
                _vfxHolder.Position = StudioCenter;
                _vfxHolder.Basis = PreviewRotation.Scaled(Vector3.One * scale);
            }
            return;
        }
        else if (_effectiveMode == PreviewMode.ProjectileLoop)
        {
            _vfxHolder.Position = Source.Lerp(Target, Mathf.Min(_projectileDistance / _span, 1));
            Vector3 dir = Target - Source;
            if (dir.LengthSquared() > 0.0001f)
            {
                Vector3 forward = dir.Normalized();
                Vector3 up = Mathf.Abs(forward.Dot(PreviewRotation.Y)) > 0.99f ? Vector3.Forward : PreviewRotation.Y;
                _vfxHolder.LookAt(ToGlobal(_vfxHolder.Position + forward), up);
            }
            _vfxHolder.Scale = Vector3.One * scale;
        }
        else
        {
            _vfxHolder.Position = StudioCenter;
            _vfxHolder.Basis = PreviewRotation.Scaled(Vector3.One * scale);
        }
    }

    private void AdvanceProjectile(float dt)
    {
        if (_effectiveMode != PreviewMode.ProjectileLoop || !IsInstanceValid(_activeNode) || _ending)
            return;
        if (_activeNode is ProjectileEffect projectile)
        {
            Vector3 launchPath = _launchTarget - _launchSource;
            float progress = Mathf.Clamp((projectile.Position - _launchSource).Dot(launchPath) / launchPath.LengthSquared(), 0, 1);
            _projectileDistance = (projectile.IsFinished ? 1 : progress) * _span;
            projectile.Position = Source.Lerp(Target, _projectileDistance / _span);
            projectile.ApplyFacingDirection(Target - Source);
            if (!projectile.IsFinished) return;
        }
        else if (_isCombatProjectile)
        {
            if (_activeNode.Call("is_playing").AsBool()) return;
            _arrivalTime += dt;
            if (_arrivalTime >= 0.35f)
            {
                _arrivalTime = 0;
                _activeNode.Set("travel_speed", _projectileSpeed);
                _activeNode.Call("launch", ToGlobal(Source), ToGlobal(Target));
            }
            return;
        }
        else if (_projectileDistance < _span)
        {
            _projectileDistance = Mathf.Min(_span, _projectileDistance + dt * _playbackSpeed * _projectileSpeed);
            UpdateTransform();
            return;
        }
        _arrivalTime += dt;
        if (_arrivalTime >= 0.35f)
        {
            if (_activeNode is ProjectileEffect)
                SpawnPreview(projectileRepeat: true);
            else
            {
                _arrivalTime = _projectileDistance = 0;
                UpdateTransform();
                if (_emitParticles)
                {
                    if (IsStylizedProjectile(_activeNode) && _activeNode.HasMethod("play"))
                        _activeNode.Call("play");
                    else
                        RestartParticles();
                }
            }
        }
    }

    private void ConfigureOneShotReplay()
    {
        _hasOneShotReplay = false;
        _oneShotReplayTimer = _oneShotReplayInterval = 0;
        if (_tab != ViewerTab.Vfx || !IsInstanceValid(_activeNode)
            || _effectiveMode is PreviewMode.ProjectileLoop or PreviewMode.Beam)
            return;

        if (_activeNode is StarExplodeEffect)
        {
            _hasOneShotReplay = true;
            _oneShotReplayInterval = 1.35f;
            return;
        }

        foreach (var node in _scriptNodes)
        {
            if (!IsInstanceValid(node) || !node.HasMethod("is_looping") || !node.HasMethod("play")
                || node.Call("is_looping").AsBool())
                continue;

            float dur = node.HasMethod("get_duration") ? node.Call("get_duration").AsSingle() : 1.0f;
            _hasOneShotReplay = true;
            _oneShotReplayInterval = Mathf.Clamp(dur + 0.45f, 0.9f, 6.0f);
            return;
        }

        if (_animPlayers.Count == 0 && !_isCombatProjectile && _gpuParticles.Count + _cpuParticles.Count > 0
            && !_scriptNodes.Any(node => HasProperty(node, "repeat") || HasProperty(node, "loop"))
            && _gpuParticles.All(p => !IsInstanceValid(p) || p.OneShot)
            && _cpuParticles.All(p => !IsInstanceValid(p) || p.OneShot))
        {
            float maxLife = Mathf.Max(
                _gpuParticles.Where(p => IsInstanceValid(p)).Select(p => (float)p.Lifetime).DefaultIfEmpty().Max(),
                _cpuParticles.Where(p => IsInstanceValid(p)).Select(p => (float)p.Lifetime).DefaultIfEmpty().Max());
            _hasOneShotReplay = true;
            _oneShotReplayInterval = Mathf.Clamp(maxLife + 0.45f, 1.0f, 6.0f);
        }
    }

    private void AdvanceOneShotReplay(float dt)
    {
        if (_tab != ViewerTab.Vfx || !_loopAnimations || _ending || !IsInstanceValid(_activeNode))
            return;
        if (IsPortal(_activeNode) && _activeNode.HasMethod("get_state") && _activeNode.Call("get_state").AsInt32() == 0)
        {
            _activeNode.Call("open");
            return;
        }
        if (!_hasOneShotReplay) return;

        _oneShotReplayTimer += dt * _playbackSpeed;
        if (_oneShotReplayTimer < _oneShotReplayInterval) return;
        _oneShotReplayTimer = 0;
        if (_activeNode is StarExplodeEffect)
        {
            SpawnPreview();
            return;
        }
        if (!_emitParticles) return;

        var node = _scriptNodes.FirstOrDefault(n => IsInstanceValid(n) && n.HasMethod("is_looping") && n.HasMethod("play"));
        if (node != null)
        {
            node.Call("play");
            return;
        }
        RestartParticles();
    }

    private void InspectPreview()
    {
        foreach (Node node in Descendants(_activeNode))
        {
            switch (node)
            {
                case AnimationPlayer player when IsPreviewPlayerValid(player)
                    && !player.Name.ToString().StartsWith("GlobalSequencePlayer_", StringComparison.Ordinal):
                    _animPlayers.Add(player);
                    break;
                case GpuParticles3D gpu: _gpuParticles.Add(gpu); break;
                case CpuParticles3D cpu: _cpuParticles.Add(cpu); break;
                case MeshInstance3D mesh: _meshes.Add(mesh); break;
            }
            if (node.GetScript().VariantType != Variant.Type.Nil)
                _scriptNodes.Add(node);

            if (node is SpecialEffect effect)
            {
                effect.PreviewBoardId = 1;
                effect.AutoFreeOnEnd = false;
                if (effect.IsProcessing() && (effect is not ProjectileEffect
                    || effect != _activeNode || _effectiveMode == PreviewMode.ProjectileLoop))
                    _timedEffects.Add(effect);
                effect.SetProcess(false);
            }
        }

        if (_animPlayers.Any(player => !player.IsInGroup("wc3_tscn_fallback")))
            _animPlayers.RemoveAll(player => player.IsInGroup("wc3_tscn_fallback"));

        foreach (var player in _animPlayers)
        {
            string previous = player.AssignedAnimation;
            bool playing = player.IsPlaying();
            double position = playing ? player.CurrentAnimationPosition : 0;
            // Keep loop edits local to this preview instance.
            foreach (var libraryName in player.GetAnimationLibraryList())
            {
                var source = player.GetAnimationLibrary(libraryName);
                var local = new AnimationLibrary();
                foreach (var animationName in source.GetAnimationList())
                    local.AddAnimation(animationName, (Animation)source.GetAnimation(animationName).Duplicate());
                player.RemoveAnimationLibrary(libraryName);
                player.AddAnimationLibrary(libraryName, local);
            }

            if (_tab == ViewerTab.Units)
            {
                player.ProcessMode = ProcessModeEnum.Inherit;
                StringName finished = AnimationPlayer.SignalName.AnimationFinished;
                foreach (var connection in player.GetSignalConnectionList(finished))
                {
                    Callable callback = connection["callable"].AsCallable();
                    if (callback.Target == _activeNode)
                        player.Disconnect(finished, callback);
                }
            }
            foreach (var name in player.GetAnimationList())
            {
                var animation = player.GetAnimation(name);
                _clips.Add(new Clip(player, name, animation));
            }
            var initial = _clips.FirstOrDefault(clip => clip.Player == player && clip.Name.ToString() == previous);
            if (initial != null)
            {
                _playingClips[player] = initial;
                initial.Animation.LoopMode = _loopAnimations ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
                if (playing)
                {
                    player.Play(initial.Name, 0);
                    player.Seek(position, update: true);
                }
            }
        }
        UpdateAnimationList();
        _currentClip = _playingClips.Values.FirstOrDefault();
        if (_currentClip == null && _clips.Count > 0)
        {
            var preferred = _clips.FirstOrDefault(clip => !ClipName(clip).Equals("RESET", StringComparison.OrdinalIgnoreCase)
                && !ClipName(clip).Equals("close", StringComparison.OrdinalIgnoreCase)
                && !DeathNames.Any(term => Matches(clip, term))) ?? _clips[0];
            PlayClip(preferred, loop: _loopAnimations && !ClipName(preferred).Equals("open", StringComparison.OrdinalIgnoreCase));
        }
        else if (_currentClip != null)
            SyncAnimationSelection(_currentClip);
        UpdateTimeline();
    }

    private void UpdateAnimationList()
    {
        _animationList.Clear();
        _animationHeader.Text = $"Animations ({_clips.Count})";
        foreach (var clip in _clips)
        {
            string label = _animPlayers.Count > 1 ? $"{_activeNode.GetPathTo(clip.Player)} / {clip.Name}" : clip.Name.ToString();
            int index = _animationList.AddItem($"{label}  ({clip.Animation.Length:0.00}s)");
            _animationList.SetItemTooltip(index, label);
        }
        if (_clips.Count == 0)
        {
            _animationList.AddItem("(No AnimationPlayer clips)", selectable: false);
            _animationList.SetItemDisabled(0, true);
        }
    }

    private void SyncAnimationSelection(Clip clip)
    {
        int index = _clips.IndexOf(clip);
        if (index < 0) return;
        _animationList.Select(index);
        _animationList.EnsureCurrentIsVisible();
    }

    private static IEnumerable<Node> Descendants(Node root)
    {
        yield return root;
        foreach (Node child in root.GetChildren())
            foreach (Node descendant in Descendants(child))
                yield return descendant;
    }

    private void PlayUnitState(int state)
    {
        if (_clips.Count == 0) return;

        var playable = _clips.Where(clip => !ClipName(clip).Equals("RESET", StringComparison.OrdinalIgnoreCase)).ToList();
        var matches = state == 6
            ? playable.Except(Enumerable.Range(0, 6).SelectMany(index => MatchUnitState(index, playable))).ToList()
            : MatchUnitState(state, playable).ToList();
        if (state == 6 && matches.Count == 0) matches = playable;
        if (matches.Count == 0) return;

        int index = _stateIndices[state];
        _stateIndices[state] = (index + 1) % matches.Count;
        PlayClip(matches[index], _loopAnimations);
    }

    private IEnumerable<Clip> MatchUnitState(int state, List<Clip> clips)
    {
        var unit = _activeNode as UnitBase;
        string[] preferred = state switch
        {
            0 => new[] { unit?.StandAnimName, ReadAvatarAnimation("anim_idle") },
            1 => new[] { unit?.WalkAnimName, ReadAvatarAnimation("anim_walk") },
            2 => unit?.AttackAnimNames?.ToArray() ?? Array.Empty<string>(),
            3 => new[] { unit?.CastAnimName },
            4 => new[] { unit?.DeathAnimName },
            _ => new[] { unit?.WinAnimName, ReadAvatarAnimation("anim_win") }
        };
        string[] terms = state switch
        {
            0 => new[] { "stand", "idle" },
            1 => new[] { "walk", "run" },
            2 => new[] { "attack" },
            3 => new[] { "spell", "cast" },
            4 => new[] { "death", "die" },
            _ => new[] { "win", "victory", "stand - 2" }
        };

        return preferred.Where(name => !string.IsNullOrWhiteSpace(name))
            .SelectMany(name => clips.Where(clip => ClipName(clip).Equals(name, StringComparison.OrdinalIgnoreCase)
                || clip.Name.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)))
            .Concat(terms.SelectMany(term => clips.Where(clip => Matches(clip, term))))
            .Distinct();
    }

    private string ReadAvatarAnimation(string property) => _entry?.Kind == ViewerEntryKind.AvatarScene
        && _activeNode.GetPropertyList().Any(item => item["name"].AsString() == property)
        ? _activeNode.Get(property).AsString() : null;

    private static string ClipName(Clip clip) => clip.Name.ToString().Split('/')[^1];

    private static bool Matches(Clip clip, string term)
    {
        string name = ClipName(clip);
        int index = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            int end = index + term.Length;
            bool startsWord = index == 0 || !char.IsLetter(name[index - 1]) || char.IsUpper(name[index]);
            bool endsWord = end == name.Length || !char.IsLetter(name[end]) || char.IsUpper(name[end]);
            if (startsWord && endsWord) return true;
            index = name.IndexOf(term, index + 1, StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private Clip FindStateClip(IEnumerable<string> terms) =>
        terms.SelectMany(term => _clips.Where(clip => Matches(clip, term))).FirstOrDefault();

    private void PlayVfxState(int state)
    {
        if (!IsInstanceValid(_activeNode)) return;
        bool respawned = state != 2 && _ending;
        if (respawned) SpawnPreview();
        if (!IsInstanceValid(_activeNode)) return;
        _lifecycleTween?.Kill();
        _lifecycleTween = null;
        _spawnFactor = 1;
        UpdateTransform();

        switch (state)
        {
            case 0:
                if (IsPortal(_activeNode)) _activeNode.Call("open");
                var birth = FindStateClip(BirthNames);
                if (birth == null && _activeNode is SpecialEffect)
                {
                    if (!respawned) SpawnPreview();
                    return;
                }
                RestartParticles();
                if (birth != null)
                    PlayClip(birth, false);
                else
                {
                    float startScale = 0.01f;
                    _spawnFactor = startScale;
                    UpdateTransform();
                    _lifecycleTween = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
                    _lifecycleTween.TweenMethod(Callable.From<float>(value =>
                    {
                        _spawnFactor = value;
                        UpdateTransform();
                    }), startScale, 1f, 0.25);
                }
                break;
            case 1:
                SetEmission(true);
                var stand = FindStateClip(new[] { "stand", "idle", "loop", "play" })
                    ?? _clips.FirstOrDefault(clip => !BirthNames.Any(term => Matches(clip, term))
                        && !DeathNames.Any(term => Matches(clip, term)) && ClipName(clip) != "RESET");
                if (stand != null) PlayClip(stand, true);
                if (IsPortal(_activeNode))
                    _activeNode.Call("open");
                else if (_isCombatProjectile)
                {
                    if (_effectiveMode == PreviewMode.ProjectileLoop)
                        _activeNode.Call("launch", ToGlobal(Source), ToGlobal(Target));
                    else
                        _activeNode.GetNodeOrNull<Node3D>("Body")?.Call("play");
                }
                else
                {
                    foreach (var node in _scriptNodes)
                        if (IsInstanceValid(node) && !IsCombatProjectile(node.GetParent()) && node.HasMethod("play"))
                            node.Call("play");
                }
                break;
            case 2:
                _ending = true;
                foreach (var node in _scriptNodes)
                    if (IsInstanceValid(node) && node.HasMethod("stop")) node.Call("stop");
                SetEmission(false);
                if (FindStateClip(DeathNames) is { } death)
                    PlayClip(death, false);
                else if (_activeNode is SpecialEffect)
                    FadeEffect();
                break;
        }
        ApplyPlayback();
        SaveSettings();
    }

    private void FadeEffect()
    {
        _lifecycleTween = CreateTween().SetParallel();
        foreach (var mesh in Descendants(_activeNode).OfType<GeometryInstance3D>())
            _lifecycleTween.TweenProperty(mesh, "transparency", 1f, 0.25);
        _lifecycleTween.Chain().TweenCallback(Callable.From(() =>
        {
            if (IsInstanceValid(_activeNode)) _activeNode.Visible = false;
        }));
    }

    private void PlayClip(Clip clip, bool loop)
    {
        if (!IsPreviewPlayerValid(clip.Player) || !clip.Player.HasAnimation(clip.Name)) return;

        _currentClip = clip;
        PlayOnPlayer(clip);
        foreach (var player in _animPlayers)
        {
            if (player == clip.Player || !IsPreviewPlayerValid(player)) continue;
            if (player.HasAnimation(clip.Name))
                PlayOnPlayer(new Clip(player, clip.Name, player.GetAnimation(clip.Name)));
            else if (_tab == ViewerTab.Units && _playingClips.Remove(player))
                player.Stop(keepState: true);
        }

        SyncAnimationSelection(clip);
        ApplyPlayback();
        UpdateTimeline();

        void PlayOnPlayer(Clip item)
        {
            _playingClips[item.Player] = item;
            item.Animation.LoopMode = loop ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
            item.Player.Stop(keepState: true);
            item.Player.Play(item.Name, customBlend: 0);
            item.Player.Seek(0, update: true);
        }
    }

    private static bool IsPreviewPlayerValid(AnimationPlayer player) =>
        IsInstanceValid(player) && !player.IsQueuedForDeletion();

    private void SetLoop(bool enabled)
    {
        _loopAnimations = enabled;
        foreach (var clip in _playingClips.Values)
            clip.Animation.LoopMode = enabled ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
        foreach (var node in _scriptNodes)
        {
            if (!IsInstanceValid(node) || IsCombatProjectile(node) || IsCombatProjectile(node.GetParent()))
                continue;

            if (HasProperty(node, "repeat"))
            {
                node.Set("repeat", enabled);
                if (enabled && node.HasMethod("is_playing") && !node.Call("is_playing").AsBool() && node.HasMethod("play"))
                    node.Call("play");
            }
            else if (HasProperty(node, "loop") && !IsFireRain(node))
            {
                node.Set("loop", enabled);
                if (enabled && node.HasMethod("is_playing") && !node.Call("is_playing").AsBool() && node.HasMethod("play"))
                    node.Call("play");
                else if (enabled && node.HasMethod("is_active") && !node.Call("is_active").AsBool() && node.HasMethod("play"))
                    node.Call("play");
            }
        }
        if (enabled) _oneShotReplayTimer = 0;
    }

    private void SetPaused(bool paused)
    {
        _paused = paused;
        _pauseButton.Text = paused ? "Play [P]" : "Pause [P]";
        ApplyPlayback();
    }

    private void ApplyPlayback()
    {
        foreach (var player in _animPlayers)
            if (IsInstanceValid(player)) player.SpeedScale = _paused ? 0 : _playbackSpeed;
        foreach (var (player, clip) in _playingClips)
        {
            if (!IsInstanceValid(player)) continue;
            if (_paused)
            {
                if (player.IsPlaying()) player.Pause();
            }
            else if (!player.IsPlaying() && player.AssignedAnimation == clip.Name.ToString()
                && player.CurrentAnimationPosition < clip.Animation.Length)
            {
                player.Play(clip.Name);
            }
        }
        foreach (var node in _scriptNodes)
        {
            if (!IsInstanceValid(node) || node is SpecialEffect) continue;
            if (HasProperty(node, "time_scale")) node.Set("time_scale", _playbackSpeed);
            if (HasProperty(node, "speed_scale")) node.Set("speed_scale", _paused ? 0f : _playbackSpeed);
            if (HasProperty(node, "speed") && !IsStylizedProjectile(node)) node.Set("speed", _playbackSpeed);
        }
        foreach (var particles in _gpuParticles)
            if (IsInstanceValid(particles)) particles.SpeedScale = _paused ? 0 : _playbackSpeed;
        foreach (var particles in _cpuParticles)
            if (IsInstanceValid(particles)) particles.SpeedScale = _paused ? 0 : _playbackSpeed;

        if (_paused)
        {
            foreach (var node in _scriptNodes)
            {
                if (!IsInstanceValid(node) || node is SpecialEffect || _pausedScripts.ContainsKey(node))
                    continue;
                _pausedScripts.Add(node, (node.IsProcessing(), node.IsPhysicsProcessing()));
                node.SetProcess(false);
                node.SetPhysicsProcess(false);
            }
            if (IsInstanceValid(_activeNode))
            {
                foreach (var timer in Descendants(_activeNode).OfType<Timer>())
                {
                    if (timer.Paused) continue;
                    timer.Paused = true;
                    _pausedTimers.Add(timer);
                }
            }
        }
        else
        {
            foreach (var (node, flags) in _pausedScripts)
            {
                if (!IsInstanceValid(node)) continue;
                node.SetProcess(flags.Idle);
                node.SetPhysicsProcess(flags.Physics);
            }
            _pausedScripts.Clear();
            foreach (var timer in _pausedTimers)
                if (IsInstanceValid(timer)) timer.Paused = false;
            _pausedTimers.Clear();
        }

        if (_lifecycleTween?.IsValid() == true)
        {
            _lifecycleTween.SetSpeedScale(_playbackSpeed);
            if (_paused) _lifecycleTween.Pause();
            else _lifecycleTween.Play();
        }
    }

    private void Seek(double position)
    {
        foreach (var (player, clip) in _playingClips)
        {
            if (!IsInstanceValid(player)) continue;
            if (player.AssignedAnimation != clip.Name.ToString())
                player.AssignedAnimation = clip.Name;
            player.Seek(Math.Clamp(position, 0, clip.Animation.Length), update: true, updateOnly: true);
        }
        if (_currentClip != null)
            _time.Text = $"{position:0.00} / {_currentClip.Animation.Length:0.00} s";
    }

    private void UpdateTimeline()
    {
        bool hasClip = _currentClip != null && IsInstanceValid(_currentClip.Player);
        double length = hasClip ? _currentClip.Animation.Length : 0;
        double position = hasClip ? _currentClip.Player.CurrentAnimationPosition : 0;
        _timeline.Editable = hasClip;
        _timeline.MaxValue = length;
        _timeline.SetValueNoSignal(position);
        _time.Text = $"{position:0.00} / {length:0.00} s";
    }

    private void StepFrame(int direction)
    {
        if (_currentClip == null) return;
        SetPaused(true);
        double position = Math.Clamp(_timeline.Value + direction / 60d, 0, _timeline.MaxValue);
        Seek(position);
        _timeline.SetValueNoSignal(position);
    }

    private void SetEmission(bool enabled)
    {
        _emitParticles = enabled;
        _emitToggle?.SetPressedNoSignal(enabled);
        foreach (var particles in _gpuParticles)
            if (IsInstanceValid(particles)) particles.Emitting = enabled;
        foreach (var particles in _cpuParticles)
            if (IsInstanceValid(particles)) particles.Emitting = enabled;
    }

    private void RestartParticles()
    {
        SetEmission(true);
        foreach (var particles in _gpuParticles)
            if (IsInstanceValid(particles)) particles.Restart();
        foreach (var particles in _cpuParticles)
            if (IsInstanceValid(particles)) particles.Restart();
    }

    private CheckBox _emitToggle;

    private void BuildHud()
    {
        var canvas = new CanvasLayer();
        AddChild(canvas);
        _hud = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        canvas.AddChild(_hud);
        _hud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var browserPanel = CreateHudPanel(_hud, 12, 10);
        browserPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.LeftWide);
        browserPanel.OffsetLeft = 12;
        browserPanel.OffsetRight = 284;
        browserPanel.OffsetTop = 12;
        browserPanel.OffsetBottom = -62;
        var browser = new VBoxContainer();
        browser.AddThemeConstantOverride("separation", 7);
        browserPanel.AddChild(browser);

        var tabs = Row(browser);
        var group = new ButtonGroup();
        _vfxTab = AddButton(tabs, $"VFX ({_vfxCatalog.Count})", () => ShowTab(ViewerTab.Vfx));
        _unitsTab = AddButton(tabs, $"Units ({_unitCatalog.Count})", () => ShowTab(ViewerTab.Units));
        _vfxTab.ToggleMode = _unitsTab.ToggleMode = true;
        _vfxTab.ButtonGroup = _unitsTab.ButtonGroup = group;
        _vfxTab.SizeFlagsHorizontal = _unitsTab.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

        _searchBox = new LineEdit { PlaceholderText = "Search name or path...", ClearButtonEnabled = true };
        browser.AddChild(_searchBox);
        _searchBox.TextChanged += _ => ApplyFilter();
        _searchBox.TextSubmitted += _ => _searchBox.ReleaseFocus();
        _category = AddOption(browser, null, Array.Empty<string>(), _ => ApplyFilter());
        _entryList = new ItemList
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.None,
            SameColumnWidth = false
        };
        browser.AddChild(_entryList);
        _entryList.ItemSelected += index => SelectFilteredEntry((int)index);

        var navigation = Row(browser);
        AddButton(navigation, "< Prev [", () => SelectFilteredEntry(_entryIndex - 1));
        _entryCount = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        navigation.AddChild(_entryCount);
        AddButton(navigation, "Next ] >", () => SelectFilteredEntry(_entryIndex + 1));

        var inspectorPanel = CreateHudPanel(_hud, 12, 10);
        inspectorPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.RightWide);
        inspectorPanel.OffsetLeft = -338;
        inspectorPanel.OffsetRight = -12;
        inspectorPanel.OffsetTop = 12;
        inspectorPanel.OffsetBottom = -62;
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        inspectorPanel.AddChild(scroll);
        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 7);
        scroll.AddChild(content);

        _info = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _info.AddThemeColorOverride("font_color", new Color(0.72f, 0.79f, 0.89f));
        _info.AddThemeFontSizeOverride("font_size", 12);
        content.AddChild(_info);

        var vfxStates = new GridContainer { Columns = 3 };
        content.AddChild(vfxStates);
        _vfxStates = vfxStates;
        AddButton(vfxStates, "Birth", () => PlayVfxState(0)).SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        AddButton(vfxStates, "Stand / Loop", () => PlayVfxState(1)).SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        AddButton(vfxStates, "Death / End", () => PlayVfxState(2)).SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

        var unitStates = new GridContainer { Columns = 3 };
        content.AddChild(unitStates);
        _unitStates = unitStates;
        string[] states = { "Stand", "Walk", "Attack", "Cast / Spell", "Death", "Victory", "Other" };
        for (int i = 0; i < states.Length; i++)
        {
            int state = i;
            AddButton(unitStates, states[i], () => PlayUnitState(state)).SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }

        var transport = Row(content);
        AddButton(transport, "Replay [Space]", () => SpawnPreview());
        _pauseButton = AddButton(transport, "Pause [P]", () => SetPaused(!_paused));
        AddButton(transport, "-1f", () => StepFrame(-1));
        AddButton(transport, "+1f", () => StepFrame(1));

        _animationHeader = Section(content, "Animations (0)");
        _animationList = new ItemList
        {
            CustomMinimumSize = new Vector2(0, 145),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.None,
            SameColumnWidth = false
        };
        content.AddChild(_animationList);
        _animationList.ItemClicked += (index, _, button) =>
        {
            if (button == (long)MouseButton.Left && index >= 0 && index < _clips.Count)
                PlayClip(_clips[(int)index], _loopAnimations);
        };
        var timelineRow = Row(content);
        _timeline = new HSlider { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Step = 0.001 };
        timelineRow.AddChild(_timeline);
        _time = new Label { CustomMinimumSize = new Vector2(98, 0), HorizontalAlignment = HorizontalAlignment.Right };
        timelineRow.AddChild(_time);
        _timeline.ValueChanged += Seek;
        _timeline.DragStarted += () =>
        {
            _scrubbing = true;
            _resumeAfterScrub = !_paused;
            SetPaused(true);
        };
        _timeline.DragEnded += _ =>
        {
            _scrubbing = false;
            if (_resumeAfterScrub) SetPaused(false);
        };
        AddToggle(content, "Loop", _loopAnimations, SetLoop);
        var speed = AddSlider(content, "Speed", 0.1, 3, 0.05, _playbackSpeed, value =>
        {
            _playbackSpeed = value;
            ApplyPlayback();
        }, "x");
        var speeds = Row(content);
        foreach (float preset in new[] { 0.25f, 0.5f, 1f, 2f })
            AddButton(speeds, $"{preset:0.##}x", () => speed.Value = preset);

        var unitOptions = new VBoxContainer();
        _unitControls = unitOptions;
        content.AddChild(unitOptions);
        Section(unitOptions, "Unit");
        var stars = Row(unitOptions);
        var starGroup = new ButtonGroup();
        for (int i = 1; i <= 3; i++)
        {
            int level = i;
            var button = AddButton(stars, $"{i}\u2605", () =>
            {
                _unitStarLevel = level;
                ApplyUnitOptions();
                SaveSettings();
            });
            button.ToggleMode = true;
            button.ButtonGroup = starGroup;
            button.SetPressedNoSignal(i == _unitStarLevel);
        }
        var unitToggles = Row(unitOptions);
        AddToggle(unitToggles, "Outline", _unitOutlineVisible, enabled =>
        {
            _unitOutlineVisible = enabled;
            ApplyUnitOptions();
        });
        AddToggle(unitToggles, "Health Bar", _unitHealthBarVisible, enabled =>
        {
            _unitHealthBarVisible = enabled;
            ApplyUnitOptions();
        });

        var vfxOptions = new VBoxContainer();
        _vfxControls = vfxOptions;
        content.AddChild(vfxOptions);
        Section(vfxOptions, "Particles & Preview");
        var particles = Row(vfxOptions);
        _emitToggle = AddToggle(particles, "Emit", _emitParticles, SetEmission);
        AddButton(particles, "Restart Particles", () =>
        {
            RestartParticles();
            SaveSettings();
        });
        AddToggle(vfxOptions, "Hitbox Wireframe", VFX.DebugDrawHitboxes, enabled =>
        {
            VFX.DebugDrawHitboxes = enabled;
            if (IsInstanceValid(_activeNode))
                foreach (var effect in Descendants(_activeNode).OfType<SpecialEffect>())
                {
                    effect.RefreshDebugHitboxVisual();
                    effect.SetProcess(false);
                }
        });
        var previewMode = AddOption(vfxOptions, "Preview Mode", new[] { "Auto", "Static", "Beam", "Projectile Loop" }, index =>
        {
            _previewMode = (PreviewMode)index;
            SpawnPreview();
            SaveSettings();
        });
        previewMode.Select((int)_previewMode);
        AddSlider(vfxOptions, "Span", 2, 14, 0.1, _span, value =>
        {
            _span = value;
            PathTransformChanged();
        }, " m");
        AddSlider(vfxOptions, "Proj Speed", 2, 25, 0.1, _projectileSpeed, value =>
        {
            _projectileSpeed = value;
            if (_activeNode is ProjectileEffect projectile) projectile.ProjectileSpeed = value;
            if (_isCombatProjectile && IsInstanceValid(_activeNode)) _activeNode.Set("travel_speed", value);
        });
        _referenceOption = AddOption(vfxOptions, "Reference Model",
            new[] { NoReference, SilhouetteReference }.Concat(_referenceEntries.Select(entry => entry.Name)),
            index =>
            {
                SelectReference(index);
                SaveSettings();
            });

        Section(content, "Transform");
        _scaleSlider = AddSlider(content, "Scale", 0.25, 4, 0.01, _vfxScale, value =>
        {
            _vfxScale = value;
            UpdateTransform();
        });
        _heightSlider = AddSlider(content, "Height Y", 0, 3, 0.01, _heightY, value =>
        {
            _heightY = value;
            PathTransformChanged();
        }, " m");
        _yawSlider = AddSlider(content, "Yaw", 0, 360, 1, _vfxYawDeg, value =>
        {
            _vfxYawDeg = value;
            PathTransformChanged();
        }, "\u00b0");
        _pitchSlider = AddSlider(content, "Pitch", -90, 90, 1, _vfxPitchDeg, value =>
        {
            _vfxPitchDeg = value;
            PathTransformChanged();
        }, "\u00b0");
        _autoRotateToggle = AddToggle(content, "Auto-Rotate", _autoRotate, enabled => _autoRotate = enabled);
        AddButton(content, "Reset Transform", ResetTransform);

        Section(content, "Studio View");
        var background = AddOption(content, "Background", new[] { "Dark Studio", "Mid Grey", "Light", "Pure Black" },
            index =>
            {
                _backgroundIndex = index;
                _worldEnv.Environment.BackgroundColor = Backgrounds[index];
                SaveSettings();
            });
        background.Select(_backgroundIndex);
        AddToggle(content, "Grid & Axes", _gridVisible, enabled => _gridNode.Visible = _gridVisible = enabled);
        AddToggle(content, "Glow / Bloom", _glowEnabled, enabled => _worldEnv.Environment.GlowEnabled = _glowEnabled = enabled);
        AddToggle(content, "Dir Light", _dirLightVisible, enabled => _dirLight.Visible = _dirLightVisible = enabled);

        var cameraCenter = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _hud.AddChild(cameraCenter);
        cameraCenter.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        cameraCenter.OffsetTop = -52;
        cameraCenter.OffsetBottom = -10;
        var cameraBar = Row(CreateHudPanel(cameraCenter, 10, 6));
        for (int i = 0; i < CameraPresets.Length; i++)
        {
            int preset = i;
            AddButton(cameraBar, CameraPresets[i].Name, () => SetCameraPreset(preset));
        }
        AddToggle(cameraBar, "Turntable", _turntable, enabled => _turntable = enabled);
        AddButton(cameraBar, "Hide UI [H]", () => SetHudVisible(false));
        _showHud = AddButton(canvas, "Show UI [H]", () => SetHudVisible(true));
        _showHud.Position = new Vector2(12, 12);
        _showHud.Visible = false;
    }

    private static PanelContainer CreateHudPanel(Node parent, float horizontalMargin, float verticalMargin)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.10f, 0.15f, 0.96f),
            ContentMarginLeft = horizontalMargin, ContentMarginRight = horizontalMargin,
            ContentMarginTop = verticalMargin, ContentMarginBottom = verticalMargin,
            CornerRadiusTopLeft = 9, CornerRadiusTopRight = 9,
            CornerRadiusBottomLeft = 9, CornerRadiusBottomRight = 9
        });
        parent.AddChild(panel);
        return panel;
    }

    private void SetHudVisible(bool visible)
    {
        _hud.Visible = visible;
        _showHud.Visible = !visible;
    }

    private void PathTransformChanged()
    {
        if (_effectiveMode == PreviewMode.ProjectileLoop && (_activeNode is ProjectileEffect || _isCombatProjectile))
            SpawnPreview(projectileRepeat: true);
        else
            UpdateTransform();
    }

    private void ResetTransform()
    {
        _vfxScale = 1;
        _heightY = _vfxYawDeg = _vfxPitchDeg = _autoYaw = 0;
        _autoRotate = false;
        _scaleSlider.Value = 1;
        _heightSlider.Value = _yawSlider.Value = _pitchSlider.Value = 0;
        _autoRotateToggle.SetPressedNoSignal(false);
        PathTransformChanged();
        SaveSettings();
    }

    private static Label Section(Container parent, string text)
    {
        parent.AddChild(new HSeparator());
        var label = new Label { Text = text };
        label.AddThemeColorOverride("font_color", new Color(0.65f, 0.82f, 1f));
        parent.AddChild(label);
        return label;
    }

    private static HBoxContainer Row(Node parent)
    {
        var row = new HBoxContainer();
        parent.AddChild(row);
        return row;
    }

    private static Button AddButton(Node parent, string text, Action action)
    {
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
        parent.AddChild(button);
        button.Pressed += action;
        return button;
    }

    private CheckBox AddToggle(Node parent, string text, bool initial, Action<bool> action)
    {
        var toggle = new CheckBox { Text = text, ButtonPressed = initial, FocusMode = Control.FocusModeEnum.None };
        parent.AddChild(toggle);
        toggle.Toggled += enabled =>
        {
            action(enabled);
            SaveSettings();
        };
        return toggle;
    }

    private static OptionButton AddOption(Container parent, string label, IEnumerable<string> options, Action<int> action)
    {
        if (label != null) parent.AddChild(new Label { Text = label });
        var option = new OptionButton
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, FocusMode = Control.FocusModeEnum.None
        };
        parent.AddChild(option);
        foreach (string text in options) option.AddItem(text);
        option.ItemSelected += index => action((int)index);
        return option;
    }

    private HSlider AddSlider(Container parent, string label, double min, double max, double step,
        double initial, Action<float> action, string suffix = "")
    {
        var row = Row(parent);
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(78, 0) });
        var slider = new HSlider
        {
            MinValue = min, MaxValue = max, Step = step, Value = initial,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.None
        };
        row.AddChild(slider);
        var readout = new Label { Text = $"{initial:0.##}{suffix}", CustomMinimumSize = new Vector2(48, 0) };
        row.AddChild(readout);
        slider.ValueChanged += value =>
        {
            readout.Text = $"{value:0.##}{suffix}";
            action((float)value);
            SaveSettings();
        };
        return slider;
    }
}
