# FLAFYO GAME TRANSLATOR — Android Edition

Native Android project isolated under `/android`. Windows WPF source and Windows release workflows remain unchanged.

## Current branch and platform

- Repository: `gamingtarek725-cmd/FLAFYO`
- Android work branch: `android/native-foundation`
- Package: `com.flafyo.gametranslator`
- Kotlin + Jetpack Compose
- Minimum Android: API 26
- Java: 17

## OCR engines

The Android OCR layer now has a common engine interface and two integrated providers:

1. **Google ML Kit Text Recognition (unbundled / Play services delivered):** intended for Latin-script game text. The model may be downloaded by Google Play services on first use. It is not an Arabic-script recognizer.
2. **Tesseract 5 via Tesseract4Android:** on-device engine. Language data is kept outside the APK under the app-private `files/tesseract/tessdata` directory. English (`eng`) and Arabic (`ara`) require their respective trained-data files to be installed before recognition.

**PaddleOCR is listed as a future third provider, not active or selectable yet.** It will only be enabled after Android model packaging, runtime compatibility, and device performance are verified.

The current screen provides engine selection. The OCR providers are wired at code level. A checksum-verified Tesseract language-pack installer is present; callers must supply a pinned SHA-256 and expected byte size before a pack can be installed. A user-consented MediaProjection foreground service and start/stop controls are also present. The service currently acquires and closes frames safely; it does not yet pass frames into OCR. Do not treat OCR capture or live translation as complete until that pipeline is implemented and image-based tests pass on Android devices.

## Still to implement

- Connect MediaProjection frames to the selected OCR engine with throttling and lifecycle-safe processing.
- Region selection and continuous frame processing.
- Ship pinned Arabic/English Tesseract pack metadata and add pause/resume for large language downloads.
- ML Kit model availability/download status and graceful fallback.
- PaddleOCR Android provider and downloadable model pack.
- Floating translation overlay that does not block game touch input.
- Offline English-to-Arabic translation runtime and downloadable model packs.
- Dictionary, history, per-game settings, text/image/document tools.
- Unit, emulator, and physical-device acceptance tests for accuracy, latency, memory, battery, and touch behavior.

## Build

Open `android/` in Android Studio and build `:app:assembleDebug`. GitHub Actions is configured to build and publish a debug APK artifact on Android-branch changes. A successful CI build does not by itself prove the runtime OCR or game overlay works.

## Isolation rules

- Keep all Android changes on `android/native-foundation` under `android/`.
- Do not modify Windows source files or Windows release workflows.
- Do not merge into the default branch without explicit owner approval.
