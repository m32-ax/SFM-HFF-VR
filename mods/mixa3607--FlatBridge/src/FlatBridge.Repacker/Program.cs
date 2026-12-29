#nullable enable

using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Sfm.FlatBridge.Repacker;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        var tpkPath = Path.Combine(AppContext.BaseDirectory, "assets", "classdata.tpk");

        try
        {
            switch (args[0])
            {
                case "list-scenes" when args.Length >= 2:
                {
                    var repacker = new SceneRepacker(args[1], tpkPath);
                    foreach (var s in repacker.ListScenes())
                        Console.WriteLine($"[{s.BuildIndex,2}] {s.LevelFileName,-8} {s.SceneName,-20} {s.ScenePath}");
                    return 0;
                }
                case "repack" when args.Length >= 4:
                {
                    var humanDataDir = args[1];
                    var sceneSelector = args[2];
                    var outputDir = args[3];
                    var compressLz4 = ParseCompressLz4Option(args, startIndex: 4, commandName: "repack");

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var repacker = new SceneRepacker(humanDataDir, tpkPath);
                    var result = repacker.RepackScene(sceneSelector, outputDir, compressLz4);
                    sw.Stop();

                    Console.WriteLine(
                        $"[OK] Repacked '{result.SceneName}' in {sw.Elapsed.TotalSeconds:F2}s -> {result.OutputBundlePath} " +
                        $"({result.BundleBytes / (1024.0 * 1024.0):F2} MB, sceneObjs={result.SceneObjectCount}, " +
                        $"sharedAssets={result.SharedAssetCount}, sceneTypes={result.SceneTypeCount}, sharedTypes={result.SharedTypeCount}, " +
                        $"resS={result.ResSBytes / (1024.0 * 1024.0):F2} MB, resource={result.ResourceBytes / (1024.0 * 1024.0):F2} MB)");
                    return 0;
                }
                case "repack-all" when args.Length >= 3:
                {
                    var humanDataDir = args[1];
                    var outputRootDir = args[2];
                    var compressLz4 = true;
                    var includeUtility = false;
                    var jobs = 1;
                    for (var i = 3; i < args.Length; i++)
                    {
                        if (string.Equals(args[i], "--uncompressed", StringComparison.OrdinalIgnoreCase))
                        {
                            compressLz4 = false;
                        }
                        else if (string.Equals(args[i], "--include-utility", StringComparison.OrdinalIgnoreCase))
                        {
                            includeUtility = true;
                        }
                        else if (string.Equals(args[i], "--jobs", StringComparison.OrdinalIgnoreCase))
                        {
                            if (i + 1 >= args.Length || !int.TryParse(args[++i], out jobs) || jobs < 1)
                                throw new ArgumentException("--jobs requires a positive integer.");
                        }
                        else
                        {
                            throw new ArgumentException($"Unknown option for 'repack-all': '{args[i]}'.");
                        }
                    }
                    return RepackAllScenes(humanDataDir, outputRootDir, tpkPath, compressLz4, includeUtility, jobs);
                }
                case "repack-thumbnails" when args.Length >= 3:
                {
                    var humanDataDir = args[1];
                    var outputRootDir = args[2];
                    var compressLz4 = ParseCompressLz4Option(args, startIndex: 3, commandName: "repack-thumbnails");

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var dataContext = new FlatDataContext(humanDataDir, tpkPath);
                    var res = ThumbnailRepacker.RepackThumbnails(dataContext, outputRootDir, compressLz4);
                    sw.Stop();
                    Console.WriteLine(FormatThumbnailSummary(res, sw.Elapsed.TotalSeconds));
                    return 0;
                }
                case "inspect-bundle" when args.Length >= 2:
                {
                    var dumpScripts = false;
                    string? dumpTypeFilter = null;
                    for (var i = 2; i < args.Length; i++)
                    {
                        if (string.Equals(args[i], "--scripts", StringComparison.OrdinalIgnoreCase))
                        {
                            dumpScripts = true;
                        }
                        else if (string.Equals(args[i], "--dump-type", StringComparison.OrdinalIgnoreCase))
                        {
                            if (i + 1 >= args.Length)
                                throw new ArgumentException("--dump-type requires a substring argument.");
                            dumpTypeFilter = args[++i];
                        }
                        else
                        {
                            throw new ArgumentException($"Unknown option for 'inspect-bundle': '{args[i]}'.");
                        }
                    }

                    InspectBundle(args[1], tpkPath, dumpScripts, dumpTypeFilter);
                    return 0;
                }
                default:
                    PrintUsage();
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ERROR] {ex.Message}");
            return 2;
        }
    }

    private static readonly HashSet<string> UtilitySceneNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Startup",
        "Credits",
        "Empty",
        "Customization"
    };

    private static int RepackAllScenes(
        string humanDataDir,
        string outputRootDir,
        string tpkPath,
        bool compressLz4,
        bool includeUtility,
        int jobs)
    {
        var totalSw = System.Diagnostics.Stopwatch.StartNew();
        var dataContext = new FlatDataContext(humanDataDir, tpkPath);
        dataContext.AssertOutputOutsideSource(Path.GetFullPath(outputRootDir));
        var repacker = new SceneRepacker(dataContext);
        var allScenes = repacker.ListScenes();
        var scenes = includeUtility
            ? allScenes
            : allScenes.Where(s => !UtilitySceneNames.Contains(s.SceneName)).ToList();

        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scene in scenes)
        {
            SceneRepacker.ValidateSceneName(scene.SceneName, scene.BuildIndex);
            if (!seenDirs.Add(scene.SceneName))
                throw new InvalidDataException($"Duplicate scene output directory name '{scene.SceneName}' in BuildSettings.");
        }

        var succeeded = 0;
        var failed = new System.Collections.Concurrent.ConcurrentBag<(SceneEntry Scene, string Error)>();
        long totalBytes = 0;
        var consoleLock = new object();

        Console.WriteLine(
            $"[RepackAll] Repacking {scenes.Count}/{allScenes.Count} scene(s) from {humanDataDir} " +
            $"(jobs={jobs}, lz4={compressLz4}). Output root: {outputRootDir}");

        Parallel.ForEach(
            scenes,
            new ParallelOptions { MaxDegreeOfParallelism = jobs },
            scene =>
            {
                var sceneOutDir = Path.Combine(outputRootDir, scene.SceneName);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var result = repacker.RepackScene(scene, sceneOutDir, compressLz4);
                    sw.Stop();
                    Interlocked.Increment(ref succeeded);
                    Interlocked.Add(ref totalBytes, result.BundleBytes);
                    lock (consoleLock)
                    {
                        Console.WriteLine(
                            $"[OK] [{scene.BuildIndex,2}] {scene.SceneName,-18} {sw.Elapsed.TotalSeconds,5:F2}s " +
                            $"{result.BundleBytes / (1024.0 * 1024.0),6:F2} MB (sceneObjs={result.SceneObjectCount}, shared={result.SharedAssetCount}, " +
                            $"types={result.SceneTypeCount}/{result.SharedTypeCount})");
                    }
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    failed.Add((scene, ex.Message));
                    lock (consoleLock)
                    {
                        Console.Error.WriteLine($"[FAIL] [{scene.BuildIndex,2}] {scene.SceneName} ({scene.LevelFileName}): {ex.Message}");
                    }
                }
            });

        string? thumbError = null;
        var thumbSw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var thumbRes = ThumbnailRepacker.RepackThumbnails(dataContext, outputRootDir, compressLz4);
            thumbSw.Stop();
            Interlocked.Add(ref totalBytes, thumbRes.BundleBytes);
            Console.WriteLine(FormatThumbnailSummary(thumbRes, thumbSw.Elapsed.TotalSeconds));
        }
        catch (Exception ex)
        {
            thumbSw.Stop();
            thumbError = ex.Message;
            Console.Error.WriteLine($"[FAIL] Thumbnails: {ex.Message}");
        }

        totalSw.Stop();
        Console.WriteLine(
            $"\n[RepackAll] Done in {totalSw.Elapsed.TotalSeconds:F1}s: {succeeded}/{scenes.Count} scenes succeeded, " +
            $"{failed.Count} failed, thumbnails={(thumbError == null ? "OK" : "FAILED")}, total={totalBytes / (1024.0 * 1024.0):F2} MB.");

        foreach (var (scene, err) in failed.OrderBy(f => f.Scene.BuildIndex))
            Console.Error.WriteLine($"  FAILED [{scene.BuildIndex,2}] {scene.SceneName}: {err}");
        if (thumbError != null)
            Console.Error.WriteLine($"  FAILED [thumbnails]: {thumbError}");

        return failed.IsEmpty && thumbError == null ? 0 : 2;
    }

    private static bool ParseCompressLz4Option(string[] args, int startIndex, string commandName)
    {
        var compressLz4 = true;
        for (var i = startIndex; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--uncompressed", StringComparison.OrdinalIgnoreCase))
                compressLz4 = false;
            else
                throw new ArgumentException($"Unknown option for '{commandName}': '{args[i]}'.");
        }
        return compressLz4;
    }

    private static string FormatThumbnailSummary(ThumbnailRepackResult res, double elapsedSeconds)
    {
        return $"[OK] Repacked thumbnails in {elapsedSeconds:F2}s -> {res.OutputBundlePath} " +
               $"({res.BundleBytes / (1024.0 * 1024.0):F2} MB, levels={res.LevelImageCount}, lobbies={res.LobbyImageCount}, " +
               $"textures={res.UniqueTextureCount}, resS={res.ResSBytes / (1024.0 * 1024.0):F2} MB)";
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine("  FlatLevelRepacker list-scenes <FlatHuman_DataDir>");
        Console.Error.WriteLine("  FlatLevelRepacker repack <FlatHuman_DataDir> <SceneName|levelIndex> <OutputDir> [--uncompressed]");
        Console.Error.WriteLine("  FlatLevelRepacker repack-all <FlatHuman_DataDir> <OutputRootDir> [--uncompressed] [--include-utility] [--jobs <N>]");
        Console.Error.WriteLine("  FlatLevelRepacker repack-thumbnails <FlatHuman_DataDir> <OutputRootDir> [--uncompressed]");
        Console.Error.WriteLine("  FlatLevelRepacker inspect-bundle <BundleFilePath> [--scripts] [--dump-type <Substring>]");
    }

    private static void InspectBundle(string bundlePath, string tpkPath, bool dumpScripts, string? dumpTypeFilter)
    {
        var am = new AssetsManager();
        try
        {
            using (var tpkStream = File.OpenRead(tpkPath))
                am.LoadClassPackage(tpkStream);
            var bunInst = am.LoadBundleFile(bundlePath, true);
            var bun = bunInst.file;
            Console.WriteLine($"Bundle: sig={bun.Header.Signature} ver={bun.Header.Version} gen={bun.Header.GenerationVersion} eng={bun.Header.EngineVersion} flags=0x{bun.Header.FileStreamHeader.Flags:X}");
            Console.WriteLine($"BlockAndDirInfo count={bun.BlockAndDirInfo.DirectoryInfos.Count}:");
            for (var i = 0; i < bun.BlockAndDirInfo.DirectoryInfos.Count; i++)
            {
                var dir = bun.BlockAndDirInfo.DirectoryInfos[i];
                Console.WriteLine($"  [{i}] name='{dir.Name}' offset={dir.Offset} size={dir.DecompressedSize} flags=0x{dir.Flags:X}");
            }

            for (var i = 0; i < bun.BlockAndDirInfo.DirectoryInfos.Count; i++)
            {
                var dir = bun.BlockAndDirInfo.DirectoryInfos[i];
                if ((dir.Flags & 4) == 0)
                    continue;

                var aInst = am.LoadAssetsFileFromBundle(bunInst, i, loadDeps: false);
                var af = aInst.file;
                Console.WriteLine($"\n--- AssetsFile [{i}] '{dir.Name}' ---");
                Console.WriteLine($"  Header: ver={af.Header.Version} dataOff={af.Header.DataOffset} unity='{af.Metadata.UnityVersion}' plat={af.Metadata.TargetPlatform} typeTree={af.Metadata.TypeTreeEnabled}");
                Console.WriteLine($"  Externals ({af.Metadata.Externals.Count}):");
                foreach (var ext in af.Metadata.Externals)
                    Console.WriteLine($"    path='{ext.PathName}' orig='{ext.OriginalPathName}' type={ext.Type}");
                Console.WriteLine($"  Types={af.Metadata.TypeTreeTypes.Count}, ScriptTypes={af.Metadata.ScriptTypes.Count}, AssetInfos={af.AssetInfos.Count}");

                if (dumpScripts)
                {
                    for (var si = 0; si < af.Metadata.ScriptTypes.Count; si++)
                    {
                        var sp = af.Metadata.ScriptTypes[si];
                        string msDesc;
                        if (sp.FileId == 0 && sp.PathId == 0)
                        {
                            msDesc = "null";
                        }
                        else if (sp.FileId == 0 && af.GetAssetInfo(sp.PathId) is { } msInfo)
                        {
                            var ms = am.GetBaseField(aInst, msInfo);
                            msDesc = $"{ms["m_AssemblyName"].AsString}::{ms["m_Namespace"].AsString}.{ms["m_ClassName"].AsString}";
                        }
                        else
                        {
                            msDesc = "external";
                        }
                        Console.WriteLine($"    ScriptType[{si}] = ({sp.FileId}, {sp.PathId}) -> {msDesc}");
                    }
                }

                if (!string.IsNullOrEmpty(dumpTypeFilter))
                {
                    foreach (var t in af.Metadata.TypeTreeTypes)
                    {
                        var match = t.Nodes.Any(n =>
                            n.GetNameString(t.StringBufferBytes).Contains(dumpTypeFilter, StringComparison.OrdinalIgnoreCase) ||
                            n.GetTypeString(t.StringBufferBytes).Contains(dumpTypeFilter, StringComparison.OrdinalIgnoreCase));
                        if (!match)
                            continue;

                        Console.WriteLine($"  MATCH TypeId={t.TypeId} ScriptIdx={t.ScriptTypeIndex} Nodes={t.Nodes.Count}:");
                        foreach (var n in t.Nodes.Take(25))
                            Console.WriteLine($"    L{n.Level} {n.GetTypeString(t.StringBufferBytes)} {n.GetNameString(t.StringBufferBytes)} size={n.ByteSize} ver={n.Version} flags={(int)n.TypeFlags} meta=0x{n.MetaFlags:X}");
                    }
                }

                var abInfo = af.AssetInfos.FirstOrDefault(a => a.TypeId == (int)AssetClassID.AssetBundle);
                if (abInfo != null)
                {
                    Console.WriteLine("  AssetBundle (142):");
                    var bf = am.GetBaseField(aInst, abInfo);
                    foreach (var c in bf["m_Container"]["Array"].Children)
                        Console.WriteLine($"    container: '{c["first"].AsString}'");
                    Console.WriteLine($"    isStreamedScene={bf["m_IsStreamedSceneAssetBundle"].AsBool}");
                }
            }
        }
        finally
        {
            am.UnloadAll(true);
        }
    }
}
