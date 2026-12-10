# FLAFYO GAME TRANSLATOR — Changelog

## v0.3.6 — Development candidate

### Live translation reliability
- Replace detached per-frame resolver tasks with two persistent FIFO translation workers.
- Coalesce pending work per screen zone so newer OCR text replaces obsolete queued values.
- Bound the number of tracked screen zones and translation work.
- Version overlay snapshots to reject stale completions.
- Preserve the newest OCR geometry while translation is in progress.
- Retry empty or failed translations on a later OCR refresh.

### Diagnostics and branding
- Show active translation workers, queued screen zones, and dropped capture frames in the live status view.
- Use the verified PNG brand asset as the source for the Windows icon.
- Set application and installer metadata to 0.3.6.

### Release gate
- Automated tests and Windows build must pass on the exact release commit.
- Real-game compatibility, input passthrough, upgrade/uninstall acceptance, and target-PC performance are not claimed by CI alone.
- MADLAD remains disabled until its ONNX runtime integration produces reviewed Arabic output.
- This is a development candidate, not a published stable release.
