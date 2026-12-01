# 0.6 consolidated release acceptance

**Status:** 0.6.7 final feature validation candidate; not production certified. The user's 0.6 RC macOS logs passed all executed automated tests including packaged native smoke. This revision adds managed Bash synchronization and has not been compiled/run as a C# application in the authoring environment.

## Automated run (once on the authorized macOS/Linux setup)

```sh
bash scripts/verify-release.sh user@known-host [second-known-host]
```

- [ ] C# and Go restore/build/test, with zero warnings; inspect output.
- [ ] Existing local and real SFTP integrity, collision, metadata, nested file/dir recovery, cancellation, queue, discovery, settings, range preview and video/cache checks.
- [ ] Browser-follow routing policy, no repeat or feedback, stop on host change; headless real file grid performance/hover/press/selection, resize/navigation.
- [ ] Both real native panes in packaged client, isolated local fixture, bounded native grid, independent navigation, native LibVLC (bundled on macOS/Windows) and helper present, no standalone FFmpeg.
- [ ] Performance at least 90% of same-direction SCP in representative repeated measurements; the suite's benchmark is diagnostic, not a hard gate.
- [ ] Distinct physical second SSH host (optional parameter; otherwise SKIP). Linux CI has two separate local daemons/host keys as an additional fixture, not equivalent to two physical hosts.

## Remaining manual checks, consolidate into one session

- [ ] Grid hover affects only the hovered card; check multi-select and drag/drop on the native desktop, real large folder and local/remote video previews.
- [ ] On an OSC-7-capable shell, enable both follow options on one pane, navigate in browser and shell, verify correct session selection, no focus stealing or loop; ensure long-running commands remain untouched. Check non-OSC-7 fallback.
- [ ] Confirm no native terminal cursor/keyboard regressions; physical Wi-Fi interruption and restart recovery were tested in earlier revisions but are not reproduced by this native smoke.

## Open feature and production gates

- [ ] Same-shell automatic cwd mutation for opt-in remote Bash 5.1+ with compatible profiles: live SSH PTY and packaged native bidirectional tests must pass. Other shells retain session routing; universal same-shell integration is not implemented. Review the scope and race limitations in README.
- Cross-platform native Windows/Linux validation, security review (host key, config, filesystem races, dependency vulnerabilities), source/license obligations for LibVLC and its included codecs, lockfiles and signed/notarized packages, large-data and fault stress tests are production gates. No production release or 0.7 UI redesign is included.


## 0.7.0 UI gate
- [ ] Run the consolidated release script; inspect all PASS, SKIP and NOTE lines. Verify the new native drawer, icon, persistence and terminal assertions.
- [ ] Inspect actual light/dark window at narrow and wide sizes, list and grid with previews, both drawers, and settings. Check clipping, contrast, hover, selection, tooltips, keyboard focus and native drag/drop. Confirm terminal synchronization controls are discoverable and hiding/showing preserves interactive shell.
- [ ] Confirm previous verified 0.6.7 core behavior remains unchanged. Do not call this production certified from static inspection.

### 0.7.4 added gates (unverified)
- [ ] Actual SHA-256 bytes progress for source and target, including forced resume verification; cancel while verifying.
- [ ] Waiting intent crash recovery and prepared-record deduplication; check no extra copy is started on journal promotion.
- [ ] Native scroll restore and parent selection; list and grid, forward/back/up and workspace switching.
- [ ] Quick Look double click, Space, arrows, Escape; rapid switching during a slow remote preview.
- [ ] Active/history transfer drawer, no full-row focus highlight; dialogs and settings at light/dark theme and narrow widths.
- [ ] Native list marquee from blank name-column region; preserve drag from actual file/icon/metadata.
- [ ] Actual embedded audio/video playback (not implemented; do not mark complete).

### 0.7.5 gates (not yet run in authoring environment)
- Native: delayed navigation keeps both panes, toolbar and sidebar enabled; second pane can navigate; latest request wins; serialized file operation leaves navigation enabled.
- Live SSH: combined canonical listing, browser listing during concurrent transfers; collect paired download median and browser latency.
- Headless: adaptive grid near third-column threshold, existing bounded controls and selection geometry.
- Manual: remote folder navigation during transfer, no grey flash; splitter near grid threshold; outside-click on path edit; light/dark text selection and compact status bar.
- Embedded media playback not implemented; cross-platform and distinct second host remain separate validation.

### 0.7.6 additional gates (pending)
- Headless icon geometry and arranged center, tab content baseline and close control, folder selection label.
- Native inactive workspace and terminal tab close preserves active state; last workspace tab remains.
- Visual review on Retina and normal-density displays, both themes, narrow drawer headers; scrollbar rendering may vary with native terminal control.
- Confirm close of live terminal and hide-without-close separately.
- Embedded Quick Look audio/video remains unimplemented.

### 0.7.7 additional gates (pending)
- [ ] Build and headless scrollbar/tab/thumbnail tests pass.
- [ ] Native slider persistence and previously verified navigation/transfer tests pass.
- [ ] Windows second-host drive discovery, repeated `/D:/` browsing, PowerShell PTY initial directory, and two-direction SHA-256 transfers pass.
- [ ] Inspect file and terminal scrollbars, inactive tab close icons, slider popover, Settings and dialog appearance on a physical display.
- [ ] Embedded Quick Look audio/video and drag reorder of tabs remain outstanding.


### 0.8.0 media consolidation gates (pending)
- [ ] Local and remote uncached video thumbnail, persistent worker reuse, recovery and seek tests.
- [ ] Large local landscape/portrait and remote image thumbnail tests, corrupt image fallback.
- [ ] Clean packaged macOS native playback/preview, large-video browsing, no standalone FFmpeg.
- [ ] Cross-platform native media and redistribution review.
