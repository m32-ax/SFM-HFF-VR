#nullable enable

using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Sfm.FlatBridge.Repacker;

/// <summary>
///     Incrementally constructs a Unity 2017.4 <see cref="AssetsFile" /> with canonical TypeTrees,
///     deduplicated externals, and deduplicated <c>ScriptTypes</c>.
/// </summary>
internal sealed class AssetsFileBuilder
{
    private const uint Unity2017FormatVersion = 17;
    private const uint TargetPlatformWin64 = 19;

    private readonly List<AssetsFileExternal> _externals = new();
    private readonly Dictionary<string, int> _externalIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TypeTreeType> _types = new();
    private readonly Dictionary<(int TypeId, ushort ScriptIdx), int> _typeIndexMap = new();
    private readonly List<AssetPPtr> _scriptTypes = new();
    private readonly Dictionary<(int FileId, long PathId), ushort> _scriptIdxMap = new();
    private readonly List<AssetFileInfo> _infos = new();

    public int AssetCount => _infos.Count;
    public int TypeCount => _types.Count;

    public int AddExternal(string pathName, AssetsFileExternalType type = AssetsFileExternalType.Normal)
    {
        if (_externalIndex.TryGetValue(pathName, out var existing))
            return existing;

        _externals.Add(new AssetsFileExternal
        {
            VirtualAssetPathName = string.Empty,
            Guid = new GUID128(),
            Type = type,
            PathName = pathName,
            OriginalPathName = pathName
        });
        var newFileId = _externals.Count;
        _externalIndex[pathName] = newFileId;
        return newFileId;
    }

    public int EnsureBuiltinExternal(AssetsFileExternal srcExt, string normalizedPath)
    {
        if (_externalIndex.TryGetValue(normalizedPath, out var existing))
            return existing;

        _externals.Add(new AssetsFileExternal
        {
            VirtualAssetPathName = srcExt.VirtualAssetPathName ?? string.Empty,
            Guid = srcExt.Guid,
            Type = srcExt.Type,
            PathName = normalizedPath,
            OriginalPathName = normalizedPath
        });
        var newFileId = _externals.Count;
        _externalIndex[normalizedPath] = newFileId;
        return newFileId;
    }

    public ushort EnsureScriptType(int newFileId, long newPathId)
    {
        var effectiveFileId = newPathId == 0 ? 0 : newFileId;
        var key = (effectiveFileId, newPathId);
        if (_scriptIdxMap.TryGetValue(key, out var existing))
            return existing;

        if (_scriptTypes.Count >= ushort.MaxValue)
            throw new InvalidOperationException($"Exceeded maximum Unity ScriptTypes count ({ushort.MaxValue - 1}).");

        var scriptIdx = (ushort)_scriptTypes.Count;
        _scriptTypes.Add(new AssetPPtr(effectiveFileId, newPathId));
        _scriptIdxMap[key] = scriptIdx;
        return scriptIdx;
    }

    public void AddAsset(
        long pathId,
        int typeId,
        ushort scriptIdx,
        Hash128 scriptIdHash,
        Hash128 typeHash,
        byte stripped,
        AssetTypeTemplateField template,
        byte[] data)
    {
        var typeKey = (typeId, scriptIdx);
        if (!_typeIndexMap.TryGetValue(typeKey, out var outTypeIdx))
        {
            outTypeIdx = _types.Count;
            _types.Add(TypeTreeConverter.BuildTypeTreeType(
                typeId,
                scriptIdx,
                scriptIdHash,
                typeHash,
                template));
            _typeIndexMap[typeKey] = outTypeIdx;
        }

        var info = new AssetFileInfo
        {
            PathId = pathId,
            TypeIdOrIndex = outTypeIdx,
            TypeId = typeId,
            ScriptTypeIndex = scriptIdx,
            Stripped = stripped
        };
        info.SetNewData(data);
        _infos.Add(info);
    }

    public void AddAssetBundleHeader(ClassDatabaseFile cldb, string sceneContainerPath)
    {
        AddAssetBundleHeaderCore(cldb, "data", isStreamedScene: true, abField =>
        {
            AppendContainerPair(abField["m_Container"]["Array"], sceneContainerPath, preloadIndex: 0, preloadSize: 0, assetPathId: 0);
        });
    }

