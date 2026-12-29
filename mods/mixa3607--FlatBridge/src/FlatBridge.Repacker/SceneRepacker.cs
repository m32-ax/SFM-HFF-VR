#nullable enable

using System.Buffers;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Sfm.FlatBridge.Repacker;

internal sealed record SceneEntry(int BuildIndex, string ScenePath, string SceneName, string LevelFileName);

internal sealed record RepackResult(
    string SceneName,
    string OutputBundlePath,
    string MetadataPath,
    int SceneObjectCount,
    int SharedAssetCount,
    int SceneTypeCount,
    int SharedTypeCount,
    long BundleBytes,
    long ResSBytes,
    long ResourceBytes);

/// <summary>
///     Repacks a standalone Unity 2017.4 scene (<c>levelN</c> + transitive dependencies from
///     <c>sharedassets*.assets</c>/<c>resources.assets</c>/<c>globalgamemanagers.assets</c>) into a
///     standard Unity 2017.4 streamed-scene <c>UnityFS</c> AssetBundle with canonical TypeTrees
///     that Human Fall Flat VR (Unity 2022.3) can load natively via <c>AssetBundle.LoadFromFile</c>.
///     Uses <see cref="BinaryAssetScanner" /> to crawl and rewrite non-streaming assets in-place
///     without building multi-hundred-MB <see cref="AssetTypeValueField" /> DOM trees.
/// </summary>
internal sealed class SceneRepacker
{
    private readonly FlatDataContext _dataContext;

    public SceneRepacker(FlatDataContext dataContext)
    {
        _dataContext = dataContext;
    }

    public SceneRepacker(string humanDataDir, string tpkPath)
        : this(new FlatDataContext(humanDataDir, tpkPath))
    {
    }

    public static void ValidateSceneName(string sceneName, int buildIndex)
    {
        if (string.IsNullOrWhiteSpace(sceneName) ||
            sceneName is "." or ".." ||
            sceneName.Contains('/') ||
            sceneName.Contains('\\') ||
            sceneName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidDataException($"Unsafe scene name '{sceneName}' at buildIndex={buildIndex}.");
        }
    }

    public List<SceneEntry> ListScenes()
    {
        var am = _dataContext.CreateManager();
        try
        {
            var ggmPath = Path.Combine(_dataContext.HumanDataDir, "globalgamemanagers");
            var ggmInst = am.LoadAssetsFile(ggmPath, loadDeps: false);
            FlatDataContext.EnsureSupportedAssetsVersion(ggmInst);
            am.LoadClassDatabaseFromPackage(ggmInst.file.Metadata.UnityVersion);

            var buildSettingsInfo = ggmInst.file.GetAssetsOfType(AssetClassID.BuildSettings).FirstOrDefault()
                                    ?? throw new InvalidDataException("BuildSettings not found in globalgamemanagers.");
            var bf = am.GetBaseField(ggmInst, buildSettingsInfo);
            var scenesArr = bf["scenes"]["Array"];

            var result = new List<SceneEntry>(scenesArr.Children.Count);
            for (var i = 0; i < scenesArr.Children.Count; i++)
            {
                var path = scenesArr.Children[i].AsString.Replace('\\', '/');
                var name = Path.GetFileNameWithoutExtension(path);
                result.Add(new SceneEntry(i, path, name, $"level{i}"));
            }
            return result;
        }
        finally
        {
            FlatDataContext.UnloadManager(am);
        }
    }

    public RepackResult RepackScene(string sceneSelector, string outputDir, bool compressLz4 = true)
    {
        var target = ResolveTargetScene(sceneSelector);
        return RepackScene(target, outputDir, compressLz4);
    }

