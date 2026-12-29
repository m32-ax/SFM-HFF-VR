using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Preloader.Core.Patching;
using Mono.Cecil;

namespace Sfm.FlatBridge.Preloader;

/// <summary>
///     BepInEx 6 Mono Preloader for FlatBridge:
///     1. Configures <c>SteamAppId=477160</c> before Unity initializes Steamworks (when enabled in config).
///     2. Forwards public top-level Flat script types from <c>Sfm.FlatBridge.CompatScripts.dll</c> and
///        moved Unity package types (<c>TMPro</c>, <c>PostProcessing</c>) out of <c>Assembly-CSharp.dll</c>
///        and <c>HumanAPI.dll</c> via <see cref="ExportedType" /> forwarders.
///     3. Stages and registers <c>Sfm.FlatBridge.CompatScripts.dll</c> as a Unity 2022 User Assembly
///        (type <c>16</c>) in <c>Managed/</c> and <c>ScriptingAssemblies.json</c>.
/// </summary>
[PatcherPluginInfo("sfm.flat-bridge.preloader", "Sfm.FlatBridge.Preloader", global::Sfm.Build.ModVersionInfo.Version)]
public sealed class FlatBridgePatcher : BasePatcher
{
    private const string CompatDllFileName = "Sfm.FlatBridge.CompatScripts.dll";
    private const string ManifestFileName = "flat-scripts-manifest.tsv";
    private const string DefaultTargetAssembly = "Assembly-CSharp.dll";

    private readonly object _resolveLock = new();
    private string _compatDllPath = string.Empty;
    private Assembly? _loadedCompatAssembly;
    private AssemblyNameReference? _compatAsmRef;

    private readonly Dictionary<string, List<(string Ns, string Cls)>> _injectedByTarget = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<(string ToAsm, string Ns, string Cls)>> _movedByTarget = new(StringComparer.OrdinalIgnoreCase);

    public override void Initialize()
    {
        if (!SteamAppIdBootstrap.Apply(Log))
            return;

        var patcherDir = Path.GetDirectoryName(typeof(FlatBridgePatcher).Assembly.Location) ?? string.Empty;
        _compatDllPath = Path.Combine(patcherDir, CompatDllFileName);
        var manifestPath = Path.Combine(patcherDir, ManifestFileName);

        if (!File.Exists(_compatDllPath))
        {
            Log.LogError($"[FlatBridge.Preloader] Missing compat DLL: {_compatDllPath}");
            return;
        }

        if (!File.Exists(manifestPath))
        {
            Log.LogError($"[FlatBridge.Preloader] Missing manifest: {manifestPath}");
            return;
        }

        var routeOverrides = ParseManifest(manifestPath);

        using (var compatDef = AssemblyDefinition.ReadAssembly(_compatDllPath))
        {
            _compatAsmRef = new AssemblyNameReference(compatDef.Name.Name, compatDef.Name.Version);

            foreach (var type in compatDef.MainModule.Types)
            {
                if (!type.IsPublic || type.IsNested || type.Name == "<Module>" || type.Name.StartsWith("<", StringComparison.Ordinal))
                    continue;

                var fullName = string.IsNullOrEmpty(type.Namespace) ? type.Name : $"{type.Namespace}.{type.Name}";
                var targetAsm = routeOverrides.TryGetValue(fullName, out var routed) ? routed : DefaultTargetAssembly;

                if (!_injectedByTarget.TryGetValue(targetAsm, out var list))
                {
                    list = new List<(string, string)>();
                    _injectedByTarget[targetAsm] = list;
                }
                list.Add((type.Namespace, type.Name));
            }
        }

        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
        EnsureRegisteredAsUnityUserAssembly();

        Log.LogInfo(
            $"[FlatBridge.Preloader] Ready: compat='{_compatAsmRef.FullName}', " +
            $"injected={_injectedByTarget.Values.Sum(l => l.Count)}, " +
            $"moved={_movedByTarget.Values.Sum(l => l.Count)}.");
    }

    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        if (string.IsNullOrEmpty(args.Name) || _compatAsmRef == null)
            return null;

        var comma = args.Name.IndexOf(',');
        var requestedName = (comma >= 0 ? args.Name.Substring(0, comma) : args.Name).Trim();
        if (!string.Equals(requestedName, _compatAsmRef.Name, StringComparison.OrdinalIgnoreCase))
            return null;

        lock (_resolveLock)
        {
            if (_loadedCompatAssembly == null)
            {
                _loadedCompatAssembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => string.Equals(a.GetName().Name, _compatAsmRef.Name, StringComparison.OrdinalIgnoreCase));
            }

