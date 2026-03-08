using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class ServerContextRoundTripTest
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

    private static List<GowServerContext> GetServerContexts(WadFile wad) =>
        wad.NamespaceResources.OfType<GowServerContext>().ToList();

    [Fact]
    public void ServerContextsAreParsed()
    {
        using var _ = TestParseLog.For("ServerContextsAreParsed");
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var (wad, _) = ImportWad(packageFile);
        var serverContexts = GetServerContexts(wad);

        Assert.True(serverContexts.Count > 0, "No server contexts found (expected ~20 per WAD)");

        bool allValid = true;
        foreach (var svrCtx in serverContexts)
        {
            var p = svrCtx.ParmData;
            bool valid = p.MaxClients == p.MaxConnections
                && (p.Magic & 0x80000000) != 0
                && p.Padding04 == 0;
            if (!valid) allValid = false;
        }

        Assert.True(allValid, "Some server contexts are invalid");
    }

    [Fact]
    public void BytePerfectRoundTrip()
    {
        using var _ = TestParseLog.For("BytePerfectRoundTrip");
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var (wad, originalBytes) = ImportWad(packageFile);

        var exportedBytes = ExportWad(wad);

        Assert.Equal(originalBytes.Length, exportedBytes.Length);

        int firstDiff = -1;
        for (int i = 0; i < originalBytes.Length; i++)
        {
            if (originalBytes[i] != exportedBytes[i]) { firstDiff = i; break; }
        }

        Assert.True(firstDiff < 0, $"First difference at offset 0x{firstDiff:X8}");
    }

    [Fact]
    public void MaxClientsModificationPersists()
    {
        using var _ = TestParseLog.For("MaxClientsModificationPersists");
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var (wad, _) = ImportWad(packageFile);
        var serverContexts = GetServerContexts(wad);

        var target = serverContexts.FirstOrDefault(s => s.ParmData.MaxClients > 0);
        if (target == null) return; // No suitable context — nothing to test

        uint originalMaxClients = target.ParmData.MaxClients;
        uint newMaxClients = originalMaxClients + 42;

        target.ParmData.MaxClients = newMaxClients;
        target.ParmData.MaxConnections = newMaxClients;
        target.Metadata.IsDirty = true;

        var exportedBytes = ExportWad(wad);

        var tempPath = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(tempPath, exportedBytes);
            using var _reimport = TestParseLog.Disabled();
            var reimportedPkg = new DiskPackageFile(tempPath);
            var (reimportedWad, _) = ImportWad(reimportedPkg);
            var reimportedContexts = GetServerContexts(reimportedWad);

            var reimported = reimportedContexts
                .FirstOrDefault(s => s.ParmData.ServerIndex == target.ParmData.ServerIndex);
            Assert.NotNull(reimported);
            Assert.Equal(newMaxClients, reimported.ParmData.MaxClients);
            Assert.Equal(newMaxClients, reimported.ParmData.MaxConnections);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void AllWadsServerContextRoundTrip()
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
                    Console.WriteLine($"{wadPkg.Name}: FAIL size {originalBytes.Length}->{exportedBytes.Length}");
                    failed++;
                    continue;
                }

                int firstDiff = -1;
                for (int i = 0; i < originalBytes.Length; i++)
                {
                    if (originalBytes[i] != exportedBytes[i]) { firstDiff = i; break; }
                }

                if (firstDiff < 0) passed++;
                else { Console.WriteLine($"{wadPkg.Name}: FAIL diff at 0x{firstDiff:X8}"); failed++; }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"{wadPkg.Name}: ERROR {ex.Message}");
                failed++;
            }
        }

        Console.WriteLine($"Results: {passed} passed, {failed} failed out of {allWads.Count}");
        Assert.Equal(0, failed);
    }
}
