#!/usr/bin/env bash
set -euo pipefail

# Builds and packages all 12 VR (x64) and Flat (x86) mod artifacts and User-All-In-One bundles.
#
# Artifacts written to <out-dir> (default: mods/output/release):
#   VR-BepInEx-<ver>.zip             Flat-BepInEx-<ver>.zip
#   VR-FlatBridge-<ver>.zip          Flat-FlatBridge-<ver>.zip
#   VR-LanTransport-<ver>.zip        Flat-LanTransport-<ver>.zip
#   VR-ConfigReloader-<ver>.zip      Flat-ConfigReloader-<ver>.zip
#   VR-DesktopBypass-<ver>.zip
#   VR-RuntimeControl-<ver>.zip
#   VR-User-All-In-One-<ver>.zip     (VR-BepInEx + VR-ConfigReloader + VR-FlatBridge)
#   Flat-User-All-In-One-<ver>.zip   (Flat-BepInEx + Flat-ConfigReloader + Flat-FlatBridge)
#   SHA256SUMS.txt

usage() {
    cat <<'EOF'
Usage: ./mods/package-release.sh [--version <semver>] [--out-dir <dir>] [--rebuild-bepinex] [--print-version]

Options:
  --version <semver>  Explicit SemVer version (optional leading 'v' is stripped; no '+meta').
                      Defaults to exact git tag 'v*' on HEAD, else '0.0.0-g<short_sha>'.
  --out-dir <dir>     Output directory for packaged zip files (default: mods/output/release).
  --rebuild-bepinex   Force rebuilding VR (x64) and Flat (x86) BepInEx payloads via Docker.
  --print-version     Print the resolved version and exit without building.
  -h, --help          Show this help text.
EOF
}

MODS_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd -- "$MODS_DIR/.." && pwd)"
OUT_DIR="$MODS_DIR/output/release"
VERSION_ARG=""
VERSION_SET=0
REBUILD_BEPINEX=0
PRINT_VERSION_ONLY=0

