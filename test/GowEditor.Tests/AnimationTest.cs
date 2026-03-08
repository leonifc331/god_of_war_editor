using GowEditor.Core;
using GowEditor.Core.Animation;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class AnimationTest
{
    [Fact]
    public void ClipPlayerBasics()
    {
        var player = new ClipPlayer();
        player.Play();
        player.Update(0.016f);
        player.Stop();
        // Passes if no exception is thrown
    }

    [Fact]
    public void AnimationParsingFromWad()
    {
        var packageFile = TestGameFiles.RequireWad("R_HERO0.WAD");
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        var animations = wadFile.NamespaceResources.OfType<GowAnimation>().ToList();
        Assert.True(animations.Count > 0, $"WAD should have animations, found {animations.Count}");
    }
}
