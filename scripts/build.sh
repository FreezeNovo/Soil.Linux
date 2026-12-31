#!/usr/bin/env bash
# Build into a fresh directory. Only switch dist/current after all requested checks pass.
set -euo pipefail
cd "$(dirname -- "${BASH_SOURCE[0]}")/.."
if [[ $# -gt 1 || (${1:-} != --test && $# -ne 0) ]]; then
    echo 'Usage: ./scripts/build.sh [--test]' >&2
    exit 2
fi
if [[ $(uname -sm) != 'Linux x86_64' ]]; then
    echo '需要 Linux x86_64 构建环境。' >&2
    exit 1
fi
sdk=${SOIL_DOTNET:-dotnet}
if ! command -v "$sdk" >/dev/null; then
    echo '请安装 .NET 10 SDK 或设置 SOIL_DOTNET 为 dotnet 的绝对路径。' >&2
    exit 1
fi
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
lib=lib/FFXIVQuickLauncher
if [[ ! -f $lib/src/XIVLauncher.Common/Dalamud/SoilStableUpdates.cs ]]; then
    echo '缺少内置共享库，请使用完整源码包。' >&2
    exit 1
fi
if [[ -e .git ]]; then
    revision=$(git rev-parse HEAD)
    epoch=$(git show -s --format=%ct HEAD)
    if [[ -n $(git status --porcelain --untracked-files=normal) ]]; then revision+=-dirty; fi
elif [[ -f SOURCE-REVISIONS ]]; then
    epoch=$(awk '$1=="timestamp" {print $2}' SOURCE-REVISIONS)
    revision=$(awk '$1=="launcher" {print $2}' SOURCE-REVISIONS)
else
    echo '请使用完整 Git 工作树或包含 SOURCE-REVISIONS 的源码包。' >&2
    exit 1
fi
[[ $epoch =~ ^[0-9]+$ ]] || exit 1
[[ $revision =~ ^[0-9a-f]{40}(-dirty)?$ ]] || exit 1
project=src/XIVLauncher.Core/XIVLauncher.Core.csproj
version=$(sed -n 's:.*<Version>\([^<]*\)</Version>.*:\1:p' "$project")
[[ $version =~ ^[0-9a-z.-]+$ ]] || exit 1
name="Soil-Linux-v$version-linux-x64"
mkdir -p dist
if [[ -e dist/current && ! -L dist/current ]]; then
    echo 'dist/current 已存在且不是符号链接，请先检查原文件。' >&2
    exit 1
fi
output=$(mktemp -d "$PWD/dist/build.XXXXXXXX")
bundle="$output/$name"
opts=(-c Release -p:ExtraDefineConstants=WINE_XIV_ARCH_LINUX --disable-build-servers -m:1)
"$sdk" publish "$project" "${opts[@]}" -r linux-x64 --self-contained true \
    --artifacts-path "$output/intermediate" -p:IncludeSourceRevisionInInformationalVersion=false \
    -p:BuildHash="${revision:0:12}${revision:40}" -p:DebugType=None -p:DebugSymbols=false -o "$bundle"
install -m755 scripts/start-soil.sh "$bundle/"
install -m644 RELEASE.md "$bundle/"
install -m644 docs/USAGE.md "$bundle/README.md"
install -Dm644 LICENSE "$bundle/licenses/launcher.txt"
install -Dm644 "$lib/LICENSE" "$bundle/licenses/shared.txt"
cp -R licenses/upstream "$bundle/licenses/"
install -m644 licenses/NOTICE.txt licenses/ORIGINS.md "$bundle/licenses/"
install -m644 src/XIVLauncher.Core/Resources/logo.png "$bundle/Soil-Linux.png"
python3 scripts/collect-licenses.py "$bundle/XIVLauncher.Core.deps.json" \
    "$output/intermediate/obj/XIVLauncher.Core/project.assets.json" "$bundle/licenses"
cmp licenses/COMPONENTS.tsv "$bundle/licenses/COMPONENTS.tsv"
diff -qr licenses/packages "$bundle/licenses/packages"
sha256sum --check --quiet licenses/ORIGINS.sha256
echo "a7ae15660d00eb0b15e76902736721d2cc7450fed811dfbde879a07336ae65cd  $bundle/Resources/binaries/sdologinentry64.dll" | sha256sum --check --quiet
printf '%s\n%s\n' "$version" "$revision" > "$bundle/BUILD"
[[ -x $bundle/XIVLauncher.Core && -s $bundle/Resources/binaries/sdologinentry64.dll ]]
if [[ ${1:-} == --test ]]; then
    for suite in Soil.SmokeTests Soil.UpdateTests Soil.ReleaseTests; do
        "$sdk" build "tests/$suite/$suite.csproj" "${opts[@]}" -p:BuildHash=offline-tests
        "$sdk" "tests/$suite/bin/Release/net10.0/$suite.dll"
    done
    "$sdk" build tools/Soil.Update/Soil.Update.csproj "${opts[@]}"
    SOIL_BUNDLE="$bundle" SOIL_DOTNET="$sdk" python3 -m unittest discover -s tests -p 'test_*.py'
fi
(
    cd "$bundle"
    find . -type f ! -path ./SHA256SUMS -print0 | LC_ALL=C sort -z | xargs -0 sha256sum > SHA256SUMS
    sha256sum --check --quiet SHA256SUMS
    cd "$output"
    tar --sort=name --mtime="@$epoch" --owner=0 --group=0 --numeric-owner --mode='u+rwX,go+rX,go-w' -czf "$name.tar.gz" "$name"
    sha256sum "$name.tar.gz" > "$name.tar.gz.sha256"
    ln -s "$(basename "$output")/$name" current
    mv -Tf current ../current
)
printf '预编译包 %s\n启动入口 %s\n' "$output/$name.tar.gz" "$PWD/dist/current/start-soil.sh"
