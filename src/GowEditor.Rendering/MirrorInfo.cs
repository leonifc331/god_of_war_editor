using OpenTK.Mathematics;

namespace GowEditor.Rendering;

/// Represents a mirror surface for stencil-based reflection rendering.
/// Holds collected draw calls for the mirror geometry and reflection matrix.
public class MirrorSurface
{
    /// Draw calls for the mirror surface geometry.
    /// These are rendered to stencil buffer to mask reflection area.
    public List<DrawCall> DrawCalls { get; } = new();

    /// Reflection matrix for this mirror surface.
    /// Transforms the view matrix to render reflected scene.
    public Matrix4 ReflectionMatrix { get; set; }

    /// Mirror plane equation: ax + by + cz + d = 0
    /// Used for clip plane to cull objects behind mirror.
    public Vector4 PlaneEquation { get; set; }

    /// Resource ID of the mirror (for debugging/identification).
    public Guid MirrorId { get; set; }

    /// Original transform matrix of the mirror surface.
    /// Used for debug visualization.
    public Matrix4 Transform { get; set; }

    /// Create a MirrorSurface from a transform matrix.
    /// The mirror plane normal is extracted from the Y-axis of the transform (per GOW tPortal::Test).
    public static MirrorSurface FromTransform(Matrix4 transform, Guid mirrorId)
    {
        var planeEquation = MirrorInfo.PlaneFromTransform(transform);
        var reflectionMatrix = MirrorInfo.CalculateReflectionMatrix(planeEquation);

        return new MirrorSurface
        {
            PlaneEquation = planeEquation,
            ReflectionMatrix = reflectionMatrix,
            MirrorId = mirrorId,
            Transform = transform
        };
    }

}

/// Represents a mirror/portal surface for reflection rendering.
/// Mirrors are detected via script-applied flags on game objects.
///
/// GOW2 tPortal structure (48 bytes):
/// +0x00 VUVec4  m_vPortalPlane   // Mirror plane equation
/// +0x10 VUVec4  m_vToPortal      // Vector to portal center
/// +0x20 renGROB *m_pGROB         // Graphics object
/// +0x24 BOOL    m_bBlur          // Blur effect enabled
/// +0x28 BOOL    m_bNoUserObjects // Exclude user objects from reflection
public class MirrorInfo
{
    /// Mirror plane equation: ax + by + cz + d = 0
    /// where (a,b,c) is the plane normal and d is the distance from origin.
    public Vector4 PlaneEquation { get; set; }

    /// Vector from camera to portal center (used for view determination).
    public Vector3 ToPortal { get; set; }

    /// Resource ID of the mirror surface geometry.
    public Guid SurfaceResourceId { get; set; }

    /// Pre-calculated reflection matrix for this mirror.
    public Matrix4 ReflectionMatrix { get; private set; }

    /// Whether to apply blur effect to reflection.
    public bool BlurEnabled { get; set; }

    /// Whether to exclude user-controlled objects from reflection.
    public bool ExcludeUserObjects { get; set; }

    /// Extract plane equation from a transform matrix.
    /// GOW uses Y-axis (up vector, row 1) as the mirror plane normal.
    /// This makes sense for floor mirrors where the surface faces up.
    public static Vector4 PlaneFromTransform(Matrix4 transform)
    {
        // Mirror plane normal is the Y-axis of the transform (up direction)
        // GOW tPortal::Test loads from offset 0x10 which is row 1 (Y-axis)
        var normal = new Vector3(transform.M21, transform.M22, transform.M23);
        normal.Normalize();

        // Plane distance from origin: d = -dot(normal, point_on_plane)
        var position = new Vector3(transform.M41, transform.M42, transform.M43);
        float d = -Vector3.Dot(normal, position);

        return new Vector4(normal.X, normal.Y, normal.Z, d);
    }

    /// Calculate the reflection matrix for a given plane.
    /// This matrix reflects points across the plane.
    ///
    /// For plane equation ax + by + cz + d = 0, reflection matrix is:
    ///
    /// Column-vector convention (M * v) - translation in 4th column:
    /// | 1-2a²  -2ab   -2ac   -2da |
    /// | -2ab   1-2b²  -2bc   -2db |
    /// | -2ac   -2bc   1-2c²  -2dc |
    /// |   0      0      0      1  |
    ///
    /// OpenTK Matrix4 stores in row-major order but the shader uses column-vector
    /// multiplication (M * v), so we need translation in the 4th column (M14, M24, M34).
    public static Matrix4 CalculateReflectionMatrix(Vector4 plane)
    {
        var n = new Vector3(plane.X, plane.Y, plane.Z);
        n.Normalize();
        float d = plane.W;

        float a = n.X;
        float b = n.Y;
        float c = n.Z;

        // OpenTK Matrix4(row0, row1, row2, row3) constructor
        // For column-vector convention: translation goes in 4th column (element index 3 of each row)
        return new Matrix4(
            new Vector4(1 - 2*a*a, -2*a*b,     -2*a*c,     -2*d*a),  // Row 0, with translation X
            new Vector4(-2*a*b,    1 - 2*b*b,  -2*b*c,     -2*d*b),  // Row 1, with translation Y
            new Vector4(-2*a*c,    -2*b*c,     1 - 2*c*c,  -2*d*c),  // Row 2, with translation Z
            new Vector4(0,         0,          0,          1)        // Row 3
        );
    }

}
