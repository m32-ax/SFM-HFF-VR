using HarmonyLib;
using HumanAPI;

namespace Sfm.FlatBridge.VR.Compat;

/// <summary>
///     Temporarily substitutes <c>builtin:HumanDefaultBody</c> during <see cref="RagdollCustomization.RebindMain" />
///     when a player wears a Flat-only or unsubscribed <c>ModelFull</c> skin, preventing invisible ragdolls while
///     keeping the caller's preset metadata and CRC untouched.
/// </summary>
internal static class FlatSkinFallback
{
    private const string DefaultFullBodyModel = "builtin:HumanDefaultBody";

    [HarmonyPatch(typeof(RagdollCustomization), "RebindMain")]
    [HarmonyPrefix]
    private static void EnsureMainModelExistsPrefix(RagdollPresetMetadata? preset, out string? __state)
    {
        __state = null;
        if (!Plugin.Settings.FallbackMissingSkins.Value || preset?.main == null)
            return;

        var repo = WorkshopRepository.instance?.GetPartRepository(WorkshopItemType.ModelFull);
        if (repo == null)
            return;

        var originalPath = preset.main.modelPath;
        if (string.IsNullOrEmpty(originalPath) || repo.GetItem(originalPath) == null)
        {
            __state = originalPath ?? string.Empty;
            Plugin.LogVerbose(
                $"[FlatBridge.Skins] Missing ModelFull '{originalPath ?? "<null>"}'; temporarily substituting '{DefaultFullBodyModel}'.");
            preset.main.modelPath = DefaultFullBodyModel;
        }
    }

    [HarmonyPatch(typeof(RagdollCustomization), "RebindMain")]
    [HarmonyFinalizer]
    private static void RestoreMainModelPathFinalizer(RagdollPresetMetadata? preset, string? __state)
    {
        if (__state != null && preset?.main != null)
            preset.main.modelPath = __state.Length == 0 ? null : __state;
    }
}
