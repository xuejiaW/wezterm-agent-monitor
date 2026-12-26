#!/bin/bash
set -euo pipefail

source_dir="$(cd "$(dirname "$0")/.." && pwd)"
install_dir="$HOME/Applications"
app_name="WezTermAgentMonitor.app"
build_dir="$(mktemp -d)"
trap 'rm -rf "$build_dir"' EXIT
app="$build_dir/$app_name"
if [[ $# -gt 0 && "$1" != osx-arm64 ]]; then
    echo "Only Apple Silicon (osx-arm64) is supported" >&2
    exit 2
fi

mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$install_dir"
cp "$source_dir/macos/Info.plist" "$app/Contents/Info.plist"
cp "$source_dir/Assets/Floating.icns" "$app/Contents/Resources/Floating.icns"
cp -R "$source_dir/macos/en.lproj" "$source_dir/macos/zh-Hans.lproj" "$app/Contents/Resources/"
dotnet publish "$source_dir/WezTermAgentMonitor.csproj" -c Release -r osx-arm64 --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None \
    --artifacts-path "$build_dir/artifacts" \
    --source https://api.nuget.org/v3/index.json \
    -o "$app/Contents/MacOS"
codesign --force --sign - "$app"
codesign --verify --strict "$app"
ditto "$app" "$install_dir/$app_name"
printf '%s\n' "$install_dir/$app_name"
