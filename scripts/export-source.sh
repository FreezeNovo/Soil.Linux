#!/usr/bin/env bash
# Include the exact tracked inputs of the launcher and shared library without their working data.
set -euo pipefail
cd "$(dirname -- "${BASH_SOURCE[0]}")/.."
if [[ ! -e .git || -n $(git status --porcelain) ]]; then
    echo '请在干净的 Git 工作树中导出源码。' >&2
    exit 1
fi
main_rev=$(git rev-parse HEAD)
epoch=$(git show -s --format=%ct HEAD)
mkdir -p dist
out=$(mktemp -d "$PWD/dist/source.XXXXXXXX")
name="Soil-Linux-${main_rev:0:12}-source"
tree="$out/$name"
mkdir "$tree"
git archive "$main_rev" | tar -xf - -C "$tree"
grep -Fxq "launcher $main_rev" "$tree/SOURCE-REVISIONS"
grep -Fxq "timestamp $epoch" "$tree/SOURCE-REVISIONS"
(cd "$tree" && sha256sum --check --quiet licenses/ORIGINS.sha256)
cd "$out"
tar --sort=name --mtime="@$epoch" --owner=0 --group=0 --numeric-owner --mode='u+rwX,go+rX,go-w' -czf "$name.tar.gz" "$name"
sha256sum "$name.tar.gz" > "$name.tar.gz.sha256"
printf '%s\n' "$out/$name.tar.gz"
