# FLAFYO GAME TRANSLATOR — Changelog

## 0.3.17 — Multi-pass OCR and live game-audio translation

- Added selectable OCR and audio translation channels: OCR only, audio only, or both together.
- Added a high-accuracy OCR option that runs a second image-processing pass for compact text scenes and compares text-quality scores rather than choosing by word count alone.
- Added local multilingual Whisper Base speech recognition. The model is downloaded once to %LOCALAPPDATA%\\FLAFYO\\models\\whisper and remains available offline.
- Added Windows audio loopback capture without a microphone, short speech segmentation, in-memory 16 kHz mono conversion, and local speech transcription.
- Audio translations use the same offline/online translation resolver but render in an independent bottom caption so audio and OCR cards do not erase each other.
- Audio samples remain in memory and are not saved as recordings.
- Region selection, region capture geometry, and OCR overlay placement are unchanged.
- The first audio implementation captures the default Windows output mix; other applications playing through the same output can also be heard by the recognizer.

## 0.3.16 — Region OCR noise filtering

- Reject hashtags, keyboard shortcut hints, decorative OCR symbols, punctuation embedded inside words, and clusters of implausible one- or two-letter fragments before translation.
- Preserve valid short dialogue and key prompts such as "Press E to open".
- Repair the high-confidence speaker-label pattern "Peter. Mr. Parker." into "Peter: Mr. Parker." so only "Mr. Parker." is sent to the translator.
- Region capture geometry, selection, and overlay placement are unchanged.

## 0.3.15 — OCR diagnostics

- Added a separate, size-bounded local OCR diagnostics log at %LOCALAPPDATA%\FLAFYO\ocr-diagnostics.log.
- Region mode records original OCR lines, normalized text, character-name separation, filtered text, and whether text was queued, rejected, or ignored as OCR jitter.
- Full-screen mode records OCR line fragments, their screen coordinates, and the grouped blocks sent toward translation.
- Diagnostics are written only when the recognized content changes; error.log and translation history remain separate.
- No capture-area, region-selection, or overlay-position behavior changed.

## 0.3.14 — OCR stability and character-name handling

- Full-screen mode now waits for the same OCR text to appear in two independent scans before translating it, reducing partial-word translations.
- Full-screen text blocks tolerate wider same-row OCR fragments while preserving distant HUD columns.
- Existing full-screen translations are retained across multiple missed OCR scans to reduce overlay flicker.
- Region OCR filters recognized lines individually and preserves a standalone character name as a speaker label; only dialogue is sent to translation.
- Region capture geometry and selection behavior are unchanged.

## v0.3.13 — Development candidate

### Whole-screen sentence grouping
- Join same-row OCR fragments into a sentence before text-quality filtering, so isolated short words are not discarded or translated as separate overlay cards.
- Keep distant HUD columns separate with a bounded horizontal-gap and baseline-alignment check.
- Route only whole-screen mode through the new grouping path. The default block builder and region-mode pipeline are unchanged.
- Add unit and pipeline regression tests proving that a fragmented sentence is translated once and distant columns remain separate.
- Exact-commit CI and real-game acceptance are required before distributing this candidate.

## v0.3.12 — Development candidate

### OCR stability and noise filtering
- Keep the last valid whole-screen translation through a brief OCR miss; remove it only after the source remains undetected for 1.2 seconds.
- Reset the miss timer immediately when the text is detected again, preventing flicker from a single unstable OCR frame.
- Filter short isolated OCR tokens, acronym-only HUD labels, timestamps/counters and number-heavy UI strings in both capture modes.
- Add regression coverage for transient fullscreen OCR misses and noisy examples such as Yai, RTX VSR, PS5 PRO, and FIRST LIGHT 007.
- Exact-commit CI and real-game testing are required before distributing this candidate.


## v0.3.11 — Development candidate

### Whole-screen overlay visibility
- Treat each successful whole-screen OCR pass as a fresh view of the screen.
- Remove a translated text block from the overlay as soon as its source text is no longer detected, even while other text remains visible.
- Cancel stale queued or in-flight translation results by removing their source zone from the active set before they can republish an old overlay card.

### Verification gate
- A regression test covers a disappearing text block while another block remains visible.
- Exact-commit Windows CI and real-model checks must pass.
- Real-game acceptance is still required to verify OCR behavior and avoid intermittent-recognition flicker on the target PC. This is a development candidate, not a stable release.


## v0.3.10 — Development candidate

### Closing lifecycle hardening
- Make concurrent Stop button and window-close requests share the same in-flight worker-shutdown task, so the close path cannot return while an earlier stop is still disposing capture or translation workers.
- Stop the background watcher when the first close request is received and ignore duplicate close requests while shutdown is in progress.
- Replace the awaited Background-priority dispatcher close with a non-awaited ApplicationIdle callback, after the original WPF Closing/InternalClose stack has unwound.
- Add one SystemIdle retry if WPF still reports the window as closing, and record each close-flow stage in the application error log.

### Diagnostic review
- The latest supplied exception is raised by `MainWindow.OnClosing` / `Window.InternalClose`. It identifies a re-entrant close lifecycle problem, not an OCR recognition exception or a failure specific to the full-screen capture API.
- The supplied region-mode history includes clean speaker cues such as `Tommy:`, `Sam:`, `Paulie:`, `Greenway:`, and `Bond:`. The history records translated text only, so it cannot verify the on-screen color itself.
- Some OCR entries combine subtitle text with timestamps or video/window overlays; those remain candidates for further capture-quality tuning.

### Verification gate
- Exact-commit Windows CI, real-model checks, and Setup/portable builds must pass.
- Real-device testing must specifically exercise repeated close requests, closing while a manual Stop is already running, and closing after both region and whole-screen translation.
- This is a development candidate, not a stable release.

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