    public RepackResult RepackScene(SceneEntry target, string outputDir, bool compressLz4 = true)
    {
        ValidateSceneName(target.SceneName, target.BuildIndex);
        var fullOutputDir = Path.GetFullPath(outputDir);
        _dataContext.AssertOutputOutsideSource(fullOutputDir);

        var levelFilePath = Path.Combine(_dataContext.HumanDataDir, target.LevelFileName);
        if (!File.Exists(levelFilePath))
            throw new FileNotFoundException($"Scene file not found: {levelFilePath}");

        var bundleBaseName = $"BuildPlayer-{target.SceneName}";
        var sharedFileName = $"{bundleBaseName}.sharedAssets";
        var sharedExternalUri = BundleWriter.FormatArchiveExternalUri(bundleBaseName, sharedFileName);
        var sceneContainerPath = $"Assets/{target.SceneName}.unity";

        Directory.CreateDirectory(fullOutputDir);
        var sceneTmpPath = Path.Combine(fullOutputDir, $"{bundleBaseName}.scene.tmp");
        var sharedTmpPath = Path.Combine(fullOutputDir, $"{bundleBaseName}.shared.tmp");

        string unityVersion;
        int sceneObjectCount;
        int sharedAssetCount;
        int sceneTypeCount;
        int sharedTypeCount;

        using var streamPacker = new StreamPacker(_dataContext.HumanDataDir, bundleBaseName, fullOutputDir);
        try
        {
            var am = _dataContext.CreateManager();
            try
            {
                var levelInst = am.LoadAssetsFile(levelFilePath, loadDeps: false);
                FlatDataContext.EnsureSupportedAssetsVersion(levelInst);

                unityVersion = levelInst.file.Metadata.UnityVersion;
                var cldb = am.LoadClassDatabaseFromPackage(unityVersion);
                var loadedFiles = new Dictionary<string, AssetsFileInstance>(StringComparer.OrdinalIgnoreCase)
                {
                    [Path.GetFileName(levelFilePath)] = levelInst
                };
                var ctx = new RepackContext(am, loadedFiles, streamPacker);

                // Phase 1: Crawl scene and transitive shared dependencies without retaining ASTs in RAM.
                var (sceneRefs, sharedRefs) = DiscoverDependencies(ctx, levelInst);

                // Phase 2: Sort sharedAssets deterministically so MonoScript (115) precedes MonoBehaviour (114).
                var orderedShared = AssignSharedPathIds(sharedRefs, ctx.SharedAssetMap);
                sharedRefs.Clear();

                // Phase 3a: Stream-serialize scene file directly to disk; builder goes out of scope on return.
                (sceneObjectCount, sceneTypeCount) = WriteSceneAssetsFile(
                    ctx, levelInst, sharedExternalUri, sceneRefs, sceneTmpPath, unityVersion);
                sceneRefs.Clear();

                // Phase 3b: Stream-serialize shared file directly to disk; builder goes out of scope on return.
                (sharedAssetCount, sharedTypeCount) = WriteSharedAssetsFile(
                    ctx, cldb, sceneContainerPath, orderedShared, sharedTmpPath, unityVersion);
                orderedShared.Clear();
                ctx.SharedAssetMap.Clear();
            }
            finally
            {
                FlatDataContext.UnloadManager(am);
            }

            streamPacker.CloseOutputStreams();

            var entries = new List<(string Name, bool IsSerialized, string FilePath)>
            {
                (sharedFileName, true, sharedTmpPath),
                (bundleBaseName, true, sceneTmpPath)
            };
            streamPacker.AppendBundleEntries(entries);

            var outBundlePath = Path.Combine(fullOutputDir, "data");
            BundleWriter.WriteUnityFsBundleFromFiles(outBundlePath, unityVersion, entries, compressLz4);

            var metaPath = Path.Combine(fullOutputDir, "metadata.json");
            BundleWriter.WriteWorkshopMetadata(metaPath, target.SceneName, outBundlePath);

            var bundleLength = new FileInfo(outBundlePath).Length;
            return new RepackResult(
                target.SceneName,
                outBundlePath,
                metaPath,
                sceneObjectCount,
                sharedAssetCount,
                sceneTypeCount,
                sharedTypeCount,
                bundleLength,
                streamPacker.ResSLength,
                streamPacker.ResourceLength);
        }
        finally
        {
            BundleWriter.TryDeleteTempFile(sceneTmpPath);
            BundleWriter.TryDeleteTempFile(sharedTmpPath);
        }
    }

    private readonly record struct AssetRef(
        AssetsFileInstance SrcInst,
        AssetFileInfo SrcInfo,
        TypeTreeType SrcType,
        int DiscoveryOrder);

