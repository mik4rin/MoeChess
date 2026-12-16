using System.Collections.Generic;
using Godot;
using MoeChess.Players;

// Owns only scenery LOD bias; visibility, shadows and animation keep their existing owners.
public partial class BoardViewOptimizer : Node
{
    private enum Tier { Full, Reduced, Outside }
    private sealed class Entry
    {
        public MeshInstance3D Mesh;
        public float Baseline;
        public Tier Tier;
        public double BelowThreshold;
        public Aabb Bounds;
        public bool BoundsVerified;
        public Transform3D LastTransform;
        public float MaximumLodError = float.PositiveInfinity;
        public bool PendingDemotion;
        public bool Counted = true;
        public int DowngradedIndex = -1;
        public Tier PendingTier;
    }
    // Reviewed vertex functions only copy geometry attributes into varyings.
    private static readonly HashSet<string> UndisplacedShaders = new()
    {
        "res://scenes/boards/matrix_void/materials/matrix_cyber_obsidian.gdshader",
        "res://scenes/boards/matrix_void/materials/matrix_pillar_code.gdshader",
        "res://scenes/boards/matrix_void/materials/matrix_shard_edge.gdshader",
        "res://scenes/boards/matrix_void/materials/matrix_debris_phase.gdshader",
        "res://scenes/boards/matrix_void/materials/matrix_retro_digit.gdshader"
    };
    private readonly Dictionary<ulong, Entry> _entries = new();
    private readonly Dictionary<ulong, float> _meshErrors = new();
    private readonly List<Entry> _downgraded = new();
    private readonly Plane[] _planes = new Plane[6];
    private bool _frustumValid;
    private readonly Vector3[] _corners = new Vector3[8];
    private CameraRegistry _cameraRegistry;
    private sealed class CameraRegistry
    {
        private static readonly Dictionary<ulong, CameraRegistry> Registries = new();
        private readonly SceneTree _tree;
        private readonly HashSet<ulong> _ids = new();
        public readonly List<Camera3D> Cameras = new();
        private int _users;
        private bool _disposed;

        private CameraRegistry(SceneTree tree)
        {
            _tree = tree;
            tree.NodeAdded += OnAdded;
            tree.NodeRemoved += OnRemoved;
            tree.Root.TreeExiting += Dispose;
            foreach (Node node in tree.Root.FindChildren("*", "Camera3D", true, false)) OnAdded(node);
        }

        public static CameraRegistry Acquire(SceneTree tree)
        {
            ulong id = tree.GetInstanceId();
            if (!Registries.TryGetValue(id, out var registry)) Registries[id] = registry = new CameraRegistry(tree);
            registry._users++;
            return registry;
        }

        public void Release()
        {
            if (--_users == 0) Dispose();
        }

        private void OnAdded(Node node)
        {
            if (node is Camera3D camera && _ids.Add(camera.GetInstanceId())) Cameras.Add(camera);
        }

        private void OnRemoved(Node node)
        {
            if (node is Camera3D camera && _ids.Remove(camera.GetInstanceId())) Cameras.Remove(camera);
        }

