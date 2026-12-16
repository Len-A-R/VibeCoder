#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mode=${1:-simulator}
if [[ "$mode" == help || "$mode" == --help ]]; then
    echo "bash build/apple.sh [desktop|simulator|device] [simulator-udid]"
    exit 0
fi
[[ "$(uname -s)" == Darwin ]] || { echo "Для запуска нужен macOS." >&2; exit 1; }
case "$(uname -m)" in
  arm64) arch=arm64 ;;
  x86_64) arch=x64 ;;
  *) echo "Неизвестная архитектура Mac" >&2; exit 1 ;;
esac
command -v dotnet >/dev/null
command -v python3 >/dev/null
version=$(python3 -c 'import xml.etree.ElementTree as ET; print(ET.parse("src/Directory.Build.props").findtext(".//Version"))')
out="$PWD/dist/$version"
mkdir -p "$out"
if [[ "$mode" == desktop ]]; then
    exec python3 build/apple-desktop.py "$arch" --out "$out"
fi
xcodebuild -version
project=src/VibeCoder.iOS/VibeCoder.iOS.csproj
bundle=${VIBECODER_IOS_ID:-app.vibecoder.mobile}
case "$mode" in
  simulator)
    rid="iossimulator-$arch"
    xcrun --sdk iphonesimulator --show-sdk-version
    device=${2:-}
    if [[ -z "$device" ]]; then
        device=$(xcrun simctl list devices available -j | python3 -c '
import json,sys
phones = [d for runtime,items in json.load(sys.stdin)["devices"].items() if ".iOS-" in runtime
          for d in items if d["name"].startswith("iPhone")]
if not phones: sys.exit("Установите симулятор iPhone в Xcode.")
print(next((d for d in phones if d["state"]=="Booted"), phones[-1])["udid"])')
    fi
    dotnet build "$project" -c Debug -r "$rid" "-p:ApplicationId=$bundle"
    app="src/VibeCoder.iOS/bin/Debug/net10.0-ios/$rid/VibeCoder.iOS.app"
    test -d "$app"
    xcrun simctl bootstatus "$device" -b
    open -a Simulator --args -CurrentDeviceUDID "$device"
    xcrun simctl install "$device" "$app"
    xcrun simctl launch "$device" "$bundle"
    ;;
  device)
    : "${VIBECODER_IOS_ID:?Задайте App ID в VIBECODER_IOS_ID}"
    : "${VIBECODER_IOS_SIGN:?Задайте имя сертификата из Keychain в VIBECODER_IOS_SIGN}"
    : "${VIBECODER_IOS_PROFILE:?Задайте профиль в VIBECODER_IOS_PROFILE}"
    dotnet publish "$project" -c Release -r ios-arm64 -o "$out/ios" \
      "-p:ApplicationId=$bundle" "-p:CodesignKey=$VIBECODER_IOS_SIGN" \
      "-p:CodesignProvision=$VIBECODER_IOS_PROFILE" -p:ArchiveOnBuild=true -p:BuildIpa=true
    ipa=$(find "$out/ios" -name '*.ipa' -type f -print -quit)
    [[ -n "$ipa" ]] || { echo "IPA не найден" >&2; exit 1; }
    unzip -tq "$ipa"
    echo "$ipa"
    ;;
  *) echo "Допустимы desktop, simulator или device." >&2; exit 2 ;;
esac
