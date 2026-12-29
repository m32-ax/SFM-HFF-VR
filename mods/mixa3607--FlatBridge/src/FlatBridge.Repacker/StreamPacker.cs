#nullable enable

using AssetsTools.NET;

namespace Sfm.FlatBridge.Repacker;

/// <summary>
///     Packs referenced external streaming data slices (<c>*.resS</c> for textures/meshes and
///     <c>*.resource</c> for audio clips) from Flat <c>Human_Data/</c> into temporary disk-backed
///     streams (avoiding multi-hundred-MB RAM buffers), rewrites each asset's streaming descriptor
///     fields with exact-case archive URIs, and ensures <c>AudioClip</c> assets preload synchronously
///     before <c>AssetBundle.Unload(false)</c>.
/// </summary>
internal sealed class StreamPacker : IDisposable
{
    private const int AudioClipLoadTypeCompressedInMemory = 1;
    private const int AudioClipLoadTypeStreaming = 2;

    private readonly string _humanDataDir;
    private readonly string _bundleBaseName;
    private readonly string _tempDir;
    private readonly Dictionary<string, FileStream> _openSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string SourcePath, ulong Offset, ulong Size), ulong> _resSCache = new();
    private readonly Dictionary<(string SourcePath, ulong Offset, ulong Size), ulong> _resourceCache = new();
    private readonly byte[] _copyBuffer = new byte[BundleWriter.IoBufferBytes];

    private FileStream? _resSStream;
    private FileStream? _resourceStream;
    private bool _closed;

    public StreamPacker(string humanDataDir, string bundleBaseName, string tempDir)
    {
        _humanDataDir = humanDataDir;
        _bundleBaseName = bundleBaseName;
        _tempDir = tempDir;
    }

    public string ResSFileName => $"{_bundleBaseName}.resS";
    public string ResourceFileName => $"{_bundleBaseName}.resource";
    public string ResSTempPath => Path.Combine(_tempDir, $"{_bundleBaseName}.resS.tmp");
    public string ResourceTempPath => Path.Combine(_tempDir, $"{_bundleBaseName}.resource.tmp");
    public bool HasResS => ResSLength > 0;
    public bool HasResource => ResourceLength > 0;
    public long ResSLength { get; private set; }
    public long ResourceLength { get; private set; }

    /// <summary>
    ///     Single source of truth matching <see cref="RewriteStreamingFields" />: checks whether
    ///     the root template has a top-level <c>m_StreamData</c> (<c>StreamingInfo</c>) or
    ///     <c>m_Resource</c> (<c>StreamedResource</c>) descriptor.
    /// </summary>
    public static bool HasStreamingFields(AssetTypeTemplateField root)
    {
        foreach (var child in root.Children)
        {
            if ((string.Equals(child.Name, "m_StreamData", StringComparison.Ordinal) &&
                 string.Equals(child.Type, "StreamingInfo", StringComparison.Ordinal)) ||
                (string.Equals(child.Name, "m_Resource", StringComparison.Ordinal) &&
                 string.Equals(child.Type, "StreamedResource", StringComparison.Ordinal)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    ///     Flushes and closes the temporary output streams so <see cref="BundleWriter" /> can stream-read them.
    /// </summary>
    public void CloseOutputStreams()
    {
        _closed = true;
        _resSStream?.Dispose();
        _resSStream = null;
        _resourceStream?.Dispose();
        _resourceStream = null;
    }

    public void AppendBundleEntries(List<(string Name, bool IsSerialized, string FilePath)> entries)
    {
        if (HasResS)
            entries.Add((ResSFileName, false, ResSTempPath));
        if (HasResource)
            entries.Add((ResourceFileName, false, ResourceTempPath));
    }

    public void RewriteStreamingFields(AssetTypeValueField baseField)
    {
        var sd = baseField["m_StreamData"];
        if (!sd.IsDummy && string.Equals(sd.TypeName, "StreamingInfo", StringComparison.Ordinal))
        {
            var size = sd["size"].AsULong;
            var path = sd["path"].AsString;
            if (size > 0 && !string.IsNullOrEmpty(path))
            {
                var oldOffset = sd["offset"].AsULong;
                var newOffset = CopySlice(path, oldOffset, size, isResource: false);
                sd["offset"].AsULong = newOffset;
                sd["path"].AsString = BundleWriter.FormatArchiveStreamUri(_bundleBaseName, ResSFileName);
            }
        }

        var res = baseField["m_Resource"];
        if (!res.IsDummy && string.Equals(res.TypeName, "StreamedResource", StringComparison.Ordinal))
        {
            var size = res["m_Size"].AsULong;
            var source = res["m_Source"].AsString;
            if (size > 0 && !string.IsNullOrEmpty(source))
            {
                var oldOffset = res["m_Offset"].AsULong;
                var newOffset = CopySlice(source, oldOffset, size, isResource: true);
                res["m_Offset"].AsULong = newOffset;
                res["m_Source"].AsString = BundleWriter.FormatArchiveStreamUri(_bundleBaseName, ResourceFileName);

                if (string.Equals(baseField.TypeName, "AudioClip", StringComparison.Ordinal))
                {
                    var loadType = baseField["m_LoadType"];
                    if (!loadType.IsDummy && loadType.AsInt == AudioClipLoadTypeStreaming)
                        loadType.AsInt = AudioClipLoadTypeCompressedInMemory;

                    var preload = baseField["m_PreloadAudioData"];
                    if (!preload.IsDummy)
                        preload.AsBool = true;

                    var loadInBg = baseField["m_LoadInBackground"];
                    if (!loadInBg.IsDummy)
                        loadInBg.AsBool = false;
                }
            }
        }
    }

    private ulong CopySlice(string rawSourcePath, ulong offset, ulong size, bool isResource)
    {
        var fileName = Path.GetFileName(rawSourcePath.Replace('\\', '/'));
        if (string.IsNullOrEmpty(fileName) || fileName is "." or "..")
            throw new InvalidDataException($"Invalid streaming resource filename in '{rawSourcePath}'.");

        var resolvedPath = Path.Combine(_humanDataDir, fileName);
        if (!File.Exists(resolvedPath))
            throw new FileNotFoundException($"Referenced streaming file not found: '{resolvedPath}' (raw='{rawSourcePath}')");

        if (offset > long.MaxValue || size > long.MaxValue)
            throw new InvalidDataException($"Streaming slice out of range for '{resolvedPath}' (offset={offset}, size={size}).");

        var cache = isResource ? _resourceCache : _resSCache;
        var key = (resolvedPath, offset, size);
        if (cache.TryGetValue(key, out var cachedOffset))
            return cachedOffset;

        var target = GetOrCreateOutputStream(isResource);
        var pad = (16 - (target.Position % 16)) % 16;
        for (var i = 0; i < pad; i++)
            target.WriteByte(0);

        var newOffset = (ulong)target.Position;
        var src = GetOrOpenSource(resolvedPath);
        if ((long)offset > src.Length || (long)size > src.Length - (long)offset)
            throw new EndOfStreamException($"Streaming slice exceeds length of '{resolvedPath}' (offset={offset}, size={size}, fileLength={src.Length}).");

        src.Position = (long)offset;

        var remaining = (long)size;
        while (remaining > 0)
        {
            var toRead = (int)Math.Min(remaining, _copyBuffer.Length);
            var read = src.Read(_copyBuffer, 0, toRead);
            if (read <= 0)
                throw new EndOfStreamException($"Unexpected EOF reading '{resolvedPath}' at offset {offset} (size={size}).");
            target.Write(_copyBuffer, 0, read);
            remaining -= read;
        }

        cache[key] = newOffset;
        if (isResource)
            ResourceLength = target.Length;
        else
            ResSLength = target.Length;
        return newOffset;
    }

    private FileStream GetOrCreateOutputStream(bool isResource)
    {
        if (_closed)
            throw new InvalidOperationException("Cannot append streaming slices after CloseOutputStreams() has been called.");

        ref var slot = ref (isResource ? ref _resourceStream : ref _resSStream);
        if (slot == null)
        {
            Directory.CreateDirectory(_tempDir);
            var path = isResource ? ResourceTempPath : ResSTempPath;
            slot = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, BundleWriter.IoBufferBytes);
        }
        return slot;
    }

    private FileStream GetOrOpenSource(string path)
    {
        if (_openSources.TryGetValue(path, out var fs))
            return fs;

        fs = File.OpenRead(path);
        _openSources[path] = fs;
        return fs;
    }

    public void Dispose()
    {
        foreach (var fs in _openSources.Values)
            fs.Dispose();
        _openSources.Clear();
        CloseOutputStreams();
        BundleWriter.TryDeleteTempFile(ResSTempPath);
        BundleWriter.TryDeleteTempFile(ResourceTempPath);
    }
}
