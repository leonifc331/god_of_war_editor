using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;

namespace GowEditor;

/// Headless WAD importer for debugging mesh parsing
class HeadlessImporter
{
    public static void Run()
    {
        Console.WriteLine("=== God of War Headless Importer ===");
        Console.WriteLine();

        // Enable ALL debug flags for verbose output
        DebugFlags.EnableAll = true;
        DebugFlags.WadLoading = true;

        var wadsDir = Environment.GetEnvironmentVariable("GOW_GAME_PATH");

        if (string.IsNullOrEmpty(wadsDir))
        {
            Console.WriteLine("ERROR: GOW_GAME_PATH environment variable not set");
            return;
        }

        if (!Directory.Exists(wadsDir))
        {
            Console.WriteLine($"ERROR: WADs directory not found: {wadsDir}");
            return;
        }

        var project = new Project();
        var log = LogContext.Root;

        Console.WriteLine($"Created project");
        Console.WriteLine();

        var wadFiles = Directory.GetFiles(wadsDir, "*.WAD");
        Console.WriteLine($"Found {wadFiles.Length} WAD files");
        Console.WriteLine();

        // Import all WAD files
        int meshCount = 0;
        for (int i = 0; i < wadFiles.Length; i++)
        {
            var wadPath = wadFiles[i];
            var wadFileName = Path.GetFileName(wadPath);

            Console.WriteLine($"======== [{i + 1}/{wadFiles.Length}] {wadFileName} ========");

            try
            {
                var packageFile = new DiskPackageFile(wadPath);
                var importer = new WadImporter(log.Sub(wadFileName), packageFile);
                var wad = importer.Import();
                project.AddWadFile(wad);

                Console.WriteLine($"Imported {wadFileName} ({packageFile.Length:N0} bytes, {wad.NamespaceCount} resources)");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR importing {wadPath}: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
            }

            Console.WriteLine();

            // Stop after first few meshes for analysis
            var currentMeshCount = project.GetAllResources().Count(r => r is GowMesh);
            if (currentMeshCount > meshCount && currentMeshCount >= 5)
            {
                Console.WriteLine($"===== STOPPING AFTER {currentMeshCount} MESHES FOR ANALYSIS =====");
                break;
            }
            meshCount = currentMeshCount;
        }

        Console.WriteLine();
        Console.WriteLine("========================================");
        Console.WriteLine("IMPORT SUMMARY");
        Console.WriteLine("========================================");

        // Analyze imported meshes
        var meshes = project.GetAllResources().OfType<GowMesh>().ToList();
        var models = project.GetAllResources().OfType<GowModel>().ToList();

        Console.WriteLine($"Total meshes: {meshes.Count}");
        Console.WriteLine($"Total models: {models.Count}");
        Console.WriteLine();

        // Analyze first 5 meshes in detail
        Console.WriteLine("========================================");
        Console.WriteLine("DETAILED MESH ANALYSIS (First 5)");
        Console.WriteLine("========================================");

        for (int i = 0; i < Math.Min(5, meshes.Count); i++)
        {
            var mesh = meshes[i];
            Console.WriteLine();
            Console.WriteLine($"--- MESH {i + 1}: {mesh.Metadata.Name} ---");
            Console.WriteLine($"  ID: {mesh.Id}");

            if (mesh.MeshData != null)
            {
                Console.WriteLine($"  Parts: {mesh.MeshData.Parts.Length}");

                int totalVerts = 0;
                int totalIndices = 0;
                int vertsWithSkip = 0;
                int totalObjects = 0;

                foreach (var part in mesh.MeshData.Parts)
                {
                    Console.WriteLine($"    Part: {part.Groups.Length} groups");

                    foreach (var group in part.Groups)
                    {
                        Console.WriteLine($"      Group: {group.Primitives.Length} primitives");
                        totalObjects += group.Primitives.Length;

                        foreach (var obj in group.Primitives)
                        {
                            totalVerts += obj.Vertices.Length;
                            totalIndices += obj.Indices.Length;
                            vertsWithSkip += obj.Vertices.Count(v => v.Skip);

                            Console.WriteLine($"        Object: {obj.Vertices.Length} verts, {obj.Indices.Length} indices");
                            Console.WriteLine($"          Verts with Skip flag: {obj.Vertices.Count(v => v.Skip)}");
                            Console.WriteLine($"          Triangles: {obj.Indices.Length / 3}");

                            // Show first few vertices
                            Console.WriteLine($"          First 5 vertices:");
                            for (int v = 0; v < Math.Min(5, obj.Vertices.Length); v++)
                            {
                                var vert = obj.Vertices[v];
                                Console.WriteLine($"            [{v}] Pos:{vert.Position} J1:{vert.JointIndex1} J2:{vert.JointIndex2} W:{vert.Weight:F2} Skip:{vert.Skip}");
                            }

                            // Show first few indices
                            Console.WriteLine($"          First 15 indices (5 triangles):");
                            for (int idx = 0; idx < Math.Min(15, obj.Indices.Length); idx += 3)
                            {
                                if (idx + 2 < obj.Indices.Length)
                                {
                                    Console.WriteLine($"            Triangle: [{obj.Indices[idx]}, {obj.Indices[idx + 1]}, {obj.Indices[idx + 2]}]");
                                }
                            }
                        }
                    }
                }

                Console.WriteLine($"  TOTALS: {totalObjects} objects, {totalVerts} verts, {totalIndices} indices, {vertsWithSkip} with skip flag");
                Console.WriteLine($"  Percentage with skip: {(totalVerts > 0 ? (vertsWithSkip * 100.0 / totalVerts) : 0):F1}%");
            }
            else
            {
                Console.WriteLine($"  MeshData is NULL!");
            }
        }

        // Analyze models
        if (models.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("========================================");
            Console.WriteLine("DETAILED MODEL ANALYSIS (First 5)");
            Console.WriteLine("========================================");

            for (int i = 0; i < Math.Min(5, models.Count); i++)
            {
                var model = models[i];
                Console.WriteLine();
                Console.WriteLine($"--- MODEL {i + 1}: {model.Metadata.Name} ---");
                Console.WriteLine($"  ID: {model.Id}");
                Console.WriteLine($"  Mesh Refs: {model.Meshes.Count}");
                Console.WriteLine($"  Material Refs: {model.Materials.Count}");

                for (int j = 0; j < model.Meshes.Count; j++)
                {
                    var meshRef = model.Meshes[j];
                    var referencedMesh = meshRef;
                    if (referencedMesh != null)
                    {
                        Console.WriteLine($"    Mesh[{j}]: {referencedMesh.Metadata.Name} (ID: {referencedMesh.Id})");
                    }
                    else
                    {
                        Console.WriteLine($"    Mesh[{j}]: UNRESOLVED");
                    }
                }

                for (int j = 0; j < model.Materials.Count; j++)
                {
                    var matRef = model.Materials[j];
                    var referencedMat = matRef;
                    if (referencedMat != null)
                    {
                        Console.WriteLine($"    Material[{j}]: {referencedMat.Metadata.Name}");
                    }
                    else
                    {
                        Console.WriteLine($"    Material[{j}]: UNRESOLVED");
                    }
                }
            }
        }

        // Save any new strings discovered during import
        TwkHasher.SaveNewStrings();

        Console.WriteLine();
        Console.WriteLine("========================================");
        Console.WriteLine("Import complete - exiting");
        Console.WriteLine("========================================");
    }
}
