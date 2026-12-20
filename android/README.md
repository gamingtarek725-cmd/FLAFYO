# FLAFYO GAME TRANSLATOR — Android Edition

This is a native Android application project. It is intentionally isolated under `/android` and does not replace, modify, or build the Windows WPF application.

## Source baseline

- Repository: `gamingtarek725-cmd/FLAFYO`
- Desktop reference branch: `feature/translation-tools-and-text-stability`
- Android work branch: `android/native-foundation`
- Android package: `com.flafyo.gametranslator`
- Minimum Android version: Android 8.0 (API 26)
- Initial target SDK: API 35
- Language/UI: Kotlin + Jetpack Compose

## Current status

**Foundation only — not a feature-complete app and not yet verified as a buildable APK.**

The current source contains:
- A separate Android Gradle project and app module.
- A native launcher activity and initial dark FLAFYO theme.
- Platform permission declarations reserved for later user-approved screen-capture and overlay flows.

Not implemented yet:
- MediaProjection capture service and capture-consent flow.
- OCR engine and region selection.
- Translation overlay and touch/input behavior.
- Offline translation runtime and downloadable model packs.
- Dictionary, glossary, cache, and history persistence.
- Text, image, PDF, DOCX, RTF, and TXT tools.
- Performance profiles, diagnostics, and acceptance tests.

## Architecture plan

1. **Android platform layer:** MediaProjection foreground service, capture lifecycle, Android permission flows, and overlay window service.
2. **OCR layer:** Android-compatible on-device OCR with line/box coordinates, image preprocessing, region crop support, and language-pack availability checks.
3. **Portable translation core:** Port the platform-neutral FLAFYO rules (normalization, text quality, dictionary/phrasebook lookup, idiom rewriting, title protection, cache, and bounded latest-text queue) into Kotlin with parity tests against desktop fixtures.
4. **Offline inference:** Evaluate ONNX Runtime Android compatibility and model graph/tokenizer requirements. Do not advertise a model as available until an actual English-to-Arabic inference test passes on physical Android hardware.
5. **User data:** Room/DataStore-backed history, settings, dictionaries, and per-game profiles; safe model download, checksum verification, pause/resume, and deletion.
6. **Tools:** Android document picker and format-specific extractors; image OCR; text translation; export to TXT/DOCX where supported.
7. **Verification:** Unit tests, emulator tests, and physical-device acceptance for capture, overlay, game input, battery/thermal impact, memory, and end-to-end latency.

## Build

Open the `android` directory in Android Studio, install the Android SDK platform/build tools required by the Gradle configuration, sync Gradle, then build the debug APK from **Build > Build Bundle(s) / APK(s) > Build APK(s)**.

The first build must be verified before an APK is distributed. A successful source commit or CI configuration alone is not evidence that the APK installs or that runtime features work.

## Isolation rules

- Keep Windows source files and Windows release workflows unchanged.
- Make Android changes only under `android/` on the Android work branch.
- Do not merge any pull request without explicit owner approval.
- Keep feature status tied to test evidence, not implementation claims.
