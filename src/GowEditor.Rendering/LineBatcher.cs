using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace GowEditor.Rendering;

/// Shared line shader cache - all LineBatchers use the same shader
public static class LineShaderCache
{
    private static ShaderProgram? _shader;
    private static readonly object _lock = new();

    public static ShaderProgram GetShader()
    {
        if (_shader != null) return _shader;
        lock (_lock)
        {
            // Create shader inline to ensure consistency with LineBatcher's vertex layout
            // Attributes: location 0 = position (vec3), location 1 = color (vec4)
            _shader ??= new ShaderProgram(
                @"#version 330 core
                layout(location = 0) in vec3 aPosition;
                layout(location = 1) in vec4 aColor;
                uniform mat4 uProjection;
                uniform mat4 uView;
                uniform mat4 uModel;
                out vec4 vColor;
                void main() {
                    gl_Position = uProjection * uView * uModel * vec4(aPosition, 1.0);
                    vColor = aColor;
                }",
                @"#version 330 core
                in vec4 vColor;
                out vec4 FragColor;
                void main() {
                    FragColor = vColor;
                }"
            );
        }
        return _shader;
    }

}

/// Batches line rendering for debug visualizations (normals, bounds, etc.)
/// Optimized with shared shader and pre-allocated buffers.
public class LineBatcher : IDisposable
{
    private List<LineVertex> _vertices = new();
    private int _vao;
    private int _vbo;
    private bool _initialized;
    private bool _dirty = true;
    private int _uploadedCount;

    // Pre-allocated buffers to avoid per-frame allocations
    private float[] _vertexBuffer = Array.Empty<float>();
    private int _gpuBufferCapacity = 0;

    private struct LineVertex
    {
        public Vector3 Position;
        public Vector4 Color;

        public LineVertex(Vector3 position, Vector4 color)
        {
            Position = position;
            Color = color;
        }
    }

    public LineBatcher()
    {
        Initialize();
    }

    private void Initialize()
    {
        GL.GenVertexArrays(1, out _vao);
        GL.GenBuffers(1, out _vbo);

        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);

