#!/usr/bin/env bash
set -euo pipefail

PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APK_OUT="${PROJECT_DIR}/Builds/BusGame.apk"
LOG_FILE="${PROJECT_DIR}/Builds/unity_build.log"
DOWNLOADS_DIR="${USERPROFILE:-$HOME}/Downloads"

# Resolve Unity Editor binary (override via UNITY_BIN env var if installed elsewhere)
if [[ -n "${UNITY_BIN:-}" && -x "${UNITY_BIN}" ]]; then
  UNITY="${UNITY_BIN}"
elif [[ -x "/c/Program Files/Unity/Hub/Editor/2022.3.50f1/Editor/Unity.exe" ]]; then
  UNITY="/c/Program Files/Unity/Hub/Editor/2022.3.50f1/Editor/Unity.exe"
elif [[ -x "/c/Program Files/Unity/Hub/Editor/6000.1.5f1/Editor/Unity.exe" ]]; then
  UNITY="/c/Program Files/Unity/Hub/Editor/6000.1.5f1/Editor/Unity.exe"
elif command -v unity-editor >/dev/null 2>&1; then
  UNITY="$(command -v unity-editor)"
elif [[ -x "/Applications/Unity/Hub/Editor/2022.3.50f1/Unity.app/Contents/MacOS/Unity" ]]; then
  UNITY="/Applications/Unity/Hub/Editor/2022.3.50f1/Unity.app/Contents/MacOS/Unity"
else
  echo "ERROR: Unity Editor binary not found. Set UNITY_BIN=/path/to/Unity(.exe) and re-run." >&2
  exit 1
fi

mkdir -p "${PROJECT_DIR}/Builds"

echo "Building signed Android APK using: ${UNITY}"
"${UNITY}" \
  -batchmode \
  -nographics \
  -quit \
  -projectPath "${PROJECT_DIR}" \
  -buildTarget Android \
  -executeMethod BusGame.Editor.BuildScript.BuildAndroid \
  -logFile "${LOG_FILE}"

if [[ ! -f "${APK_OUT}" ]]; then
  echo "ERROR: Build finished but ${APK_OUT} was not produced. Check ${LOG_FILE}" >&2
  exit 1
fi

mkdir -p "${DOWNLOADS_DIR}"
cp -f "${APK_OUT}" "${DOWNLOADS_DIR}/BusGame.apk"
echo "SUCCESS: APK copied to ${DOWNLOADS_DIR}/BusGame.apk"
