# One-command regression tests (0.5 automation update)

These tests execute actual production file-system, SSH, discovery and thumbnail code, not a separate implementation. Run on an authorized, known SSH server with its host key already trusted by your local OpenSSH client. No server setup, sudo, agents, SSH configuration changes, or network-wide scans are performed. Stop the running application first so timings are comparable.

```bash
bash scripts/verify-full.sh user@your-host
```

For your second authorized host, optionally append another alias. The script uses 64 MiB random data by default; run `REMOTE_EXPLORER_TEST_MIB=1024 bash scripts/verify-full.sh user@your-host` for the original 1 GiB performance regression. Allow several times that size in free local/remote space. The script includes a native SCP comparison (diagnostic, not a hard timing gate); set `REMOTE_EXPLORER_TEST_BENCHMARK=0` to skip it. URI and colon-containing host strings skip the SCP comparison. The script uses Bash and works on macOS/Linux; CI runs the component projects directly on Windows as well.

`bash scripts/verify.sh` runs build, Go tests, .NET core tests and headless thumbnail tests without an external host. (The following older FFmpeg instructions are historical; see 0.8.0 note below.) The optional FFmpeg video tests skip explicitly if FFmpeg is absent locally. To enable, install a trusted local FFmpeg binary or set `REMOTE_EXPLORER_FFMPEG` to its absolute path. Nothing is installed remotely. Do not confuse SKIP with PASS.

The full suite generates uniquely named `remote-explorer-autotest-*` and `remote-explorer-media-test-*` subdirectories of the remote account's home and uses local temporary directories, isolated settings and thumbnail cache. It cleans only these unique fixtures in finally blocks. If the host becomes unreachable during cleanup, the suite fails and prints the test folder (the core suite prints it on creation); remove only that identified fixture after reconnecting. Never run against an untrusted SSH config or a host where test data is prohibited. Ctrl+C or a killed process may leave fixtures.

Coverage: existing core tests, SSH config aliases/Include parsing, persistent custom ports and pane settings, isolated loopback SSH vs HTTP banner probe, real SSH PTY working directory, real SFTP upload/download/roundtrip, Unicode and nested paths, zero-length files/empty folders, rename/delete/collision, parallel copies with independent cancellation, staged-file cleanup, injected connection failure after a confirmed remote partial write, post-resume SHA-256, authenticated HTTP range preview and invalid token, actual local/remote image and optional video decode, thumbnail cache hit/clear and corrupt image fallback. Separate second host optional. The injected transport exception is deterministic, not a Wi-Fi interruption or a killed SSH transport.

Reports: `test-results/verify-*.log` contains PASS/SKIP/FAIL and timing metrics. Any failed assertion exits nonzero. The suite is fail-fast, so tests after a failure may not have executed. Headless media tests use Avalonia's Skia renderer without a real OS window.

Still manual: native multi-selection drag-and-drop, Finder drops, Retina caret placement, physical key input/terminal emulator behavior, full UI layout, actual mDNS discovery on the local network, real network interruption and reconnect, per-job cancellation UI wiring. A real PTY launch tests the shell but does not certify terminal rendering. OS packaging/signing and Windows/Linux runtime certification remain separate gates.

New tests have not been compiled or executed in the authoring environment; validate in your SDK environment before treating any item as passed.

## Consolidated 0.6 RC verification

Use `bash scripts/verify-release.sh user@known-host [second-known-host]` on an interactive desktop. It runs the entire prior integration suite (256 MiB performance fixture by default), then publishes the application with FFmpeg and launches the actual packaged window using `--smoke-test`. The smoke test initializes both real panes in an isolated temporary folder, verifies independent navigation and bounded native grid realization, and exits automatically. The script checks the actual assertion marker, not just an exit code. No settings/cache/journal belonging to the normal instance are modified by this smoke mode. It is not a physical drag/drop or terminal-rendering test. On Linux CI, two distinct OpenSSH daemons on separate loopback ports test remote-to-remote transfer with independent host keys; they are not distinct physical hosts. CI also runs the pinned FFmpeg tests. Native smoke outside Linux CI requires an interactive display. A missing second physical SSH host is explicitly reported as a skip, not a pass.


## 0.8.0 current media verification
No standalone FFmpeg is required for any test or package. `verify-media.sh` uses the embedded synthetic MP4 fixture and generated large BMP fixtures. macOS prepares its pinned LibVLC runtime; Linux requires installed LibVLC and plugins. Windows uses the native NuGet package. The release script checks that no standalone FFmpeg executable is included.