        // Position attribute (location = 0)
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 7 * sizeof(float), 0);

        // Color attribute (location = 1) - matches line.vert shader
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 7 * sizeof(float), 3 * sizeof(float));

        GL.BindVertexArray(0);
        _initialized = true;
    }

    public void AddLine(Vector3 start, Vector3 end, Color4 color)
    {
        _vertices.Add(new LineVertex(start, new Vector4(color.R, color.G, color.B, color.A)));
        _vertices.Add(new LineVertex(end, new Vector4(color.R, color.G, color.B, color.A)));
        _dirty = true;
    }

    public void AddLine(Vector3 start, Vector3 end, Vector4 color)
    {
        _vertices.Add(new LineVertex(start, color));
        _vertices.Add(new LineVertex(end, color));
        _dirty = true;
    }

    public void AddBox(Vector3 min, Vector3 max, Vector4 color)
    {
        // Bottom face
        AddLine(new Vector3(min.X, min.Y, min.Z), new Vector3(max.X, min.Y, min.Z), color);
        AddLine(new Vector3(max.X, min.Y, min.Z), new Vector3(max.X, min.Y, max.Z), color);
        AddLine(new Vector3(max.X, min.Y, max.Z), new Vector3(min.X, min.Y, max.Z), color);
        AddLine(new Vector3(min.X, min.Y, max.Z), new Vector3(min.X, min.Y, min.Z), color);

        // Top face
        AddLine(new Vector3(min.X, max.Y, min.Z), new Vector3(max.X, max.Y, min.Z), color);
        AddLine(new Vector3(max.X, max.Y, min.Z), new Vector3(max.X, max.Y, max.Z), color);
        AddLine(new Vector3(max.X, max.Y, max.Z), new Vector3(min.X, max.Y, max.Z), color);
        AddLine(new Vector3(min.X, max.Y, max.Z), new Vector3(min.X, max.Y, min.Z), color);

        // Vertical edges
        AddLine(new Vector3(min.X, min.Y, min.Z), new Vector3(min.X, max.Y, min.Z), color);
        AddLine(new Vector3(max.X, min.Y, min.Z), new Vector3(max.X, max.Y, min.Z), color);
        AddLine(new Vector3(max.X, min.Y, max.Z), new Vector3(max.X, max.Y, max.Z), color);
        AddLine(new Vector3(min.X, min.Y, max.Z), new Vector3(min.X, max.Y, max.Z), color);
    }

    public void AddBox(Vector3 min, Vector3 max, Color4 color)
    {
        AddBox(min, max, new Vector4(color.R, color.G, color.B, color.A));
    }

    public void AddCube(Vector3 center, float halfSize, Color4 color)
    {
        AddBox(
            center - new Vector3(halfSize, halfSize, halfSize),
            center + new Vector3(halfSize, halfSize, halfSize),
            color);
    }

    public void AddSphere(Vector3 center, float radius, Color4 color, int segments = 16)
    {
        AddSphere(center, radius, new Vector4(color.R, color.G, color.B, color.A), segments);
    }

    public void AddSphere(Vector3 center, float radius, Vector4 color, int segments = 16)
    {
        float angleStep = MathF.PI * 2.0f / segments;

        for (int plane = 0; plane < 3; plane++)
        {
            for (int i = 0; i < segments; i++)
            {
                float angle1 = i * angleStep;
                float angle2 = (i + 1) * angleStep;

                Vector3 p1, p2;
                switch (plane)
                {
                    case 0: // XY plane
                        p1 = center + new Vector3(MathF.Cos(angle1) * radius, MathF.Sin(angle1) * radius, 0);
                        p2 = center + new Vector3(MathF.Cos(angle2) * radius, MathF.Sin(angle2) * radius, 0);
                        break;
                    case 1: // XZ plane
                        p1 = center + new Vector3(MathF.Cos(angle1) * radius, 0, MathF.Sin(angle1) * radius);
                        p2 = center + new Vector3(MathF.Cos(angle2) * radius, 0, MathF.Sin(angle2) * radius);
                        break;
                    default: // YZ plane
                        p1 = center + new Vector3(0, MathF.Cos(angle1) * radius, MathF.Sin(angle1) * radius);
                        p2 = center + new Vector3(0, MathF.Cos(angle2) * radius, MathF.Sin(angle2) * radius);
                        break;
                }

                AddLine(p1, p2, color);
            }
        }
    }

    public void AddCross(Vector3 center, float size, Color4 color)
    {
        AddCross(center, size, new Vector4(color.R, color.G, color.B, color.A));
    }

    public void AddCross(Vector3 center, float size, Vector4 color)
    {
        AddLine(center - new Vector3(size, 0, 0), center + new Vector3(size, 0, 0), color);
        AddLine(center - new Vector3(0, size, 0), center + new Vector3(0, size, 0), color);
        AddLine(center - new Vector3(0, 0, size), center + new Vector3(0, 0, size), color);
    }

    public void AddAxes(Vector3 origin, float length)
    {
        AddLine(origin, origin + new Vector3(length, 0, 0), new Color4(1.0f, 0.0f, 0.0f, 1.0f));
        AddLine(origin, origin + new Vector3(0, length, 0), new Color4(0.0f, 1.0f, 0.0f, 1.0f));
        AddLine(origin, origin + new Vector3(0, 0, length), new Color4(0.0f, 0.0f, 1.0f, 1.0f));
    }

    public void AddAxes(Matrix4 transform, float length)
    {
        var origin = transform.ExtractTranslation();
        var xAxis = new Vector3(transform.M11, transform.M12, transform.M13).Normalized();
        var yAxis = new Vector3(transform.M21, transform.M22, transform.M23).Normalized();
        var zAxis = new Vector3(transform.M31, transform.M32, transform.M33).Normalized();

        AddLine(origin, origin + xAxis * length, new Color4(1.0f, 0.0f, 0.0f, 1.0f));
        AddLine(origin, origin + yAxis * length, new Color4(0.0f, 1.0f, 0.0f, 1.0f));
        AddLine(origin, origin + zAxis * length, new Color4(0.0f, 0.0f, 1.0f, 1.0f));
    }

    public void AddCircle(Vector3 center, Vector3 normal, float radius, Color4 color, int segments = 32)
    {
        var tangent = Vector3.Cross(normal, Vector3.UnitY);
        if (tangent.LengthSquared < 0.01f)
            tangent = Vector3.Cross(normal, Vector3.UnitZ);
        tangent.Normalize();

        var bitangent = Vector3.Cross(normal, tangent).Normalized();

        for (int i = 0; i < segments; i++)
        {
            float angle1 = (float)i / segments * MathHelper.TwoPi;
            float angle2 = (float)(i + 1) / segments * MathHelper.TwoPi;

            var p1 = center + (MathF.Cos(angle1) * tangent + MathF.Sin(angle1) * bitangent) * radius;
            var p2 = center + (MathF.Cos(angle2) * tangent + MathF.Sin(angle2) * bitangent) * radius;

            AddLine(p1, p2, color);
        }
    }

    public void Render(Matrix4 projection, Matrix4 view, Matrix4 model)
    {
        if (_vertices.Count == 0 || !_initialized) return;

        // Upload data if dirty, using pre-allocated buffers
        if (_dirty)
        {
            int requiredSize = _vertices.Count * 7;

            // Grow CPU buffer if needed (doubling strategy)
            if (_vertexBuffer.Length < requiredSize)
            {
                int newSize = Math.Max(requiredSize, Math.Max(1024, _vertexBuffer.Length * 2));
                _vertexBuffer = new float[newSize];
            }

            // Fill buffer
            int i = 0;
            foreach (var vertex in _vertices)
            {
                _vertexBuffer[i++] = vertex.Position.X;
                _vertexBuffer[i++] = vertex.Position.Y;
                _vertexBuffer[i++] = vertex.Position.Z;
                _vertexBuffer[i++] = vertex.Color.X;
                _vertexBuffer[i++] = vertex.Color.Y;
                _vertexBuffer[i++] = vertex.Color.Z;
                _vertexBuffer[i++] = vertex.Color.W;
            }

            GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);

            // Grow GPU buffer if needed
            if (requiredSize > _gpuBufferCapacity)
            {
                _gpuBufferCapacity = Math.Max(requiredSize, Math.Max(1024, _gpuBufferCapacity * 2));
                GL.BufferData(BufferTarget.ArrayBuffer, _gpuBufferCapacity * sizeof(float),
                    IntPtr.Zero, BufferUsageHint.DynamicDraw);
            }

            // Update only the used portion
            GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero,
                requiredSize * sizeof(float), _vertexBuffer);

            _uploadedCount = _vertices.Count;
            _dirty = false;
        }

        // Use shared line shader
        var shader = LineShaderCache.GetShader();
        shader.Use();
        shader.SetMatrix4("uProjection", projection);
        shader.SetMatrix4("uView", view);
        shader.SetMatrix4("uModel", model);

        // Draw lines
        GL.BindVertexArray(_vao);
        GL.DrawArrays(PrimitiveType.Lines, 0, _uploadedCount);
        GL.BindVertexArray(0);
    }

    public void Clear()
    {
        _vertices.Clear();
        _dirty = true;
    }

    public void Dispose()
    {
        if (_initialized)
        {
            GL.DeleteVertexArray(_vao);
            GL.DeleteBuffer(_vbo);
        }
        GC.SuppressFinalize(this);
    }
}
