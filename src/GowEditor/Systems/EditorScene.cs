using GowEditor.Systems.Scene;
using OpenTK.Mathematics;

namespace GowEditor.Systems;

/// Manages the scene graph for an editor tab.
/// Contains all objects to be rendered and provides selection/picking support.
public class EditorScene : IDisposable
{
    private readonly List<ISceneObject> _objects = new();
    private readonly Dictionary<Guid, ISceneObject> _objectsById = new();
    private EditorGrid? _grid;

    public EditorGrid? Grid => _grid;

    public void AddObject(ISceneObject obj)
    {
        _objects.Add(obj);
        _objectsById[obj.Id] = obj;
    }

    public void Reset()
    {
        foreach (var obj in _objects)
        {
            if (obj is IDisposable disposable)
                disposable.Dispose();
        }
        _objects.Clear();
        _objectsById.Clear();
        _grid = null;
    }

    public void AddEditorGrid(float gridSize = 100f, int divisions = 20, float axisLength = 1000f)
    {
        _grid = new EditorGrid(gridSize, divisions, axisLength);
    }

    public void Select(ISceneObject obj)
    {
        ClearSelection();
        obj.Selected = true;
    }

    public void ClearSelection()
    {
        foreach (var obj in _objects)
        {
            obj.Selected = false;
        }
    }

    public IEnumerable<ISceneObject> GetSelectedObjects()
    {
        return _objects.Where(o => o.Selected);
    }

    public IEnumerable<ISceneObject> GetVisibleObjects()
    {
        return _objects.Where(o => o.Visible);
    }

    /// Calculate bounds containing all visible objects
    public (Vector3 Min, Vector3 Max)? GetVisibleBounds()
    {
        Vector3? min = null;
        Vector3? max = null;

        foreach (var obj in GetVisibleObjects())
        {
            var bounds = obj.GetWorldBounds();
            if (bounds.HasValue)
            {
                if (min == null)
                {
                    min = bounds.Value.Min;
                    max = bounds.Value.Max;
                }
                else
                {
                    min = Vector3.ComponentMin(min.Value, bounds.Value.Min);
                    max = Vector3.ComponentMax(max!.Value, bounds.Value.Max);
                }
            }
        }

        return min.HasValue ? (min.Value, max!.Value) : null;
    }

    /// Calculate bounds containing selected objects
    public (Vector3 Min, Vector3 Max)? GetSelectedBounds()
    {
        Vector3? min = null;
        Vector3? max = null;

        foreach (var obj in GetSelectedObjects())
        {
            var bounds = obj.GetWorldBounds();
            if (bounds.HasValue)
            {
                if (min == null)
                {
                    min = bounds.Value.Min;
                    max = bounds.Value.Max;
                }
                else
                {
                    min = Vector3.ComponentMin(min.Value, bounds.Value.Min);
                    max = Vector3.ComponentMax(max!.Value, bounds.Value.Max);
                }
            }
        }

        return min.HasValue ? (min.Value, max!.Value) : null;
    }

    /// Pick object at screen coordinates using ray casting
    public ISceneObject? Pick(Vector3 rayOrigin, Vector3 rayDirection)
    {
        ISceneObject? closest = null;
        float closestDist = float.MaxValue;

        foreach (var obj in GetVisibleObjects())
        {
            var dist = obj.RayIntersect(rayOrigin, rayDirection);
            if (dist.HasValue && dist.Value < closestDist)
            {
                closestDist = dist.Value;
                closest = obj;
            }
        }

        return closest;
    }

    public void Dispose()
    {
        Reset();
        _grid?.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// Editor grid with world axes
public class EditorGrid : IDisposable
{
    private Rendering.LineBatcher? _lineBatcher;
    private bool _initialized;

    public float GridSize { get; }
    public int Divisions { get; }
    public float AxisLength { get; }

    public EditorGrid(float gridSize = 100f, int divisions = 20, float axisLength = 1000f)
    {
        GridSize = gridSize;
        Divisions = divisions;
        AxisLength = axisLength;
    }

    public void Render(Matrix4 projection, Matrix4 view)
    {
        if (!_initialized)
        {
            Initialize();
        }

        _lineBatcher?.Render(projection, view, Matrix4.Identity);
    }

    private void Initialize()
    {
        _lineBatcher = new Rendering.LineBatcher();

        float halfSize = GridSize * Divisions / 2.0f;

        var majorColor = new Color4(0.5f, 0.5f, 0.5f, 1.0f);
        var minorColor = new Color4(0.3f, 0.3f, 0.3f, 1.0f);

        for (int i = -Divisions / 2; i <= Divisions / 2; i++)
        {
            var pos = i * GridSize;
            var color = (i == 0) ? majorColor : minorColor;

            _lineBatcher.AddLine(
                new Vector3(pos, 0, -halfSize),
                new Vector3(pos, 0, halfSize),
                color
            );

            _lineBatcher.AddLine(
                new Vector3(-halfSize, 0, pos),
                new Vector3(halfSize, 0, pos),
                color
            );
        }

        _lineBatcher.AddLine(Vector3.Zero, new Vector3(AxisLength, 0, 0), new Color4(1.0f, 0.0f, 0.0f, 1.0f));
        _lineBatcher.AddLine(Vector3.Zero, new Vector3(0, AxisLength, 0), new Color4(0.0f, 1.0f, 0.0f, 1.0f));
        _lineBatcher.AddLine(Vector3.Zero, new Vector3(0, 0, AxisLength), new Color4(0.0f, 0.0f, 1.0f, 1.0f));

        _initialized = true;
    }

    public void Dispose()
    {
        _lineBatcher?.Dispose();
        GC.SuppressFinalize(this);
    }
}
