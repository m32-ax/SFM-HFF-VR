#nullable enable

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AssetsTools.NET;

namespace Sfm.FlatBridge.Repacker;

/// <summary>
///     Packs disk-backed Unity 2017.4 assets and stream files into <c>UnityFS</c> AssetBundles
///     (both streamed-scene <c>data</c> + HFF Workshop <c>metadata.json</c> and generic asset bundles
///     such as <c>thumbnails.bundle</c>) using <see cref="ContentReplacerFromStream" /> streaming I/O
///     so bundle size never multiplies RAM usage.
/// </summary>
internal static class BundleWriter
{
    internal const int IoBufferBytes = 256 * 1024;
    private const string FallbackUnity2017Version = "2017.4.13f1";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    /// <summary>
    ///     Formats a Unity <c>archive:/</c> streaming URI preserving exact case.
    ///     Unity's FMOD <c>ArchiveStorage</c> looks up <c>AudioClip.m_Resource.m_Source</c>
    ///     case-sensitively against <c>AssetBundleDirectoryInfo.Name</c>.
    /// </summary>
    public static string FormatArchiveStreamUri(string bundleBaseName, string entryName)
    {
        return $"archive:/{bundleBaseName}/{entryName}";
    }

    /// <summary>
    ///     Formats a lowercase Unity <c>archive:/</c> external reference URI matching Unity's
    ///     canonical <c>AssetsFileExternal.PathName</c> convention for cross-file PPtrs.
    /// </summary>
    public static string FormatArchiveExternalUri(string bundleBaseName, string entryName)
    {
        return FormatArchiveStreamUri(bundleBaseName.ToLowerInvariant(), entryName.ToLowerInvariant());
    }

    public static void WriteUnityFsBundleFromFiles(
        string outPath,
        string unityVersion,
        IReadOnlyList<(string Name, bool IsSerialized, string FilePath)> entries,
        bool compressLz4)
    {
        if (entries.Count == 0)
            throw new ArgumentException("Bundle must contain at least one entry.", nameof(entries));

        var openStreams = new List<FileStream>(entries.Count);
        try
        {
            var dirInfos = new List<AssetBundleDirectoryInfo>(entries.Count);
            long totalPayloadBytes = 0;
            foreach (var (name, isSerialized, filePath) in entries)
            {
                var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, IoBufferBytes);
                openStreams.Add(fs);
                totalPayloadBytes += fs.Length;

                var di = AssetBundleDirectoryInfo.Create(name, isSerialized);
                di.Replacer = new ContentReplacerFromStream(fs, offset: 0, length: -1, closeOnWrite: false);
                dirInfos.Add(di);
            }

            if (totalPayloadBytes == 0)
                throw new InvalidDataException("Bundle payload is empty (0 bytes).");

            var bundle = new AssetBundleFile
            {
                Header = new AssetBundleHeader
                {
                    Signature = "UnityFS",
                    Version = 6,
                    GenerationVersion = "5.x.x",
                    EngineVersion = string.IsNullOrEmpty(unityVersion) ? FallbackUnity2017Version : unityVersion,
                    FileStreamHeader = new AssetBundleFSHeader
                    {
                        // HasDirectoryInfo (0x40) is required by Unity's UnityFS loader even for uncompressed bundles.
                        Flags = AssetBundleFSHeaderFlags.HasDirectoryInfo
                    }
                },
                BlockAndDirInfo = new AssetBundleBlockAndDirInfo
                {
                    Hash = Hash128.NewBlankHash(),
                    BlockInfos = Array.Empty<AssetBundleBlockInfo>(),
                    DirectoryInfos = dirInfos
                }
            };

            void WriteUncompressedBundle(string destPath)
            {
                foreach (var fs in openStreams)
                    fs.Position = 0;

                using var outFs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, IoBufferBytes);
                using var writer = new AssetsFileWriter(outFs);
                bundle.Write(writer);
                writer.Flush();
            }

            if (!compressLz4)
            {
                WriteAtomicallyViaTemp(outPath, WriteUncompressedBundle);
                return;
            }

            var uncompTmpPath = outPath + ".uncomp.tmp";
            try
            {
                WriteUncompressedBundle(uncompTmpPath);

                WriteAtomicallyViaTemp(outPath, tmpPath =>
                {
                    using var readFs = new FileStream(uncompTmpPath, FileMode.Open, FileAccess.Read, FileShare.Read, IoBufferBytes);
                    var packBundle = new AssetBundleFile();
                    try
                    {
                        packBundle.Read(new AssetsFileReader(readFs));
                        using var outFs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, IoBufferBytes);
                        using var outWriter = new AssetsFileWriter(outFs);
                        packBundle.Pack(outWriter, AssetBundleCompressionType.LZ4);
                        outWriter.Flush();
                    }
                    finally
                    {
                        packBundle.DataReader?.Close();
                        packBundle.Reader?.Close();
                    }
                });
            }
            finally
            {
                TryDeleteTempFile(uncompTmpPath);
            }
        }
        finally
        {
            foreach (var fs in openStreams)
                fs.Dispose();
        }
    }

    public static void WriteWorkshopMetadata(string metaPath, string sceneName, string bundlePath)
    {
        ulong hash;
        using (var fs = File.OpenRead(bundlePath))
        {
            var digest = SHA256.HashData(fs);
            hash = BitConverter.ToUInt64(digest, 0);
        }

        var meta = new
        {
            type = "Levels",
            workshopId = 0UL,
            title = $"Flat: {sceneName}",
            description = $"Locally repacked from Human Fall Flat Human_Data ({sceneName}).",
            typeTags = 1,
            playerTags = 7,
            themeTags = "FlatOfficial",
            flags = 1,
            hash,
            levelType = 2
        };

        var json = JsonSerializer.Serialize(meta, IndentedJson) + "\n";
        WriteAtomicallyViaTemp(metaPath, tmpPath => File.WriteAllText(tmpPath, json, Utf8NoBom));
    }

    private static void WriteAtomicallyViaTemp(string targetPath, Action<string> writeTemp)
    {
        var tmpPath = targetPath + ".tmp";
        try
        {
            writeTemp(tmpPath);
            File.Move(tmpPath, targetPath, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tmpPath);
            throw;
        }
    }

    internal static void TryDeleteTempFile(string tmpPath)
    {
        try
        {
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
        }
        catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Repack][Warn] Failed to delete temp file '{tmpPath}': {cleanupEx.Message}");
        }
    }
}