while (($# > 0)); do
    case "$1" in
        --version)
            if (($# < 2)); then
                echo "Error: --version requires a value." >&2
                exit 2
            fi
            VERSION_ARG="$2"
            VERSION_SET=1
            shift 2
            ;;
        --out-dir)
            if (($# < 2)); then
                echo "Error: --out-dir requires a value." >&2
                exit 2
            fi
            OUT_DIR="$2"
            shift 2
            ;;
        --rebuild-bepinex)
            REBUILD_BEPINEX=1
            shift
            ;;
        --print-version)
            PRINT_VERSION_ONLY=1
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            echo "Error: unknown argument '$1'." >&2
            usage >&2
            exit 2
            ;;
    esac
done

resolve_version() {
    local raw=""
    if (( VERSION_SET == 1 )); then
        if [[ -z "$VERSION_ARG" ]]; then
            echo "Error: --version must not be empty." >&2
            exit 2
        fi
        raw="${VERSION_ARG#v}"
    elif [[ "${GITHUB_REF_TYPE:-}" == "tag" && "${GITHUB_REF_NAME:-}" == v* ]]; then
        raw="${GITHUB_REF_NAME#v}"
    else
        local exact_tag
        if exact_tag="$(git -C "$REPO_ROOT" describe --exact-match --tags --match 'v*' HEAD 2>/dev/null)"; then
            raw="${exact_tag#v}"
        else
            local short_sha
            short_sha="$(git -C "$REPO_ROOT" rev-parse --short=7 HEAD)"
            raw="0.0.0-g${short_sha}"
        fi
    fi

    # Strict SemVer 2.0 without '+build' metadata (GitHub Releases rewrites '+' to '.' in asset names).
    if [[ ! "$raw" =~ ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-((0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(\.(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?$ ]]; then
        echo "Error: invalid SemVer version '$raw' (expected X.Y.Z or X.Y.Z-prerelease, no '+meta')." >&2
        exit 2
    fi

    local core="${raw%%-*}"
    local major minor patch
    IFS='.' read -r major minor patch <<< "$core"
    if (( major > 65534 || minor > 65534 || patch > 65534 )); then
        echo "Error: version '$raw' exceeds PE AssemblyVersion/FileVersion maximum (65534)." >&2
        exit 2
    fi
    printf '%s\n' "$raw"
}

VERSION="$(resolve_version)"
if (( PRINT_VERSION_ONLY == 1 )); then
    printf '%s\n' "$VERSION"
    exit 0
fi

if (( VERSION_SET == 0 )) && [[ -n "$(git -C "$REPO_ROOT" status --porcelain)" ]]; then
    echo "[release][Warn] Working tree has uncommitted changes; packaging as version '$VERSION'." >&2
fi

echo "[release] Packaging version: $VERSION"
echo "[release] Output directory : $OUT_DIR"

BEPINEX_DIR="$MODS_DIR/BepInEx--BepInEx"
VR_BEPINEX_PAYLOAD="$BEPINEX_DIR/output/payload"
FLAT_BEPINEX_PAYLOAD="$MODS_DIR/output/bepinex-x86/payload"

if (( REBUILD_BEPINEX == 1 )); then
    rm -rf -- "$BEPINEX_DIR/output" "$FLAT_BEPINEX_PAYLOAD"
fi
if [[ ! -d "$VR_BEPINEX_PAYLOAD" ]]; then
    echo "[release] Building BepInEx 6 Mono (x64) payload..."
    "$BEPINEX_DIR/build.sh"
fi
if [[ ! -d "$FLAT_BEPINEX_PAYLOAD" ]]; then
    echo "[release] Building BepInEx 6 Mono (x86) payload..."
    "$BEPINEX_DIR/build.sh" --arch x86 --out-dir "$FLAT_BEPINEX_PAYLOAD"
fi

for payload in "$VR_BEPINEX_PAYLOAD" "$FLAT_BEPINEX_PAYLOAD"; do
    test -f "$payload/BepInEx/core/BepInEx.Unity.Mono.dll"
    test -f "$payload/winhttp.dll"
    test -f "$payload/doorstop_config.ini"
done
if cmp -s "$VR_BEPINEX_PAYLOAD/winhttp.dll" "$FLAT_BEPINEX_PAYLOAD/winhttp.dll"; then
    echo "Error: VR (x64) and Flat (x86) winhttp.dll are identical; rebuild BepInEx with --rebuild-bepinex." >&2
    exit 1
fi

SFM_MODS_SRC="$MODS_DIR/mixa3607--SfmMods/src"
FLATBRIDGE_DIR="$MODS_DIR/mixa3607--FlatBridge"

echo "[release] Building, testing & publishing Sfm.Mods.slnx (version=$VERSION)..."
dotnet build "$SFM_MODS_SRC/Sfm.Mods.slnx" -c Release -p:ModVersion="$VERSION"
(cd "$MODS_DIR/mixa3607--SfmMods" && dotnet test src/Sfm.Mods.slnx -c Release --no-build)
dotnet publish "$SFM_MODS_SRC/Sfm.Mods.slnx" -c Release --no-build -p:ModVersion="$VERSION"

echo "[release] Publishing FlatBridge.slnx (version=$VERSION)..."
dotnet publish "$FLATBRIDGE_DIR/src/FlatBridge.slnx" -c Release -p:ModVersion="$VERSION"

WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/hff-release.XXXXXX")"
trap 'rm -rf -- "$WORK_DIR"' EXIT

REPACKER_STAGE="$WORK_DIR/repacker-win-x64"
echo "[release] Publishing self-contained win-x64 FlatLevelRepacker (version=$VERSION)..."
dotnet publish "$FLATBRIDGE_DIR/src/FlatBridge.Repacker/Sfm.FlatBridge.Repacker.csproj" \
    -c Release \
    -r win-x64 \
    --self-contained true \
    -p:ModVersion="$VERSION" \
    -p:PublishSingleFile=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=none \
    -p:DebugSymbols=false \
    -o "$REPACKER_STAGE"

ARTIFACTS=(
    VR-BepInEx
    Flat-BepInEx
    VR-FlatBridge
    Flat-FlatBridge
    VR-LanTransport
    Flat-LanTransport
    VR-ConfigReloader
    Flat-ConfigReloader
    VR-DesktopBypass
    VR-RuntimeControl
    VR-User-All-In-One
    Flat-User-All-In-One
)

STAGE="$WORK_DIR/stage"
for name in "${ARTIFACTS[@]}"; do
    mkdir -p -- "$STAGE/$name"
done

# 1. Base loaders (VR x64, Flat x86)
cp -a "$VR_BEPINEX_PAYLOAD/." "$STAGE/VR-BepInEx/"
cp -a "$FLAT_BEPINEX_PAYLOAD/." "$STAGE/Flat-BepInEx/"

# 2. FlatBridge (VR includes canonical Sfm.Mods.Shared + Preloader + VR plugin + Repacker + .bat)
cp -a "$FLATBRIDGE_DIR/src/FlatBridge.VR/bin/publish/." "$STAGE/VR-FlatBridge/"
cp -a "$SFM_MODS_SRC/Shared/Sfm.Mods.Shared/bin/publish/." "$STAGE/VR-FlatBridge/"
cp "$FLATBRIDGE_DIR/src/FlatBridge.Repacker/RepackFlatLevels.bat" \
    "$STAGE/VR-FlatBridge/BepInEx/plugins/FlatBridge/RepackFlatLevels.bat"
mkdir -p "$STAGE/VR-FlatBridge/BepInEx/plugins/FlatBridge/tools/assets"
cp "$REPACKER_STAGE/FlatLevelRepacker.exe" \
    "$STAGE/VR-FlatBridge/BepInEx/plugins/FlatBridge/tools/FlatLevelRepacker.exe"
cp "$REPACKER_STAGE/assets/classdata.tpk" \
    "$STAGE/VR-FlatBridge/BepInEx/plugins/FlatBridge/tools/assets/classdata.tpk"

cp -a "$FLATBRIDGE_DIR/src/FlatBridge.Flat/bin/publish/." "$STAGE/Flat-FlatBridge/"

# 3. SfmMods individual artifacts
cp -a "$SFM_MODS_SRC/Mods.LanTransport/Sfm.Mods.LanTransport.VR/bin/publish/." "$STAGE/VR-LanTransport/"
cp -a "$SFM_MODS_SRC/Mods.LanTransport/Sfm.Mods.LanTransport.Flat/bin/publish/." "$STAGE/Flat-LanTransport/"
cp -a "$SFM_MODS_SRC/Mods.ConfigReloader/Sfm.Mods.ConfigReloader/bin/publish/." "$STAGE/VR-ConfigReloader/"
cp -a "$SFM_MODS_SRC/Mods.ConfigReloader/Sfm.Mods.ConfigReloader.Flat/bin/publish/." "$STAGE/Flat-ConfigReloader/"
cp -a "$SFM_MODS_SRC/Mods.DesktopBypass/Sfm.Mods.DesktopBypass/bin/publish/." "$STAGE/VR-DesktopBypass/"
cp -a "$SFM_MODS_SRC/Mods.RuntimeControl/Sfm.Mods.RuntimeControl/bin/publish/." "$STAGE/VR-RuntimeControl/"

# 4. End-user All-In-One release bundles
for part in VR-BepInEx VR-ConfigReloader VR-FlatBridge; do
    cp -a "$STAGE/$part/." "$STAGE/VR-User-All-In-One/"
done
for part in Flat-BepInEx Flat-ConfigReloader Flat-FlatBridge; do
    cp -a "$STAGE/$part/." "$STAGE/Flat-User-All-In-One/"
done

# 5. Zip all 12 artifacts cleanly into OUT_DIR (remove only prior builds of these 12 artifact prefixes)
mkdir -p -- "$OUT_DIR"
OUT_DIR_ABS="$(cd -- "$OUT_DIR" && pwd)"
ZIP_NAMES=()
ZIP_PATHS=()
for name in "${ARTIFACTS[@]}"; do
    rm -f -- "$OUT_DIR_ABS/${name}-"*.zip
    zip_name="${name}-${VERSION}.zip"
    zip_path="$OUT_DIR_ABS/$zip_name"
    (cd "$STAGE/$name" && zip -qr "$zip_path" .)
    ZIP_NAMES+=("$zip_name")
    ZIP_PATHS+=("$zip_path")
done
rm -f -- "$OUT_DIR_ABS/SHA256SUMS.txt"

(cd "$OUT_DIR_ABS" && sha256sum -- "${ZIP_NAMES[@]}" > SHA256SUMS.txt)

echo ""
echo "[release] Packaged ${#ARTIFACTS[@]} artifacts for v${VERSION} in ${OUT_DIR_ABS}:"
ls -lh -- "${ZIP_PATHS[@]}" "$OUT_DIR_ABS/SHA256SUMS.txt"
