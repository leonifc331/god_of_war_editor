using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using static GowEditor.Serialization.DebugFlags;

namespace GowEditor;

class Program
{
    static void Main(string[] args)
    {
        // Check if we should run in headless import mode
        if (args.Length > 0 && args[0] == "--headless")
        {
            HeadlessImporter.Run();
            return;
        }

        // Check if we should run in import-only mode (parse WADs and exit)
        if (args.Length > 0 && (args[0] == "--import-only" || args[0] == "--no-gui"))
        {
            bool enableParseLogs = args.Contains("--parse-logs");
            bool analyzeFlags = args.Contains("--analyze-flags");
            var importPath = args.FirstOrDefault(a => !a.StartsWith("--"));
            ImportOnlyMode(importPath, enableParseLogs, analyzeFlags).Wait();
            return;
        }

        Console.WriteLine("Starting God of War Editor v3...");

        // Enable model reference debugging
        DebugFlags.ModelReferences = true;

        // Last non-flag argument is the game path (directory, .wad, .toc, or .bin)
        var gamePath = args.LastOrDefault(a => !a.StartsWith("--"));
        if (gamePath != null && !Directory.Exists(gamePath))
        {
            var ext = Path.GetExtension(gamePath).ToLowerInvariant();
            if (ext is not (".wad" or ".toc" or ".bin"))
                gamePath = null;
        }

        using var window = new EditorWindow(gamePath);
        window.Run();
    }