        private void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _tree.NodeAdded -= OnAdded;
            _tree.NodeRemoved -= OnRemoved;
            _tree.Root.TreeExiting -= Dispose;
            Registries.Remove(_tree.GetInstanceId());
            Cameras.Clear();
            _ids.Clear();
        }
    }
    private Node3D _root;
    private bool _viewed = true;
    private bool _dirty = true;
    private double _stationaryTimer;
    private double _grace;
    private Camera3D _camera;
    private Transform3D _cameraTransform;
    private Projection _projection;
    private Transform3D _viewTransform;
    private uint _sharedViewMask;
    private bool _orthographic;
    private float _near;
    private Vector2 _viewportSize;
    public int FullCount { get; private set; }
    public int ReducedCount { get; private set; }
    public int OutsideCount { get; private set; }
    public ulong LastClassificationUsec { get; private set; }

    public void Initialize(PlayerBoard board, Node3D themeRoot)
    {
        Release();
        _root = themeRoot;
        if (_root == null) return;
        Cache(_root);
        _grace = 0.40;
        _dirty = true;
        SetProcess(HasReducedCandidates());
    }

    private void Cache(Node node)
    {
        if (node is UnitBase || node is SpecialEffect || node is CharacterBody3D || node is CanvasLayer) return;
        if (node is MeshInstance3D mesh) RegisterVisual(mesh);
        foreach (Node child in node.GetChildren()) Cache(child);
    }

    public void RegisterVisual(MeshInstance3D mesh)
    {
        if (mesh == null || _root == null || !(_root == mesh || _root.IsAncestorOf(mesh))) return;
        ulong id = mesh.GetInstanceId();
        if (!_entries.TryGetValue(id, out Entry entry))
        {
            entry = new Entry { Mesh = mesh, Baseline = mesh.LodBias };
            _entries.Add(id, entry);
            FullCount++;
        }
        entry.BoundsVerified = mesh.Mesh != null;
        if (mesh.Mesh != null)
            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                Material material = mesh.GetActiveMaterial(surface);
                for (int pass = 0; material != null && pass < 8; pass++, material = material.NextPass)
                    if (material is ShaderMaterial shader && !UndisplacedShaders.Contains(shader.Shader?.ResourcePath ?? ""))
                        entry.BoundsVerified = false;
            }
        entry.Bounds = mesh.GetAabb().Grow(0.02f);
        entry.MaximumLodError = GetMaximumLodError(mesh.Mesh);
        _dirty = true;
        SetProcess(HasReducedCandidates());
    }

    private bool HasReducedCandidates()
    {
        foreach (Entry entry in _entries.Values)
            if (entry.BoundsVerified && GodotObject.IsInstanceValid(entry.Mesh) && float.IsFinite(entry.MaximumLodError)) return true;
        return false;
    }

    private float GetMaximumLodError(Mesh mesh)
    {
        if (mesh is not ArrayMesh || mesh.ResourcePath.Length == 0) return float.PositiveInfinity;
        ulong id = mesh.GetInstanceId();
        if (_meshErrors.TryGetValue(id, out float cached)) return cached;
        float error = 0;
        bool hasLods = false;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var data = RenderingServer.MeshGetSurface(mesh.GetRid(), surface);
            if (!data.TryGetValue("lods", out Variant value)) continue;
            foreach (Variant lodValue in value.AsGodotArray())
            {
                var lod = lodValue.AsGodotDictionary();
                if (!lod.TryGetValue("edge_length", out Variant distance)) continue;
                error = Mathf.Max(error, distance.AsSingle());
                hasLods = true;
            }
        }
        // Imported edge_length is the cumulative simplifier error multiplied by mesh scale.
        error = hasLods && float.IsFinite(error) ? error : float.PositiveInfinity;
        _meshErrors[id] = error;
        return error;
    }

    public void SetBoardViewed(bool viewed)
    {
        if (_viewed == viewed) return;
        _viewed = viewed;
        _grace = 0.40;
        Restore();
        _dirty = true;
    }

    public void RefreshNow()
    {
        foreach (Entry entry in _entries.Values)
        {
            if (!GodotObject.IsInstanceValid(entry.Mesh)) continue;
            float owned = entry.Tier == Tier.Full ? entry.Baseline : Mathf.Min(entry.Baseline, PovRenderOptimizer.ReducedLodBias);
            if (!Mathf.IsEqualApprox(entry.Mesh.LodBias, owned)) entry.Baseline = entry.Mesh.LodBias;
            Apply(entry, Tier.Full);
        }
        _dirty = true;
    }

    public void Release()
    {
        Restore();
        _entries.Clear();
        _downgraded.Clear();
        _frustumValid = false;
        FullCount = ReducedCount = OutsideCount = 0;
        _meshErrors.Clear();
        _root = null;
        _camera = null;
        SetProcess(false);
    }

    public override void _Ready() => _cameraRegistry = CameraRegistry.Acquire(GetTree());

    public override void _ExitTree()
    {
        _cameraRegistry?.Release();
        _cameraRegistry = null;
        Release();
    }

    private void UpdateSharedViewMask()
    {
        _sharedViewMask = 0;
        var world = _camera.GetWorld3D();
        foreach (Camera3D camera in _cameraRegistry.Cameras)
        {
            if (!GodotObject.IsInstanceValid(camera) || camera == _camera || !camera.IsInsideTree() || !camera.Current) continue;
            if (camera.GetWorld3D() != world) continue;
            if (camera.GetViewport() is SubViewport viewport && viewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled) continue;
            _sharedViewMask |= camera.CullMask;
        }
    }

    private bool RequiresAnotherView(MeshInstance3D mesh) => (_sharedViewMask & mesh.Layers) != 0;

    private void Restore()
    {
        foreach (Entry entry in _entries.Values) Apply(entry, Tier.Full);
    }

    public override void _Process(double delta)
    {
        if (!_viewed || !GodotObject.IsInstanceValid(_root)) return;
        Camera3D camera = GetViewport()?.GetCamera3D();
        if (camera == null) { Restore(); _dirty = true; return; }
        Transform3D transform = camera.GetCameraTransform();
        Projection projection = camera.GetCameraProjection();
        Vector2 size = GetViewport().GetVisibleRect().Size;
        bool changed = camera != _camera || transform != _cameraTransform || projection != _projection || size != _viewportSize;
        _camera = camera; _cameraTransform = transform; _projection = projection; _viewportSize = size;
        _viewTransform = transform.AffineInverse();
        _orthographic = camera.Projection == Camera3D.ProjectionType.Orthogonal;
        _near = camera.Near;
        uint previousSharedMask = _sharedViewMask;
        UpdateSharedViewMask();
        changed |= previousSharedMask != _sharedViewMask;
        _stationaryTimer += delta;
        _grace = System.Math.Max(0, _grace - delta);
        if (_grace > 0) return;
        bool refreshAll = changed || _dirty;
        if (refreshAll)
        {
            CameraFrustumSnapshot.Shared.Refresh(camera);
            _frustumValid = CameraFrustumSnapshot.Shared.IsValid;
            if (_frustumValid)
                for (int i = 0; i < _planes.Length; i++) _planes[i] = CameraFrustumSnapshot.Shared.Planes[i];
        }
        ulong start = Time.GetTicksUsec();
        if (!refreshAll && _stationaryTimer < 0.10)
        {
            // Only downgraded meshes can need an immediate quality promotion.
            for (int i = _downgraded.Count - 1; i >= 0; i--)
            {
                Entry entry = _downgraded[i];
                if (!GodotObject.IsInstanceValid(entry.Mesh)) { RemoveInvalid(entry); continue; }
                if (entry.Mesh.GlobalTransform == entry.LastTransform
                    && entry.Mesh.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off
                    && !RequiresAnotherView(entry.Mesh)) continue;
                Reclassify(entry, camera, size, 0);
            }
            LastClassificationUsec = Time.GetTicksUsec() - start;
            return;
        }
        double elapsed = _stationaryTimer;
        _stationaryTimer = 0;
        _dirty = false;
        foreach (Entry entry in _entries.Values)
        {
            if (!GodotObject.IsInstanceValid(entry.Mesh)) { RemoveInvalid(entry); continue; }
            if (refreshAll || entry.PendingDemotion || entry.Mesh.GlobalTransform != entry.LastTransform
                || (entry.Tier != Tier.Full && (entry.Mesh.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off || RequiresAnotherView(entry.Mesh))))
                Reclassify(entry, camera, size, elapsed);
        }
        LastClassificationUsec = Time.GetTicksUsec() - start;
    }

    private void Reclassify(Entry entry, Camera3D camera, Vector2 size, double elapsed)
    {
        Tier desired = ClassifyBounds(entry, camera, size);
        entry.LastTransform = entry.Mesh.GlobalTransform;
        bool pending = desired != Tier.Full && desired != entry.Tier;
        if (!pending || !entry.PendingDemotion || entry.PendingTier != desired) entry.BelowThreshold = 0;
        entry.PendingDemotion = pending;
        entry.PendingTier = desired;
        if (desired == Tier.Full)
        {
            entry.BelowThreshold = 0;
            Apply(entry, Tier.Full);
        }
        else if (entry.PendingDemotion)
        {
            entry.BelowThreshold += elapsed;
            if (entry.BelowThreshold >= 0.25)
            {
                Apply(entry, desired);
                entry.PendingDemotion = false;
                entry.BelowThreshold = 0;
            }
        }
    }

    private void RemoveInvalid(Entry entry)
    {
        RemoveDowngraded(entry);
        if (!entry.Counted) return;
        entry.Counted = false;
        switch (entry.Tier) { case Tier.Full: FullCount--; break; case Tier.Reduced: ReducedCount--; break; default: OutsideCount--; break; }
    }

    private void RemoveDowngraded(Entry entry)
    {
        int index = entry.DowngradedIndex;
        if (index < 0) return;
        int last = _downgraded.Count - 1;
        Entry moved = _downgraded[last];
        _downgraded[index] = moved;
        moved.DowngradedIndex = index;
        _downgraded.RemoveAt(last);
        entry.DowngradedIndex = -1;
    }

    private Tier ClassifyBounds(Entry entry, Camera3D camera, Vector2 size)
    {
        MeshInstance3D mesh = entry.Mesh;
        if (!_frustumValid || mesh.Mesh == null || size.X <= 0 || size.Y <= 0) return Tier.Full;
        if (!entry.BoundsVerified || RequiresAnotherView(mesh)) return Tier.Full;
        Aabb bounds = entry.Bounds;
        Transform3D world = mesh.GlobalTransform;
        Vector3 center = world * bounds.GetCenter();
        Vector3 half = bounds.Size * 0.5f;
        Vector3 hx = world.Basis.X * half.X, hy = world.Basis.Y * half.Y, hz = world.Basis.Z * half.Z;
        float nearest = float.MaxValue;
        Vector2 min = new(float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue);
        Transform3D view = _viewTransform;
        for (int i = 0; i < 8; i++)
        {
            Vector3 point = world * bounds.GetEndpoint(i);
            _corners[i] = point;
            float depth = -(view * point).Z;
            nearest = Mathf.Min(nearest, depth);
        }
        // Near-plane clipping uncertainty, including camera-inside, always keeps full quality.
        if (nearest <= _near * 1.01f) return Tier.Full;
        float margin = 32f * nearest / Mathf.Max(size.Y * Mathf.Abs(_projection.Y.Y), 0.001f);
        if (_orthographic) margin = 32f / Mathf.Max(size.Y * Mathf.Abs(_projection.Y.Y), 0.001f);
        bool fullyInside = true;
        for (int planeIndex = 0; planeIndex < _planes.Length; planeIndex++)
        {
            Plane plane = _planes[planeIndex];
            float radius = Mathf.Abs(plane.Normal.Dot(hx)) + Mathf.Abs(plane.Normal.Dot(hy)) + Mathf.Abs(plane.Normal.Dot(hz));
            float distance = plane.DistanceTo(center);
            // Godot frustum planes face outwards.
            if (distance - radius > margin)
                return mesh.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off ? Tier.Outside : Tier.Full;
            if (distance + radius > 0) fullyInside = false;
        }
        if (fullyInside) return Tier.Full;
        // Budget the worst native imported LOD, even if the renderer selects a finer level.
        if (mesh.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) return Tier.Full;
        float error = entry.MaximumLodError;
        if (error < 0 || !float.IsFinite(error)) return Tier.Full;
        float scale = Mathf.Sqrt(world.Basis.X.LengthSquared() + world.Basis.Y.LengthSquared() + world.Basis.Z.LengthSquared());
        float pixels = error * scale * size.Y * Mathf.Abs(_projection.Y.Y) * 0.5f;
        if (!_orthographic) pixels /= nearest;
        if (pixels > 0.5f) return Tier.Full;
        foreach (Vector3 point in _corners)
        {
            Vector2 projected = camera.UnprojectPosition(point);
            min = min.Min(projected); max = max.Max(projected);
        }
        Vector2 extent = max - min;
        float area = extent.X * extent.Y;
        if (area <= 0.001f) return Tier.Full;
        Vector2 visible = max.Min(size) - min.Max(Vector2.Zero);
        float coverage = Mathf.Max(visible.X, 0) * Mathf.Max(visible.Y, 0) / area;
        return coverage < (entry.Tier == Tier.Reduced ? 0.95f : 0.85f) ? Tier.Reduced : Tier.Full;
    }

    private void Apply(Entry entry, Tier tier)
    {
        if (tier == Tier.Full)
        {
            entry.PendingDemotion = false;
            entry.BelowThreshold = 0;
        }
        if (!GodotObject.IsInstanceValid(entry.Mesh)) { RemoveInvalid(entry); return; }
        float previous = entry.Tier == Tier.Full ? entry.Baseline : Mathf.Min(entry.Baseline, PovRenderOptimizer.ReducedLodBias);
        // A newer settings writer takes precedence over our captured baseline.
        if (!Mathf.IsEqualApprox(entry.Mesh.LodBias, previous)) entry.Baseline = entry.Mesh.LodBias;
        float bias = tier == Tier.Full ? entry.Baseline : Mathf.Min(entry.Baseline, PovRenderOptimizer.ReducedLodBias);
        if (!Mathf.IsEqualApprox(entry.Mesh.LodBias, bias)) entry.Mesh.LodBias = bias;
        if (entry.Tier != tier)
        {
            switch (entry.Tier) { case Tier.Full: FullCount--; break; case Tier.Reduced: ReducedCount--; break; default: OutsideCount--; break; }
            switch (tier) { case Tier.Full: FullCount++; break; case Tier.Reduced: ReducedCount++; break; default: OutsideCount++; break; }
            if (tier == Tier.Full) RemoveDowngraded(entry);
            else if (entry.Tier == Tier.Full)
            {
                entry.DowngradedIndex = _downgraded.Count;
                _downgraded.Add(entry);
            }
        }
        entry.Tier = tier;
    }
}
