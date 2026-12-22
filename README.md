# Remote Explorer

A cross-platform, dual-pane desktop file manager for SSH/SFTP servers, with an embedded terminal and media previews. Built with [Avalonia](https://avaloniaui.net/) and .NET 10.

Remote Explorer runs entirely on your machine. The remote server only needs standard SFTP and, for the terminal, a POSIX-compatible shell. No agent or extra software is installed on the server.

> **Status: pre-release (0.8.1).** The automated test suite passes on macOS (Apple silicon) against a real SSH host. On Windows and Linux, CI runs the core and media tests and starts the packaged app, but nobody has validated them by hand. Don't use it on irreplaceable data yet. See [Limitations](#limitations).

## Features

- **Dual-pane browsing.** Local and remote folders side by side, with workspace tabs, back/forward/up, an editable path bar, filtering, hidden-file toggle, and list or grid view with adjustable thumbnail sizes. The virtualized grid stays responsive with tens of thousands of entries.
- **Safe transfers.** Copy and drag between panes, including remote-to-remote. Files are written to a temporary `.partial` file, checked, then renamed into place; existing files are never overwritten automatically. SHA-256 verification is on by default. Interrupted transfers resume, and the queue can be recovered after a restart. Parallel transfers with per-item cancel.
- **Embedded terminal.** A real PTY shell per tab, opened in the current folder of the active pane. The browser can follow the shell's directory (OSC 7), and for remote Bash 5.1+ the shell can follow the browser.
- **Media previews.** Quick Look for images, text, audio and video (local or remote, streamed without downloading). Video thumbnails and playback use LibVLC; large images are decoded with SkiaSharp under a memory cap.
- **Host discovery.** Hosts from `~/.ssh/config`, remembered hosts, mDNS (`_ssh._tcp`) discovery, and an opt-in port scan of networks you are allowed to scan.
- **Windows servers.** Drive roots such as `D:\` and PowerShell terminals on Windows OpenSSH servers.
- **Themes and settings.** Light, dark or system theme. Preferences and window layout are saved per user.

## Download

Packages for macOS (Apple silicon), Windows x64 and Linux x64 are on the [Releases](https://github.com/fdutoglu/RemoteExplorer/releases) page, with first-launch instructions for each platform. Intel Macs need to [build from source](#build-an-app).

## Requirements

**To run**

- OpenSSH client (`ssh`) on your machine.
- An SSH host you can already log in to **without a password prompt** (key or agent), with its host key already in `known_hosts`. Unknown host keys are rejected.
- Linux only: LibVLC 3 and its plugins installed on the client for media previews (Debian/Ubuntu: `libvlc5 vlc-plugin-base vlc-plugin-video-output`). macOS and Windows builds bundle LibVLC.

**To build**

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Go 1.25+](https://go.dev/dl/) (builds the bundled SFTP helper; not needed at runtime)
- Internet access on the first build to restore NuGet and Go packages (and, on macOS, to download the pinned VLC runtime).

## Getting started

Check that SSH works first, and accept the host key there:

```sh
ssh my-host
```

Then run from source:

```sh
dotnet run --project RemoteExplorer.csproj
```

Select a host from the sidebar or type one into a pane's device picker. Use an alias from `~/.ssh/config` or `user@hostname`; custom ports, `ProxyJump`, identities and so on come from your OpenSSH config.

### Build an app

macOS (ad-hoc signed, not notarized):

```sh
bash scripts/publish-macos.sh
open "dist/Remote Explorer.app"
```

Other platforms:

```sh
bash scripts/publish.sh linux-x64   # or linux-arm64, win-x64, win-arm64, osx-x64, osx-arm64
```

## Testing

| Command | What it runs |
| --- | --- |
| `bash scripts/verify.sh` | Build, Go tests, .NET core tests, headless thumbnail tests. No SSH host needed. |
| `bash scripts/verify-media.sh [user@host]` | Media, thumbnail and playback tests. |
| `bash scripts/verify-full.sh user@host [host2]` | Full integration suite against a real SSH host. |
| `bash scripts/verify-release.sh user@host [host2]` | Full suite, then builds the app and runs a native-window smoke test. |

The SSH tests create and remove uniquely named `remote-explorer-*` folders in the remote home directory. Only run them against hosts where that's allowed. Results are written to `test-results/`. Details: [tests/AUTOMATION.md](tests/AUTOMATION.md), manual checks: [tests/MANUAL.md](tests/MANUAL.md), release checklist: [docs/RELEASE-CHECKLIST.md](docs/RELEASE-CHECKLIST.md).

## How it works

- **UI:** Avalonia 11.3 on .NET 10.
- **Terminal:** [Iciclecreek.Avalonia.Terminal](https://www.nuget.org/packages/Iciclecreek.Avalonia.Terminal) (XTerm.NET + Porta.Pty).
- **SSH:** the system OpenSSH client handles transport, keys, agents, host-key checking and jump hosts. Sessions run with `BatchMode` and strict host-key checking, and reuse a private `ControlMaster` socket on macOS/Linux.
- **SFTP:** a small local Go helper (`helper/`, using [`github.com/pkg/sftp`](https://pkg.go.dev/github.com/pkg/sftp)) talks to `ssh -s … sftp`. Nothing runs on the remote machine.
- **Media:** [LibVLCSharp](https://github.com/videolan/libvlcsharp) / LibVLC 3 for playback and video thumbnails (in isolated worker processes); remote media is streamed over a localhost, token-protected HTTP range server.
- **Discovery:** [Zeroconf](https://github.com/novotnyllc/Zeroconf) for mDNS.

### Environment variables

| Variable | Purpose |
| --- | --- |
| `REMOTE_EXPLORER_SSH` | Absolute path to the `ssh` executable to use. |
| `REMOTE_EXPLORER_VLC_ROOT` | Custom location of the LibVLC runtime. |
| `REMOTE_EXPLORER_THUMB_CACHE` | Custom thumbnail cache folder. |
| `REMOTE_EXPLORER_THUMB_PROFILE` | Set to `1` to log thumbnail timing. |

## Limitations

- Pre-release software: Windows and Linux desktop behavior, drag and drop with the OS file manager, and terminal rendering still need manual validation.
- Symlinks and special files are not transferred. Permissions, ownership, timestamps, ACLs and extended attributes are not preserved.
- Dragging remote files out to Finder/Explorer is not supported; copy them to the local pane instead.
- Remote file names must be valid UTF-8.
- Plain SFTP can't make every operation atomic. A disconnect during the final rename can leave the result uncertain; check both names before retrying.
- Builds are not notarized or code-signed for distribution.

## Project layout

```
*.cs              Application source (MainWindow.cs is the main UI)
helper/           Go SFTP helper
tests/            Core and media test projects
scripts/          Build, publish and verification scripts
Assets/           App icon and Adwaita icon set
docs/             Release notes and checklist, hotfix notes, past test reports
CHANGELOG.md      Development history
```

## License

[GNU General Public License v3.0](LICENSE). Bundled and third-party components keep their own licenses; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
