using GowEditor.Core.Resources;
using GowEditor.Rendering;
using OpenTK.Mathematics;

namespace GowEditor.Systems.Scene;

/// Scene object that renders a GowModel
public class ModelSceneObject : IRenderableSceneObject
{
    private readonly GowModel _model;
    private Vector3? _cachedBoundsMin;
    private Vector3? _cachedBoundsMax;

    public Guid Id { get; }
    public string Name { get; }
    public Matrix4 Transform { get; set; } = Matrix4.Identity;
    public bool Visible { get; set; } = true;
    public bool Selected { get; set; }

    public GowModel Model => _model;

    public ModelSceneObject(GowModel model)
    {
        _model = model;
        Id = model.Id;
        Name = model.Metadata.Name;
    }

    public (Vector3 Min, Vector3 Max)? GetWorldBounds()
    {
        if (!_cachedBoundsMin.HasValue)
        {
            CalculateBounds();
        }

        if (!_cachedBoundsMin.HasValue) return null;

        var localMin = _cachedBoundsMin.Value;
        var localMax = _cachedBoundsMax!.Value;

        var corners = new Vector3[]
        {
            new(localMin.X, localMin.Y, localMin.Z),
            new(localMax.X, localMin.Y, localMin.Z),
            new(localMin.X, localMax.Y, localMin.Z),
            new(localMax.X, localMax.Y, localMin.Z),
            new(localMin.X, localMin.Y, localMax.Z),
            new(localMax.X, localMin.Y, localMax.Z),
            new(localMin.X, localMax.Y, localMax.Z),
            new(localMax.X, localMax.Y, localMax.Z),
        };

        var worldMin = new Vector3(float.MaxValue);
        var worldMax = new Vector3(float.MinValue);

        foreach (var corner in corners)
        {
            var worldCorner = Vector3.TransformPosition(corner, Transform);
            worldMin = Vector3.ComponentMin(worldMin, worldCorner);
            worldMax = Vector3.ComponentMax(worldMax, worldCorner);
        }

        return (worldMin, worldMax);
    }

    private void CalculateBounds()
    {
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        bool hasData = false;

        foreach (var mesh in _model.Meshes)
        {
            if (mesh?.MeshData?.Parts == null) continue;

            foreach (var part in mesh.MeshData.Parts)
            {
                foreach (var group in part.Groups)
                {
                    foreach (var prim in group.Primitives)
                    {
                        foreach (var vert in prim.Vertices)
                        {
                            var pos = new Vector3(vert.Position.X, vert.Position.Y, vert.Position.Z);
                            min = Vector3.ComponentMin(min, pos);
                            max = Vector3.ComponentMax(max, pos);
                            hasData = true;
                        }
                    }
                }
            }
        }

        if (hasData)
        {
            _cachedBoundsMin = min;
            _cachedBoundsMax = max;
        }
    }

    public float? RayIntersect(Vector3 rayOrigin, Vector3 rayDirection)
    {
        var bounds = GetWorldBounds();
        if (!bounds.HasValue) return null;

        if (!MeshPicker.RayAABBIntersection(rayOrigin, rayDirection, bounds.Value.Min, bounds.Value.Max).HasValue)
            return null;

        return MeshPicker.RayModelIntersection(rayOrigin, rayDirection, _model, Transform, skeleton: null);
    }

    public void CollectDrawCalls(DrawCallCollector collector, MeshRenderer meshRenderer, TextureManager textureManager)
    {
        collector.AddModelSimple(_model, Transform, meshRenderer, textureManager);
    }
}
