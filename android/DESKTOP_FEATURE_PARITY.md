# FLAFYO Android — Desktop Feature Parity

This is the migration checklist for bringing the Windows desktop feature set to Android. An item is not complete merely because a screen or placeholder exists.

## Windows desktop capabilities found in the source branch

| Desktop capability | Android migration target | Current status |
|---|---|---|
| Drag-to-select screen region | Adjustable Android crop rectangle with saved normalized coordinates | Implemented in code: full-screen / centered / free-form drag selection; coordinate alignment and touch behavior still need device testing |
| Periodic region capture | MediaProjection foreground service | Implemented in code; device test required |
| Windows offline OCR (English) | Android OCR providers with language packs | Multiple ML Kit script-specific recognizers + Tesseract 5; user-facing local `.traineddata` import, progress, installed-pack list and delete controls are implemented. A curated verified remote catalogue is not shipped |
| Non-blocking capture → detect → OCR → translate pipeline | Bounded coroutine pipeline, stale-frame dropping, cancellation | Partial: current single-flight throttled processing |
| Change detection to skip unchanged frames | Sampled frame fingerprint gate | Implemented in code; threshold tuning/device test required |
| Drop-oldest bounded queues | Back-pressure and latest-frame processing | Partial |
| Translation resolver: dictionary → cache → model | Local dictionary + translation cache + offline model | Implemented for local glossary → built-in glossary → cache → ML Kit model; resolver runtime still needs device testing |
| Built-in and user-editable game dictionary | In-app dictionary editor/import/export | Built-in glossary + add/edit/delete user glossary (up to 300 terms); import/export not implemented |
| Translation cache | Persistent bounded cache | Implemented: persistent cache capped at 500 entries |
| Standalone text/image/document translation tools | Android image OCR + text entry + document reader/export | Partial: image OCR, typed text, TXT/DOCX extraction, PDF page OCR, chunked translation, copy and TXT export; RTF and PDF embedded-text extraction are not implemented |
| Online fallback translator | Optional provider abstraction and privacy controls | Not implemented |
| OPUS-MT English→Arabic ONNX offline model | Downloadable ONNX pack, integrity checks, tokenizer/runtime | Not implemented on Android |
| Model download progress and installed state | Download manager with pause/resume/retry/delete | Explicit model-preparation button and busy/success/error status are implemented; byte progress, installed-state query, retry queue and delete controls are pending |
| Lazy model loading and CPU thread tuning | Device-aware model loading and performance profiles | Not implemented |
| Transparent click-through overlay positioned by selected region | Non-touchable overlay positioned at crop bounds | Partial: non-touchable floating overlay exists; positioning relative to selected crop and capture exclusion are not implemented |
| Overlay hidden from capture | Android capture exclusion / secure overlay behavior where supported | Not implemented / platform-dependent |
| Live OCR, translation and latency display | Android live diagnostics | Partial: OCR duration and processed/skipped frame counters exposed; translation latency pending |
| Weak / balanced / fast speed presets | Frame interval, OCR cadence, CPU and resolution controls | Basic battery / balanced / fast OCR cadence exists (1600 / 900 / 500 ms); CPU and resolution tuning are pending |
| Start / stop lifecycle and resource cleanup | Foreground service lifecycle and recovery | Implemented in code; device test required |

## Android-only additions
- Multiple OCR providers with downloadable language data.
- Android permission and foreground-service flow.
- Translation history stored privately on-device.

## Completion rules
1. Keep all Android work under android/ on android/native-foundation.
2. Do not modify Windows source or merge branches without explicit approval.
3. Port behavior, not just labels or visual placeholders.
4. Add unit/instrumentation tests for each portable component.
5. Build a debug APK in CI after each coherent batch.
6. Mark runtime features as verified only after physical-device or emulator tests.

## Logo
- Editable vector source: android/branding/flafyo-logo.svg
- Android launcher vector: android/app/src/main/res/drawable/ic_flafyo_logo.xml

## Latest Android implementation batch
- Added sampled frame fingerprints to skip OCR on unchanged captured frames.
- Added OCR elapsed-time, processed-frame and skipped-frame diagnostics to the live status.
- Added local Tesseract pack import UI with progress and installed-pack removal; import replacement now attempts to restore the previous pack on failure.
- Added an explicit control to prepare the English-to-Arabic ML Kit model before gameplay.
- Reduced unnecessary frame allocation while the region-selection overlay is active and made transient translation failures retryable.
- Added Android document tools for TXT/DOCX extraction and PDF page OCR, with bounded processing, chunked translation, copy and TXT export.
- Downsampled large image inputs before OCR to reduce memory pressure; added unit tests for document translation chunking.
- CI build must pass before publishing the corresponding APK; overlay, capture, language packs and translation still require device testing.
