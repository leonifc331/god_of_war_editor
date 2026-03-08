using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using System.Numerics;
using Xunit;

namespace GowEditor.Tests;

public class WadExportTest
{
    private static (WadFile wad, byte[] originalBytes) ImportWad(PackageFile packageFile)
    {
        byte[] originalBytes;
        using (var stream = packageFile.OpenRead())
        {
            originalBytes = new byte[packageFile.Length];
            stream.ReadExactly(originalBytes);
        }
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wad = importer.Import();
        return (wad, originalBytes);
    }

    private static byte[] ExportWad(WadFile wad)
    {
        var log = LogContext.Root.Sub("export");
        var ctx = new WadExportContext { Log = log, Wad = wad };
        ctx.CollectDependencies(wad.NamespaceResources);
        ctx.ValidateAgainstWad();

        if (ctx.HasErrors)
        {
            foreach (var issue in ctx.Issues)
                Console.WriteLine($"  {issue.Severity}: {issue.Message}");
            throw new Exception("Export validation failed");
        }

        var exporter = new WadExporter(ctx);
        return exporter.ExportToBytes();
    }

    [Fact]
    public void RoundTripIsIdentical()
    {
        using var _ = TestParseLog.For("RoundTripIsIdentical");
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var (wad, originalBytes) = ImportWad(packageFile);
        var exportedBytes = ExportWad(wad);

        Assert.Equal(originalBytes.Length, exportedBytes.Length);

        int firstDiff = -1;
        for (int i = 0; i < originalBytes.Length; i++)
        {
            if (originalBytes[i] != exportedBytes[i])
            {
                firstDiff = i;
                break;
            }
        }

        if (firstDiff >= 0)
        {
            PrintDiffContext(originalBytes, exportedBytes, firstDiff);
        }

        Assert.True(firstDiff < 0, $"First difference at offset 0x{firstDiff:X8}");
    }

    [Fact]
    public void MaterialModificationPersists()
    {
        using var _ = TestParseLog.For("MaterialModificationPersists");
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var (wad, _) = ImportWad(packageFile);

        var material = wad.NamespaceResources.OfType<GowMaterial>().FirstOrDefault();
        if (material == null)
        {
            // No materials — nothing to test
            return;
        }

        var newColor = new Vector3(1.0f, 0.0f, 0.0f);
        material.MatData.m_AmbientDiffuseSpecCoeff = newColor;
        material.Metadata.IsDirty = true;

        var exportedBytes = ExportWad(wad);

        var tempPath = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(tempPath, exportedBytes);
            using var _reimport = TestParseLog.Disabled();
            var reimportedPkg = new DiskPackageFile(tempPath);
            var (reimportedWad, _) = ImportWad(reimportedPkg);

            var reimportedMat = reimportedWad.NamespaceResources.OfType<GowMaterial>()
                .FirstOrDefault(m => m.Metadata.Name == material.Metadata.Name);
            Assert.NotNull(reimportedMat);

            var reimportedColor = reimportedMat.MatData.m_AmbientDiffuseSpecCoeff;
            Assert.True(
                Math.Abs(reimportedColor.X - newColor.X) < 0.0001f &&
                Math.Abs(reimportedColor.Y - newColor.Y) < 0.0001f &&
                Math.Abs(reimportedColor.Z - newColor.Z) < 0.0001f,
                "Material color did not persist after export/reimport");
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void InstanceTransformModificationPersists()
    {
        using var _ = TestParseLog.For("InstanceTransformModificationPersists");
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var (wad, _) = ImportWad(packageFile);

        var instance = wad.NamespaceResources.OfType<GowGameObjectInstance>().FirstOrDefault();
        if (instance == null)
        {
            // No instances — nothing to test
            return;
        }

        var originalPos = instance.InstanceData.LocalPosition;
        var newPos = new Vector4(100.0f, 200.0f, 300.0f, originalPos.W);
        instance.InstanceData.LocalPosition = newPos;
        instance.UpdateTransform();
        instance.Metadata.IsDirty = true;

        var exportedBytes = ExportWad(wad);

        var tempPath = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(tempPath, exportedBytes);
            using var _reimport = TestParseLog.Disabled();
            var reimportedPkg = new DiskPackageFile(tempPath);
            var (reimportedWad, _) = ImportWad(reimportedPkg);

            var reimportedInst = reimportedWad.NamespaceResources.OfType<GowGameObjectInstance>()
                .FirstOrDefault(i => i.Metadata.Name == instance.Metadata.Name);
            Assert.NotNull(reimportedInst);

            var reimportedPos = reimportedInst.InstanceData.LocalPosition;
            Assert.True(
                Math.Abs(reimportedPos.X - newPos.X) < 0.0001f &&
                Math.Abs(reimportedPos.Y - newPos.Y) < 0.0001f &&
                Math.Abs(reimportedPos.Z - newPos.Z) < 0.0001f,
                "Instance position did not persist after export/reimport");
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void AllWadsBytePerfectExport()
    {
        using var _ = TestParseLog.Disabled();
        TwkHasher.Initialize();

        var allWads = TestGameFiles.AllWads();
        int passed = 0, failed = 0;

        foreach (var wadPkg in allWads)
        {
            try
            {
                byte[] originalBytes;
                using (var s = wadPkg.OpenRead()) { originalBytes = new byte[wadPkg.Length]; s.ReadExactly(originalBytes); }
                var log = LogContext.Root.Sub(wadPkg.Name);
                var importer = new WadImporter(log, wadPkg);
                var wad = importer.Import();

                var exportedBytes = ExportWad(wad);

                if (originalBytes.Length != exportedBytes.Length)
                {
                    Console.WriteLine($"FAIL {wadPkg.Name}: size {originalBytes.Length}->{exportedBytes.Length}");
                    failed++;
                    continue;
                }

                int firstDiff = -1;
                for (int i = 0; i < originalBytes.Length; i++)
                {
                    if (originalBytes[i] != exportedBytes[i]) { firstDiff = i; break; }
                }

                if (firstDiff < 0)
                    passed++;
                else
                {
                    Console.WriteLine($"FAIL {wadPkg.Name}: first diff at 0x{firstDiff:X8}");
                    failed++;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR {wadPkg.Name}: {ex.Message}");
                failed++;
            }
        }

        Console.WriteLine($"Results: {passed} passed, {failed} failed out of {allWads.Count}");
        Assert.Equal(0, failed);
    }

    private static void PrintDiffContext(byte[] original, byte[] exported, int offset)
    {
        int start = Math.Max(0, offset - 16);
        int end = Math.Min(Math.Min(original.Length, exported.Length), offset + 32);

        Console.Write($"  Context around 0x{offset:X8}: Original: ");
        for (int i = start; i < end && i < original.Length; i++)
        {
            if (i == offset) Console.Write("[");
            Console.Write($"{original[i]:X2}");
            if (i == offset) Console.Write("]");
            Console.Write(" ");
        }
        Console.WriteLine();

        Console.Write("  Exported: ");
        for (int i = start; i < end && i < exported.Length; i++)
        {
            if (i == offset) Console.Write("[");
            Console.Write($"{exported[i]:X2}");
            if (i == offset) Console.Write("]");
            Console.Write(" ");
        }
        Console.WriteLine();
    }
}
