#nullable enable

using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Sfm.FlatBridge.Repacker;

internal sealed record ThumbnailRepackResult(
    string OutputBundlePath,
    int LevelImageCount,
    int LobbyImageCount,
    int UniqueTextureCount,
    long BundleBytes,
    long ResSBytes);

/// <summary>
///     Extracts official Flat <c>HFFResources.LevelImages</c> and <c>HFFResources.LobbyImages</c>
///     <c>Texture2D</c> assets from Flat <c>Human_Data/</c> and packs them into a single
///     UnityFS AssetBundle (<c>thumbnails.bundle</c>) for VR menus.
/// </summary>
internal static class ThumbnailRepacker
{
    private const string ThumbnailBundleFileName = "thumbnails.bundle";
    private const string BundleBaseName = "CAB-flat-thumbnails";

    private static readonly string[] CandidateHffResourcesFiles =
    {
        "level0",
        "sharedassets0.assets",
        "resources.assets"
    };

    public static ThumbnailRepackResult RepackThumbnails(
        FlatDataContext dataContext,
        string outputRootDir,
        bool compressLz4 = true)
    {
        var fullOutputDir = Path.GetFullPath(outputRootDir);
        dataContext.AssertOutputOutsideSource(fullOutputDir);

        Directory.CreateDirectory(fullOutputDir);
        var assetsTmpPath = Path.Combine(fullOutputDir, $"{BundleBaseName}.assets.tmp");

        string unityVersion;
        int levelCount;
        int lobbyCount;
        int uniqueTextureCount;

        using var streamPacker = new StreamPacker(dataContext.HumanDataDir, BundleBaseName, fullOutputDir);
        try
        {
            var am = dataContext.CreateManager();
            try
            {
                var loadedFiles = new Dictionary<string, AssetsFileInstance>(StringComparer.OrdinalIgnoreCase);
                var (hffInst, hffField, foundUnityVersion, cldb) = FindHffResources(dataContext, am, loadedFiles);
                unityVersion = foundUnityVersion;

                var builder = new AssetsFileBuilder();
                var containerEntries = new List<(string AssetPath, long PathId)>();
                var texturePathIdMap = new Dictionary<(string FileName, long PathId), long>();
                long nextPathId = 2; // PathID 1 reserved for AssetBundle (142)

                levelCount = CollectSpriteTextures(
                    dataContext,
                    am,
                    loadedFiles,
                    hffInst,
                    hffField["LevelImages"]["Array"],
                    prefix: "LevelImages/",
                    builder,
                    streamPacker,
                    texturePathIdMap,
                    containerEntries,
                    ref nextPathId);

                lobbyCount = CollectSpriteTextures(
                    dataContext,
                    am,
                    loadedFiles,
                    hffInst,
                    hffField["LobbyImages"]["Array"],
                    prefix: "LobbyImages/",
                    builder,
                    streamPacker,
                    texturePathIdMap,
                    containerEntries,
                    ref nextPathId);

                if (containerEntries.Count == 0)
                    throw new InvalidDataException("No LevelImages or LobbyImages textures were found in HFFResources.");

                uniqueTextureCount = texturePathIdMap.Count;
                builder.AddAssetBundleHeader(cldb, "flat-thumbnails", containerEntries);
                builder.WriteToFile(assetsTmpPath, unityVersion);
            }
            finally
            {
                FlatDataContext.UnloadManager(am);
            }

            streamPacker.CloseOutputStreams();

            var entries = new List<(string Name, bool IsSerialized, string FilePath)>
            {
                (BundleBaseName, true, assetsTmpPath)
            };
            streamPacker.AppendBundleEntries(entries);

            var outPath = Path.Combine(fullOutputDir, ThumbnailBundleFileName);
            BundleWriter.WriteUnityFsBundleFromFiles(outPath, unityVersion, entries, compressLz4);

            return new ThumbnailRepackResult(
                outPath,
                levelCount,
                lobbyCount,
                uniqueTextureCount,
                new FileInfo(outPath).Length,
                streamPacker.ResSLength);
        }
        finally
        {
            BundleWriter.TryDeleteTempFile(assetsTmpPath);
        }
    }

