using OpenTK.Mathematics;
using ImGuiNET;

namespace GowEditor.Systems;

/// Editor camera with orbit controls. Each editor tab gets its own instance.
public class EditorCamera
{
    private Vector3 _target = Vector3.Zero;
    private float _distance = 500f;
    private float _yaw = 45f;
    private float _pitch = 30f;
    private float _fov = 60f;
    private float _nearPlane = 1f;
    private float _farPlane = 100000f;

    public Vector3 Target
    {
        get => _target;
        set => _target = value;
    }

    public float Distance
    {
        get => _distance;
        set => _distance = Math.Max(1f, value);
    }

    public float Yaw
    {
        get => _yaw;
        set => _yaw = value % 360f;
    }

    public float Pitch
    {
        get => _pitch;
        set => _pitch = Math.Clamp(value, -89f, 89f);
    }

    public float Fov
    {
        get => _fov;
        set => _fov = Math.Clamp(value, 10f, 120f);
    }

    public float NearPlane
    {
        get => _nearPlane;
        set => _nearPlane = Math.Max(0.01f, value);
    }

    public float FarPlane
    {
        get => _farPlane;
        set => _farPlane = Math.Max(_nearPlane + 1f, value);
    }

    public Vector3 GetPosition()
    {
        float yawRad = MathHelper.DegreesToRadians(_yaw);
        float pitchRad = MathHelper.DegreesToRadians(_pitch);

        float x = _distance * MathF.Cos(pitchRad) * MathF.Sin(yawRad);
        float y = _distance * MathF.Sin(pitchRad);
        float z = _distance * MathF.Cos(pitchRad) * MathF.Cos(yawRad);

        return _target + new Vector3(x, y, z);
    }

    public Vector3 GetForward()
    {
        return Vector3.Normalize(_target - GetPosition());
    }

    public Vector3 GetRight()
    {
        return Vector3.Normalize(Vector3.Cross(GetForward(), Vector3.UnitY));
    }

    public Vector3 GetUp()
    {
        return Vector3.Normalize(Vector3.Cross(GetRight(), GetForward()));
    }

    public Matrix4 GetViewMatrix()
    {
        return Matrix4.LookAt(GetPosition(), _target, Vector3.UnitY);
    }

    public Matrix4 GetProjectionMatrix(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return Matrix4.Identity;

        float aspect = (float)width / height;
        return Matrix4.CreatePerspectiveFieldOfView(
            MathHelper.DegreesToRadians(_fov),
            aspect,
            _nearPlane,
            _farPlane);
    }

    public void Rotate(float deltaYaw, float deltaPitch)
    {
        _yaw += deltaYaw;
        _pitch = Math.Clamp(_pitch + deltaPitch, -89f, 89f);
    }

    public void Pan(float deltaX, float deltaY)
    {
        float panSpeed = _distance * 0.001f;
        Vector3 right = GetRight();
        Vector3 up = GetUp();

        _target -= right * deltaX * panSpeed;
        _target += up * deltaY * panSpeed;
    }

    public void Zoom(float delta)
    {
        float zoomSpeed = _distance * 0.1f;
        _distance = Math.Max(1f, _distance - delta * zoomSpeed);
    }

    public void FitToBounds(Vector3 min, Vector3 max, float fillPercentage = 0.8f, float minDistance = 50f)
    {
        Vector3 center = (min + max) * 0.5f;
        Vector3 size = max - min;
        float maxExtent = Math.Max(Math.Max(size.X, size.Y), size.Z);

        float fovRad = MathHelper.DegreesToRadians(_fov);
        float requiredDistance = (maxExtent * 0.5f) / MathF.Tan(fovRad * 0.5f);

        _target = center;
        _distance = Math.Max(minDistance, requiredDistance / fillPercentage);
    }

    /// Handle camera input from ImGui IO
    /// Returns true if input was handled
    public bool HandleInput(ImGuiIOPtr io, bool isHovered)
    {
        if (!isHovered) return false;

        bool handled = false;

        if (ImGui.IsMouseDown(ImGuiMouseButton.Right))
        {
            Rotate(-io.MouseDelta.X * 0.5f, io.MouseDelta.Y * 0.5f);
            handled = true;
        }

        bool shiftHeld = ImGui.IsKeyDown(ImGuiKey.LeftShift) || ImGui.IsKeyDown(ImGuiKey.RightShift);
        if (ImGui.IsMouseDown(ImGuiMouseButton.Middle) ||
            (ImGui.IsMouseDown(ImGuiMouseButton.Left) && shiftHeld))
        {
            Pan(io.MouseDelta.X, io.MouseDelta.Y);
            handled = true;
        }

        if (io.MouseWheel != 0)
        {
            Zoom(io.MouseWheel);
            handled = true;
        }

        return handled;
    }

    /// Get ray from screen coordinates
    public (Vector3 Origin, Vector3 Direction) ScreenToRay(int screenX, int screenY, int viewportWidth, int viewportHeight)
    {
        Matrix4 view = GetViewMatrix();
        Matrix4 projection = GetProjectionMatrix(viewportWidth, viewportHeight);
        Matrix4 viewProjection = view * projection;
        Matrix4 inverse = viewProjection.Inverted();

        float ndcX = (2.0f * screenX / viewportWidth) - 1.0f;
        float ndcY = 1.0f - (2.0f * screenY / viewportHeight);

        Vector4 nearPoint = new Vector4(ndcX, ndcY, -1f, 1f) * inverse;
        Vector4 farPoint = new Vector4(ndcX, ndcY, 1f, 1f) * inverse;

        nearPoint /= nearPoint.W;
        farPoint /= farPoint.W;

        Vector3 origin = nearPoint.Xyz;
        Vector3 direction = Vector3.Normalize(farPoint.Xyz - origin);

        return (origin, direction);
    }
}