    private sealed class RepackContext(
        AssetsManager am,
        Dictionary<string, AssetsFileInstance> loadedFiles,
        StreamPacker streamPacker)
    {
        public AssetsManager Am { get; } = am;
        public Dictionary<string, AssetsFileInstance> LoadedFiles { get; } = loadedFiles;
        public StreamPacker StreamPacker { get; } = streamPacker;
        public Dictionary<(string FileName, int TypeIndex), BinaryAssetScanner.CompiledTemplate> Templates { get; } = new();
        public Dictionary<(string FileName, long PathId), long> SharedAssetMap { get; } = new();
        public List<BinaryAssetScanner.PPtrHit> PPtrScratch { get; } = new();

        public BinaryAssetScanner.CompiledTemplate GetTemplate(AssetsFileInstance srcInst, AssetFileInfo srcInfo)
        {
            var key = (Path.GetFileName(srcInst.path), srcInfo.TypeIdOrIndex);
            if (Templates.TryGetValue(key, out var cached))
                return cached;

            var template = Am.GetTemplateBaseField(srcInst, srcInfo)
                           ?? throw new InvalidDataException(
                               $"Failed to resolve template for PathID={srcInfo.PathId} (TypeId={srcInfo.TypeId}) in '{key.Item1}'.");
            var compiled = BinaryAssetScanner.CompiledTemplate.Compile(template);
            Templates[key] = compiled;
            return compiled;
        }

        public long LookupSharedPathId(AssetsFileInstance srcInst, long srcPathId) =>
            SharedAssetMap.TryGetValue((Path.GetFileName(srcInst.path), srcPathId), out var id) ? id : 0;
    }

    private static void ScanAssetPPtrsFast(
        RepackContext ctx,
        AssetsFileInstance srcInst,
        AssetFileInfo srcInfo,
        BinaryAssetScanner.CompiledTemplate compiled,
        Action<int, long> onPPtr)
    {
        if (!compiled.HasPPtr)
            return;

        if (compiled.SupportsBinaryScan && srcInfo.ByteSize <= int.MaxValue)
        {
            var size = (int)srcInfo.ByteSize;
            var rented = ArrayPool<byte>.Shared.Rent(size);
            var ok = false;
            try
            {
                BinaryAssetScanner.ReadRawAssetInto(srcInst, srcInfo, rented.AsSpan(0, size));
                ok = compiled.TryCollectPPtrs(rented.AsSpan(0, size), ctx.PPtrScratch);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }

            if (ok)
            {
                foreach (var hit in ctx.PPtrScratch)
                    onPPtr(hit.FileId, hit.PathId);
                return;
            }
        }

        // Safe side-effect-free fallback when a custom MonoBehaviour / stripped asset does not match exact binary length.
        var baseField = FlatDataContext.ReadBaseFieldChecked(ctx.Am, srcInst, srcInfo);
        BinaryAssetScanner.VisitPPtrs(baseField, pptr => onPPtr(pptr.Children[0].AsInt, pptr.Children[1].AsLong));
    }

    private byte[] SerializeAssetStreaming(
        RepackContext ctx,
        AssetsFileInstance srcInst,
        AssetFileInfo srcInfo,
        BinaryAssetScanner.CompiledTemplate compiled,
        bool isTargetSceneFile,
        AssetsFileBuilder builder)
    {
        // Fast path 1: no PPtrs and no streaming fields -> raw byte copy (0 AST allocations).
        if (compiled.SupportsBinaryScan && !compiled.HasPPtr && !compiled.HasStreaming)
            return BinaryAssetScanner.ReadRawAssetBytes(srcInst, srcInfo);

        // Fast path 2: PPtrs only (no streaming fields) -> collect PPtr offsets side-effect-free, then patch in-place.
        // Avoids multi-hundred-MB DOM allocation for Shader (37 MB -> 875 MB DOM), Font (22 MB -> 2.5 GB DOM), etc.
        if (!compiled.HasStreaming && compiled.SupportsBinaryScan && srcInfo.ByteSize <= int.MaxValue)
        {
            var raw = BinaryAssetScanner.ReadRawAssetBytes(srcInst, srcInfo);
            if (compiled.TryCollectPPtrs(raw, ctx.PPtrScratch))
            {
                foreach (var hit in ctx.PPtrScratch)
                {
                    var (newFileId, newPathId) = RemapPPtr(ctx, hit.FileId, hit.PathId, srcInst, isTargetSceneFile, builder);
                    if (newFileId != hit.FileId || newPathId != hit.PathId)
                        BinaryAssetScanner.WritePPtr(raw, hit.Offset, newFileId, newPathId);
                }
                return raw;
            }
        }

        // Streaming assets (Texture2D / Mesh / AudioClip) or fallback: DOM rewrite + serialize.
        var baseField = FlatDataContext.ReadBaseFieldChecked(ctx.Am, srcInst, srcInfo);
        if (compiled.HasPPtr)
            RewriteAssetPPtrs(ctx, baseField, srcInst, isTargetSceneFile, builder);
        if (compiled.HasStreaming)
            ctx.StreamPacker.RewriteStreamingFields(baseField);

        return baseField.WriteToByteArray();
    }

