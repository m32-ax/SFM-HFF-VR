using HumanAPI;
using I2.Loc;
using Multiplayer;
using Sfm.FlatBridge.VR.Crossplay;
using UnityEngine;

namespace Sfm.FlatBridge.VR.Levels;

/// <summary>
///     Single source of truth for official Flat level &amp; lobby catalogs, display titles,
///     catalog folder keys, and singleplayer/crossplay menu gating.
/// </summary>
internal static class FlatLevelCatalog
{
    public const ulong BuiltInLobbyMaxId = 128UL;
    public const ulong WorkshopMinPublishedId = 33UL;
    public const ulong VrBuiltInLobbyCount = 3UL;

    private static readonly string[] FlatBuiltInLevels =
    {
        "Intro",
        "Push",
        "Carry",
        "Climb",
        "Break",
        "Siege",
        "River",
        "Power",
        "Aztec",
        "Halloween",
        "Steam_merged",
        "Ice_merged",
        "Intro_Reprise",
        "Credits"
    };

    private static readonly string[] FlatEditorPickLevels =
    {
        "Thermal",
        "Factory",
        "Golf",
        "City",
        "Forest",
        "Lab",
        "Lumber",
        "RedRock",
        "Tower",
        "Miniature",
        "CopperWorld",
        "Naval",
        "Naval_Ben",
        "OceanAdventure",
        "Dockyard",
        "Museum",
        "Hike",
        "Candyland",
        "Facility",
        "SteamPunk",
        "Viking",
        "Anniversary",
        "Jail"
    };

    private static readonly string[] DefaultFlatBuiltInLobbies =
    {
        "WorkshopLobby",
        "Lobby",
        "Xmas",
        "Zodiac"
    };

    // Mirrors Flat's HFFResources.LobbyParams schedule evaluated by WorkshopRepository.InitializeSeasonalLobbies().
    private static readonly (int StartMonth, int StartDay, int EndMonth, int EndDay, string[] Order)[] SeasonalFlatLobbyWindows =
    {
        (12, 1, 1, 6, new[] { "Xmas", "WorkshopLobby", "Lobby", "Zodiac" }),
        (1, 18, 2, 28, new[] { "Zodiac", "WorkshopLobby", "Lobby", "Xmas" })
    };

    private static readonly string[] ActiveFlatBuiltInLobbies = ResolveActiveFlatBuiltInLobbies();

    private static string[] ResolveActiveFlatBuiltInLobbies()
    {
        var now = DateTime.Now;
        for (var i = 0; i < SeasonalFlatLobbyWindows.Length; i++)
        {
            var window = SeasonalFlatLobbyWindows[i];
            var start = new DateTime(now.Year, window.StartMonth, window.StartDay);
            var end = new DateTime(now.Year, window.EndMonth, window.EndDay);
            // Intentionally preserve Flat's exact InitializeSeasonalLobbies() year-wrap check
            // (including Jan 1-5 falling back to default) so VR built-in lobby IDs match Flat hosts 1:1.
            if (end < start)
                end = end.AddYears(1);
            if (now > start && now < end)
                return window.Order;
        }

        return DefaultFlatBuiltInLobbies;
    }

