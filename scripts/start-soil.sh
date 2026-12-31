#!/usr/bin/env bash
set -euo pipefail
umask 077
bundle=$(dirname -- "$(realpath -- "${BASH_SOURCE[0]}")")
if [[ -n ${SOIL_LINUX_HOME:-} && $SOIL_LINUX_HOME != /* ]]; then
    export SOIL_LINUX_HOME="$PWD/$SOIL_LINUX_HOME"
fi
unset XL_CLEAR_ALL XL_CLEAR_SETTINGS XL_CLEAR_PREFIX XL_CLEAR_PLUGINS XL_CLEAR_TOOLS XL_CLEAR_LOGS
unset SOIL_BASELINE_NO_PATCH DALAMUD_NOT_HAVE_PLUGINS
cd "$bundle"
exec ./XIVLauncher.Core "$@"