    private (List<AssetRef> SceneRefs, List<AssetRef> SharedRefs) DiscoverDependencies(
        RepackContext ctx,
        AssetsFileInstance levelInst)
    {
        var discoveredKeys = new HashSet<(string FileName, long PathId)>();
        var discoveredList = new List<(AssetsFileInstance SrcInst, AssetFileInfo SrcInfo)>();

        void DiscoverSharedAsset(AssetsFileInstance srcInst, long srcPathId)
        {
            if (srcPathId == 0)
                return;

            var key = (Path.GetFileName(srcInst.path), srcPathId);
            if (!discoveredKeys.Add(key))
                return;

            var info = srcInst.file.GetAssetInfo(srcPathId);
            if (info != null)
                discoveredList.Add((srcInst, info));
        }

        void HandleDiscoveredPPtr(AssetsFileInstance srcInst, bool isSceneSource, int oldFileId, long oldPathId)
        {
            if (oldPathId == 0)
                return;

            if (oldFileId == 0)
            {
                if (!isSceneSource)
                    DiscoverSharedAsset(srcInst, oldPathId);
                return;
            }

            var depInst = _dataContext.ResolveExternalFile(ctx.Am, ctx.LoadedFiles, srcInst, oldFileId);
            if (depInst != null)
                DiscoverSharedAsset(depInst, oldPathId);
        }

        foreach (var sp in levelInst.file.Metadata.ScriptTypes)
        {
            if (sp.FileId == 0 || sp.PathId == 0)
                continue;
            var depInst = _dataContext.ResolveExternalFile(ctx.Am, ctx.LoadedFiles, levelInst, sp.FileId);
            if (depInst != null)
                DiscoverSharedAsset(depInst, sp.PathId);
        }

        var sceneRefs = new List<AssetRef>(levelInst.file.AssetInfos.Count);
        for (var i = 0; i < levelInst.file.AssetInfos.Count; i++)
        {
            var srcInfo = levelInst.file.AssetInfos[i];
            var srcType = levelInst.file.Metadata.TypeTreeTypes[srcInfo.TypeIdOrIndex];
            var compiled = ctx.GetTemplate(levelInst, srcInfo);
            ScanAssetPPtrsFast(ctx, levelInst, srcInfo, compiled, (f, p) => HandleDiscoveredPPtr(levelInst, true, f, p));
            sceneRefs.Add(new AssetRef(levelInst, srcInfo, srcType, i));
        }

        var sharedRefs = new List<AssetRef>();
        for (var cursor = 0; cursor < discoveredList.Count; cursor++)
        {
            var (srcInst, srcInfo) = discoveredList[cursor];
            var srcType = srcInst.file.Metadata.TypeTreeTypes[srcInfo.TypeIdOrIndex];

            if (TryResolveScriptPointer(ctx, srcInst, srcType.ScriptTypeIndex, out var scriptDepInst, out var scriptPathId))
                DiscoverSharedAsset(scriptDepInst, scriptPathId);

            var compiled = ctx.GetTemplate(srcInst, srcInfo);
            ScanAssetPPtrsFast(ctx, srcInst, srcInfo, compiled, (f, p) => HandleDiscoveredPPtr(srcInst, false, f, p));
            sharedRefs.Add(new AssetRef(srcInst, srcInfo, srcType, cursor));
        }

        return (sceneRefs, sharedRefs);
    }