    private static readonly Dictionary<string, string> BuiltInLocalizationKeyOverrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Push"] = "Train",
        ["River"] = "Water",
        ["Steam_merged"] = "Steam",
        ["Ice_merged"] = "Ice"
    };

    private static readonly Dictionary<string, string> FriendlyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RedRock"] = "Red Rock",
        ["CopperWorld"] = "Copper World",
        ["Naval_Ben"] = "Port",
        ["OceanAdventure"] = "Underwater",
        ["SteamPunk"] = "Clockwork",
        ["WorkshopLobby"] = "Workshop Lobby",
        ["Intro_Reprise"] = "Intro Reprise"
    };

    private static bool _flatEditorPickPopulated;
    private static bool _flatBuiltInLobbiesPopulated;
    private static bool _flatBuiltInExtrasPopulated;

    /// <summary>
    ///     Returns <c>true</c> only in pure singleplayer when local Flat menu &amp; repacked-bundle support
    ///     is enabled. Multiplayer VR host and VR client sessions stay 100% VR-native unless connected to a
    ///     Flat host (<see cref="CrossplaySession.IsFlat" />).
    /// </summary>
    public static bool ShouldUseLocalFlatContent(bool requireRepackedPresent = true)
    {
        return Plugin.Settings.Enabled.Value &&
               Plugin.Settings.UseFlatLevelsInSingleplayer.Value &&
               !NetGame.isNetStarted &&
               !NetGame.isNetStarting &&
               !NetGame.isClient &&
               !NetGame.isServer &&
               !MultiplayerSelectLobbyMenu.InLobbySelectMenu &&
               (!requireRepackedPresent || FlatLevelLoader.HasAnyRepackedLevels());
    }

    public static bool ShouldUseFlatMenuCatalog()
    {
        return Plugin.Settings.Enabled.Value &&
               (CrossplaySession.IsFlat || ShouldUseLocalFlatContent(requireRepackedPresent: true));
    }

    public static string GetCatalogFolderPath(WorkshopItemSource levelType, ulong levelId)
    {
        return levelType switch
        {
            WorkshopItemSource.BuiltIn => "builtin:" + levelId,
            WorkshopItemSource.EditorPick => "editorpick:" + levelId,
            WorkshopItemSource.BuiltInLobbies => "builtinlobby:" + levelId,
            _ => "ws:" + levelId + "/"
        };
    }

    public static string? ResolveFlatSceneName(WorkshopItemSource levelType, ulong levelNumber)
    {
        return levelType switch
        {
            WorkshopItemSource.BuiltIn when levelNumber < (ulong)FlatBuiltInLevels.Length => FlatBuiltInLevels[levelNumber],
            WorkshopItemSource.EditorPick when levelNumber < (ulong)FlatEditorPickLevels.Length => FlatEditorPickLevels[levelNumber],
            _ => null
        };
    }

    public static string? ResolveFlatBuiltInLobbyName(ulong lobbyId)
    {
        return lobbyId < (ulong)ActiveFlatBuiltInLobbies.Length ? ActiveFlatBuiltInLobbies[lobbyId] : null;
    }

    public static string ResolveAuthoritativeFlatLobbyName(string fallbackSceneName, ulong lobbyId)
    {
        return ResolveFlatBuiltInLobbyName(lobbyId) ?? fallbackSceneName;
    }

    public static string GetFlatLevelDisplayTitle(WorkshopItemSource levelType, string sceneName)
    {
        var locKey = levelType == WorkshopItemSource.BuiltIn &&
                     BuiltInLocalizationKeyOverrides.TryGetValue(sceneName, out var mapped)
            ? mapped
            : sceneName;
        return ResolveDisplayTitle("LEVEL/", locKey, sceneName);
    }

    public static string GetFlatLobbyDisplayTitle(ulong lobbyId)
    {
        var lobbyName = ResolveFlatBuiltInLobbyName(lobbyId);
        return string.IsNullOrEmpty(lobbyName)
            ? $"Lobby #{lobbyId}"
            : ResolveDisplayTitle("LOBBY/", lobbyName!, lobbyName!);
    }

    public static void PopulateFlatEditorPickLevels(WorkshopRepository repo, bool includeUnavailableForLobbyUi)
    {
        PopulateCatalog(
            repo,
            FlatEditorPickLevels,
            WorkshopItemSource.EditorPick,
            WorkshopItemType.Level,
            thumbDir: "LevelImages/",
            includeUnavailableForLobbyUi,
            static (_, name) => GetFlatLevelDisplayTitle(WorkshopItemSource.EditorPick, name),
            static (index, name) => HasExactVrBuiltInMatch(WorkshopItemSource.EditorPick, (ulong)index, name),
            // Flat's WorkshopRepository.LoadEditorPickLevels skips index 11 ("Naval"): 10=CopperWorld -> 12=Naval_Ben.
            skipIndex: 11);
        _flatEditorPickPopulated = true;
    }

    public static void PopulateFlatBuiltInLobbies(WorkshopRepository repo, bool includeUnavailableForLobbyUi)
    {
        PopulateCatalog(
            repo,
            ActiveFlatBuiltInLobbies,
            WorkshopItemSource.BuiltInLobbies,
            WorkshopItemType.Lobbies,
            thumbDir: "LobbyImages/",
            includeUnavailableForLobbyUi,
            static (index, _) => GetFlatLobbyDisplayTitle((ulong)index),
            static (_, name) => Application.CanStreamedLevelBeLoaded(name));
        _flatBuiltInLobbiesPopulated = true;
    }

    public static void EnsureFlatBuiltInExtras(WorkshopRepository repo)
    {
        if (repo == null || repo.levelRepo == null)
            return;

        for (var i = 12; i < FlatBuiltInLevels.Length; i++)
        {
            var sceneName = FlatBuiltInLevels[i];
            repo.levelRepo.AddItem(WorkshopItemSource.BuiltIn, new BuiltinLevelMetadata
            {
                folder = GetCatalogFolderPath(WorkshopItemSource.BuiltIn, (ulong)i),
                workshopId = (ulong)i,
                levelType = WorkshopItemSource.BuiltIn,
                itemType = WorkshopItemType.Level,
                internalName = sceneName,
                title = GetFlatLevelDisplayTitle(WorkshopItemSource.BuiltIn, sceneName),
                _thumbPath = "res:LevelImages/" + sceneName
            });
        }

        _flatBuiltInExtrasPopulated = true;
    }

    public static void ClearAllStaleFlatCatalogs(WorkshopRepository? repo)
    {
        if (repo == null)
            return;

        ClearStaleFlatCatalogIfNeeded(repo, WorkshopItemSource.EditorPick);
        ClearStaleFlatCatalogIfNeeded(repo, WorkshopItemSource.BuiltInLobbies);
        ClearStaleFlatCatalogIfNeeded(repo, WorkshopItemSource.BuiltIn);
    }

    public static void ClearStaleFlatCatalogIfNeeded(WorkshopRepository repo, WorkshopItemSource source)
    {
        if (repo == null || repo.levelRepo == null)
            return;

        switch (source)
        {
            case WorkshopItemSource.EditorPick when _flatEditorPickPopulated:
                repo.levelRepo.Clear(WorkshopItemSource.EditorPick);
                _flatEditorPickPopulated = false;
                break;
            case WorkshopItemSource.BuiltInLobbies when _flatBuiltInLobbiesPopulated:
                repo.levelRepo.Clear(WorkshopItemSource.BuiltInLobbies);
                _flatBuiltInLobbiesPopulated = false;
                break;
            case WorkshopItemSource.BuiltIn when _flatBuiltInExtrasPopulated:
                repo.levelRepo.Clear(WorkshopItemSource.BuiltIn);
                _flatBuiltInExtrasPopulated = false;
                break;
        }
    }

    public static bool HasExactVrBuiltInMatch(WorkshopItemSource levelType, ulong levelNumber, string expectedSceneName)
    {
        var game = Game.instance;
        var vrArray = game == null
            ? null
            : (levelType == WorkshopItemSource.BuiltIn ? game.levels : game.editorPickLevels);

        if (vrArray == null || levelNumber >= (ulong)vrArray.Length)
            return false;

        var vrSceneName = vrArray[levelNumber];
        return string.Equals(vrSceneName, expectedSceneName, StringComparison.OrdinalIgnoreCase) &&
               Application.CanStreamedLevelBeLoaded(vrSceneName);
    }

    private static void PopulateCatalog(
        WorkshopRepository repo,
        string[] sceneNames,
        WorkshopItemSource source,
        WorkshopItemType itemType,
        string thumbDir,
        bool includeUnavailableForLobbyUi,
        Func<int, string, string> titleResolver,
        Func<int, string, bool> hasExactBuiltin,
        int? skipIndex = null)
    {
        if (repo == null || repo.levelRepo == null)
            return;

        repo.levelRepo.Clear(source);

        for (var i = 0; i < sceneNames.Length; i++)
        {
            if (skipIndex.HasValue && i == skipIndex.Value)
                continue;

            var sceneName = sceneNames[i];
            if (!includeUnavailableForLobbyUi)
            {
                var hasRepacked = FlatLevelLoader.HasRepackedBundle(sceneName);
                if (!hasRepacked && !hasExactBuiltin(i, sceneName))
                    continue;
            }

            repo.levelRepo.AddItem(source, new BuiltinLevelMetadata
            {
                folder = GetCatalogFolderPath(source, (ulong)i),
                workshopId = (ulong)i,
                levelType = source,
                itemType = itemType,
                internalName = sceneName,
                title = titleResolver(i, sceneName),
                _thumbPath = "res:" + thumbDir + sceneName
            });
        }
    }

    private static string ResolveDisplayTitle(string locPrefix, string locKey, string fallbackSceneName)
    {
        var term = locPrefix + locKey;
        var localized = ScriptLocalization.Get(term);
        if (!IsMissingLocalization(localized, term))
            return localized;

        return FriendlyNames.TryGetValue(fallbackSceneName, out var friendly) ? friendly : fallbackSceneName;
    }

    private static bool IsMissingLocalization(string? localized, string key)
    {
        return string.IsNullOrWhiteSpace(localized) ||
               string.Equals(localized, key, StringComparison.OrdinalIgnoreCase) ||
               localized!.StartsWith("Missing:", StringComparison.OrdinalIgnoreCase);
    }
}