    static async Task ImportOnlyMode(string? pathArg, bool enableParseLogs = false, bool analyzeFlags = false)
    {
        Console.WriteLine("God of War Editor v3 - Import Only Mode");
        Console.WriteLine("========================================");
        if (enableParseLogs)
        {
            ParseLog.Enabled = true;
            Console.WriteLine($"Parse logging enabled (--parse-logs), dir: {ParseLog.RootDir}");

            if (Directory.Exists(ParseLog.RootDir))
                Directory.Delete(ParseLog.RootDir, recursive: true);
            Directory.CreateDirectory(ParseLog.RootDir);
        }

        // Initialize TWK hasher for name resolution
        TwkHasher.Initialize();
        var project = new Project();
        var log = LogContext.Root;

        Console.WriteLine($"Created project");
        Console.WriteLine();

        var gamePath = Environment.GetEnvironmentVariable("GOW_GAME_PATH") ?? pathArg;
        if (string.IsNullOrEmpty(gamePath))
        {
            Console.WriteLine("ERROR: No game path specified. Set GOW_GAME_PATH or pass path as argument.");
            return;
        }
        Console.WriteLine($"Loading from: {gamePath}");
        Console.WriteLine();

        GamePackageLoader loader;
        try
        {
            loader = GamePackageLoader.FromPath(gamePath);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to create loader: {ex.Message}");
            return;
        }

        var packageFiles = loader.EnumerateFiles()
            .Where(f => f.Name.EndsWith(".WAD", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Console.WriteLine($"Found {packageFiles.Count} WAD files to import...");
        Console.WriteLine();

        for (int i = 0; i < packageFiles.Count; i++)
        {
            var packageFile = packageFiles[i];

            try
            {
                var importer = new WadImporter(log.Sub(packageFile.Name), packageFile);
                var wad = importer.Import();
                project.AddWadFile(wad);

                Console.WriteLine($"[{i + 1}/{packageFiles.Count}] Imported {packageFile.Name} ({packageFile.Length:N0} bytes, {wad.NamespaceCount} resources)");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{i + 1}/{packageFiles.Count}] Error importing {packageFile.Name}: {ex.Message}");
            }
        }

        if (loader is IDisposable disposable)
            disposable.Dispose();

        Console.WriteLine();
        Console.WriteLine("Import complete!");
        Console.WriteLine($"Total resources: {project.GetAllResources().Count()}");

        if (analyzeFlags)
            AnalyzePrimMaterialFlags(project);
    }

    record struct FlagRow(
        string Wad, string Model, string Mesh, int Part, int Group, int PrimIdx,
        ushort PrimTypeId, uint PrimFlags, uint PrimFlagsMask,
        int MatIdx, ulong MatFlags, ulong MatFlagsMask, int LayerCount,
        uint ComposedFlags,
        uint GifY, uint GifZ,
        ushort GifPRIM, byte GifNREG, byte GifStitch,
        bool HasMetaBlocks, int MetaBlockCount,
        HashSet<(uint, uint)> UniqueGifYZPerPrim);

    static void AnalyzePrimMaterialFlags(Project project)
    {
        Console.WriteLine("\n=== Prim / Material / GIF-Tag Flag Correlation Analysis ===\n");

        var rows = new List<FlagRow>();

        foreach (var resource in project.GetAllResources())
        {
            if (resource is not GowModel model) continue;
            if (model.Meshes.Count == 0) continue;

            var wadName = "?";

            for (int mi = 0; mi < model.Meshes.Count; mi++)
            {
                var mesh = model.Meshes[mi];
                if (mesh?.MeshData == null) continue;

                for (int pi = 0; pi < mesh.MeshData.Parts.Length; pi++)
                {
                    var part = mesh.MeshData.Parts[pi];
                    for (int gi = 0; gi < part.Groups.Length; gi++)
                    {
                        var group = part.Groups[gi];
                        for (int pri = 0; pri < group.Primitives.Length; pri++)
                        {
                            var prim = group.Primitives[pri];

                            int matIdx = prim._uMaterialID;
                            ulong matFlags = 0, matFlagsMask = 0;
                            int layerCount = 0;
                            if (matIdx < model.Materials.Count)
                            {
                                var mat = model.Materials[matIdx];
                                if (mat?.MatData?.Layers?.Length > 0)
                                {
                                    matFlags = mat.MatData.Layers[0]._Flags;
                                    matFlagsMask = mat.MatData.Layers[0]._FlagsMask;
                                    layerCount = mat.MatData.Layers.Length;
                                }
                            }

                            uint gifY = 0, gifZ = 0;
                            ushort gifPRIM = 0;
                            byte gifNREG = 0, gifStitch = 0;
                            bool hasMeta = prim.VifMetadataBlocks?.Count > 0;
                            int metaCount = prim.VifMetadataBlocks?.Count ?? 0;
                            var uniqueGifYZ = new HashSet<(uint, uint)>();

                            if (hasMeta)
                            {
                                var blk = prim.VifMetadataBlocks![0];
                                gifY = BitConverter.ToUInt32(blk, 4);
                                gifZ = BitConverter.ToUInt32(blk, 8);
                                gifPRIM = (ushort)((gifY >> 15) & 0x7FF);
                                gifNREG = (byte)((gifY >> 28) & 0xF);
                                gifStitch = (byte)((gifY >> 12) & 0x3);

                                foreach (var b in prim.VifMetadataBlocks)
                                {
                                    uint y = BitConverter.ToUInt32(b, 4);
                                    uint z = BitConverter.ToUInt32(b, 8);
                                    // Mask out per-block variable bits: NLOOP(X), stitch(Y bits 13:12), DataAdvance high nibble(Y bits 7:4), PRE(Y bit 14)
                                    // Keep: PRIM(Y bits 25:15), NREG(Y bits 31:28), FLG(Y bits 27:26), stride(Y bits 3:0)
                                    uint yStable = y & 0xFFFF_8000u & ~0x4000u; // keep NREG+FLG+PRIM, mask PRE
                                    // Actually let's keep it simpler: mask out variable per-block bits
                                    uint yGsRelevant = (y >> 15) & 0x1FFFF; // PRIM(11) + FLG(2) + NREG(4) = bits 15-31
                                    uniqueGifYZ.Add((yGsRelevant, z));
                                }
                            }

                            uint composed = (uint)((ulong)matFlags & 0x7F & prim._FlagsMask) | prim._Flags;

                            rows.Add(new FlagRow(
                                wadName, model.Metadata.Name, mesh.Metadata.Name,
                                pi, gi, pri,
                                prim.m_uID, prim._Flags, prim._FlagsMask,
                                matIdx, matFlags, matFlagsMask, layerCount,
                                composed,
                                gifY, gifZ,
                                gifPRIM, gifNREG, gifStitch,
                                hasMeta, metaCount,
                                uniqueGifYZ));
                        }
                    }
                }
            }
        }

        Console.WriteLine($"Total primitives collected: {rows.Count}\n");

        // --- TSV dump ---
        Console.WriteLine("=== TSV DATA ===");
        Console.WriteLine("Wad\tModel\tMesh\tPart\tGroup\tPrim\tTypeID\tPrimFlags\tPrimFlagsMask\tMatIdx\tMatFlags\tMatFlagsMask\tLayers\tComposed\tGifPRIM\tGifNREG\tGifZ\tGifStitch\tMetaBlocks");
        foreach (var r in rows)
        {
            Console.WriteLine($"{r.Wad}\t{r.Model}\t{r.Mesh}\t{r.Part}\t{r.Group}\t{r.PrimIdx}\t0x{r.PrimTypeId:X4}\t0x{r.PrimFlags:X8}\t0x{r.PrimFlagsMask:X8}\t{r.MatIdx}\t0x{r.MatFlags:X16}\t0x{r.MatFlagsMask:X16}\t{r.LayerCount}\t0x{r.ComposedFlags:X8}\t0x{r.GifPRIM:X4}\t{r.GifNREG}\t0x{r.GifZ:X8}\t0x{r.GifStitch:X2}\t{r.MetaBlockCount}");
        }
        Console.WriteLine("=== END TSV ===\n");

        // --- Correlation 1: Unique (PrimFlags, PrimFlagsMask) ---
        Console.WriteLine("=== Unique (PrimFlags, PrimFlagsMask) combinations ===");
        var flagPairs = rows.GroupBy(r => (r.PrimFlags, r.PrimFlagsMask))
            .OrderByDescending(g => g.Count());
        foreach (var g in flagPairs)
            Console.WriteLine($"  Flags=0x{g.Key.PrimFlags:X8} Mask=0x{g.Key.PrimFlagsMask:X8}  count={g.Count()}");

        // --- Correlation 2: PrimFlags -> (GifPRIM, GifNREG, GifZ) ---
        Console.WriteLine("\n=== PrimFlags -> GIF tag mapping (is GIF determined by PrimFlags?) ===");
        var flagsToGif = rows.Where(r => r.HasMetaBlocks)
            .GroupBy(r => r.PrimFlags);
        foreach (var g in flagsToGif.OrderBy(g => g.Key))
        {
            var gifCombos = g.Select(r => (r.GifPRIM, r.GifNREG, r.GifZ)).Distinct().ToList();
            string status = gifCombos.Count == 1 ? "1:1" : $"1:{gifCombos.Count} MISMATCH";
            Console.WriteLine($"  PrimFlags=0x{g.Key:X8} -> {status}  count={g.Count()}");
            foreach (var (prim, nreg, z) in gifCombos)
                Console.WriteLine($"    PRIM=0x{prim:X4} NREG={nreg} Z=0x{z:X8}");
        }

        // --- Correlation 3: (MatFlags_low7, PrimFlagsMask) -> PrimFlags ---
        Console.WriteLine("\n=== (MatFlags_low7, PrimFlagsMask) -> PrimFlags (are prim flags determined by material?) ===");
        var matToPrim = rows.GroupBy(r => ((byte)(r.MatFlags & 0x7F), r.PrimFlagsMask));
        foreach (var g in matToPrim.OrderBy(g => g.Key))
        {
            var primFlagsSet = g.Select(r => r.PrimFlags).Distinct().ToList();
            if (primFlagsSet.Count > 1)
            {
                Console.WriteLine($"  MatLow7=0x{g.Key.Item1:X2} Mask=0x{g.Key.Item2:X8} -> MULTIPLE PrimFlags ({primFlagsSet.Count}):  count={g.Count()}");
                foreach (var pf in primFlagsSet)
                    Console.WriteLine($"    PrimFlags=0x{pf:X8}  (n={g.Count(r => r.PrimFlags == pf)})");
            }
        }
        // Summary: how many 1:1 vs 1:N
        int oneToOne = matToPrim.Count(g => g.Select(r => r.PrimFlags).Distinct().Count() == 1);
        int oneToN = matToPrim.Count(g => g.Select(r => r.PrimFlags).Distinct().Count() > 1);
        Console.WriteLine($"  Summary: {oneToOne} unique (MatLow7,Mask)->1 PrimFlags, {oneToN} -> multiple PrimFlags");

        // --- Correlation 4: Per PrimFlagsMask — which material bits vary ---
        Console.WriteLine("\n=== Per PrimFlagsMask: which material flag bits vary ===");
        var byMask = rows.GroupBy(r => r.PrimFlagsMask);
        foreach (var g in byMask.OrderBy(g => g.Key))
        {
            var matFlagsLow = g.Select(r => (uint)(r.MatFlags & 0xFFFFFFFF)).Distinct().ToList();
            uint orAll = 0, andAll = 0xFFFFFFFF;
            foreach (var f in matFlagsLow) { orAll |= f; andAll &= f; }
            uint varying = orAll ^ andAll;
            Console.WriteLine($"  Mask=0x{g.Key:X8}  prims={g.Count()}  matFlagsLow_unique={matFlagsLow.Count}  varying_bits=0x{varying:X8}  always_set=0x{andAll:X8}");
        }

        // --- Correlation 5: PrimFlags -> all observed MatFlags low byte ---
        Console.WriteLine("\n=== PrimFlags -> observed MatFlags low byte ===");
        var flagsToMatLow = rows.GroupBy(r => r.PrimFlags);
        foreach (var g in flagsToMatLow.OrderBy(g => g.Key))
        {
            var matLowBytes = g.Select(r => (byte)(r.MatFlags & 0xFF)).Distinct().OrderBy(x => x).ToList();
            Console.WriteLine($"  PrimFlags=0x{g.Key:X8}  matLowBytes=[{string.Join(", ", matLowBytes.Select(b => $"0x{b:X2}"))}]  count={g.Count()}");
        }

        // --- Correlation 6: Per-prim GIF tag consistency ---
        Console.WriteLine("\n=== Per-prim GIF tag consistency (do all metadata blocks in a prim have same GS fields?) ===");
        int consistent = 0, inconsistent = 0;
        foreach (var r in rows.Where(r => r.HasMetaBlocks))
        {
            if (r.UniqueGifYZPerPrim.Count <= 1)
                consistent++;
            else
            {
                inconsistent++;
                if (inconsistent <= 20)
                {
                    Console.WriteLine($"  INCONSISTENT: {r.Wad}/{r.Mesh} part={r.Part} group={r.Group} prim={r.PrimIdx}  unique_combos={r.UniqueGifYZPerPrim.Count}");
                    foreach (var (ygs, z) in r.UniqueGifYZPerPrim)
                        Console.WriteLine($"    Y_GS=0x{ygs:X8} Z=0x{z:X8}");
                }
            }
        }
        Console.WriteLine($"  Consistent: {consistent}, Inconsistent: {inconsistent}");

        // --- Correlation 7: ComposedFlags distribution ---
        Console.WriteLine("\n=== ComposedFlags distribution (runtime VU1 variant index) ===");
        var composedGroups = rows.GroupBy(r => r.ComposedFlags).OrderByDescending(g => g.Count());
        foreach (var g in composedGroups)
            Console.WriteLine($"  Composed=0x{g.Key:X8}  count={g.Count()}");

        Console.WriteLine("\n=== Analysis complete ===");
    }
}
