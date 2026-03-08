using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class CollisionRoundTripTest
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

    private static List<(GowCollision collision, byte[] originalData)> GetCollisionResources(WadFile wad)
    {
        var results = new List<(GowCollision, byte[])>();
        CollectCollisionResources(wad.RootTags, results);
        return results;
    }

    private static void CollectCollisionResources(List<WadTag> tags, List<(GowCollision, byte[])> results)
    {
        foreach (var tag in tags)
        {
            if (tag is WadTagResource rt && rt.Resource is GowCollision coll)
                results.Add((coll, rt.OriginalData));
            if (tag is WadTagGroup group)
                CollectCollisionResources(group.Children, results);
        }
    }

    [Fact]
    public void CollisionBallHullBytePerfect()
    {
        using var _ = TestParseLog.Disabled();
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var (wad, _) = ImportWad(packageFile);
        var collisions = GetCollisionResources(wad);

        var ballHulls = collisions.Where(c => c.collision.Shape is CollisionBallHull).ToList();
        Assert.True(ballHulls.Count > 0, "No BallHull collisions found");

        foreach (var (coll, original) in ballHulls)
        {
            var marshaled = coll.Marshal();
            Assert.Equal(original.Length, marshaled.Length);

            int firstDiff = -1;
            for (int i = 0; i < original.Length; i++)
            {
                if (original[i] != marshaled[i]) { firstDiff = i; break; }
            }
            Assert.True(firstDiff < 0,
                $"BallHull '{coll.Metadata.Name}': first diff at 0x{firstDiff:X4}");
        }
    }

    [Fact]
    public void CollisionRibSheetRoundTrip()
    {
        using var _ = TestParseLog.Disabled();
        var packageFile = TestGameFiles.RequireWad("ATHN01A.WAD");
        var (wad, _) = ImportWad(packageFile);
        var collisions = GetCollisionResources(wad);

        var ribSheets = collisions.Where(c => c.collision.Shape is CollisionRibSheet).ToList();
        Assert.True(ribSheets.Count > 0, "No RibSheet collisions found");

        foreach (var (coll, original) in ribSheets)
        {
            var rs1 = (CollisionRibSheet)coll.Shape!;
            var marshaled = coll.Marshal();

            // Re-parse the marshaled bytes
            var rs2 = CollisionRibSheet.Parse(new BufStack(marshaled, "re-parsed"));

            Assert.Equal(rs1.AtrVersion, rs2.AtrVersion);
            Assert.Equal(rs1.SheetVersion, rs2.SheetVersion);
            Assert.Equal(rs1.Height, rs2.Height);
            Assert.Equal(rs1.KdTreeNodes.Length, rs2.KdTreeNodes.Length);
            Assert.Equal(rs1.ContextNames.Length, rs2.ContextNames.Length);
            Assert.Equal(rs1.Materials.Length, rs2.Materials.Length);
            Assert.Equal(rs1.MaterialFields.Length, rs2.MaterialFields.Length);
            Assert.Equal(rs1.Triangles.Length, rs2.Triangles.Length);
            Assert.Equal(rs1.Quads.Length, rs2.Quads.Length);
            Assert.Equal(rs1.Vertices.Length, rs2.Vertices.Length);
            Assert.Equal(rs1.Zones.Length, rs2.Zones.Length);
            Assert.Equal(rs1.OccludersData.Length, rs2.OccludersData.Length);
            Assert.Equal(rs1.ContextZoneLookup.Length, rs2.ContextZoneLookup.Length);

            for (int i = 0; i < rs1.MaterialFields.Length; i++)
            {
                Assert.Equal(rs1.MaterialFields[i].Name, rs2.MaterialFields[i].Name);
                Assert.Equal(rs1.MaterialFields[i].Type, rs2.MaterialFields[i].Type);
                Assert.Equal(rs1.MaterialFields[i].OffsetBytes, rs2.MaterialFields[i].OffsetBytes);
                Assert.Equal(rs1.MaterialFields[i].OffsetBits, rs2.MaterialFields[i].OffsetBits);
            }

            for (int i = 0; i < rs1.Materials.Length; i++)
            {
                Assert.Equal(rs1.Materials[i].Name, rs2.Materials[i].Name);
                foreach (var (key, val1) in rs1.Materials[i].Values)
                {
                    Assert.True(rs2.Materials[i].Values.ContainsKey(key),
                        $"Material '{rs1.Materials[i].Name}' missing key '{key}'");
                    Assert.Equal(val1.ToString(), rs2.Materials[i].Values[key].ToString());
                }
            }

            for (int i = 0; i < rs1.Vertices.Length; i++)
                Assert.Equal(rs1.Vertices[i], rs2.Vertices[i]);

            Assert.True(rs1.OccludersData.SequenceEqual(rs2.OccludersData));
            Assert.True(rs1.ContextZoneLookup.SequenceEqual(rs2.ContextZoneLookup));
        }
    }

    [Fact]
    public void CollisionDbgHdrBytePerfect()
    {
        using var _ = TestParseLog.Disabled();
        var packageFile = TestGameFiles.RequireWad("ATHN01A.WAD");
        var (wad, _) = ImportWad(packageFile);
        var collisions = GetCollisionResources(wad);

        var dbgHdrs = collisions.Where(c => c.collision.Shape is CollisionDbgHdr).ToList();
        Assert.True(dbgHdrs.Count > 0, "No DbgHdr collisions found");

        foreach (var (coll, original) in dbgHdrs)
        {
            var marshaled = coll.Marshal();
            Assert.Equal(original.Length, marshaled.Length);

            int firstDiff = -1;
            for (int i = 0; i < original.Length; i++)
            {
                if (original[i] != marshaled[i]) { firstDiff = i; break; }
            }
            Assert.True(firstDiff < 0,
                $"DbgHdr '{coll.Metadata.Name}': first diff at 0x{firstDiff:X4}");
        }
    }

    [Fact]
    public void AllCollisionResourcesBytePerfect()
    {
        using var _ = TestParseLog.Disabled();
        TwkHasher.Initialize();

        var allWads = TestGameFiles.AllWads();
        int totalCollisions = 0, passed = 0, failed = 0;
        var failMessages = new List<string>();

        foreach (var wadPkg in allWads)
        {
            try
            {
                var log = LogContext.Root.Sub(wadPkg.Name);
                var importer = new WadImporter(log, wadPkg);
                var wad = importer.Import();
                var collisions = GetCollisionResources(wad);

                foreach (var (coll, original) in collisions)
                {
                    totalCollisions++;
                    var marshaled = coll.Marshal();

                    if (coll.Shape is CollisionRibSheet)
                    {
                        // RibSheet: structural round-trip (name fields have post-null garbage)
                        var rs2 = CollisionRibSheet.Parse(new BufStack(marshaled, "re"));
                        var rs1 = (CollisionRibSheet)coll.Shape;
                        if (rs1.Triangles.Length == rs2.Triangles.Length &&
                            rs1.Vertices.Length == rs2.Vertices.Length &&
                            rs1.Materials.Length == rs2.Materials.Length)
                        {
                            passed++;
                        }
                        else
                        {
                            failMessages.Add($"{wadPkg.Name}/{coll.Metadata.Name} ({coll.ShapeName}): FAIL structural mismatch");
                            failed++;
                        }
                        continue;
                    }

                    if (original.Length != marshaled.Length)
                    {
                        failMessages.Add($"{wadPkg.Name}/{coll.Metadata.Name} ({coll.ShapeName}): FAIL size {original.Length}->{marshaled.Length}");
                        failed++;
                        continue;
                    }

                    int firstDiff = -1;
                    for (int i = 0; i < original.Length; i++)
                    {
                        if (original[i] != marshaled[i]) { firstDiff = i; break; }
                    }

                    if (firstDiff < 0) passed++;
                    else
                    {
                        failMessages.Add($"{wadPkg.Name}/{coll.Metadata.Name} ({coll.ShapeName}): FAIL diff at 0x{firstDiff:X4}");
                        failed++;
                    }
                }
            }
            catch (Exception ex)
            {
                failMessages.Add($"{wadPkg.Name}: ERROR {ex.Message}");
                failed++;
            }
        }

        Assert.True(failed == 0,
            $"Collision round-trip: {passed} passed, {failed} failed out of {totalCollisions} total\n" +
            string.Join("\n", failMessages.Take(20)));
    }
}
