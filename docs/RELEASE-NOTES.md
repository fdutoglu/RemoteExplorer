Remote Explorer is a dual-pane SSH/SFTP file manager with an embedded terminal and media previews.

**New in 0.8.1**

- New, simpler app icon on macOS.
- macOS: the menu bar shows "Remote Explorer" instead of "Avalonia Application", with its own About window.

**This is pre-release software.** Automated tests and a packaged-app startup test pass on all three platforms, but Windows and Linux have not been tested by hand. Don't use it on irreplaceable data yet.

| Platform | Download |
| --- | --- |
| macOS, Apple silicon | `RemoteExplorer-osx-arm64.zip` |
| Windows, x64 | `RemoteExplorer-win-x64.zip` |
| Linux, x64 | `RemoteExplorer-linux-x64.tar.gz` |

You need an OpenSSH client and a host you can already log in to with an SSH key, without a password prompt.

- **macOS:** unzip and move the app to Applications. It is not notarized, so macOS blocks the first launch: open **System Settings > Privacy & Security** and choose **Open Anyway**.
- **Windows:** unzip and run `RemoteExplorer.exe`. SmartScreen may warn because the app is not signed.
- **Linux:** extract and run `RemoteExplorer`. Media previews need VLC 3 libraries; on Debian/Ubuntu: `sudo apt install libvlc5 vlc-plugin-base vlc-plugin-video-output`.

`SHA256SUMS.txt` has checksums for each file. Licensed under GPL-3.0; bundled components are listed in `THIRD-PARTY-NOTICES.md`.
