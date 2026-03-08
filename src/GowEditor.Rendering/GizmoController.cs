using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using GowEditor.Rendering.Core;

namespace GowEditor.Rendering;

public class GizmoController : IDisposable
{
    private LineBatcher _lineBatcher = new();

    public GizmoMode Mode { get; set; } = GizmoMode.Translate;
    public bool IsDragging { get; private set; }

    private GizmoAxis _activeAxis = GizmoAxis.None;
    private GizmoAxis _hoveredAxis = GizmoAxis.None;

    private Vector3 _gizmoOrigin;
    private Vector3 _dragPrevPoint;
    private float _dragPrevAngle;

    private const float SCREEN_SIZE_FACTOR = 0.08f;
    private const float AXIS_PICK_THRESHOLD = 0.15f;
    private const float CIRCLE_PICK_TOLERANCE = 0.12f;
    private const int CIRCLE_SEGMENTS = 32;

    public float GetGizmoSize(Vector3 gizmoPos, Vector3 cameraPos)
        => (gizmoPos - cameraPos).Length * SCREEN_SIZE_FACTOR;

    public GizmoAxis PickAxis(Vector3 rayOrigin, Vector3 rayDir, Vector3 gizmoPos, Vector3 cameraPos)
    {
        if (Mode == GizmoMode.None) return GizmoAxis.None;

        float size = GetGizmoSize(gizmoPos, cameraPos);
        float threshold = size * AXIS_PICK_THRESHOLD;

        if (Mode == GizmoMode.Translate || Mode == GizmoMode.Scale)
        {
            return PickAxisLines(rayOrigin, rayDir, gizmoPos, size, threshold);
        }
        else if (Mode == GizmoMode.Rotate)
        {
            return PickAxisCircles(rayOrigin, rayDir, gizmoPos, size, cameraPos);
        }

        return GizmoAxis.None;
    }

    private GizmoAxis PickAxisLines(Vector3 rayOrigin, Vector3 rayDir, Vector3 gizmoPos, float size, float threshold)
    {
        float bestDist = float.MaxValue;
        GizmoAxis bestAxis = GizmoAxis.None;

        var axes = new (Vector3 dir, GizmoAxis axis)[]
        {
            (Vector3.UnitX, GizmoAxis.X),
            (Vector3.UnitY, GizmoAxis.Y),
            (Vector3.UnitZ, GizmoAxis.Z)
        };

        foreach (var (dir, axis) in axes)
        {
            var lineEnd = gizmoPos + dir * size;
            float? hit = MeshPicker.RayLineIntersection(rayOrigin, rayDir, gizmoPos, lineEnd, threshold);
            if (hit.HasValue && hit.Value < bestDist)
            {
                bestDist = hit.Value;
                bestAxis = axis;
            }
        }

        return bestAxis;
    }

    private GizmoAxis PickAxisCircles(Vector3 rayOrigin, Vector3 rayDir, Vector3 gizmoPos, float size, Vector3 cameraPos)
    {
        float radius = size * 0.8f;
        float tolerance = size * CIRCLE_PICK_TOLERANCE;
        float bestDist = float.MaxValue;
        GizmoAxis bestAxis = GizmoAxis.None;

        var normals = new (Vector3 normal, GizmoAxis axis)[]
        {
            (Vector3.UnitX, GizmoAxis.X),
            (Vector3.UnitY, GizmoAxis.Y),
            (Vector3.UnitZ, GizmoAxis.Z)
        };

        foreach (var (normal, axis) in normals)
        {
            float? hitDist = RayCircleIntersection(rayOrigin, rayDir, gizmoPos, normal, radius, tolerance);
            if (hitDist.HasValue && hitDist.Value < bestDist)
            {
                bestDist = hitDist.Value;
                bestAxis = axis;
            }
        }

        return bestAxis;
    }

    private static float? RayCircleIntersection(Vector3 rayOrigin, Vector3 rayDir, Vector3 center, Vector3 normal, float radius, float tolerance)
    {
        float denom = Vector3.Dot(rayDir, normal);
        if (MathF.Abs(denom) < 1e-6f) return null;

        float t = Vector3.Dot(center - rayOrigin, normal) / denom;
        if (t < 0) return null;

        var hitPoint = rayOrigin + rayDir * t;
        float distFromCenter = (hitPoint - center).Length;

        if (MathF.Abs(distFromCenter - radius) <= tolerance)
            return t;

        return null;
    }

