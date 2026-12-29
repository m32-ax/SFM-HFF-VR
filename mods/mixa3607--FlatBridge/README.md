# FlatBridge

Unified VR-to-Flat parity and crossplay mod suite for **Human Fall Flat VR** (`Unity 2022.3.26f1` x64, `netCode=18`, Steam AppID `2777220`) targeting **Human Fall Flat** (`Unity 2017.4.13f1` x86, `netCode=33`, Steam AppID `477160`).

## Architecture & Contracts

```mermaid
flowchart LR
    Preloader["FlatBridge.Preloader\n(BepInEx/patchers/FlatBridge)"] --> Unity["Unity 2022.3 VR Runtime"]
    Plugin["FlatBridge.VR\n(BepInEx/plugins/FlatBridge)"] --> Unity
    Repacker["FlatLevelRepacker CLI\n+ RepackFlatLevels.bat"] -->|"BepInEx/plugins/FlatBridge/\nFlatRepackedLevels/"| Plugin
    Plugin <-->|"Steam Online / LAN\nnetCode 33 (+vrhands1)"| FlatHost["FlatBridge.Flat (optional)\n(Human.exe host, net46)"]
```

- **VR↔VR isolation**: singleplayer Flat menus and official Flat level redirection are gated strictly to pure singleplayer or active Flat crossplay sessions (`WireMode != VrNative`). Hosting a VR lobby or joining a VR host (`netCode=18`) remains 100% VR-native.
- **Preloader + Plugin boundary**: `FlatBridge.Preloader` runs before Unity loads `Assembly-CSharp.dll` / `ScriptingAssemblies.json` / `SteamAPI_Init()` to configure `SteamAppId=477160` (when `[Steam] UseFlatAppId = true`), forward missing Flat script types via `Mono.Cecil` `ExportedType` entries, and register `Sfm.FlatBridge.CompatScripts.dll` as a Unity User Assembly (`type=16`). Both assemblies publish into a single unified VR payload exposed by [`vr/layer.yaml`](vr/layer.yaml).
- **Steam profile protection**: when running under spoofed AppID `477160`, `SteamRemoteStorage` writes/deletes and `SteamUserStats` mutations are blocked so VR sessions never modify the player's flat Steam Cloud saves, stats, or achievements.
- **Self-contained plugin data**: repacked official Flat levels and `thumbnails.bundle` default to `BepInEx/plugins/FlatBridge/FlatRepackedLevels/` (overridable via `[FlatContent] RepackedLevelsDir`).
- **CI / fresh-clone buildability**: all projects compile solely from tracked reference packages in [`mods/mixa3607--SfmMods/refs/`](../mixa3607--SfmMods/refs/) (`Sfm.GameRefs.HumanFallFlatVR` + `Sfm.GameRefs.HumanFallFlat`) and prebuilt compatibility binaries in `prebuilt/` — neither `original/files/`, sibling `SFM-HFF-Flat`, nor Unity Editor is required for normal builds.

## Prebuilt Binary Provenance

- `prebuilt/flat-shaders.bundle`: compiled from `SFM-HFF-Flat` (`public-26159008`) missing shaders + VR Single-Pass Instanced stereo overrides in `tools/shader-overrides/` via `tools/build-shaders.sh` (Unity `2022.3.26f1`).
- `prebuilt/Sfm.FlatBridge.CompatScripts.dll` & `prebuilt/flat-scripts-manifest.tsv`: generated from `SFM-HFF-Flat` (`public-26159008`) missing level scripts + `tools/script-overrides/` via `tools/sync-flat-compat.ts` and `tools/CompatScripts/Sfm.FlatBridge.CompatScripts.csproj`.
- `src/FlatBridge.Repacker/assets/classdata.tpk`: pinned AssetsTools.NET type-tree class database for Unity `2017.4` / `2022.3` bundle repacking.

## Build & Packaging

```sh
# Build and publish SFM profile layers (VR + Flat host + CLI)
dotnet publish mods/mixa3607--FlatBridge/src/FlatBridge.slnx -c Release

# Package all 12 VR/Flat release artifacts and User-All-In-One bundles into mods/output/release/
./mods/package-release.sh
```

`mods/package-release.sh` produces versioned archives under `mods/output/release/`, including the two end-user release bundles:
- `VR-User-All-In-One-<ver>.zip` (`VR-BepInEx` + `VR-ConfigReloader` + `VR-FlatBridge`): extract into the `HumanFallFlatVR` root, then drag-and-drop the flat `Human Fall Flat` folder (or `Human.exe` / `Human_Data`) onto `BepInEx/plugins/FlatBridge/RepackFlatLevels.bat`.
- `Flat-User-All-In-One-<ver>.zip` (`Flat-BepInEx` + `Flat-ConfigReloader` + `Flat-FlatBridge`): optional bundle for flat `Human Fall Flat` hosts to enable full 6DoF VR hands for joining VR players.

## Updating After a Flat Game Patch

1. Update the sibling `SFM-HFF-Flat` baseline and regenerate `Sfm.GameRefs.HumanFallFlat` into `mods/mixa3607--SfmMods/refs/` (`./tools/sfm-tools.sh mods pack-refs --repo-root ../SFM-HFF-Flat --output-dir mods/mixa3607--SfmMods/refs --clean`) and update `mods/mixa3607--SfmMods/src/Build/FlatGame.props`.
2. Re-sync scripts and shaders:
   ```sh
   deno run --allow-read --allow-write --allow-env mods/mixa3607--FlatBridge/tools/sync-flat-compat.ts
   ./mods/mixa3607--FlatBridge/tools/build-shaders.sh
   dotnet build mods/mixa3607--FlatBridge/tools/CompatScripts/Sfm.FlatBridge.CompatScripts.csproj -c Release
   cp mods/mixa3607--FlatBridge/tools/CompatScripts/bin/Release/netstandard2.1/Sfm.FlatBridge.CompatScripts.dll \
      mods/mixa3607--FlatBridge/prebuilt/Sfm.FlatBridge.CompatScripts.dll
   ```
3. Rebuild and verify `mods/mixa3607--FlatBridge/src/FlatBridge.slnx`.
