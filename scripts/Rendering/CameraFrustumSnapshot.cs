using Godot;

public sealed class CameraFrustumSnapshot
{
    public static CameraFrustumSnapshot Shared { get; } = new();

    private Camera3D _camera;
    private ulong _cameraId;
    private Transform3D _transform;
    private Projection _projection;
    private Vector2 _viewportSize;

    public Plane[] Planes { get; } = new Plane[6];
    public bool IsValid { get; private set; }
    public Transform3D Transform => _transform;
    public Projection Projection => _projection;
    public Vector2 ViewportSize => _viewportSize;
    public Camera3D Camera => _camera;

    public bool Refresh(Camera3D camera)
    {
        if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
        {
            IsValid = false;
            _camera = null;
            _cameraId = 0;
            return false;
        }

        ulong id = camera.GetInstanceId();
        Transform3D transform = camera.GetCameraTransform();
        Projection projection = camera.GetCameraProjection();
        Vector2 vpSize = camera.GetViewport()?.GetVisibleRect().Size ?? Vector2.Zero;

        if (IsValid && id == _cameraId && transform == _transform && projection == _projection && vpSize == _viewportSize)
            return true;

        var nativePlanes = camera.GetFrustum();
        using var nativeArray = (Godot.Collections.Array)nativePlanes;
        if (nativePlanes == null || nativePlanes.Count < 6)
        {
            IsValid = false;
            _camera = null;
            return false;
        }

        for (int i = 0; i < 6; i++) Planes[i] = nativePlanes[i];
        _camera = camera;
        _cameraId = id;
        _transform = transform;
        _projection = projection;
        _viewportSize = vpSize;
        IsValid = true;
        return true;
    }

    public bool IsSphereVisible(Vector3 center, float radius)
    {
        if (!IsValid) return true;
        for (int i = 0; i < 6; i++)
        {
            if (Planes[i].DistanceTo(center) > radius) return false;
        }
        return true;
    }

    public void Invalidate()
    {
        IsValid = false;
        _camera = null;
        _cameraId = 0;
    }
}