    private static (AssetsFileInstance Inst, AssetTypeValueField Field, string UnityVersion, ClassDatabaseFile Cldb) FindHffResources(
        FlatDataContext dataContext,
        AssetsManager am,
        Dictionary<string, AssetsFileInstance> loadedFiles)
    {
        foreach (var fileName in CandidateHffResourcesFiles)
        {
            var fullPath = Path.Combine(dataContext.HumanDataDir, fileName);
            if (!File.Exists(fullPath))
                continue;

            var inst = am.LoadAssetsFile(fullPath, loadDeps: false);
            FlatDataContext.EnsureSupportedAssetsVersion(inst);
            loadedFiles[fileName] = inst;

            var unityVersion = inst.file.Metadata.UnityVersion;
            var cldb = am.LoadClassDatabaseFromPackage(unityVersion);

            foreach (var info in inst.file.GetAssetsOfType(AssetClassID.MonoBehaviour))
            {
                var bf = am.GetBaseField(inst, info);
                if (bf == null)
                    continue;

                var levelImages = bf["LevelImages"];
                var lobbyImages = bf["LobbyImages"];
                if (!levelImages.IsDummy && !lobbyImages.IsDummy &&
                    levelImages["Array"].Children.Count > 0)
                {
                    return (inst, bf, unityVersion, cldb);
                }
            }
        }

        throw new InvalidDataException(
            $"HFFResources MonoBehaviour with LevelImages/LobbyImages not found in {dataContext.HumanDataDir}.");
    }

    private static int CollectSpriteTextures(
        FlatDataContext dataContext,
        AssetsManager am,
        Dictionary<string, AssetsFileInstance> loadedFiles,
        AssetsFileInstance ownerInst,
        AssetTypeValueField spriteArrayField,
        string prefix,
        AssetsFileBuilder builder,
        StreamPacker streamPacker,
        Dictionary<(string FileName, long PathId), long> texturePathIdMap,
        List<(string AssetPath, long PathId)> containerEntries,
        ref long nextPathId)
    {
        var count = 0;
        var seenAssetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var spritePtr in spriteArrayField.Children)
        {
            var spriteFileId = spritePtr["m_FileID"].AsInt;
            var spritePathId = spritePtr["m_PathID"].AsLong;
            if (spritePathId == 0)
                continue;

            var spriteInst = dataContext.ResolveExternalFile(am, loadedFiles, ownerInst, spriteFileId);
            var spriteInfo = spriteInst?.file.GetAssetInfo(spritePathId);
            if (spriteInst == null || spriteInfo == null || spriteInfo.TypeId != (int)AssetClassID.Sprite)
                continue;

            var spriteField = FlatDataContext.ReadBaseFieldChecked(am, spriteInst, spriteInfo);
            var spriteName = spriteField["m_Name"].AsString;
            if (string.IsNullOrWhiteSpace(spriteName))
                continue;

            var assetPath = prefix + spriteName;
            if (seenAssetPaths.Contains(assetPath))
                continue;

            var rd = spriteField["m_RD"];
            if (rd.IsDummy)
                continue;

            var texPtr = rd["texture"];
            if (texPtr.IsDummy)
                continue;

            var texFileId = texPtr["m_FileID"].AsInt;
            var texPathId = texPtr["m_PathID"].AsLong;
            if (texPathId == 0)
                continue;

            var texInst = dataContext.ResolveExternalFile(am, loadedFiles, spriteInst, texFileId);
            var texInfo = texInst?.file.GetAssetInfo(texPathId);
            if (texInst == null || texInfo == null || texInfo.TypeId != (int)AssetClassID.Texture2D)
                continue;

            var texKey = (Path.GetFileName(texInst.path), texInfo.PathId);
            if (!texturePathIdMap.TryGetValue(texKey, out var newTexPathId))
            {
                var texField = FlatDataContext.ReadBaseFieldChecked(am, texInst, texInfo);
                var texType = texInst.file.Metadata.TypeTreeTypes[texInfo.TypeIdOrIndex];
                streamPacker.RewriteStreamingFields(texField);

                newTexPathId = nextPathId++;
                builder.AddAsset(
                    newTexPathId,
                    texInfo.TypeId,
                    ushort.MaxValue,
                    texType.ScriptIdHash,
                    texType.TypeHash,
                    texInfo.Stripped,
                    texField.TemplateField,
                    texField.WriteToByteArray());
                texturePathIdMap[texKey] = newTexPathId;
            }

            seenAssetPaths.Add(assetPath);
            containerEntries.Add((assetPath, newTexPathId));
            count++;
        }

        return count;
    }
}
