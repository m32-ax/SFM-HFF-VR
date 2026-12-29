#nullable enable

using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Sfm.FlatBridge.Repacker;

/// <summary>
///     Shared read-only loader and path-safety context for Flat <c>Human_Data/</c> assets,
///     used by both <see cref="SceneRepacker" /> and <see cref="ThumbnailRepacker" />.
/// </summary>
internal sealed class FlatDataContext
{
    private const uint MinSupportedAssetsFormatVersion = 17;

    public string HumanDataDir { get; }
    public string TpkPath { get; }

    public FlatDataContext(string humanDataDir, string tpkPath)
    {
        HumanDataDir = Path.GetFullPath(humanDataDir);
        TpkPath = Path.GetFullPath(tpkPath);
    }

    public AssetsManager CreateManager()
    {
        var am = new AssetsManager
        {
            UseTemplateFieldCache = true,
            UseMonoTemplateFieldCache = true,
            UseRefTypeManagerCache = true
        };
        using (var tpkStream = File.OpenRead(TpkPath))
            am.LoadClassPackage(tpkStream);
        var managedDir = Path.Combine(HumanDataDir, "Managed");
        if (!Directory.Exists(managedDir))
            throw new DirectoryNotFoundException($"Flat Managed directory not found: {managedDir}");
        am.MonoTempGenerator = new SafeMonoTempGenerator(managedDir);
        return am;
    }

    public static void UnloadManager(AssetsManager am)
    {
        am.UnloadAll(true);
    }

    public void AssertOutputOutsideSource(string fullOutputDir)
    {
        var normalizedSource = HumanDataDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedOutput = fullOutputDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(normalizedOutput, normalizedSource, StringComparison.OrdinalIgnoreCase) ||
            normalizedOutput.StartsWith(normalizedSource + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Output directory '{fullOutputDir}' must not be inside read-only Human_Data directory '{HumanDataDir}'.");
        }
    }

    public AssetsFileInstance? ResolveExternalFile(
        AssetsManager am,
        Dictionary<string, AssetsFileInstance> loadedFiles,
        AssetsFileInstance fromInst,
        int fileId)
    {
        if (fileId == 0)
            return fromInst;

        var extIdx = fileId - 1;
        if (extIdx < 0 || extIdx >= fromInst.file.Metadata.Externals.Count)
            return null;

        var ext = fromInst.file.Metadata.Externals[extIdx];
        if (AssetsFileBuilder.TryNormalizeBuiltinExternalPath(ext.PathName, out _))
            return null;

        var fileName = Path.GetFileName(ext.PathName.Replace('\\', '/'));
        if (string.IsNullOrEmpty(fileName) || fileName is "." or "..")
            return null;

        if (loadedFiles.TryGetValue(fileName, out var cached))
            return cached;

        var fullPath = Path.Combine(HumanDataDir, fileName);
        if (!File.Exists(fullPath))
            return null;

        var inst = am.LoadAssetsFile(fullPath, loadDeps: false);
        EnsureSupportedAssetsVersion(inst);
        loadedFiles[fileName] = inst;
        return inst;
    }

    public static AssetTypeValueField ReadBaseFieldChecked(AssetsManager am, AssetsFileInstance inst, AssetFileInfo info)
    {
        var baseField = am.GetBaseField(inst, info);
        if (baseField == null || baseField.TemplateField == null)
        {
            throw new InvalidDataException(
                $"Failed to deserialize asset PathID={info.PathId} (TypeId={info.TypeId}) from '{Path.GetFileName(inst.path)}'.");
        }
        return baseField;
    }

    public static void EnsureSupportedAssetsVersion(AssetsFileInstance inst)
    {
        if (inst.file.Header.Version < MinSupportedAssetsFormatVersion)
        {
            throw new NotSupportedException(
                $"Unsupported AssetsFile format version {inst.file.Header.Version} in '{Path.GetFileName(inst.path)}' (expected >= {MinSupportedAssetsFormatVersion}).");
        }

        if (inst.file.Header.Endianness)
        {
            throw new NotSupportedException(
                $"Unsupported big-endian AssetsFile '{Path.GetFileName(inst.path)}'; only little-endian assets are supported.");
        }
    }
}