    private static List<(AssetRef Asset, long NewPathId)> AssignSharedPathIds(
        List<AssetRef> sharedRefs,
        Dictionary<(string FileName, long PathId), long> map)
    {
        var sorted = sharedRefs
            .OrderBy(a => GetSharedAssetLoadPriority(a.SrcInfo.TypeId))
            .ThenBy(a => a.DiscoveryOrder)
            .ToList();

        var ordered = new List<(AssetRef Asset, long NewPathId)>(sorted.Count);
        long nextSharedPathId = 2; // PathID 1 reserved for AssetBundle (142)

        foreach (var asset in sorted)
        {
            var key = (Path.GetFileName(asset.SrcInst.path), asset.SrcInfo.PathId);
            var newId = nextSharedPathId++;
            map[key] = newId;
            ordered.Add((asset, newId));
        }

        return ordered;
    }

    private (int AssetCount, int TypeCount) WriteSceneAssetsFile(
        RepackContext ctx,
        AssetsFileInstance levelInst,
        string sharedExternalUri,
        List<AssetRef> sceneRefs,
        string outPath,
        string unityVersion)
    {
        var builder = new AssetsFileBuilder();
        builder.AddExternal(sharedExternalUri);

        var levelScriptRemap = new ushort[levelInst.file.Metadata.ScriptTypes.Count];
        for (var si = 0; si < levelInst.file.Metadata.ScriptTypes.Count; si++)
        {
            var oldPtr = levelInst.file.Metadata.ScriptTypes[si];
            if (oldPtr.FileId == 0)
            {
                levelScriptRemap[si] = builder.EnsureScriptType(0, oldPtr.PathId);
                continue;
            }

            var depInst = oldPtr.PathId != 0
                ? _dataContext.ResolveExternalFile(ctx.Am, ctx.LoadedFiles, levelInst, oldPtr.FileId)
                : null;
            var newScriptPathId = depInst != null ? ctx.LookupSharedPathId(depInst, oldPtr.PathId) : 0;
            levelScriptRemap[si] = builder.EnsureScriptType(1, newScriptPathId);
        }

        foreach (var item in sceneRefs)
        {
            var compiled = ctx.GetTemplate(levelInst, item.SrcInfo);
            var bytes = SerializeAssetStreaming(ctx, levelInst, item.SrcInfo, compiled, isTargetSceneFile: true, builder);

            var srcScriptIdx = item.SrcType.ScriptTypeIndex;
            var newScriptIdx = srcScriptIdx != ushort.MaxValue && srcScriptIdx < levelScriptRemap.Length
                ? levelScriptRemap[srcScriptIdx]
                : ushort.MaxValue;

            builder.AddAsset(item.SrcInfo.PathId, item.SrcInfo.TypeId, newScriptIdx,
                item.SrcType.ScriptIdHash, item.SrcType.TypeHash, item.SrcInfo.Stripped, compiled.Root, bytes);
        }

        builder.WriteToFile(outPath, unityVersion);
        return (builder.AssetCount, builder.TypeCount);
    }

    private (int AssetCount, int TypeCount) WriteSharedAssetsFile(
        RepackContext ctx,
        ClassDatabaseFile cldb,
        string sceneContainerPath,
        List<(AssetRef Asset, long NewPathId)> orderedShared,
        string outPath,
        string unityVersion)
    {
        var builder = new AssetsFileBuilder();
        builder.AddAssetBundleHeader(cldb, sceneContainerPath);

        foreach (var (item, newPathId) in orderedShared)
        {
            var compiled = ctx.GetTemplate(item.SrcInst, item.SrcInfo);
            var bytes = SerializeAssetStreaming(ctx, item.SrcInst, item.SrcInfo, compiled, isTargetSceneFile: false, builder);

            var newScriptIdx = ushort.MaxValue;
            if (item.SrcType.ScriptTypeIndex != ushort.MaxValue &&
                item.SrcType.ScriptTypeIndex < item.SrcInst.file.Metadata.ScriptTypes.Count)
            {
                var remappedScriptPathId = TryResolveScriptPointer(
                    ctx,
                    item.SrcInst,
                    item.SrcType.ScriptTypeIndex,
                    out var scriptDepInst,
                    out var scriptPathId)
                    ? ctx.LookupSharedPathId(scriptDepInst, scriptPathId)
                    : 0;
                newScriptIdx = builder.EnsureScriptType(0, remappedScriptPathId);
            }

            builder.AddAsset(newPathId, item.SrcInfo.TypeId, newScriptIdx,
                item.SrcType.ScriptIdHash, item.SrcType.TypeHash, item.SrcInfo.Stripped, compiled.Root, bytes);
        }

        builder.WriteToFile(outPath, unityVersion);
        return (builder.AssetCount, builder.TypeCount);
    }

