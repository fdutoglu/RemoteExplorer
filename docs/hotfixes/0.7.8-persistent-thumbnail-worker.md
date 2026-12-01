# Persistent thumbnail worker hotfix (0.7.8)

Apply on top of RemoteExplorer-0.7.8-ThumbnailHotfix.zip. Only MediaEngine.cs, Thumbnails.cs, Program.cs and tests/MediaTests/Program.cs are replaced. Playback, per-pane scheduling, HTTP range and SFTP helper, cache format, and prior fixes remain unchanged.

- Each lane starts a child lazily when its first uncached video is requested. The child retains one LibVLC instance; per-job media, player and frame buffer are still stopped/disposed. JSON requests are sent over redirected stdin (no shell), with THUMB_READY and THUMB_DONE responses. The next job reuses the worker only after cleanup completes.
- Request cancellation or failure kills and replaces that child. If a complete PNG was written but native cleanup does not finish within 500 ms, keep the PNG and replace the child. Existing 8-second active job deadline remains, with a bounded additional process cleanup wait. Application shutdown terminates registered worker processes.
- Profiling reports worker_started/worker_reused and per-job stages. Tests exercise successful reuse, hung cleanup recovery, cancellation recovery, and two distinct uncached sizes with real LibVLC. Large-file comparison now measures two sizes for each backend as well; unavailable is not a successful thumbnail.
- No native performance or compilation verification in the Linux authoring container: .NET SDK and macOS VLC runtime are unavailable. Run verify-media.sh on the target, with clean build folders. Set REMOTE_EXPLORER_TEST_LARGE_REMOTE to an existing absolute video path to test large-file throughput.
