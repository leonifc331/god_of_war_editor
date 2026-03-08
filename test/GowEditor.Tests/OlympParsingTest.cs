using GowEditor.Core;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class OlympParsingTest
{
    [Fact]
    public void ParseOlymp04Wad()
    {
        using var _ = TestParseLog.For("ParseOlymp04Wad");
        var packageFile = TestGameFiles.RequireWad("OLYMP04.WAD");

        DebugFlags.WadLoading = true;
        try
        {
            var log = LogContext.Root.Sub("OLYMP04.WAD");
            var importer = new WadImporter(log, packageFile);
            var wad = importer.Import();

            Assert.True(wad.NamespaceCount > 0, "Should import resources");
        }
        finally
        {
            DebugFlags.WadLoading = false;
        }
    }
}
