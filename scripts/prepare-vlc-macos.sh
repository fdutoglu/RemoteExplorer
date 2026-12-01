#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
version=3.0.24
case "${1:-$(uname -m)}" in
  osx-arm64|arm64|aarch64) arch=arm64; hash=64a89d93cdd30b0e97131743e246373db82d6826ea882d265d46d74b136da2b7;;
  osx-x64|x86_64) arch=intel64; hash=1ef6c903e2dc026d4e58ddf7b2a9ed0eb6f8caf80a9a9f46f96490340b962707;;
  *) echo 'Unsupported macOS architecture' >&2;exit 2;;
esac
root="$PWD/.tools/vlc/$version/$arch";mkdir -p "$root"
dmg="$root/vlc.dmg";url="https://www.mirrorservice.org/sites/videolan.org/vlc/$version/macosx/vlc-$version-$arch.dmg"
sha(){ shasum -a 256 "$1" | awk '{print $1}'; }
if [[ ! -f "$dmg" || "$(sha "$dmg")" != "$hash" ]]; then
  curl --fail --location --proto '=https' --connect-timeout 15 --max-time 300 --retry 2 "$url" -o "$dmg.part" >&2
  [[ "$(sha "$dmg.part")" == "$hash" ]] || { rm -f "$dmg.part";echo 'VLC DMG SHA-256 mismatch' >&2;exit 1; }
  mv "$dmg.part" "$dmg"
fi
if [[ ! -f "$root/runtime/lib/libvlc.dylib" || ! -d "$root/runtime/plugins" ]]; then
  tmp=$(mktemp -d "$root/.mount.XXXXXX");mounted=0
  cleanup(){ if [[ "$mounted" == 1 ]];then hdiutil detach "$tmp/mount" >&2 || true;fi;rm -rf "$tmp"; };trap cleanup EXIT
  mkdir "$tmp/mount";hdiutil attach -readonly -nobrowse -mountpoint "$tmp/mount" "$dmg" >&2;mounted=1
  src="$tmp/mount/VLC.app/Contents/MacOS";mkdir "$tmp/runtime"
  ditto "$src/lib" "$tmp/runtime/lib";ditto "$src/plugins" "$tmp/runtime/plugins"
  [[ -f "$tmp/runtime/lib/libvlc.dylib" ]] || exit 1
  printf 'VLC %s (%s), official DMG SHA-256 %s\nSource: https://www.videolan.org/vlc/download-sources.html\nReview GPL/LGPL and plugin licensing before distribution.\n' "$version" "$arch" "$hash" > "$tmp/runtime/NOTICE.txt"
  rm -rf "$root/runtime";mv "$tmp/runtime" "$root/runtime"
fi
# VLC's standalone app UI and notification modules depend on Sparkle/Growl,
# which are not used by embedded LibVLC. Remove only these from our private runtime.
plugins="$root/runtime/plugins"
if [[ -f "$plugins/libosx_notifications_plugin.dylib" || -f "$plugins/libmacosx_plugin.dylib" ]]; then
  rm -f "$plugins/libosx_notifications_plugin.dylib" "$plugins/libmacosx_plugin.dylib" "$plugins/plugins.dat"
fi
printf '%s\n' "$root/runtime"
