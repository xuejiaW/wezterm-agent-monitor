#!/bin/bash
set -euo pipefail

source_dir="$(cd "$(dirname "$0")/.." && pwd)"
install_dir="$HOME/Applications"
app_name="WezTermAgentMonitor.app"
build_dir="$(mktemp -d)"
trap 'rm -rf "$build_dir"' EXIT
app="$build_dir/$app_name"
case "${1:-$(uname -m)}" in
    arm64|osx-arm64) runtime=osx-arm64 ;;
    x86_64|osx-x64) runtime=osx-x64 ;;
    *) echo "Expected osx-arm64 or osx-x64" >&2; exit 2 ;;
esac

mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$install_dir"
cp "$source_dir/macos/Info.plist" "$app/Contents/Info.plist"
cp -R "$source_dir/macos/zh-Hans.lproj" "$app/Contents/Resources/"
dotnet publish "$source_dir/WezTermAgentMonitor.csproj" -c Release -r "$runtime" --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None \
    --artifacts-path "$build_dir/artifacts" \
    --source https://api.nuget.org/v3/index.json \
    -o "$app/Contents/MacOS"
codesign --force --sign - "$app"
codesign --verify --strict "$app"
ditto "$app" "$install_dir/$app_name"
printf '%s\n' "$install_dir/$app_name"