            if (_loadedCompatAssembly == null)
            {
                var managedPath = !string.IsNullOrEmpty(Paths.ManagedPath)
                    ? Path.Combine(Paths.ManagedPath, CompatDllFileName)
                    : string.Empty;
                var loadPath = File.Exists(managedPath) ? managedPath : _compatDllPath;
                if (File.Exists(loadPath))
                    _loadedCompatAssembly = Assembly.LoadFrom(loadPath);
            }

            return _loadedCompatAssembly;
        }
    }

    [TargetAssembly("Assembly-CSharp.dll")]
    public void PatchAssemblyCSharp(AssemblyDefinition assembly)
    {
        ApplyForwarders(assembly, "Assembly-CSharp.dll");
    }

    [TargetAssembly("HumanAPI.dll")]
    public void PatchHumanApi(AssemblyDefinition assembly)
    {
        ApplyForwarders(assembly, "HumanAPI.dll");
    }

    private void ApplyForwarders(AssemblyDefinition targetAsm, string targetFileName)
    {
        if (_compatAsmRef == null)
            return;

        var module = targetAsm.MainModule;
        var existingTypes = new HashSet<string>(
            module.Types.Select(t => string.IsNullOrEmpty(t.Namespace) ? t.Name : $"{t.Namespace}.{t.Name}"),
            StringComparer.Ordinal);
        var existingExports = new HashSet<string>(
            module.ExportedTypes.Select(t => string.IsNullOrEmpty(t.Namespace) ? t.Name : $"{t.Namespace}.{t.Name}"),
            StringComparer.Ordinal);

        var addedCompat = 0;
        var addedMoved = 0;

        if (_injectedByTarget.TryGetValue(targetFileName, out var compatList) && compatList.Count > 0)
        {
            var compatRef = EnsureAssemblyRef(module, _compatAsmRef.Name, _compatAsmRef.Version);
            foreach (var (ns, cls) in compatList)
            {
                var full = string.IsNullOrEmpty(ns) ? cls : $"{ns}.{cls}";
                if (existingTypes.Contains(full) || !existingExports.Add(full))
                    continue;

                module.ExportedTypes.Add(new ExportedType(ns, cls, module, compatRef) { IsForwarder = true });
                addedCompat++;
            }
        }

        if (_movedByTarget.TryGetValue(targetFileName, out var movedList) && movedList.Count > 0)
        {
            foreach (var (toAsmFile, ns, cls) in movedList)
            {
                var full = string.IsNullOrEmpty(ns) ? cls : $"{ns}.{cls}";
                if (existingTypes.Contains(full) || !existingExports.Add(full))
                    continue;

                var simpleAsmName = Path.GetFileNameWithoutExtension(toAsmFile);
                var toRef = EnsureAssemblyRef(module, simpleAsmName, new Version(0, 0, 0, 0));
                module.ExportedTypes.Add(new ExportedType(ns, cls, module, toRef) { IsForwarder = true });
                addedMoved++;
            }
        }

        Log.LogInfo(
            $"[FlatBridge.Preloader] Patched {targetFileName}: +{addedCompat} FlatCompat forwarders, +{addedMoved} moved-package forwarders.");
    }

    private static AssemblyNameReference EnsureAssemblyRef(ModuleDefinition module, string name, Version version)
    {
        var existing = module.AssemblyReferences.FirstOrDefault(
            r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
            return existing;

        var created = new AssemblyNameReference(name, version);
        module.AssemblyReferences.Add(created);
        return created;
    }

    private Dictionary<string, string> ParseManifest(string manifestPath)
    {
        var routes = new Dictionary<string, string>(StringComparer.Ordinal);
        var lineNo = 0;

        foreach (var rawLine in File.ReadLines(manifestPath))
        {
            lineNo++;
            var line = rawLine.TrimEnd('\r', '\n');
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal))
                continue;

            var parts = line.Split('\t');
            switch (parts[0])
            {
                case "route" when parts.Length == 3:
                    routes[parts[1]] = parts[2];
                    break;
                case "moved" when parts.Length == 5:
                    if (!_movedByTarget.TryGetValue(parts[1], out var list))
                    {
                        list = new List<(string, string, string)>();
                        _movedByTarget[parts[1]] = list;
                    }
                    list.Add((parts[2], parts[3], parts[4]));
                    break;
                default:
                    throw new InvalidDataException(
                        $"[FlatBridge.Preloader] Malformed manifest line {lineNo} in {manifestPath}: '{line}'");
            }
        }

        return routes;
    }

    [DataContract]
    private sealed class ScriptingAssembliesManifest
    {
        [DataMember(Name = "names")]
        public List<string>? Names { get; set; }

        [DataMember(Name = "types")]
        public List<int>? Types { get; set; }
    }

    private void EnsureRegisteredAsUnityUserAssembly()
    {
        var managedDir = Paths.ManagedPath;
        if (string.IsNullOrEmpty(managedDir) || !Directory.Exists(managedDir))
            return;

        var dataDir = Path.GetDirectoryName(managedDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(dataDir))
            return;

        StageCompatAssemblyToManaged(managedDir);
        RegisterInScriptingAssembliesJson(dataDir);
    }

    private void StageCompatAssemblyToManaged(string managedDir)
    {
        var managedCompatDst = Path.Combine(managedDir, CompatDllFileName);
        try
        {
            if (FilesHaveIdenticalSha256(_compatDllPath, managedCompatDst))
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.LogWarning($"[FlatBridge.Preloader] Could not inspect {managedCompatDst} ({ex.Message}); attempting refresh.");
        }

        if (TryReplaceFileAtomically(
                managedCompatDst,
                tmpPath => File.Copy(_compatDllPath, tmpPath, overwrite: true),
                $"stage {CompatDllFileName} into {managedDir}"))
        {
            Log.LogInfo($"[FlatBridge.Preloader] Staged {CompatDllFileName} into {managedDir}.");
        }
    }

    private void RegisterInScriptingAssembliesJson(string dataDir)
    {
        var jsonPath = Path.Combine(dataDir, "ScriptingAssemblies.json");
        if (!File.Exists(jsonPath))
            return;

        var serializer = new DataContractJsonSerializer(typeof(ScriptingAssembliesManifest));
        ScriptingAssembliesManifest? manifest;
        try
        {
            using var readStream = new FileStream(jsonPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            manifest = serializer.ReadObject(readStream) as ScriptingAssembliesManifest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SerializationException)
        {
            Log.LogWarning($"[FlatBridge.Preloader] Failed to parse {jsonPath} ({ex.Message}); skipping auto-registration.");
            return;
        }

        if (manifest?.Names == null || manifest.Types == null || manifest.Names.Count != manifest.Types.Count)
        {
            Log.LogWarning($"[FlatBridge.Preloader] Unexpected ScriptingAssemblies.json structure at {jsonPath}; skipping auto-registration.");
            return;
        }

        if (manifest.Names.Any(n => string.Equals(n, CompatDllFileName, StringComparison.OrdinalIgnoreCase)))
            return;

        manifest.Names.Add(CompatDllFileName);
        manifest.Types.Add(16);

        if (TryReplaceFileAtomically(
                jsonPath,
                tmpPath =>
                {
                    using var writeStream = File.Create(tmpPath);
                    serializer.WriteObject(writeStream, manifest);
                },
                $"register {CompatDllFileName} in {jsonPath}"))
        {
            Log.LogInfo($"[FlatBridge.Preloader] Registered {CompatDllFileName} (type=16) in {jsonPath}.");
        }
    }

    private bool TryReplaceFileAtomically(string targetPath, Action<string> writeTemp, string operationLabel)
    {
        var tmpPath = targetPath + ".tmp";
        var bakPath = targetPath + ".bak";
        var backedUp = false;

        try
        {
            writeTemp(tmpPath);

            if (File.Exists(targetPath))
            {
                if (File.Exists(bakPath))
                    File.Delete(bakPath);
                File.Move(targetPath, bakPath);
                backedUp = true;
            }

            try
            {
                File.Move(tmpPath, targetPath);
            }
            catch
            {
                if (backedUp && !File.Exists(targetPath) && File.Exists(bakPath))
                    File.Move(bakPath, targetPath);
                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteScratchFile(tmpPath);
            Log.LogWarning($"[FlatBridge.Preloader] Could not {operationLabel} ({ex.Message}).");
            return false;
        }

        if (backedUp)
            TryDeleteScratchFile(bakPath);

        return true;
    }

    private void TryDeleteScratchFile(string path)
    {
        if (!File.Exists(path))
            return;

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.LogWarning($"[FlatBridge.Preloader] Could not remove temp file {path} ({ex.Message}).");
        }
    }

    private static bool FilesHaveIdenticalSha256(string pathA, string pathB)
    {
        if (!File.Exists(pathA) || !File.Exists(pathB))
            return false;

        var infoA = new FileInfo(pathA);
        var infoB = new FileInfo(pathB);
        if (infoA.Length != infoB.Length)
            return false;

        using var sha = SHA256.Create();
        byte[] hashA;
        using (var fsA = new FileStream(pathA, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            hashA = sha.ComputeHash(fsA);

        byte[] hashB;
        using (var fsB = new FileStream(pathB, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            hashB = sha.ComputeHash(fsB);

        return hashA.AsSpan().SequenceEqual(hashB);
    }
}
