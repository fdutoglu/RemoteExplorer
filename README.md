# Remote Explorer 0.5 — media previews and usability candidate

Source alpha (not compiled or release-certified). Cross-platform Avalonia desktop file manager with a real embedded SSH terminal. No remote agent or runtime. Remote server must expose standard SFTP and a POSIX-compatible shell for the terminal. Existing verified passwordless SSH access is required.

## Run on macOS

Build prerequisites on the **local** machine only: .NET 10 SDK, Go 1.25+ (including a sufficiently recent patch release), and OpenSSH. Homebrew can install the Go toolchain (`brew install go`); install the .NET SDK via Microsoft or your preferred package manager. Internet access is required for the first NuGet and Go restore. The build automatically compiles the helper next to the desktop executable; Go is not needed at runtime once published.

```sh
ssh my-linux-host
# Verify the host key in a trusted environment, then exit the SSH session.
dotnet run --project RemoteExplorer.csproj
```

Use a literal SSH alias from `~/.ssh/config` or add `user@hostname`. Use OpenSSH config for custom ports, ProxyJump, identities, agent preferences. Unknown host keys are rejected rather than silently trusted. Agent-dependent connections require the app to inherit the agent environment (e.g. SSH_AUTH_SOCK). Set `REMOTE_EXPLORER_SSH` to a trusted absolute OpenSSH executable path if needed.

### Build macOS app / other platforms

```sh
bash scripts/publish-macos.sh
open 'dist/Remote Explorer.app'
```

The macOS script targets the machine's architecture and applies ad-hoc signing; no notarization. On Windows and Linux, install the same build prerequisites, including the local OpenSSH client. Publish with:

```sh
dotnet publish RemoteExplorer.csproj -c Release -r linux-x64 --self-contained true -o dist/linux-x64
# also: linux-arm64, win-x64, win-arm64, osx-arm64, osx-x64
```

`Helper.targets` maps target RID to Go OS/architecture and packages the local `remote-explorer-sftp[.exe]` binary automatically. Source ZIP contains no compiled binaries. Avalonia's usual desktop dependencies apply. Build scripts and cross-platform CI workflow are supplied but have not run successfully in the authoring environment.

## Architecture

- Avalonia 11.3.14 + .NET 10: existing dual-pane UI and navigation.
- Iciclecreek.Avalonia.Terminal 1.0.12 (Avalonia 11-compatible), with XTerm.NET / Porta.Pty transitively: embedded terminal control and PTY/ConPTY. No custom ANSI parser, terminal emulation or PTY implementation.
- System OpenSSH: transport, configured identities, agent, verified host keys, jump hosts and SSH alias resolution. BatchMode and StrictHostKeyChecking are forced; forwarding and configured remote commands are disabled for these managed sessions. Existing configuration is not otherwise reimplemented by the app.
- Go `github.com/pkg/sftp` v1.13.13: SFTP operations using `NewClientPipe` over `ssh -s ... sftp`. The thin local helper uses JSON on stdout for metadata and raw streams for file data. No custom SFTP packet implementation remains. No shell parsing for file operations.
- System.IO: local file operations; existing app-specific transfer coordination, bounded channel buffering, file browsing and UI.

