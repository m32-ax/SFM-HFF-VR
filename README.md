# Human Fall Flat VR — Mods

Mods for **Human Fall Flat VR** (plus an optional companion mod for flat **Human Fall Flat** hosts) adding VR ↔ Flat crossplay, Steam Workshop & Steam Online matchmaking, official flat levels in VR, and utility plugins.

<img src="./screenshot.png" width="500rem">

## Mods

### Included in End-User Releases (`*-User-All-In-One-*.zip`)

Each `User-All-In-One` archive bundles a preconfigured **BepInEx 6 Mono** loader (`x64` for VR, `x86` for Flat) together with the core mods:

- **FlatBridge (VR)** — enables VR ↔ Flat crossplay, Steam Online public lobbies & friend invites, Steam Workshop (subscribed levels & lobbies), and locally repacked official flat levels/lobbies inside **Human Fall Flat VR**. Keeps VR ↔ VR multiplayer 100% VR-native, supplies VR stereo-compatible flat shaders, missing flat scripts, and skin fallbacks, and includes `FlatLevelRepacker` + `RepackFlatLevels.bat`.
- **FlatBridge VR Hands (Flat Host, optional)** — companion mod for flat **Human Fall Flat** hosts that advertises VR hands support to joining VR `FlatBridge` clients and simulates full independent 6DoF VR hands, headset, and lean without affecting vanilla flat players.
- **ConfigReloader** — watches `BepInEx/config/*.cfg` and hot-reloads edits automatically on save (or on `F6`) with an in-game notification overlay.

### Optional & Developer Mods

Standalone modular archives for the mods below are built alongside the release bundles by the packaging workflow and `./mods/package-release.sh` (not bundled into `User-All-In-One`; extract into the game root on top of BepInEx or a `User-All-In-One` install):

- **LanTransport** (`VR-LanTransport` / `Flat-LanTransport`) — replaces Steam networking with direct UDP LAN (`LiteNetLib`) discovery and direct-IP join for Steam-free local multiplayer.
- **DesktopBypass** (`VR-DesktopBypass`) — lets you launch, play, and test **Human Fall Flat VR** on a flat desktop with mouse & keyboard (including toggleable `F` fly/noclip god mode) when no VR headset is connected; stays dormant automatically whenever an XR headset is active.
- **RuntimeControl** (`VR-RuntimeControl`) — developer loopback HTTP server for inspecting live Unity state, reading logs, capturing screenshots, and executing C# snippets on the main thread.

## Installation

### Prerequisites

- **Human Fall Flat VR** on Steam.
- **Human Fall Flat** (flat edition) on Steam is needed to:
  - Browse flat Steam Online lobbies, accept flat invites, and use Steam Workshop under flat Steam AppID `477160` (enabled by default; flat Steam Cloud saves, stats, and achievements are write-protected so VR sessions never touch your flat profile).
  - Repack official flat levels and thumbnails locally on your PC (this repository does not redistribute game assets).

### 1. VR Players (`Human Fall Flat VR`)

1. Download the latest **`VR-User-All-In-One-*.zip`** from the **Releases** page.
2. Extract its contents directly into your **Human Fall Flat VR** folder (next to `HumanFallFlatVR.exe`, so `winhttp.dll`, `doorstop_config.ini`, and `BepInEx/` sit in the game root).
3. *(Recommended)* Repack the official flat levels (see below).
4. Launch **Human Fall Flat VR**.

### 2. Repacking Official Flat Levels (VR)

To play official flat levels and lobbies in singleplayer or when joining a flat host, repack them once from your local **Human Fall Flat** installation:

1. Ensure flat **Human Fall Flat** is installed on your PC.
2. Inside your **Human Fall Flat VR** folder, open `BepInEx/plugins/FlatBridge/`.
3. **Drag and drop** your flat **Human Fall Flat** installation folder (or `Human.exe`, or `Human_Data`) onto **`RepackFlatLevels.bat`**.
4. Wait until the console displays `[DONE] Flat levels and thumbnails repacked successfully!`. Repacked bundles are written to `BepInEx/plugins/FlatBridge/FlatRepackedLevels/` (`FlatLevelRepacker.exe` is self-contained and requires no separate `.NET` runtime).

> [!TIP]
> Re-run `RepackFlatLevels.bat` after any flat **Human Fall Flat** game update to keep your repacked levels in sync with flat hosts.

If you skip repacking, Steam Workshop levels and VR ↔ VR multiplayer still work, but official flat levels and lobbies cannot be loaded in singleplayer or on a flat host (FlatBridge will disconnect cleanly with a repack hint when a flat host loads a missing official level).

### 3. Flat Hosts (`Human Fall Flat`, Optional)

1. Download the latest **`Flat-User-All-In-One-*.zip`** from the **Releases** page.
2. Extract its contents directly into your flat **Human Fall Flat** folder (next to `Human.exe`).
3. Launch **Human Fall Flat** and host as usual. Vanilla flat players can join your lobby without installing any mods.

## What If the Host Does Not Have the Mod?

**Crossplay still works even if the flat host is completely unmodded.** The only difference is how your VR hands are simulated on the server:

| Host setup | Crossplay works? | VR hand control | Effect on flat players |
| --- | --- | --- | --- |
| **Flat host without mod** (vanilla `Human Fall Flat`) | Yes | **Flat-aim mode** — hands are linked to flat aim direction instead of independent 6DoF positions (an in-VR notice banner explains this on join) | None |
| **Flat host with `Flat-User-All-In-One`** (`FlatBridge.Flat`) | Yes | **Full 6DoF VR hands**, headset tracking, and lean (detected automatically) | None — vanilla flat clients need no mod |
| **VR host** (`Human Fall Flat VR`) | Native VR | Native VR (FlatBridge crossplay layer stays inactive) | N/A |

## Configuration & Uninstalling

- Config files are generated on first launch under `BepInEx/config/` (`sfm.flat-bridge.vr.cfg`, `sfm.flat-bridge.flat.cfg`, `mixa3607.sfm.configreloader.cfg`).
- Most settings hot-reload automatically when saved (or when pressing `F6`) via `ConfigReloader`.
- Startup settings in `sfm.flat-bridge.vr.cfg` (`[General] Enabled` and `[Steam] UseFlatAppId`) are read before Unity initializes Steamworks and require restarting the game. Setting `UseFlatAppId = false` keeps the native VR Steam AppID (`2777220`), which disables flat Steam Online matchmaking and flat Steam Workshop.
- **To uninstall**, remove `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, and the `BepInEx/` folder from the game directory.

## Development

For building mods from source, packaging releases, updating after game patches, and contributor guidelines, see [`DEVELOPMENT.md`](DEVELOPMENT.md).

## License

This repository's own code, scripts, and documentation are licensed under the [Mozilla Public License 2.0](LICENSE) (`MPL-2.0`).

Third-party tools and mods referenced as submodules under `vendor/` and `mods/` retain their own upstream licenses. This repository does not include game files or proprietary third-party software.
