# 0.7.8 thumbnail performance hotfix

Apply over the existing 0.7.8 directory. No media player UI changes. Retains the first tab hotfix and copy-name hotfix, and does not overwrite the patched Windows terminal test.

- Separate per-pane image/video lanes; only own pane navigation suspends preview work.
- LibVLC thumbnail worker runs in a separate process, without a second metadata preparse. First decoded frame is scaled to the visible video track aspect ratio after capture. Software decode is retained for CPU frame callbacks; playback configuration remains separate.
- Per-video active work deadline: 8 seconds including bridge startup and worker startup; process cleanup can add a short bounded wait. Finished PNGs survive slow native cleanup. Queued requests are cancellable; unsuccessful video previews have a two-minute retry backoff. FFmpeg remains available for comparison.
- Thumbnail HTTP ranges use separate file handles with one cumulative 24 MiB read budget; streaming handler unchanged. Optional profiling reports stage timings and SFTP bytes returned to HTTP (not encrypted wire bytes). Logs exclude media paths in stage/byte messages.
- `REMOTE_EXPLORER_MEDIA_ONLY=1 bash scripts/verify-media.sh user@host` runs focused tests. Optionally set `REMOTE_EXPLORER_TEST_LARGE_LOCAL` or `REMOTE_EXPLORER_TEST_LARGE_REMOTE` to a known absolute existing video file path. Large fixtures are read only, not transferred or deleted. `unavailable` in a large-media metric is not a successful thumbnail.
- Validation here: extracted production HTTP handler and range/budget tests passed Go 1.23.2 race detector. Full project requires Go >=1.25 and .NET 10, neither available here; C# native worker, macOS signing/package and real SFTP/LibVLC behavior require target testing.
