using GowEditor.Rendering;
using OpenTK.Mathematics;

namespace GowEditor.Systems.Scene;

/// Represents an object that can be rendered in the editor scene.
public interface ISceneObject
{
    /// Unique identifier for this scene object
    Guid Id { get; }

    /// Display name for UI
    string Name { get; }

    /// World transform matrix
    Matrix4 Transform { get; set; }

    /// Whether this object is visible
    bool Visible { get; set; }

    /// Whether this object is selected
    bool Selected { get; set; }

    /// Get axis-aligned bounding box in world space
    (Vector3 Min, Vector3 Max)? GetWorldBounds();

    /// Check if a ray intersects this object
    /// Returns distance along ray if hit, null otherwise
    float? RayIntersect(Vector3 rayOrigin, Vector3 rayDirection);
}

/// Scene object that can be rendered with meshes
public interface IRenderableSceneObject : ISceneObject
{
    /// Collect draw calls into the DrawCallCollector for proper GOW rendering.
    void CollectDrawCalls(DrawCallCollector collector, MeshRenderer meshRenderer, TextureManager textureManager);
}
