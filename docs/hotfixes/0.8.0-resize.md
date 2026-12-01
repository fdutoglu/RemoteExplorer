# Remote Explorer 0.8.0 — Resize hotfix

- Grid row identity no longer depends on the pane width or adaptive display size. In-place layout bindings preserve existing thumbnail controls while the column count remains unchanged.
- The requested decode size follows the explicit grid thumbnail preference, not the adaptive display geometry. Changing columns can recreate controls, but completed thumbnails retain the same disk-cache key (unless expired, evicted, or the source changed).
- Newly visible files and explicitly changed thumbnail preferences still request thumbnails. An unfinished request can be cancelled when its card is removed during a column reflow.
- Existing persistent worker, playback, cache and SFTP code are unchanged.
- Added regression checks for width-only resize, adaptive resizing, and stable decode resolution across column reflow.
- Source/ZIP comparison verified; .NET SDK unavailable in the preparation environment, so build and runtime tests have not been executed.
