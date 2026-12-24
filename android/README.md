# FLAFYO GAME TRANSLATOR — Android Edition

Native Android project isolated under `/android`. Windows source and Windows workflows are intentionally untouched.

## Platform
- Repository: `gamingtarek725-cmd/FLAFYO`
- Android branch: `android/native-foundation`
- Kotlin + Jetpack Compose; Java 17; minimum Android API 26
- Application ID: `com.flafyo.gametranslator`

## OCR status
1. **Google ML Kit Text Recognition:** integrated for Latin-script text; not an Arabic-script OCR provider. Model availability depends on Google Play services.
2. **Tesseract 5 / Tesseract4Android:** integrated for local OCR. Arabic and English require `ara.traineddata` and `eng.traineddata` in app-private storage. The checksum-verified pack manager exists, but a user-facing verified pack catalogue/downloader is not complete yet.
3. **PaddleOCR:** planned only; not integrated and not selectable.

## Screen capture and translation status
- User-consented MediaProjection foreground capture is connected to the selected OCR engine.
- Frames are throttled and processed one at a time; image buffers and bitmaps are released after processing.
- A non-touchable floating overlay displays OCR output and, when available, translated output.
- **English-to-Arabic translation:** ML Kit on-device translation is connected to OCR. The user-editable local game glossary (up to 300 terms) has highest priority, followed by a built-in game glossary, a persistent on-device translation cache (up to 500 entries), then the ML Kit model. User terms can be added, edited, and deleted from the home screen. Its model is downloaded on first use and subsequent translation runs locally. An internet connection is required for the initial model download. The runtime path has been added, but accuracy, latency, model-download behavior, and overlay touch passthrough still require physical-device testing.
- The main screen displays both recognized English text and translated Arabic text.
- Successful OCR + translation pairs are saved in a private on-device history (newest 100 entries); the home screen shows the latest five and includes a clear-history control. No cloud sync or external storage is used.

## Not complete yet
- Free-form drag-to-select OCR region is implemented in code with a temporary touch overlay and persistent crop bounds; runtime coordinate alignment and touch behavior still require physical-device testing.
- A user-facing Tesseract language-pack manager UI, including verified Arabic/English download catalogue, progress, and delete controls. The safe local-file import core exists but is not yet wired to the screen.
- Additional OCR engines (including PaddleOCR) after compatibility and performance validation.
- Translation model download controls/progress and model removal.
- Game-specific profiles and text/image/PDF/DOCX/RTF/TXT tools.
- Emulator and physical-device acceptance tests for OCR quality, translation quality, latency, memory, battery, and touch behavior.

## User interface\n- The Android home screen uses a dark navy interface with mint/cyan accents, Arabic-first layout, engine selection, language selection, OCR region presets, capture controls, and live OCR/translation previews.\n- The screen has been visually reviewed in Figma; runtime layout and touch behavior still require Android device testing.\n\n## Build and artifact
Open `android/` in Android Studio and run `gradle :app:assembleDebug`. GitHub Actions builds a debug APK artifact on changes to this Android branch. A green CI build confirms compilation/package creation only; it does not prove runtime behavior on a phone.

## Isolation
All Android changes must stay under `android/` on `android/native-foundation`. Do not modify Windows source/workflows or merge into the default branch without explicit approval.