    public bool TryBeginDrag(Vector3 rayOrigin, Vector3 rayDir, Vector3 gizmoPos, Vector3 cameraPos)
    {
        if (Mode == GizmoMode.None) return false;

        var axis = PickAxis(rayOrigin, rayDir, gizmoPos, cameraPos);
        if (axis == GizmoAxis.None) return false;

        _activeAxis = axis;
        _gizmoOrigin = gizmoPos;
        IsDragging = true;

        if (Mode == GizmoMode.Translate || Mode == GizmoMode.Scale)
        {
            _dragPrevPoint = ProjectPointOnAxis(rayOrigin, rayDir, gizmoPos, GetAxisDirection(axis));
        }
        else if (Mode == GizmoMode.Rotate)
        {
            _dragPrevAngle = CalculateAngleOnPlane(rayOrigin, rayDir, gizmoPos, GetAxisDirection(axis));
        }

        return true;
    }

    public GizmoDragResult UpdateDrag(Vector3 rayOrigin, Vector3 rayDir, Vector3 cameraPos)
    {
        var result = new GizmoDragResult
        {
            IsActive = IsDragging,
            Mode = Mode,
            Axis = _activeAxis
        };

        if (!IsDragging) return result;

        var axisDir = GetAxisDirection(_activeAxis);

        if (Mode == GizmoMode.Translate || Mode == GizmoMode.Scale)
        {
            var currentPoint = ProjectPointOnAxis(rayOrigin, rayDir, _gizmoOrigin, axisDir);
            var delta = currentPoint - _dragPrevPoint;
            result.TranslationDelta = delta;
            _dragPrevPoint = currentPoint;
            _gizmoOrigin += delta;
        }
        else if (Mode == GizmoMode.Rotate)
        {
            float currentAngle = CalculateAngleOnPlane(rayOrigin, rayDir, _gizmoOrigin, axisDir);
            float delta = currentAngle - _dragPrevAngle;

            // Handle angle wrapping
            if (delta > MathF.PI) delta -= MathF.Tau;
            else if (delta < -MathF.PI) delta += MathF.Tau;

            result.RotationDeltaRadians = delta;
            _dragPrevAngle = currentAngle;
        }

        return result;
    }

    public void EndDrag()
    {
        IsDragging = false;
        _activeAxis = GizmoAxis.None;
    }

    public void UpdateHover(Vector3 rayOrigin, Vector3 rayDir, Vector3 gizmoPos, Vector3 cameraPos)
    {
        if (IsDragging) return;
        _hoveredAxis = PickAxis(rayOrigin, rayDir, gizmoPos, cameraPos);
    }

    private static Vector3 ProjectPointOnAxis(Vector3 rayOrigin, Vector3 rayDir, Vector3 axisOrigin, Vector3 axisDir)
    {
        var w0 = rayOrigin - axisOrigin;

        float a = Vector3.Dot(rayDir, rayDir);
        float b = Vector3.Dot(rayDir, axisDir);
        float c = Vector3.Dot(axisDir, axisDir);
        float d = Vector3.Dot(rayDir, w0);
        float e = Vector3.Dot(axisDir, w0);

        float denom = a * c - b * b;
        if (MathF.Abs(denom) < 1e-6f)
            return axisOrigin;

        float tAxis = (a * e - b * d) / denom;
        return axisOrigin + axisDir * tAxis;
    }

    private static float CalculateAngleOnPlane(Vector3 rayOrigin, Vector3 rayDir, Vector3 center, Vector3 normal)
    {
        float denom = Vector3.Dot(rayDir, normal);
        if (MathF.Abs(denom) < 1e-6f) return 0f;

        float t = Vector3.Dot(center - rayOrigin, normal) / denom;
        var hitPoint = rayOrigin + rayDir * t;
        var offset = hitPoint - center;

        // Build tangent/bitangent on the plane
        var tangent = Vector3.Cross(normal, Vector3.UnitY);
        if (tangent.LengthSquared < 0.01f)
            tangent = Vector3.Cross(normal, Vector3.UnitZ);
        tangent.Normalize();
        var bitangent = Vector3.Cross(normal, tangent);
        bitangent.Normalize();

        return MathF.Atan2(Vector3.Dot(offset, bitangent), Vector3.Dot(offset, tangent));
    }

    private static Vector3 GetAxisDirection(GizmoAxis axis) => axis switch
    {
        GizmoAxis.X => Vector3.UnitX,
        GizmoAxis.Y => Vector3.UnitY,
        GizmoAxis.Z => Vector3.UnitZ,
        _ => Vector3.Zero
    };

    public void Render(Vector3 gizmoPos, Vector3 cameraPos, Matrix4 view, Matrix4 projection)
    {
        if (Mode == GizmoMode.None) return;

        _lineBatcher.Clear();

        float size = GetGizmoSize(gizmoPos, cameraPos);

        switch (Mode)
        {
            case GizmoMode.Translate:
                RenderTranslationGizmo(gizmoPos, size);
                break;
            case GizmoMode.Rotate:
                RenderRotationGizmo(gizmoPos, size);
                break;
            case GizmoMode.Scale:
                RenderScaleGizmo(gizmoPos, size);
                break;
        }

        GL.Disable(EnableCap.DepthTest);
        _lineBatcher.Render(projection, view, Matrix4.Identity);
        GL.Enable(EnableCap.DepthTest);
    }