The helper opens a fresh logical SFTP channel per operation. On macOS/Linux, the application asks OpenSSH to reuse a master via ControlMaster=auto, ControlPersist=30 and a private per-process socket directory. If the path is too long or the directory cannot be created, existing SSH settings are used. Windows uses independent connections (unless the user's client supports and configures multiplexing). Shutdown requests master closure on a best-effort basis; idle masters expire. No helper is executed on the remote machine.
- Zeroconf 3.7.16 provides DNS-SD/mDNS discovery for advertised `_ssh._tcp.local.` services. A bounded, explicitly authorized port-22 probe remains a fallback for hosts that don't advertise. No mDNS or additional server is required on the remote machine.

Sources: https://www.nuget.org/packages/Iciclecreek.Avalonia.Terminal/1.0.12 ; https://pkg.go.dev/github.com/pkg/sftp@v1.13.13 ; https://github.com/tomlm/Porta.Pty . Third-party dependencies are restored from their standard package registries. `go.sum` and NuGet lockfiles are not supplied because dependency restore was unavailable; Go generates checksums on the initial restore. Review and commit lockfiles and third-party notices before distribution.

## Usage

- Both panes start at your local home. Click a pane to activate it. Select an SSH host from the sidebar or enter one manually. Double-click a device or bookmark to open it in the active pane. Successful hosts and manually added hosts are remembered; Forget does not modify your SSH config.
- Navigate with double-click, path field, back, forward, parent, filter and hidden-file toggle. `+` adds a workspace tab retaining host/path; `×` closes it. Remote operations use independent SFTP channels and may share a native SSH master; refresh can recover after a connection loss without restarting the app.
- Select files and use Copy → / ← Copy or application-internal Copy/Paste (Cmd/Ctrl+C/V). Drag selections between panes and local files from Finder/Explorer into a pane. Remote virtual-file drag out to Finder/Explorer is not implemented. Use the local pane for downloads.
- Transfers show byte progress and speed, and can be cancelled. Top-level items run in parallel (1–4, default 2). The transfer list shows each item; individual cancellation and failures are isolated per top-level item; Cancel all stops the batch. Enter an alternate name or skip on conflicts; no automatic overwrite or directory merge. Remote-to-remote and same-host remote copies stream through bounded RAM without a client disk staging file. Same-host Move uses rename; cross-host moves intentionally require explicit copy and verified delete.
- New folder, Rename, Delete (permanent), Refresh and bookmarks operate on the active pane. Symlinks and unsupported remote special files are not copied. Symlink deletion does not intentionally follow targets. Preferences persist in per-user application data.
- **Terminal** / **+ Terminal here** opens an embedded PTY shell in the active directory; each tab retains its own host and shell session. Drag the horizontal splitter to resize. Switch tabs without moving the control out of the visual tree. Close terminal terminates the selected process. The old one-shot command console is removed. A separate **External terminal** button is retained as a fallback. Opening in the selected path is implemented. Browse terminal folder uses the terminal library’s OSC 7 current directory when available; a shell that does not report OSC 7 will not support this action. This is user-triggered sync, not automatic bidirectional sync. Embedded behavior (including vim, htop, tab completion, Ctrl+C, resizing and session isolation) requires real-device testing.
- Discover combines library-backed mDNS discovery and explicitly authorized IPv4 scanning of configurable ports. A bounded SSH banner probe confirms the endpoint, not key access. Custom ports use OpenSSH ssh://user@host:port destinations. Only scan networks you are authorized to scan.

## Transfer integrity and current limitations

The staging mechanism creates a unique `.remote-explorer-*.partial` sibling, transfers into it and checks the byte count before standard no-overwrite rename. SHA-256 readback verification is enabled by default and can be disabled for speed; it reads both source and staged target again, which increases network traffic and verification time. A single automatic retry after an I/O failure checks the source size and partial-file type/size and resumes from the offset that actually exists on the destination. Resumed copies always require SHA-256 comparison. This is **in-session** resume, not a persistent restart queue. If reconnect or validation fails, cancellation/failure attempts cleanup and reports the temporary path if cleanup fails. No automatic overwrite or directory merge. Existing targets are protected by local exclusive creation and standard SFTP rename semantics; nonconforming servers or concurrent hostile modifications cannot be ruled out. A disconnect during final rename can produce an uncertain commit, so inspect both names before retrying. Source snapshots are not transactions, and files being modified by another process can produce a different snapshot. Symlinks and special files are intentionally not transferred; permissions, ownership, timestamps, ACLs and xattrs are not preserved. Recursive deletion revalidates entry type before descending, but remote path races cannot be made fully atomic using ordinary SFTP. Remote names must be valid UTF-8. Shell startup assumes a POSIX-compatible remote login shell. No automated UI coverage, no notarization and no verified platform builds yet. Do not use irreplaceable data before validation.

## Verification

```sh
(cd helper && go test -mod=mod ./...)
dotnet run --project tests/CoreTests.csproj
# Optional real SSH test: creates and removes a random scratch directory in the remote home.
REMOTE_EXPLORER_TEST_HOST=my-test-host dotnet run --project tests/CoreTests.csproj
```

The Go test uses the actual SFTP client/server library in-process to exercise listing, binary transfer, exclusive creation, offset reads/writes, invalid resume offsets, rename collision and deletion. The C# test covers recursive copy, byte count, collision, cancellation, changed source, injected interruption/resume and SHA-256, symlink handling, POSIX escaping, and optional real SSH transfers. `.github/workflows/build.yml` defines macOS/Windows/Linux builds and core tests, plus an isolated real OpenSSH SFTP integration fixture on Linux (not executed here). Run `bash scripts/verify.sh` on macOS/Linux for a local release gate. `tests/MANUAL.md` lists additional checks.

Authoring environment: Go 1.23.2, no .NET SDK or OpenSSH; download of Go 1.25 was attempted and failed because DNS/network access was unavailable. NuGet/Go dependencies were not restored. XML syntax, shell script syntax and Go formatting were checked; no compilation, unit tests, SSH tests, UI or package execution were verified. This is an unverified source candidate, not production quality or feature complete. See RELEASE-CHECKLIST.md for the remaining gates.

## 0.5 update and test instructions

Extract to a **new folder**; do not overwrite the previously tested 0.4 project. User settings are retained. Run `bash scripts/verify.sh` and `dotnet run -c Release --no-build`. The 64-request upload pipelining change measured on macOS is included.

- Terminal uses platform-specific monospace font (Menlo on macOS); check caret alignment at multiple window sizes.
- Internal drag preserves the complete selection from pointer-down. Avalonia 11.3 DataTransfer APIs replace deprecated APIs. Test ordinary click, Cmd-click, Shift-click, drag selection, and OS-file drop.
- Select a queue row then **Cancel selected** to cancel one top-level item, including a directory tree. **Cancel all** stops the batch. Other jobs can continue if one fails. Progress remains aggregate bytes, including bytes already transmitted by cancelled jobs.
- **Ports…** accepts comma-separated ports (1–65535, max 32); settings persist. Discover verifies SSH banners and supports nonstandard ports; only scan authorized networks. A discovered endpoint does not imply authorization; existing known_hosts policy remains strict.
- Each pane has List/Grid and independent thumbnail sizes. Previews are requested for visible entries, with two concurrent decodes; they pause during foreground operations. Cache key includes host, path, size, modification time and requested size; cache is pruned to approximately 256 MiB/30 days. Toggle Previews or clear cache from toolbar. Grid WrapPanel is not virtualized; large-directory performance still needs validation.
- Images up to 16 MiB use Avalonia's decoder; videos and larger supported images require **FFmpeg installed on the local client** (or an executable beside RemoteExplorer, or set REMOTE_EXPLORER_FFMPEG to its path). Obtain a trusted macOS arm64 build via https://ffmpeg.org/download.html; no Homebrew required if you use a standalone executable. FFmpeg is **not included** in this archive or automatically in published bundles. Use a trusted up-to-date binary and comply with the distribution license if bundling. Unsupported media or budget exhaustion displays a type icon. Remote video uses standard Go HTTP range serving over SFTP, bound to a random localhost URL; a 24 MiB read budget and timeouts prevent complete large video downloads. Small files may be read fully. Local previews never require a remote executable.
- No background transfer persistence after restart, POSIX permission preservation or automatic browser-to-shell cwd sync yet. These are deferred pending regression tests.

This revision has not been compiled in the generation environment (.NET/SSH missing, Go 1.23 below requirement). The previous 0.4 macOS tests do not establish 0.5 correctness. Run the verification and manual tests before using on important files.


## Automated regression suite

Run `bash scripts/verify-full.sh user@known-host` for the expanded real SSH and headless media regression suite. See [tests/AUTOMATION.md](tests/AUTOMATION.md) for safety, coverage, optional 1 GiB benchmarks and remaining manual checks.

## 0.6 development candidate — cache and metadata

This archive is based on the 0.5 AutomatedTests source. 0.5 passed the user's macOS/Linux-server tests; this revision has **not** been compiled or executed on macOS. Extract into a fresh folder and run `bash scripts/verify-full.sh <known-test-host>`. Existing settings are reused. New functionality is optional or isolated from the tested transfer path.

- **Preview cache…** displays the cache location, file count and disk usage, supports clearing, and persists limits (1–8192 MiB, 1–365 days, default 256 MiB / 30 days). macOS uses `~/Library/Caches/RemoteExplorer/thumbs-v1`, Linux uses `$XDG_CACHE_HOME/RemoteExplorer/thumbs-v1` or `~/.cache/RemoteExplorer/thumbs-v1`, Windows uses LocalApplicationData. An explicit `REMOTE_EXPLORER_THUMB_CACHE` overrides these. Old 0.5 cache is not migrated or deleted automatically. Only completed hash-named PNGs count toward the limit; pruning runs on configure/startup and after committing each new thumbnail. Active temporary files, other processes, or filesystem errors can still cause transient overruns. Cache hits refresh age; expired hits regenerate. Clear skips unrelated files and invalidates in-flight cache commits in the current process. Host identity is still the SSH label plus path/size/mtime/thumbnail size, not a verified host fingerprint. Offscreen preview bitmaps are released, but grid layout still uses a nonvirtualized WrapPanel.
- **Preserve metadata** (opt-in, off by default): modified timestamps for regular files and directories and ordinary POSIX permission bits for regular files on POSIX destinations. Applied after data verification, to the staged item before commit. SFTP modification times have second resolution. No directory permissions, owner/group, ACLs, xattrs, special permission bits, access time or creation time preservation. Metadata failure fails the staged copy rather than silently claiming success. Existing cancellation and no-overwrite policies are retained.
- FFmpeg publishing is opt-in and local. Provide a trusted standalone executable built for the target runtime (not a dynamically linked system installation), a trusted expected SHA-256, matching RID, and applicable third-party notices. Scripts copy it into the application bundle before signing. They do not download or include an FFmpeg binary by default, and do not independently certify its architecture or license. For personal local testing, just put FFmpeg on PATH or set `REMOTE_EXPLORER_FFMPEG` to its path. Remote computers still need no additional software.

Example, macOS ARM64 (replace placeholders with actual trusted values):

```bash
export REMOTE_EXPLORER_FFMPEG_BUNDLE=/absolute/path/to/ffmpeg
export REMOTE_EXPLORER_FFMPEG_BUNDLE_RID=osx-arm64
export REMOTE_EXPLORER_FFMPEG_SHA256="REPLACE_WITH_TRUSTED_64_HEX_DIGEST"
export REMOTE_EXPLORER_FFMPEG_NOTICES=/absolute/path/to/notices.txt
bash scripts/publish-macos.sh
```

The automated suite now includes cache policy persistence, startup/configuration eviction, retention, unrelated-file safety, local regular file metadata, and real SFTP metadata roundtrip. FFmpeg video tests remain conditional on an actual executable. Script syntax, XML parsing, Go formatting and bundler hash acceptance/rejection were checked in the authoring environment; .NET/OpenSSH are absent and installed Go is below the module requirement. No new C# or live SSH tests ran here.

Not feature complete: persistent transfer recovery across process restart, fully virtualized grid, automatic bidirectional shell synchronization, full directory permissions and stable host identity for the thumbnail cache remain pending. Do not distribute as a production build until cross-platform runtime, security and packaging validation pass.


## 0.6.1 development candidate — restart recovery and directory metadata

Changes relative to the 0.6 build tested on macOS:

- With **Preserve metadata**, ordinary permission bits of directories are now captured and applied after copying their contents, as are modified times. Windows still has no POSIX mode support. Restrictive directory modes can prevent cleanup after a failed commit; the error reports the staging location rather than silently claiming cleanup. Ownership, ACLs, xattrs and special mode bits remain outside scope.
- Regular-file UI transfers write a durable per-job record under `LocalApplicationData/RemoteExplorer/recovery-v1` before creating their staging file. Only source/destination host labels, paths, file metadata and job ID are recorded; no credentials. A per-record file lease prevents cooperating app instances from resuming an active job. The `.lock` files are empty and retained so concurrent clients do not race on a replaced lock inode.
- **Recover transfers…** opens recorded jobs; choose Resume selected and confirm. The destination must still resolve to the same canonical folder and the source size and modified time must match. The saved GUID selects the stage. A valid partial can be resumed at its observed length; if no stage is left, retry from zero. Recovery always verifies full source/stage SHA-256 before no-overwrite rename. A corrupt prefix fails instead of publishing corrupt data. An existing final target is refused even when the previous commit may have succeeded. Inspect it separately. Forget record removes only journal metadata, not any partial file.
- Recovery is deliberately explicit, for active regular-file jobs, not automatic replay. Ordinary cancellation still cleans the stage and removes the record; normal closing while busy requests cancellation. A crash or force-quit may retain the journal/stage. Not-yet-started jobs and directory trees do not persist, and a failed ordinary transfer may have already cleaned its stage, requiring restart from byte zero. Source metadata is not an immutable snapshot; no protection against adversarial modification or SSH alias remapping beyond existing SSH host verification. Do not change aliases or reuse paths between interruption and recovery.
- Added isolated local and live SSH recovery and directory metadata tests. Recovery tests simulate a persisted partial file, not an actual process kill. Manual crash/reopen regression remains required.
- Set `REMOTE_EXPLORER_REQUIRE_FFMPEG=1` when running `scripts/verify-full.sh` to fail instead of skipping missing FFmpeg. The existing trusted-binary bundle script remains opt-in. No FFmpeg binary is included. Use a trusted standalone client binary matching the host architecture, set `REMOTE_EXPLORER_FFMPEG=/absolute/path/to/ffmpeg`, and run the full suite with the strict flag. No additional remote installation is required.

Remaining: true virtualized grid, automatic two-way terminal cwd synchronization, durable whole-batch/directory recovery, bundled FFmpeg binaries for each runtime, security/cross-platform and manual UI tests. The current terminal 1.0.12 package documentation does not expose a supported input injection API; do not inject commands automatically into an arbitrary running terminal. Grid continues to use a WrapPanel. This revision is not feature complete. .NET SDK and SSH are missing in the authoring environment; only static checks have been performed.

## 0.6.2 — Queue persistence, bounded grid and terminal follow

Build from the tested 0.6.1 baseline. No changes to the Go SFTP transport, request concurrency, SSH host verification or remote requirements. New source revision is not runtime verified in the authoring environment.

- Every accepted, snapshotted top-level transfer (including jobs waiting for a parallel worker) is journaled before dispatch. Existing `recovery-v1` regular-file records remain readable. A lock is held while the batch owns each record. Intentional cancellation removes queued records and normally cleaned active records; failures can retain records for inspection. After unexpected termination use **Recover transfers…**, select a record, and confirm. Pending regular files with no stage start from zero; pending directories with no stage restart from their recorded tree after checking the current source snapshot. Active regular files resume as before, always hashing before commit. An existing interrupted directory stage is deliberately refused and left untouched. Directory offset recovery, multi-select recovery and automatic restart of the entire batch are not implemented. Do not manually delete partial directories without checking their contents. Records contain paths and metadata, not credentials; very large directory snapshots use disk space and preparation can take time. The current queue is not a transactional single batch, so a crash during journal creation can leave only the subset already written. Do not run competing copies of the application against the same paths.
- Completion rows now distinguish full SHA-256 verification from a transfer without full SHA-256 verification. If only some children of a directory required recovery, the entire directory is not labeled SHA-256 verified. Recovered records have an explicit verified-recovery row. Empty directory trees contain no file contents to hash.
- Grid mode is now bounded to 256 entries per page; the filter searches the whole directory and list view retains Avalonia's VirtualizingStackPanel. Selection is confined to the current page (use list mode for selections across pages). This is **pagination, not true continuous grid virtualization**. It limits grid UI object creation, not directory listing or sorting. No claim of measured performance for 50,000 entries. Full tile virtualization remains a later integration after qualifying an Avalonia 11-compatible panel. Existing thumbnail cancellation and release behavior is retained.
- **Follow terminal folder** (off by default) follows changed OSC 7 directory reports from the selected terminal to the active pane only if both are on the same host. It does not install or edit shell configuration, and requires the running shell to emit OSC 7. **Copy cd command** copies a quoted POSIX `cd` command for the active pane to the local clipboard, with a same-host check. Paste only at an idle compatible shell prompt. Local Windows shell command generation is intentionally disabled. No text is injected into a running shell automatically. This is not automatic bidirectional synchronization; the existing terminal package and validated Avalonia version are retained.
- FFmpeg is still a trusted local executable, not included. To require the real video tests (rather than skip them): install a trusted macOS arm64 FFmpeg from https://ffmpeg.org/download.html or set `REMOTE_EXPLORER_FFMPEG` to its absolute executable path, then run `REMOTE_EXPLORER_REQUIRE_FFMPEG=1 bash scripts/verify-full.sh user@host`. The existing `scripts/bundle-ffmpeg.sh` supports opt-in packaging with a matching runtime and a trusted SHA-256. No remote FFmpeg needed. No binary downloaded or verified here.

New core tests: pending regular and directory journal roundtrip, missing-stage recovery, preserved interrupted directory stage, changed source tree rejection, reported SHA-256 status including resumed transfers, OSC 7 path parsing, and 50,000-item page bounds. Real SSH test includes recovery of a pending directory. Manual tests: queue more items than worker count then force quit in disposable fixtures, recover pending entries one at a time; check that intentional cancellation does not resurrect queued items; inspect SHA-256 completion labels; try filtering and page navigation in a large folder, and OSC 7 follow with matching/nonmatching hosts. Existing real-SSH and media regressions should be rerun before use. 


## 0.6.3 — feature completion candidate (current; supersedes earlier notes)

Based on the tested 0.6.2 tree, not the separate 0.7 design experiment. This source revision is not runtime-verified.

- **Directory recovery:** validates the current source tree against the persisted snapshot; refuses an existing final target, extra stage entries, symlinks, invalid sizes and invalid complete file hashes. Existing valid full files are reused; partial regular files resume at their recorded on-disk length, missing children are copied, and the complete tree is checked with SHA-256 before commit. Directory metadata is applied after verification. Failed/cancelled recovery preserves the stage and journal for inspection. Corrupt partial data may leave an unpublishable staged file; do not delete or merge it automatically. As before, this is not an atomic filesystem snapshot and adversarial concurrent path changes or disconnects at final rename are not fully preventable.
- **Grid:** Avalonia.Controls.ItemsRepeater 11.1.5 and its UniformGridLayout replace the paged WrapPanel; thumbnail requests still depend on effective viewport and are bounded. Grid multi-selection (Cmd/Ctrl/Shift), drag/drop, double-click, arrows, Enter, select-all and context actions use the full filtered collection. Headless test measures realized controls and scrolling with 50,000 entries. Real desktop input/Retina/memory behavior remains to be checked. Source: https://v11.docs.avaloniaui.net/docs/reference/controls/itemsrepeater/ .
- **FFmpeg:** `bash scripts/verify-full.sh user@host` requires video tests instead of skipping them. If a local FFmpeg isn't explicitly configured or on PATH, it obtains a platform-specific, SHA-256-pinned imageio-ffmpeg 0.8.2 wheel from PyPI, extracts the binary into project-local `.tools/ffmpeg/<rid>/`, runs the tests, and copies it into the Release build output. No Python, Homebrew, sudo or remote software installation is used. The wheel and binary are not included in the source archive. `publish.sh` and `publish-macos.sh` bundle a target-specific executable by default; `REMOTE_EXPLORER_SKIP_FFMPEG_BUNDLE=1` opts out, or use the existing trusted binary override. Source/checksums: https://pypi.org/project/imageio-ffmpeg/0.8.2/ . Public redistribution still requires dependency-license review, appropriate FFmpeg notices and corresponding source obligations; current bundles are for local testing.
- **Terminal:** keep the proven Avalonia 11 + Iciclecreek 1.0.12 control. OSC 7 terminal-to-browser follow remains supported when the shell emits it. Browser-to-terminal uses the explicit Copy cd command (now focuses the terminal), or opens a fresh session in the selected directory. Truly automatic browser-to-existing-shell sync is deliberately not enabled: this dependency does not document a safe input/idle-prompt API, and blindly injecting text into vim, sudo or an unfinished command is not acceptable. Source: https://www.nuget.org/packages/Iciclecreek.Avalonia.Terminal/1.0.12 .

### One verification command

`bash scripts/verify-full.sh user@remote-host`

Requires network access on first run for dependencies and the pinned FFmpeg wheel. Reports all automated checks in `test-results/`; a missing video executable is a failure, not a silent skip. Optional second argument is a distinct authorized SSH host. Previous 0.6.2 results do not establish correctness of this revision. In the authoring environment, .NET and SSH were unavailable and dependency DNS resolution failed. Shell/XML and archive checks, and local FFmpeg smoke/bundle checks, are separate from compilation/runtime testing.

## 0.6.4 — large-directory grid responsiveness candidate

This replaces the ItemsRepeater/UniformGridLayout implementation with a row adapter on Avalonia's native ListBox/VirtualizingStackPanel, the same virtualization mechanism already used by the fast List view. Continuous scrolling is retained; there is no pagination. A row references a slice of the sorted Entry array; only realized rows build file cards. Row height and tile width are fixed for the selected thumbnail size. Window width changes regroup rows; native scrolling brings a requested tile's row into view. Tile-level selection, drag/drop, context menus and keyboard navigation remain in the pane. The obsolete repeater dependency is removed. The media placeholder layout is shared between the app and the headless tests, and non-media files no longer allocate hidden Image controls. Preview work stays asynchronous and viewport-driven; with previews disabled, there is no media decode.

Headless tests use a constrained two-pane-sized viewport and the real file-card layout with mixed folders/images/videos, measure first layout at 1k/10k/50k entries, count cumulative tile construction as well as realized controls, and verify distant scroll, return, thumbnail sizing, window resize, folder replacement and empty folders. A generous 5-second first-layout regression guard is included (not a claim of interactive speed). Headless timings are diagnostic, not actual macOS frame latency; confirm the previously slow real folder in one short desktop check. Actual mouse/keyboard selection and drag/drop need desktop confirmation. The grid issue's exact root cause was not profiled on the affected Mac; replacing its layout path is the proposed fix.

Includes the 0.6.3 SHA-256 async compiler fix already applied on the user's Mac. The prior ItemsRepeater layout-pass workaround is superseded by native list scrolling and is not needed here. Transfer logic and helper concurrency otherwise unchanged. FFmpeg, recovery, and all previous tests remain. Full automatic browser-to-existing-shell directory sync remains unavailable. No runtime build performed in the authoring container (.NET unavailable).

Run `REMOTE_EXPLORER_TEST_MIB=256 bash scripts/verify-full.sh user@host` once, then `dotnet run -c Release --no-build` if it passes.


## 0.6.5 — Grid row highlighting and terminal folder navigation

- Grid rows use an isolated, state-free container theme. Tile hover and selection are independent; normal list view retains its theme. Native row virtualization is unchanged.
- `Follow terminal folder` binds the currently active pane when enabled. It will not switch that pane to another host. Disable/re-enable to change the target pane. Requires OSC 7 from the running shell.
- `Terminal at folder` reuses a live terminal only when its reported host/directory match, or opens a fresh shell at the browser location. Existing jobs and terminal tabs are preserved. `Copy cd command` remains available for manual navigation inside an existing shell.
- **Not full automatic bidirectional sync:** Iciclecreek.Avalonia.Terminal 1.0.12 has no documented input API or prompt-state API. Newer releases require Avalonia 12; an upgrade and prompt-safe shell integration are separate, unverified work. No injected commands, reflection, remote files, or keyboard simulation are used in production.
- Added headless pointer-state regression tests and folder-terminal matching tests. Build and runtime verification required on the client. Prior 0.6.4 successful tests do not certify this revision.

## 0.6 consolidated release candidate (0.6.6)

This supersedes the old 0.6.5 terminal and release-check instructions. Based on 0.6.5, with the earlier verified SHA compiler and upload-concurrency patches retained; 0.7 UI redesign is not included.

- Opt-in **Follow browser folder** automatically routes to an already matching terminal or opens a new terminal at the browser directory, without sending shell input or taking keyboard focus. The option pins the active pane and current host, stops on host change or at 12 existing tabs, and consumes each browser location once. Enable **Follow terminal folder** on the same pane for reverse OSC 7 updates; terminal-originated navigation is acknowledged to avoid a feedback loop. Existing shells and jobs are preserved. A non-OSC-7 shell cannot reliably be matched after launch.
- This is safe bidirectional *session routing*, not automatic `cd` inside the same running shell. That stronger requirement remains unimplemented; it would require a supported command-input API plus trustworthy prompt/empty-input integration and tests on supported shells. No remote script/agent or shell-profile change is used.
- `bash scripts/verify-release.sh user@known-host [second-known-host]` runs the full test suite, publishes the client with FFmpeg, and runs a native-window smoke test with isolated local fixtures. It writes a combined report and exits nonzero for failed assertions. Prior headless grid/pointer tests remain. This revision adds browser follow policy checks and actual native packaged-window initialization/navigation. The separate physical second host, native drag/drop, terminal display and real shell OSC 7 reports are not certified by this test alone. The CI definition uses two independent OpenSSH loopback daemons and requires FFmpeg for video tests.
- The authoring environment has Go 1.23.2, no .NET SDK or OpenSSH, and no package DNS access. Source archive/XML/shell/static checks are not runtime tests. This is a consolidated candidate, not verified feature-complete or production quality. The next UI redesign is deliberately deferred.

## 0.6.7 — final feature validation candidate

Supersedes the previous terminal limitation for supported managed remote shells. Enable **Follow browser folder** before opening a new remote terminal. A Bash 5.1+ login shell with compatible prompt hooks is launched with a private session-only rcfile, sources its usual `.bashrc`, and reports OSC 7. Browser navigation requests a literal absolute path through a private, expiring mailbox over OpenSSH; the shell applies `builtin cd` without inserting text into the PTY. Prompt markers, foreground process group checks, per-request acknowledgement and timeout bound requests. Shell state and tabs are retained. Busy or unsupported shells fall back to session routing; failed/unconfirmed requests pause automatic following rather than guessing. Enable **Follow terminal folder** for reverse sync. No remote agent or persistent profile edit. Temporary `/tmp/remote-explorer-shell-*` files are normally removed on shell exit; abrupt termination can leave them.

Scope: opt-in remote Bash >=5.1 with compatible prompt setup, POSIX utilities and `/tmp`; no same-shell mutation for existing unmanaged terminals, zsh/fish/PowerShell or incompatible profiles. Signal/prompt races are mitigated but not formally eliminated. A typed draft at an idle primary prompt is not overwritten; its relative paths may be interpreted in the newly selected folder. Prompt text can remain stale until the next prompt. Busy jobs use safe session routing; automatic routing is capped. Unsupported shells keep the original functionality.

`bash scripts/verify-release.sh user@known-host [second-known-host]` now checks actual SSH PTY same-shell state, quoted/Unicode paths, busy command refusal, invalid path, cleanup and the packaged native UI's bidirectional same-tab path synchronization. Unsupported Bash capability is explicitly skipped; this does not establish same-shell support. Local Bash 5.2 PTY checks of the final hook passed, including secondary-prompt refusal. C# compilation, real SSH and native app tests require the client because the authoring environment lacks the SDK and OpenSSH. No 0.7 redesign included.


## 0.7.0 — workspace redesign candidate (from verified 0.6.7)

This is a new implementation based on the user's successful 0.6.7 release run, **not** the earlier 0.7 experiment. SSH/SFTP, managed Bash, transfer recovery, metadata, thumbnail decoder/cache and virtual row grid remain unchanged. Existing settings and journal formats are retained; window dimensions, sidebar visibility and drawer height are new optional JSON fields. Keep 0.6.7 as a fallback while validating this revision.

- Main toolbar: copy left/right, new folder, bookmark, more actions; sidebar, terminal, transfers, settings. Buttons have consistent geometry, tooltips and accessible labels. File actions are also in right-click menus. Select a pane before performing pane-specific commands. Double-click a sidebar device/bookmark to open it in that pane.
- Each pane: device picker (saved/config hosts or manual SSH address), horizontal workspace tabs, back/forward/up, editable path (Enter), refresh, filter, list/grid switch and view menu with thumbnail sizes. The grid remains virtualized with independent card selection; media icons remain until decoded thumbnails arrive. Empty/filter states and selected count are visible.
- Terminal and transfers start collapsed. Show/hide independently; new terminals and transfers open their drawer. Hide does not explicitly terminate the PTY. The terminal sync menu next to tabs toggles both directions; enable browser follow before creating a managed Bash terminal. Terminal options include explicit folder sync, close session, external terminal, browse reported directory and copy cd command. Recovery is available in the main overflow and transfer drawer. Settings controls theme, hidden files, previews, SHA-256, metadata, concurrency, cache and discovery ports.
- Cmd/Ctrl+L, F, T focus path/filter or open a terminal; Cmd/Ctrl+C/V application clipboard; F2 rename, F5 refresh, Delete delete (confirmation). Settings and window geometry persist. Workspace tabs and live terminal processes are not restored after application restart.
- Added icon/accessible-name, workspace settings and native drawer assertions; native terminal smoke additionally checks that hiding/showing the drawer retains selected session identity. Existing tests and FFmpeg packaging remain.

Validate once: `bash scripts/verify-release.sh user@host`. After success open `dist/Remote Explorer.app`. Visual design is not certified without a real window screenshot; native drag/drop and OS-specific display/input remain manual checks, Windows/Linux and distinct second SSH host remain separate release gates. This source candidate could not be built or rendered in the authoring environment (no .NET SDK/OpenSSH); see BUILD-STATUS.txt.

## 0.7.1 — design system and navigation refinement

Based on the verified 0.7.0 source, including the local `this.root` compiler fix. This is the first implementation pass from the approved visual concept, not a pixel-perfect or visually verified final design.

- Native Fluent compact density with shared light/dark surface, text and accent tokens. Softly layered panels, updated selection and tabs, filled folder icons, smaller list rows and a dark integrated terminal surface. No new runtime dependencies.
- Click a breadcrumb to navigate; the ellipsis opens older ancestors. The edit icon or Cmd/Ctrl+L opens the editable absolute path. Enter navigates, Escape restores breadcrumbs. Search is hidden by default; Cmd/Ctrl+F or the magnifier shows it; Escape or the magnifier clears and hides it. The original path strings, not the displayed labels, are used for navigation.
- List view includes modification time (local timezone) when available. Existing grid row virtualization remains unchanged. Settings now use Appearance, Transfers and Storage & discovery categories with native switches. Existing settings/journal formats remain compatible.
- Native release smoke now checks breadcrumb initialization, edit mode, navigation and filter visibility. Headless tests exercise ancestor construction, Unicode, active tabs and live light/dark token switching. Old tests remain. Historical user-supplied 0.6.7 and 0.7.0 reports are included in `test-baselines/` (private test host/path identifiers are retained for personal use, remove before public distribution).
- Not implemented in this pass: editable friendly device aliases, fully responsive/sortable extra table columns, richer transfer progress cards, an integrated search across hosts, or the exact full mockup. The existing transfer drawer and buttons are retained. No change to SSH/SFTP, journal/recovery, thumbnail decoding, shell or virtualization engines.
- Run `bash scripts/verify-release.sh user@host` once, then open the packaged app. The authoring environment still lacks .NET and OpenSSH, so compilation, real UI rendering and new tests remain unverified. Visual approval requires seeing the actual app, including narrow panes and dark mode.

## 0.7.2 presentation update

- Preserves the tested 0.7.1 SSH/SFTP, transfer, managed shell, journal and thumbnail implementations. Includes both local fixes from the 0.7.1 verification session.
- Compact grid rows and file-card geometry; keeps row virtualization with matching scroll anchoring. Real icon artwork from Adwaita (GNOME Project), with attribution and source SVGs in Assets/Adwaita. Symbolic toolbar paths use the ready set when compatible and retain existing fallbacks; color file icons use embedded raster derivatives. A video preview badge marks media type, not an implemented playback control.
- Select a device then use the device actions menu → Rename device to set a persisted display-only name. An empty name restores the raw SSH destination; no changes to SSH config or connection identity.
- List column headers sort name, size, modified date in either direction (directories first). Drag left edge of Size/Modified header to resize, scoped to that pane. Column widths and sorting are session-only. Existing name column fills remaining width.
- Transfers show individual progress bars for active top-level copy jobs and retain existing selected-job cancellation. The status still distinguishes verified and unverified completion. Recovery shows aggregate progress in the status bar and a completed history card.
- Breadcrumb scroll anchors to current segment; icon overflow and sidebar styling improved. Real visual parity with the mockup is not yet verified.
- New headless tests exercise artwork selection, sortable entry model, column width binding, per-job progress binding, and settings roundtrip. Run `bash scripts/verify-release.sh <test-host>` once. The prior 0.7.1 test log is a baseline and stopped at the original visual-parent failure; the user later confirmed the patched native smoke test independently.

## 0.7.3 interaction candidate (unverified build)

Based on the user-tested 0.7.2 archive. Normal transfers run in a separate serial batch pump; the concurrency setting governs parallel jobs within each batch. Each batch captures its source/destination host/path and verification/metadata settings. The UI stays enabled during normal copy operations. New batches can be appended while copying. Cancellation is per job or all batches. Cancelled items may be retried explicitly from the source (collision handling is still required); interrupted jobs use the existing recovery journal. Finished cards hide their active progress bars. Per-job speed and ETA are estimates, not measured end-to-end verification time.

A conservative path reservation protects the source entries and destination folder (including ancestors and descendants) of active and queued jobs from app-side rename/move/delete/create. Remote aliases are treated as possibly referring to the same machine. This is not a distributed filesystem lock; an external shell or another process can still modify files. Destructive foreground operations and recovery still use the existing serialized foreground operation guard. New batches waiting behind the current batch are in memory until planning/snapshot journaling; the existing journal persists prepared jobs as before. Automatic refresh only applies to a pane still showing the captured destination and ignores stale responses. A same-folder refresh applies list changes and changed virtual grid rows, preserves unchanged items and selections by path, and does not rebuild breadcrumbs or tabs. An unchanged refresh should create no grid tiles. Sort/filter/layout changes can still rebuild views. Thumbnail tasks are still bounded to two, but no bandwidth prioritization has been implemented.

Drag from the empty area or grid gap to marquee-select, Ctrl/Cmd toggles and Shift adds; edge scrolling is implemented using viewport offsets. The real pointer interaction and exact row/viewport geometry require manual verification on native backends. Breadcrumb overflow uses an estimated text width and is recalculated on resize; buttons use a 32 x 32 hit area, 20 px vector canvas. Grid labels wrap to two lines and common short extensions are also shown in metadata. Hidden file icons are dimmed.

Space / Quick Look in the file context menu opens a read-only image preview, a still frame for videos, or supported text files up to 512 KiB. Video playback and audio playback are not implemented. Video thumbnails attempt to find a non-black frame in the first six seconds and fall back to the first frame when that fails; remote read budget remains bounded per helper request. The video cache key has an algorithm revision (existing cache is pruned normally). No new remote dependencies.

Run `bash scripts/verify-release.sh user@known-host` from the extracted directory. In addition to existing tests, this candidate adds collection diff, breadcrumb overflow, marquee geometry, transfer card state, text preview, unchanged grid refresh, and actual local background queue navigation tests. Native pointer selection, dark/light rendering and media playback are not certified by these tests. No claim of feature complete or production quality.

## 0.7.4 — interaction polish candidate

Based on 0.7.3 with the user-applied canonical native-smoke path correction and nullable status guard. Source candidate; run the consolidated release script before use.

- SHA-256 verification emits actual bytes read from source and staged target, separately from copied-byte progress. A file's verification denominator is twice its length; for directory transfers the display identifies the currently verified member, not a cumulative tree percentage. Recovery/preflight and final verification use the same reporting API. A retry may restart a verification phase; successful completion is only shown after publication. No extra hashing pass is added.
- Transfers use independent active and history lists, passive row containers (no inherited whole-row selection chrome), compact state-specific cards, and independent cancel/retry buttons. Progress events update the active model, rather than reconstructing the drawer. The history is session-only.
- The standard prompt/confirmation/message dialog shares a title header, content spacing and primary/secondary/destructive actions. Settings uses icon-labelled navigation and grouped preference rows. Special-purpose dialogs that use other layouts retain their own controls. Actual light/dark rendering needs visual review.
- Per-pane, per-tab, per-host/path/view-mode scroll and selection state is retained for up to 512 visited locations in memory. Back, forward and parent navigation restore positions; returning to a parent selects the child that was left. Positions are clamped to the available extent; a previously unvisited folder begins at the top. The history is not persisted across app restarts.
- Double-click regular files in either view to open Quick Look; folders still navigate. Space still opens a selected file. Left/right and arrow buttons traverse the current filtered and sorted regular-file sequence, with a count and no wrap at boundaries. Escape/Space closes. Cancel superseded preview loads; stale results cannot replace a newer preview. This is still image, bounded text, and video-frame preview, **not embedded video/audio playback**. A real cross-platform player has not been integrated.
- List marquee selection can begin in the unused region of the name column as well as the empty area below files. Icon, filename and metadata areas still act as file targets. Real pointer geometry must be validated on native displays.
- New queued jobs save one durable `.queued` intent per item before entering the in-memory queue; the same ID is promoted to the prepared snapshot journal under the existing per-record lock before copying. A prepared record takes precedence if both are present after a crash. Use Recover transfers to explicitly resume or forget an unprepared waiting intent. Source metadata and destination canonical path are checked when restoring; an unprepared folder's contents were not snapshotted and must be checked at preparation. Intent recovery forces verification. Normal explicit cancellation removes waiting intents; this is crash recovery, not an automatic suspend-on-exit feature. Queue order across a process crash is not guaranteed.
- Added actual-byte hash progress and resumed hash tests, durable intent recovery/promotion tests, verification state/Quick Look boundary tests, and native navigation scroll and preview traversal assertions. All earlier tests retained. No new runtime library or remote installation.

Run `bash scripts/verify-release.sh user@known-host [second-known-host]`. Authoring environment lacks the .NET SDK, required Go version, OpenSSH and package access. The new C# build and new tests have **not** been executed here. Remaining manual gates: actual pointer marquee and OS drag/drop, rendered dialog/settings/transfer styles, real keyboard preview navigation, second host if not supplied, Windows/Linux platform testing. See BUILD-STATUS.txt.

## 0.7.5 — responsive navigation and adaptive workspace

- Per-pane latest-request navigation: cancel superseded requests, keep old content until new canonical path and listing are available, delayed local loading label, no workspace-wide disable/enable. Foreground write/recovery/discovery actions remain serialized but use captured filesystem locations; navigation and selection are independent. New transfers cannot be enqueued during a serialized file operation, and a destination pane in transition cannot accept a new transfer.
- One SFTP helper call resolves and lists a folder. Browser metadata uses a separate SSH multiplexing master on supported Unix clients; transfers and media keep the bulk master. This is isolation, not a guaranteed network QoS priority. New thumbnail starts are deferred while navigation is pending.
- Completed jobs update only matching panes, with deferred refresh for navigation in progress.
- Adaptive virtual grid: fit an extra column with up to 15% preferred-width compression (minimum 96 DIP for normal cards), distribute available width, preserve virtualized rows and use actual geometry for marquee selection.
- Path editor closes on focus loss/outside click, Escape cancels, Enter navigates; theme text selection, 14 DIP editor, consistent 30 DIP controls / 18 DIP glyphs, compact sidebar/header/footer, less saturated breadcrumb, tab strip and active-pane accent.
- Release tests include superseded/parallel navigation, serialized-operation responsiveness, real combined SFTP listing during transfers, adaptive width threshold, and three paired download benchmarks using the identical remote file with alternating order. Set REMOTE_EXPLORER_DOWNLOAD_ROUNDS=1–5 (default 3) to change measurement repetitions. Ratios remain diagnostic, not hard gates.

Limitations: Quick Look retains still video frame, image and text previews; embedded audio/video playback is not implemented. Full path-scoped concurrent destructive operations and recovery queue integration remain future work; writes/recovery/discovery are intentionally serialized. The previous 0.7.4 test report is included as baseline. New code needs build, release and visual validation.

## 0.7.6 — shared workspace chrome

Common icon drawing normalizes actual geometry bounds within a fixed 18 DIP slot. File and terminal tabs have individual close actions (middle-click also supported), and closing the last file tab is prohibited. Live shell closure always requires confirmation when idle cannot be proven; hiding the terminal still preserves sessions. Terminal and transfer panels share a compact header, and the status/selection footers use 24 DIP rows. Quick Look embedded audio/video remains outstanding.

Run `bash scripts/verify-release.sh user@host` for the regression suite, including new headless alignment checks and native tab closure checks.

## 0.7.7 — Windows navigation and workspace polish

- Windows drive paths have explicit roots (`/D:/`); `D:\\Movies` and `D:/Movies` are accepted in the remote address editor. At a drive root, Up opens a drive picker; the view menu also exposes it on Windows paths. The picker queries ready drives with the server's built-in Windows PowerShell; it does not install anything remotely. Inaccessible roots are reported by SFTP on selection.
- Windows terminal launches use an encoded, literal-path PowerShell command rather than POSIX shell syntax. This intentionally launches Windows PowerShell (including when OpenSSH's outer shell is CMD); managed same-session synchronization remains Bash-only. PowerShell is started without loading profiles. No promise of same-session PowerShell synchronization or automatic OSC 7 reporting.
- Read-only metadata operations may retry one transient SFTP-handshake EOF/reset with SSH multiplexing disabled. Browser hosts that encounter the issue use fresh browser connections for the remainder of the process. Write operations and host-key/authentication failures are never retried by this policy.
- Close buttons remain visible on inactive closable tabs; the final file tab is still protected. The slider in folder options sets each pane's preferred thumbnail size (64–256 DIP) with a short debounce and preserved grid state.
- A shared scrollbar template retains native Avalonia Track/Thumb/page scrolling, using a transparent track and a six-DIP rounded thumb. Both list and grid scrollbars remain visible when scrollable; terminal-specific theme application is included.
- Settings has Light/Dark/System cards, grouped settings, separate Storage and Discovery, informational Terminal and Shortcuts pages, and automatic saving without a Done button. Common dialog and menu styling has been adjusted. Not all specialized popups have been visually reviewed.

### Verify with both real hosts

```bash
REMOTE_EXPLORER_TEST_WINDOWS_DRIVE=/D:/ bash scripts/verify-release.sh user@linux-host 'ssh://user@windows-host:2222'
```

The second host must be an authorized SSH server already trusted in `known_hosts`. The Windows test lists the specified drive read-only and creates its disposable fixture in the SSH account's home, not at the root of D:. The suite checks drive discovery, repeated root browsing, PowerShell PTY working directory, and verified copies in both directions between hosts. Do not supply a drive to which you do not have access. The new tests are written but unexecuted in the development environment. Existing Quick Look still provides image, text and video stills, not embedded audio/video playback; drag reordering of tabs remains unimplemented.

## 0.7.8 media integration candidate (supersedes older media instructions)
- Uses LibVLCSharp.Avalonia 3.10.1 and LibVLC 3 for Quick Look playback and offscreen video thumbnails. Local audio/video and remote media play in the same preview window. Separate authenticated SSH/SFTP streaming process, localhost tokenized HTTP ranges, no 24 MiB/35 s playback cutoff; thumbnails retain that budget. Play/pause, seek, volume, mute and time display included. Controls below native video surface. No remote transcoding or download-to-disk cache.
- macOS Intel/ARM builds fetch pinned official VLC 3.0.24 disk image, verify SHA-256, and extract the native libraries/plugins; no installed VLC needed. Windows uses VideoLAN.LibVLC.Windows 3.0.24; Linux requires compatible native LibVLC and plugins on client (bundling not implemented). Native playback, packaging, hardware decode, and license redistribution are not certified.
- FFmpeg remains bundled during migration: default video thumbnail backend is LibVLC; set `REMOTE_EXPLORER_LEGACY_THUMBNAILS=1` to compare or revert. Large image decode still uses FFmpeg. Cache keys distinguish backends. Remove FFmpeg only after measured parity and replacing large-image fallback. First-frame algorithm may return dark frames; review on actual files.
- `bash scripts/verify-media.sh user@host` builds app, runs focused headless media/visual tests, measures local/remote thumbnail cold latency for both backends, exercises local/remote audio seek and HTTP ranges. Then `bash scripts/publish-macos.sh` and open the app for real video/audio visual checks. Full release checks remain available. Publish cleans old binary outputs. Native plugin loading/rendering/seek, malformed media isolation, subtitle/audio track selection, fullscreen, album artwork, and multi-platform validation remain outstanding.
- Includes original declarative Tab Hotfix, Copy Name Hotfix, and user-validated Windows prompt-driven terminal test. This is source candidate, not a verified release.


## 0.8.0 media consolidation candidate (current; supersedes all older media/build instructions)
- Standalone FFmpeg is no longer invoked, downloaded or bundled. LibVLC still includes its own codec plugins, including libavcodec; these must stay. Small image previews retain Avalonia decoding. Larger images use existing SkiaSharp sampled decoding, capped at 64 Mi pixels of decoded frame; remote large still images are read into a bounded 64 MiB buffer. Unsupported/over-budget images retain the file icon. Local large images read directly from the file. Video thumbnails still use the isolated persistent workers and bounded HTTP range access; playback is unchanged.
- Existing thumbnail cache keys, first Tab Hotfix, Copy Name Hotfix, Windows terminal test and SFTP helper hotfix retained. Two unused standalone macOS GUI/notification VLC modules removed from the private runtime. Profiling remains opt-in in normal runs.
- On macOS, `bash scripts/verify-media.sh user@known-host` prepares pinned native VLC and runs media tests without FFmpeg, including a built-in synthetic video fixture, local/remote 24 MiB BMPs and portrait aspect ratio. `bash scripts/publish-macos.sh` creates a clean application bundle. Full checks: `bash scripts/verify-release.sh user@known-host [second-known-host]`. Linux needs native LibVLC 3 and matching plugins on the client; Windows uses the existing NuGet native dependency. Do not remove codec plugins or their licensing notices.
- Prior 0.7.8 persistent-worker tests and manual macOS real large-video behavior passed per user reports; 0.8.0 changes still require actual .NET/native media and packaging verification. Previous versions below/above are historical, not current build instructions.
