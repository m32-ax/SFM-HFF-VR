#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
root="$(cd ../.. && pwd)"

arch_override=""
out_dir=""
while (($# > 0)); do
    case "$1" in
        --arch)
            if (($# < 2)); then
                echo "Error: --arch requires a value (x64 or x86)." >&2
                exit 2
            fi
            arch_override="$2"
            shift 2
            ;;
        --out-dir)
            if (($# < 2)); then
                echo "Error: --out-dir requires a value." >&2
                exit 2
            fi
            out_dir="$2"
            shift 2
            ;;
        *)
            echo "Usage: ./build.sh [--arch <x64|x86>] [--out-dir <payload-dir>]" >&2
            exit 2
            ;;
    esac
done

default_output=0
if [[ -z "$out_dir" ]]; then
    default_output=1
    if [[ -e output || -L output ]]; then
        echo "output/ already exists; remove it explicitly before rebuilding." >&2
        exit 1
    fi
elif [[ -e "$out_dir" || -L "$out_dir" ]]; then
    echo "Output path '$out_dir' already exists; remove it explicitly before rebuilding." >&2
    exit 1
fi

scripting_backend="$("$root/tools/sfm-tools.sh" config get game.scriptingBackend)"
case "$scripting_backend" in
    il2cpp|mono)
        ;;
    *)
        echo "Unsupported game.scriptingBackend '$scripting_backend' (expected 'il2cpp' or 'mono')." >&2
        exit 1
        ;;
esac

if [[ -n "$arch_override" ]]; then
    game_arch="$arch_override"
else
    game_arch="$("$root/tools/sfm-tools.sh" config get game.architecture 2>/dev/null || echo x64)"
fi
case "$game_arch" in
    x64|x86)
        ;;
    *)
        echo "Unsupported game.architecture '$game_arch' (expected 'x64' or 'x86')." >&2
        exit 1
        ;;
esac

if [[ ! -f sources/.git ]]; then
    git submodule update --init -- sources
fi
if [[ -n "$(git -C sources status --porcelain)" ]]; then
    echo "sources/ has local changes; build stopped." >&2
    exit 1
fi
commit="$(git -C sources rev-parse HEAD)"
expected="$(git ls-files --stage -- sources | awk '{print $2}')"
if [[ "$commit" != "$expected" ]]; then
    echo "sources/ differs from the recorded submodule commit; build stopped." >&2
    exit 1
fi

work="$(mktemp -d .build.XXXXXX)"
trap 'rm -rf -- "$work"' EXIT
docker buildx build --platform linux/amd64 \
    --build-arg "COMMIT=$commit" \
    --build-arg "BACKEND=$scripting_backend" \
    --build-arg "ARCH=$game_arch" \
    --output "type=local,dest=$work/output/payload" .
test -f "$work/output/payload/winhttp.dll"
test -f "$work/output/payload/doorstop_config.ini"
if [[ "$scripting_backend" == "il2cpp" ]]; then
    test -f "$work/output/payload/BepInEx/core/BepInEx.Unity.IL2CPP.dll"
    test -f "$work/output/payload/BepInEx/core/dobby.dll"
    test -f "$work/output/payload/dotnet/coreclr.dll"
else
    test -f "$work/output/payload/BepInEx/core/BepInEx.Unity.Mono.dll"
    test -f "$work/output/payload/BepInEx/core/BepInEx.Unity.Mono.Preloader.dll"
fi
if (( default_output == 1 )); then
    mv -- "$work/output" output
    echo "Built BepInEx ($scripting_backend, $game_arch) $commit in $(pwd)/output/payload"
else
    mkdir -p -- "$(dirname -- "$out_dir")"
    mv -- "$work/output/payload" "$out_dir"
    echo "Built BepInEx ($scripting_backend, $game_arch) $commit in $out_dir"
fi