    private Color4 GetAxisColor(GizmoAxis axis, Color4 baseColor)
    {
        bool isActive = IsDragging && _activeAxis == axis;
        bool isHovered = !IsDragging && _hoveredAxis == axis;

        if (isActive)
            return new Color4(1.0f, 1.0f, 0.0f, 1.0f); // Yellow when dragging
        if (isHovered)
            return new Color4(
                MathHelper.Clamp(baseColor.R + 0.4f, 0, 1),
                MathHelper.Clamp(baseColor.G + 0.4f, 0, 1),
                MathHelper.Clamp(baseColor.B + 0.4f, 0, 1),
                1.0f);
        return baseColor;
    }

    private void RenderTranslationGizmo(Vector3 origin, float size)
    {
        var redColor = GetAxisColor(GizmoAxis.X, Color4.Red);
        var greenColor = GetAxisColor(GizmoAxis.Y, Color4.Green);
        var blueColor = GetAxisColor(GizmoAxis.Z, Color4.Blue);

        _lineBatcher.AddLine(origin, origin + Vector3.UnitX * size, redColor);
        _lineBatcher.AddLine(origin, origin + Vector3.UnitY * size, greenColor);
        _lineBatcher.AddLine(origin, origin + Vector3.UnitZ * size, blueColor);

        DrawArrowTip(origin + Vector3.UnitX * size, Vector3.UnitX, size, redColor);
        DrawArrowTip(origin + Vector3.UnitY * size, Vector3.UnitY, size, greenColor);
        DrawArrowTip(origin + Vector3.UnitZ * size, Vector3.UnitZ, size, blueColor);
    }

    private void RenderRotationGizmo(Vector3 origin, float size)
    {
        float radius = size * 0.8f;

        var redColor = GetAxisColor(GizmoAxis.X, Color4.Red);
        var greenColor = GetAxisColor(GizmoAxis.Y, Color4.Green);
        var blueColor = GetAxisColor(GizmoAxis.Z, Color4.Blue);

        _lineBatcher.AddCircle(origin, Vector3.UnitX, radius, redColor, CIRCLE_SEGMENTS);
        _lineBatcher.AddCircle(origin, Vector3.UnitY, radius, greenColor, CIRCLE_SEGMENTS);
        _lineBatcher.AddCircle(origin, Vector3.UnitZ, radius, blueColor, CIRCLE_SEGMENTS);
    }

    private void RenderScaleGizmo(Vector3 origin, float size)
    {
        float cubeHalf = size * 0.15f / 2f;

        var redColor = GetAxisColor(GizmoAxis.X, Color4.Red);
        var greenColor = GetAxisColor(GizmoAxis.Y, Color4.Green);
        var blueColor = GetAxisColor(GizmoAxis.Z, Color4.Blue);

        _lineBatcher.AddLine(origin, origin + Vector3.UnitX * size, redColor);
        _lineBatcher.AddLine(origin, origin + Vector3.UnitY * size, greenColor);
        _lineBatcher.AddLine(origin, origin + Vector3.UnitZ * size, blueColor);

        _lineBatcher.AddCube(origin + Vector3.UnitX * size, cubeHalf, redColor);
        _lineBatcher.AddCube(origin + Vector3.UnitY * size, cubeHalf, greenColor);
        _lineBatcher.AddCube(origin + Vector3.UnitZ * size, cubeHalf, blueColor);

        _lineBatcher.AddCube(origin, cubeHalf * 0.7f, Color4.White);
    }

    private void DrawArrowTip(Vector3 position, Vector3 direction, float size, Color4 color)
    {
        float tipSize = size * 0.2f;
        var perpendicular1 = Vector3.Cross(direction, Vector3.UnitY);
        if (perpendicular1.LengthSquared < 0.01f)
            perpendicular1 = Vector3.Cross(direction, Vector3.UnitZ);
        perpendicular1.Normalize();

        var perpendicular2 = Vector3.Cross(direction, perpendicular1).Normalized();

        var base1 = position - direction * tipSize + perpendicular1 * tipSize * 0.3f;
        var base2 = position - direction * tipSize - perpendicular1 * tipSize * 0.3f;
        var base3 = position - direction * tipSize + perpendicular2 * tipSize * 0.3f;
        var base4 = position - direction * tipSize - perpendicular2 * tipSize * 0.3f;

        _lineBatcher.AddLine(position, base1, color);
        _lineBatcher.AddLine(position, base2, color);
        _lineBatcher.AddLine(position, base3, color);
        _lineBatcher.AddLine(position, base4, color);
    }

    public void Dispose()
    {
        _lineBatcher?.Dispose();
        GC.SuppressFinalize(this);
    }
}
