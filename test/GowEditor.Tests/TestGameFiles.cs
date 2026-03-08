using GowEditor.Core;
using Xunit.Sdk;

namespace GowEditor.Tests;

internal static class TestGameFiles
{
    // Path to game root (directory with GODOFWAR.TOC, or a .toc/.wad file).
    // Set via GOW_GAME_PATH environment variable.
    private static string? GamePath =>
        Environment.GetEnvironmentVariable("GOW_GAME_PATH");

    // Path to directory containing GLTF sample models.
    // Set via GOW_GLTF_SAMPLES_DIR environment variable.
    public static string? GltfSamplesDir =>
        Environment.GetEnvironmentVariable("GOW_GLTF_SAMPLES_DIR");

    public static GamePackageLoader CreateLoader()
    {
        var path = GamePath ?? throw SkipException.ForSkip("GOW_GAME_PATH environment variable not set");
        return GamePackageLoader.FromPath(path);
    }

    public static PackageFile? FindWad(string wadName)
    {
        try
        {
            var loader = CreateLoader();
            return loader.EnumerateFiles()
                .FirstOrDefault(f => f.Name.Equals(wadName, StringComparison.OrdinalIgnoreCase));
        }
        catch (SkipException)
        {
            return null;
        }
    }

    public static PackageFile RequireWad(string wadName) =>
        FindWad(wadName)
        ?? throw SkipException.ForSkip($"WAD '{wadName}' not found (set GOW_GAME_PATH)");

    public static IReadOnlyList<PackageFile> AllWads()
    {
        var loader = CreateLoader();
        return loader.EnumerateFiles()
            .Where(f => f.Name.EndsWith(".WAD", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public static string RequireGltfSample(string relativePath)
    {
        var dir = GltfSamplesDir
            ?? throw SkipException.ForSkip("GOW_GLTF_SAMPLES_DIR environment variable not set");
        var full = Path.Combine(dir, relativePath);
        if (!File.Exists(full))
            throw SkipException.ForSkip($"GLTF sample not found: {full}");
        return full;
    }
}
