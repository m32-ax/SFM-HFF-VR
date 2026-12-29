#nullable enable

using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Mono.Cecil;

namespace Sfm.FlatBridge.Repacker;

/// <summary>
///     Wraps <see cref="MonoCecilTempGenerator" /> so stripped or editor-only scripts (whose
///     <see cref="MonoCecilTempGenerator.GetTemplateField" /> throws <see cref="NullReferenceException" />
///     or <see cref="AssemblyResolutionException" />, or returns <c>null</c> when a type/assembly is
///     absent from <c>Managed/</c>) log a diagnostic warning and keep the base <c>MonoBehaviour</c>
///     template instead of aborting the scene repack.
/// </summary>
internal sealed class SafeMonoTempGenerator : IMonoBehaviourTemplateGenerator
{
    private readonly MonoCecilTempGenerator _inner;
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);

    public SafeMonoTempGenerator(string managedPath)
    {
        _inner = new MonoCecilTempGenerator(managedPath);
    }

    public AssetTypeTemplateField? GetTemplateField(
        AssetTypeTemplateField baseField,
        string assemblyName,
        string nameSpace,
        string className,
        UnityVersion unityVersion)
    {
        try
        {
            var result = _inner.GetTemplateField(baseField, assemblyName, nameSpace, className, unityVersion);
            if (result == null)
                WarnOnce(assemblyName, nameSpace, className, "returned null template (assembly or type missing in Managed/)");
            return result;
        }
        catch (Exception ex) when (ex is NullReferenceException or AssemblyResolutionException)
        {
            WarnOnce(assemblyName, nameSpace, className, $"{ex.GetType().Name}: {ex.Message}");
            return baseField;
        }
    }

    private void WarnOnce(string assemblyName, string nameSpace, string className, string reason)
    {
        var key = $"{assemblyName}::{nameSpace}.{className}";
        if (_warned.Add(key))
            Console.Error.WriteLine($"[Repack][Warn] MonoCecilTempGenerator fallback for '{key}' ({reason}); keeping base MonoBehaviour template.");
    }

    public void Dispose()
    {
        _inner.Dispose();
    }
}
