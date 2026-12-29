# Mods

Each `<author>--<mod-or-project>/` directory owns a self-contained runtime component (such as BepInEx), mod project, solution producing several mods, or ready-made distribution.

## Contracts

- **Ownership**: keep sources, assets, build recipes, and outputs inside the component directory. Recipes must never write into `original/`, `extracted/`, another component, or a profile's run tree.
- **Payloads**: a payload is a game-root-relative directory of installable files (no sources, archives, or build intermediates). One component may expose multiple payloads via separate `layer.yaml` files.
- **Profiles**: profiles select payloads explicitly and never build components implicitly; build/publish payloads first. See [`tools/dotnet/Sfm.Tools/docs/profile.md`](../tools/dotnet/Sfm.Tools/docs/profile.md) for layer semantics.
- **Versioning & Release Packaging**: all plugins share `ModVersion` via [`ModVersion.targets`](mixa3607--SfmMods/src/Build/ModVersion.targets) (defaults to `0.0.0-local` for direct `dotnet` builds). Run `./mods/package-release.sh` to resolve the version (exact `v*` tag stripped of `v`, else `0.0.0-g<short_sha>`) and package all 12 VR/Flat modular and `*-User-All-In-One` archives into disposable `mods/output/release/`.
- **Tracking**: keep disposable build output out of Git; ready-made binaries may be tracked with provenance in the component README.