    public void AddAssetBundleHeader(
        ClassDatabaseFile cldb,
        string bundleName,
        IReadOnlyList<(string AssetPath, long PathId)> assets)
    {
        AddAssetBundleHeaderCore(cldb, bundleName, isStreamedScene: false, abField =>
        {
            var preloadArr = abField["m_PreloadTable"]["Array"];
            var containerArr = abField["m_Container"]["Array"];
            var preloadIdxByPathId = new Dictionary<long, int>(assets.Count);

            // Unity serializes AssetBundle.m_Container (std::multimap<string, AssetInfo>) sorted lexicographically by lowercase key.
            var sortedAssets = assets
                .Select(a => (Key: a.AssetPath.ToLowerInvariant(), a.PathId))
                .OrderBy(a => a.Key, StringComparer.Ordinal);

            foreach (var (key, pathId) in sortedAssets)
            {
                if (!preloadIdxByPathId.TryGetValue(pathId, out var preloadIdx))
                {
                    preloadIdx = preloadArr.Children.Count;
                    var pptr = ValueBuilder.DefaultValueFieldFromArrayTemplate(preloadArr);
                    pptr["m_FileID"].AsInt = 0;
                    pptr["m_PathID"].AsLong = pathId;
                    preloadArr.Children.Add(pptr);
                    preloadIdxByPathId[pathId] = preloadIdx;
                }

                AppendContainerPair(containerArr, key, preloadIdx, preloadSize: 1, assetPathId: pathId);
            }
        });
    }

    private void AddAssetBundleHeaderCore(
        ClassDatabaseFile cldb,
        string bundleName,
        bool isStreamedScene,
        Action<AssetTypeValueField> populateContainer)
    {
        var abClass = cldb.FindAssetClassByID((int)AssetClassID.AssetBundle)
                      ?? throw new InvalidDataException("AssetBundle (142) missing from classdata.tpk.");
        var abTemplate = new AssetTypeTemplateField();
        abTemplate.FromClassDatabase(cldb, abClass);
        var abField = ValueBuilder.DefaultValueFieldFromTemplate(abTemplate);

        abField["m_Name"].AsString = bundleName;
        abField["m_RuntimeCompatibility"].AsUInt = 1;
        abField["m_AssetBundleName"].AsString = string.Empty;
        abField["m_IsStreamedSceneAssetBundle"].AsBool = isStreamedScene;
        abField["m_ExplicitDataLayout"].AsInt = 0;
        abField["m_PathFlags"].AsInt = 3;

        populateContainer(abField);

        AddAsset(
            pathId: 1,
            typeId: (int)AssetClassID.AssetBundle,
            scriptIdx: ushort.MaxValue,
            scriptIdHash: Hash128.NewBlankHash(),
            typeHash: Hash128.NewBlankHash(),
            stripped: 0,
            template: abTemplate,
            data: abField.WriteToByteArray());
    }

    private static void AppendContainerPair(
        AssetTypeValueField containerArr,
        string key,
        int preloadIndex,
        int preloadSize,
        long assetPathId)
    {
        var pair = ValueBuilder.DefaultValueFieldFromArrayTemplate(containerArr);
        pair["first"].AsString = key;
        pair["second"]["preloadIndex"].AsInt = preloadIndex;
        pair["second"]["preloadSize"].AsInt = preloadSize;
        pair["second"]["asset"]["m_FileID"].AsInt = 0;
        pair["second"]["asset"]["m_PathID"].AsLong = assetPathId;
        containerArr.Children.Add(pair);
    }

    public void WriteToFile(string outPath, string unityVersion)
    {
        var af = new AssetsFile
        {
            Header = new AssetsFileHeader
            {
                Version = Unity2017FormatVersion
            },
            Metadata = new AssetsFileMetadata
            {
                UnityVersion = unityVersion,
                TargetPlatform = TargetPlatformWin64,
                TypeTreeEnabled = true,
                TypeTreeTypes = _types,
                AssetInfos = _infos,
                ScriptTypes = _scriptTypes,
                Externals = _externals,
                RefTypes = new List<TypeTreeType>(),
                UserInformation = string.Empty
            }
        };

        using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None, BundleWriter.IoBufferBytes);
        using var writer = new AssetsFileWriter(fs);
        af.Write(writer);
        writer.Flush();
    }

    public static bool TryNormalizeBuiltinExternalPath(string path, out string normalized)
    {
        var lower = path.Replace('\\', '/').ToLowerInvariant();
        if (lower.Contains("unity_builtin_extra"))
        {
            normalized = "resources/unity_builtin_extra";
            return true;
        }

        if (lower.Contains("unity default resources"))
        {
            normalized = "library/unity default resources";
            return true;
        }

        normalized = string.Empty;
        return false;
    }
}
