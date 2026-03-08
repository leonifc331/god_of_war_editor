using GowEditor.Systems.Scene;
using OpenTK.Mathematics;

namespace GowEditor.Systems;

/// Result of a pick operation
public struct PickResult
{
    public ISceneObject? Object { get; init; }
    public Vector3 HitPoint { get; init; }
    public float Distance { get; init; }
    public bool HasHit => Object != null;
}

/// Handles ray casting for object selection in an editor scene.
public class PickerSystem
{
    private Vector3? _lastRayOrigin;
    private Vector3? _lastRayDirection;

    /// Pick object at screen coordinates
    public PickResult Pick(EditorScene scene, EditorCamera camera, int screenX, int screenY, int viewportWidth, int viewportHeight)
    {
        var (origin, direction) = camera.ScreenToRay(screenX, screenY, viewportWidth, viewportHeight);
        _lastRayOrigin = origin;
        _lastRayDirection = direction;

        return PickRay(scene, origin, direction);
    }

    /// Pick object using a ray
    public PickResult PickRay(EditorScene scene, Vector3 rayOrigin, Vector3 rayDirection)
    {
        var hitObject = scene.Pick(rayOrigin, rayDirection);

        if (hitObject != null)
        {
            var distance = hitObject.RayIntersect(rayOrigin, rayDirection);
            if (distance.HasValue)
            {
                return new PickResult
                {
                    Object = hitObject,
                    HitPoint = rayOrigin + rayDirection * distance.Value,
                    Distance = distance.Value
                };
            }
        }

        return new PickResult
        {
            Object = null,
            HitPoint = Vector3.Zero,
            Distance = 0
        };
    }

}
