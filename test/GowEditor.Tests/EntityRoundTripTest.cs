using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class EntityRoundTripTest
{
    [Fact]
    public void AllEntityResources_BytePerfectMarshal()
    {
        using var _ = TestParseLog.Disabled();
        TwkHasher.Initialize();

        var allWads = TestGameFiles.AllWads();
        int tested = 0, failed = 0;
        var failures = new List<string>();

        foreach (var wadPkg in allWads)
        {
            try
            {
                var log = LogContext.Root.Sub(wadPkg.Name);
                var importer = new WadImporter(log, wadPkg);
                var wad = importer.Import();

                foreach (var entity in wad.NamespaceResources.OfType<GowEntity>())
                {
                    tested++;

                    var tag = wad.FindTagForResource(entity);
                    if (tag == null)
                    {
                        failures.Add($"{wadPkg.Name}/{entity.Metadata.Name}: tag not found");
                        failed++;
                        continue;
                    }

                    var originalData = tag.OriginalData;
                    byte[] marshaledData;
                    try
                    {
                        marshaledData = entity.Marshal();
                    }
                    catch (Exception ex)
                    {
                        failures.Add($"{wadPkg.Name}/{entity.Metadata.Name}: marshal threw {ex.Message}");
                        failed++;
                        continue;
                    }

                    if (originalData.Length != marshaledData.Length)
                    {
                        failures.Add($"{wadPkg.Name}/{entity.Metadata.Name}: size {originalData.Length} -> {marshaledData.Length}");
                        failed++;
                        continue;
                    }

                    int firstDiff = -1;
                    for (int i = 0; i < originalData.Length; i++)
                    {
                        if (originalData[i] != marshaledData[i])
                        {
                            firstDiff = i;
                            break;
                        }
                    }

                    if (firstDiff >= 0)
                    {
                        var ctx = FormatDiffContext(originalData, marshaledData, firstDiff);
                        failures.Add($"{wadPkg.Name}/{entity.Metadata.Name}: diff at 0x{firstDiff:X4}\n  orig: {ctx.orig}\n  mars: {ctx.mars}");
                        failed++;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR loading {wadPkg.Name}: {ex.Message}");
            }
        }

        foreach (var f in failures)
            Console.WriteLine($"FAIL: {f}");

        Console.WriteLine($"Entity round-trip: {tested} tested, {failed} failed");
        Assert.Equal(0, failed);
    }

    [Fact]
    public void AllScriptResources_BytePerfectMarshal()
    {
        using var _ = TestParseLog.Disabled();
        TwkHasher.Initialize();

        var allWads = TestGameFiles.AllWads();
        int tested = 0, failed = 0;
        var failures = new List<string>();

        foreach (var wadPkg in allWads)
        {
            try
            {
                var log = LogContext.Root.Sub(wadPkg.Name);
                var importer = new WadImporter(log, wadPkg);
                var wad = importer.Import();

                foreach (var script in wad.NamespaceResources.OfType<GowScript>())
                {
                    tested++;

                    var tag = wad.FindTagForResource(script);
                    if (tag == null)
                    {
                        failures.Add($"{wadPkg.Name}/{script.Metadata.Name}: tag not found");
                        failed++;
                        continue;
                    }

                    var originalData = tag.OriginalData;
                    byte[] marshaledData;
                    try
                    {
                        marshaledData = script.Marshal();
                    }
                    catch (Exception ex)
                    {
                        failures.Add($"{wadPkg.Name}/{script.Metadata.Name}: marshal threw {ex.Message}");
                        failed++;
                        continue;
                    }

                    if (originalData.Length != marshaledData.Length)
                    {
                        failures.Add($"{wadPkg.Name}/{script.Metadata.Name}: size {originalData.Length} -> {marshaledData.Length}");
                        failed++;
                        continue;
                    }

                    int firstDiff = -1;
                    for (int i = 0; i < originalData.Length; i++)
                    {
                        if (originalData[i] != marshaledData[i])
                        {
                            firstDiff = i;
                            break;
                        }
                    }

                    if (firstDiff >= 0)
                    {
                        var ctx = FormatDiffContext(originalData, marshaledData, firstDiff);
                        failures.Add($"{wadPkg.Name}/{script.Metadata.Name}: diff at 0x{firstDiff:X4}\n  orig: {ctx.orig}\n  mars: {ctx.mars}");
                        failed++;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR loading {wadPkg.Name}: {ex.Message}");
            }
        }

        foreach (var f in failures)
            Console.WriteLine($"FAIL: {f}");

        Console.WriteLine($"Script round-trip: {tested} tested, {failed} failed");
        Assert.Equal(0, failed);
    }

    private static (string orig, string mars) FormatDiffContext(byte[] original, byte[] marshaled, int offset)
    {
        int start = Math.Max(0, offset - 8);
        int end = Math.Min(Math.Min(original.Length, marshaled.Length), offset + 16);

        var origStr = "";
        var marsStr = "";
        for (int i = start; i < end; i++)
        {
            var prefix = i == offset ? "[" : "";
            var suffix = i == offset ? "]" : "";
            origStr += $"{prefix}{original[i]:X2}{suffix} ";
            marsStr += $"{prefix}{marshaled[i]:X2}{suffix} ";
        }
        return (origStr.TrimEnd(), marsStr.TrimEnd());
    }
}
