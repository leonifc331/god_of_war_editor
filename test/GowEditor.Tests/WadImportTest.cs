using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class WadImportTest(ITestOutputHelper output)
{
    [Fact]
    public void ImportWadAndReportStats()
    {
        using var _ = TestParseLog.For("ImportWadAndReportStats");
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        output.WriteLine($"Imported WAD: {wadFile.Metadata.Name}");
        output.WriteLine($"Resources in namespace: {wadFile.NamespaceCount}");

        int meshes = 0, textures = 0, materials = 0, models = 0, prototypes = 0, instances = 0;

        foreach (var resource in wadFile.NamespaceResources)
        {
            switch (resource)
            {
                case GowMesh: meshes++; break;
                case GowTexture: textures++; break;
                case GowMaterial: materials++; break;
                case GowModel: models++; break;
                case GowGameObjectPrototype: prototypes++; break;
                case GowGameObjectInstance: instances++; break;
            }
        }

        output.WriteLine($"  Meshes: {meshes}");
        output.WriteLine($"  Textures: {textures}");
        output.WriteLine($"  Materials: {materials}");
        output.WriteLine($"  Models: {models}");
        output.WriteLine($"  Prototypes: {prototypes}");
        output.WriteLine($"  Instances: {instances}");

        output.WriteLine("\n--- Texture Names in Namespace ---");
        foreach (var tex in wadFile.NamespaceResources.OfType<GowTexture>().Take(10))
        {
            output.WriteLine($"  '{tex.Metadata.Name}'");
        }

        output.WriteLine("\n--- Material Texture References ---");
        foreach (var mat in wadFile.NamespaceResources.OfType<GowMaterial>().Take(5))
        {
            output.WriteLine($"  {mat.Metadata.Name}:");
            for (int i = 0; i < mat.MatData.Layers.Length; i++)
            {
                var layerTexName = mat.MatData.Layers[i].Texture;
                var resolved = mat.Textures.Count > i ? mat.Textures[i] : null;
                output.WriteLine($"    Layer[{i}] Texture='{layerTexName}' -> Resolved={resolved?.Metadata.Name ?? "NULL"}");
            }
        }

        Assert.True(wadFile.NamespaceCount > 0, "WAD should have resources");
    }
}