    private (int NewFileId, long NewPathId) RemapPPtr(
        RepackContext ctx,
        int oldFileId,
        long oldPathId,
        AssetsFileInstance srcInst,
        bool isTargetSceneFile,
        AssetsFileBuilder builder)
    {
        if (oldPathId == 0)
            return (oldFileId, 0);

        if (oldFileId == 0)
            return isTargetSceneFile ? (0, oldPathId) : (0, ctx.LookupSharedPathId(srcInst, oldPathId));

        var extIdx = oldFileId - 1;
        if (extIdx < 0 || extIdx >= srcInst.file.Metadata.Externals.Count)
            return (0, 0);

        var srcExt = srcInst.file.Metadata.Externals[extIdx];
        if (AssetsFileBuilder.TryNormalizeBuiltinExternalPath(srcExt.PathName, out var builtinPath))
            return (builder.EnsureBuiltinExternal(srcExt, builtinPath), oldPathId);

        var depInst = _dataContext.ResolveExternalFile(ctx.Am, ctx.LoadedFiles, srcInst, oldFileId);
        var remappedPathId = depInst != null ? ctx.LookupSharedPathId(depInst, oldPathId) : 0;
        var newFileId = remappedPathId == 0 ? 0 : (isTargetSceneFile ? 1 : 0);
        return (newFileId, remappedPathId);
    }

    private void RewriteAssetPPtrs(
        RepackContext ctx,
        AssetTypeValueField rootField,
        AssetsFileInstance srcInst,
        bool isTargetSceneFile,
        AssetsFileBuilder builder)
    {
        BinaryAssetScanner.VisitPPtrs(rootField, pptr =>
        {
            var oldFileId = pptr.Children[0].AsInt;
            var oldPathId = pptr.Children[1].AsLong;
            if (oldPathId == 0)
                return;

            var (newFileId, newPathId) = RemapPPtr(ctx, oldFileId, oldPathId, srcInst, isTargetSceneFile, builder);
            pptr.Children[0].AsInt = newFileId;
            pptr.Children[1].AsLong = newPathId;
        });
    }

    private bool TryResolveScriptPointer(
        RepackContext ctx,
        AssetsFileInstance srcInst,
        ushort srcScriptIdx,
        out AssetsFileInstance depInst,
        out long scriptPathId)
    {
        depInst = null!;
        scriptPathId = 0;

        if (srcScriptIdx == ushort.MaxValue || srcScriptIdx >= srcInst.file.Metadata.ScriptTypes.Count)
            return false;

        var oldPtr = srcInst.file.Metadata.ScriptTypes[srcScriptIdx];
        if (oldPtr.PathId == 0)
            return false;

        var resolved = _dataContext.ResolveExternalFile(ctx.Am, ctx.LoadedFiles, srcInst, oldPtr.FileId);
        if (resolved == null)
            return false;

        depInst = resolved;
        scriptPathId = oldPtr.PathId;
        return true;
    }

    private SceneEntry ResolveTargetScene(string sceneSelector)
    {
        var scenes = ListScenes();
        var target = int.TryParse(sceneSelector, out var idx)
            ? scenes.FirstOrDefault(s => s.BuildIndex == idx)
            : scenes.FirstOrDefault(s =>
                string.Equals(s.SceneName, sceneSelector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.LevelFileName, sceneSelector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.ScenePath, sceneSelector, StringComparison.OrdinalIgnoreCase));

        return target ?? throw new ArgumentException(
            $"Scene '{sceneSelector}' not found in BuildSettings. Use 'list-scenes' to see available scenes.");
    }

    private static int GetSharedAssetLoadPriority(int typeId) => typeId switch
    {
        (int)AssetClassID.MonoScript => 0,
        (int)AssetClassID.Shader => 1,
        (int)AssetClassID.MonoBehaviour => 3,
        _ => 2
    };
}
