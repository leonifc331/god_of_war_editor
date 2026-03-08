namespace GowEditor.Serialization;

/// Centralized debug flag configuration for controlling debug output
public static class DebugFlags
{
    /// Enable debug output for MESH parsing (DMA/VIF, vertex extraction, etc.)
    public static bool MeshParsing { get; set; } = false;

    /// Enable debug output for texture reference resolution
    public static bool TextureReferences { get; set; } = false;

    /// Enable debug output for material reference resolution
    public static bool MaterialReferences { get; set; } = false;

    /// Enable debug output for model reference resolution
    public static bool ModelReferences { get; set; } = false;

    /// Enable debug output for WAD resource lookup priority system
    public static bool ResourceLookup { get; set; } = false;

    /// Enable debug output for WAD file loading and tag parsing
    public static bool WadLoading { get; set; } = false;

    /// Enable debug output for buffer visualization (BufStack operations)
    public static bool BufferVisualization { get; set; } = false;

    /// Enable debug output for resource import operations
    public static bool ResourceImport { get; set; } = false;

    /// Enable debug output for DMA/VIF packet parsing
    public static bool DmaVifParsing { get; set; } = false;

    /// Enable debug output for animation parsing
    public static bool AnimParsing { get; set; } = true;

    /// Enable all debug flags (useful for comprehensive debugging)
    public static bool EnableAll
    {
        set
        {
            MeshParsing = value;
            TextureReferences = value;
            MaterialReferences = value;
            ModelReferences = value;
            ResourceLookup = value;
            WadLoading = value;
            BufferVisualization = value;
            ResourceImport = value;
            DmaVifParsing = value;
            AnimParsing = value;
        }
    }

    /// Helper method to write debug output with category prefix
    public static void Write(string category, bool flag, string message)
    {
        if (flag)
        {
            Console.WriteLine($"[{category}] {message}");
        }
    }
}
