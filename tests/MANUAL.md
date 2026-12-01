# Release acceptance checklist (not executed)

Run the CoreTests harness first, with and without a disposable SSH host. Then use a clean temporary local folder and a temporary remote home subfolder. Test on macOS ARM64 first, then Linux x64 and Windows x64.

- [ ] `dotnet restore` and `dotnet build` succeed without errors.
- [ ] Both local panes start correctly; navigation, filter, history and hidden files work.
- [ ] Existing SSH alias authenticates without prompting; Include alias appears; unknown host key rejected; a bad host shows an actionable error.
- [ ] Manual host, Forget, bookmarks, theme survive relaunch as expected.
- [ ] Directory names containing spaces, quotes and Unicode work in navigation and terminal.
- [ ] Tabs preserve host/path and reconnect after switching; closing the active tab selects another.
- [ ] Upload, download, and remote-to-remote (different host and same host) copies match SHA-256 of originals, including nested/empty folders and multi-GB files.
- [ ] Internal copy/paste, pane-to-pane drag and external local-file drop work.
- [ ] Conflict rename and skip leave existing files unchanged; same-host move works; copy into own descendant is blocked for the same alias.
- [ ] Cancel a large transfer and simulate loss of SSH connection. No final-named incomplete file appears; partial staging is removed or a location is reported. Refresh/reconnect succeeds; do not retry automatically.
- [ ] Delete refuses cancellation, does not follow directory symlinks, and only removes test data after confirmation.
- [ ] Terminal opens in selected directory; test `pwd`, `cd`, Tab completion, `vim`, `htop`, Ctrl+C, resize and exit. Test macOS Automation prompt and GUI agent environment.
- [ ] In-app command console shows stdout, stderr and exit status; cancellation ends the client process. Verify remote command termination separately.
- [ ] Network discovery is opt-in and bounded. Non-SSH port-22 listeners do not get auto-authenticated.
- [ ] Publish and launch each OS build. Check high-DPI display, keyboard focus, accessibility, and drag/drop on each platform.

## 0.3 additional gates (replaces old console/terminal notes)
- Verify helper binary is beside the executable for each RID, and no Go runtime is needed on the client after publishing. Verify SFTP uses existing alias, key, SSH agent and ProxyJump with strict host-key checking. Reject an unknown/changed host key.
- Open a terminal inside a remote directory containing spaces and apostrophes; verify `pwd`, Ctrl+C, tab completion, vim/htop, resize, and a second tab with a different host. Switch tabs repeatedly; close one and check others remain live. Verify application shortcuts do not intercept terminal input. Test local shell and external fallback separately.
- Cancel a large transfer while uploading and while downloading; confirm no partial file under final name, cleanup/reporting, and successful subsequent refresh. Disconnect during rename, inspect destination and staging before retrying. Verify a zero-byte file and a file altered during transfer. Test same-host and two-host copies without client disk staging. Check behavior with a large directory and many small files without and with OpenSSH multiplexing.

## 0.4 additions
- Enable SHA-256, copy random test data, compare independently generated SHA-256 on both machines; then disable verification and verify ordinary copy.
- Choose 4 concurrent transfers; copy 4 files, cancel while active, inspect stage cleanup and intact completed targets. Repeat with one target unavailable.
- Interrupt a disposable large transfer briefly (e.g. unplug test network, then restore promptly); verify offset resume when reconnect succeeds, otherwise verify clean failure and no falsely completed file.
- Check `Browse terminal folder` with a shell that emits OSC 7 and with one that does not. Verify the selected terminal's host is used, not the active pane's previous host.
- Check discovery with an advertised SSH service and with multicast blocked; manually add an unadvertised host. Check that an unknown host key is refused.

## 0.7.3 targeted native checks (after automated release test)
- Copy two large disposable files and continue navigating both panes, append another copy, open terminal; ensure all targets remain captured, Cancel one, ensure others continue; try deleting a reserved path and an unrelated path. Cancel all and inspect final names and stages.
- With a selected item in a scrolled folder, refresh unchanged and after adding a file; ensure location, selection and unchanged thumbnails stay stable.
- Drag a box from empty space in list/grid, then reverse direction, Ctrl/Cmd toggle, Shift add, drag to edge to autoscroll, then drag selected files to other pane. Check scrollbar interaction.
- Resize a pane with a long breadcrumb; verify all ancestors fit when enough space and overflow menu only when needed. Check toolbar alignment in light and dark themes.
- Space for image, text and video still preview; close during loading. Audio/video playback not included.
