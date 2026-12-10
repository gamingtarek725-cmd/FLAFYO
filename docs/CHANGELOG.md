# FLAFYO GAME TRANSLATOR — Changelog

## v0.3.9 — Development candidate

### OCR and game-name preservation
- Preserve additional titles and proper names observed in user testing, including PC Building Simulator, The Walking Dead, Need for Speed Most Wanted, Ravenfield, Dying Light, Rais, Zere, and Harran.
- Ignore FLAFYO's own live OCR timing indicator so it is not fed back into translation as game text.

### UI initialization hardening
- Guard Mods Library list refresh and selection handlers until XAML component initialization has completed, preventing early SelectionChanged events from touching controls that are not ready.

### Verification
- Exact-commit CI run 48636178806 completed successfully.
- Windows suite: 266 passed, 0 failed, 1 skipped (267 total).
- Real Marian light-model integration passed; mean similarity 0.457 (greedy) and 0.442 (beam search 3).
- Real NLLB heavy-model integration: 2 passed; mean similarity 0.434.
- MADLAD archive/ONNX contract check passed.
- Windows x64 Portable EXE and Setup installer built; both SHA-256 sidecar checks passed.
- Real-game compatibility, input passthrough, and target-PC performance still require user acceptance testing. This is a development candidate, not a stable release.

## v0.3.8 — Development candidate

### Speaker-aware game dialogue
- Detect standalone subtitle speaker labels such as `Tommy:` and retain them even when the OCR line is too short to pass normal text-quality filtering.
- Join a speaker label to the following dialogue line when the layout indicates they belong together.
- Render the original speaker name in a separate configurable color while keeping the Arabic dialogue in the main text color.
- Apply the speaker color in both region and whole-screen translation overlays, and include it in saved per-game appearance profiles.

### Appearance customization preview
- Add an always-visible preview card inside the appearance settings window.
- Update preview font family, size behavior, text color, speaker color, background, transparency, border, alignment, shadow, and original-text visibility as settings change.
- Show a speaker-colored name in the whole-screen preview sample.

### Verification gate
- CI test/build and real-model checks must pass on the exact candidate commit.
- Fullscreen-mode issue reported after v0.3.7 is pending the user's diagnostic log; do not claim fixed until the file is reviewed.
- Real-game acceptance and input passthrough remain required before a stable release.

## v0.3.7 — Development candidate

### Translation reliability
- Add per-zone OCR text stabilization in whole-screen mode so temporary partial dialogue fragments are superseded before translation.
- Preserve common game franchise titles and selected character names with numbered placeholders, then restore their original Latin spelling after translation.
- Keep the game translation queue asynchronous; stabilization delays translation only and does not block capture or game input.

### Overlay and shutdown stability
- Update existing overlay TextBlocks in place instead of moving WPF elements between parents.
- Defer the final main-window close until asynchronous worker shutdown has completed and the current Closing event has unwound.

### Verification
- Windows test suite: 253 passed, 0 failed, 1 skipped.
- Windows x64 EXE and Setup installer built; SHA-256 checksums generated.
- Light Marian and heavy NLLB real-model integration tests passed in CI.
- Real-game compatibility, input passthrough, and target-PC performance still require user acceptance testing; this remains a development candidate, not a stable release.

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
