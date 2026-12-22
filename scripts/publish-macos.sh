#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
case "$(uname -m)" in arm64|aarch64) rid=osx-arm64;; x86_64) rid=osx-x64;; *) echo 'Unsupported architecture' >&2;exit 1;; esac
out="$PWD/dist/Remote Explorer.app"
rm -rf bin obj "$out"
mkdir -p "$out/Contents/MacOS" "$out/Contents/Resources"
cp Assets/AppIcon.icns "$out/Contents/Resources/AppIcon.icns"
dotnet publish RemoteExplorer.csproj -c Release -r "$rid" --self-contained true -o "$out/Contents/MacOS" -p:DebugType=None
vlc=$(bash scripts/prepare-vlc-macos.sh "$rid")
ditto "$vlc" "$out/Contents/MacOS/vlc"
cat > "$out/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict><key>CFBundleExecutable</key><string>RemoteExplorer</string><key>CFBundleIdentifier</key><string>local.remoteexplorer.desktop</string><key>CFBundleName</key><string>Remote Explorer</string><key>CFBundleIconFile</key><string>AppIcon.icns</string><key>CFBundlePackageType</key><string>APPL</string><key>CFBundleShortVersionString</key><string>0.8.1</string><key>CFBundleVersion</key><string>24</string><key>NSHighResolutionCapable</key><true/><key>NSLocalNetworkUsageDescription</key><string>Discover and connect to SSH computers on your local network.</string><key>NSBonjourServices</key><array><string>_ssh._tcp</string></array><key>NSAppleEventsUsageDescription</key><string>Open Terminal in the selected SSH directory.</string></dict></plist>
PLIST
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' RemoteExplorer.csproj)
plutil -replace CFBundleShortVersionString -string "$version" "$out/Contents/Info.plist"
chmod +x "$out/Contents/MacOS/RemoteExplorer"
if command -v codesign >/dev/null; then codesign --force --deep --sign - "$out"; fi
printf '\nCreated: %s\n' "$out"
