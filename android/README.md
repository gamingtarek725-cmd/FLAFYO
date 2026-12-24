# FLAFYO GAME TRANSLATOR — Android Edition

Native Android project isolated under `/android`. Windows source and Windows workflows are intentionally untouched.

## Platform
- Repository: `gamingtarek725-cmd/FLAFYO`
- Android branch: `android/native-foundation`
- Kotlin + Jetpack Compose; Java 17; minimum Android API 26
- Application ID: `com.flafyo.gametranslator`

## OCR status
1. **Google ML Kit Text Recognition:** integrated for Latin-script text; not an Arabic-script OCR provider. Model availability depends on Google Play services.
2. **Tesseract 5 / Tesseract4Android:** integrated for local OCR. Arabic and English require `ara.traineddata` and `eng.traineddata` in app-private storage. The home screen now includes a local language-pack importer: enter the language code (`eng` or `ara`), select the matching `.traineddata` file, monitor copy progress, and remove installed packs. Tesseract validates the actual traineddata format when the engine initializes. A curated remote download catalogue with pinned checksums is not yet shipped.
3. **PaddleOCR:** planned only; not integrated and not selectable.

## Screen capture and translation status
- User-consented MediaProjection foreground capture is connected to the selected OCR engine.
- Frames are throttled and processed one at a time; image buffers and bitmaps are released after processing.
- A non-touchable floating overlay displays OCR output and, when available, translated output.
- **English-to-Arabic translation:** ML Kit on-device translation is connected to OCR. The user-editable local game glossary (up to 300 terms) has highest priority, followed by a built-in game glossary, a persistent on-device translation cache (up to 500 entries), then the ML Kit model. User terms can be added, edited, and deleted from the home screen. A home-screen control can explicitly prepare the translation model before gameplay; the first download requires internet, and subsequent translation runs locally. The runtime path has been added, but accuracy, latency, model-download behavior, and overlay touch passthrough still require physical-device testing.
- The main screen displays both recognized English text and translated Arabic text.
- Successful OCR + translation pairs are saved in a private on-device history (newest 100 entries); the home screen shows the latest five and includes a clear-history control. No cloud sync or external storage is used.

## Not complete yet
- Free-form drag-to-select OCR region is implemented in code with a temporary touch overlay and persistent crop bounds; runtime coordinate alignment and touch behavior still require physical-device testing.
- A curated remote Tesseract language-pack catalogue with verified URLs, exact file sizes, and pinned SHA-256 values; no unverified remote model downloads are offered.
- Additional OCR engines (including PaddleOCR) after compatibility and performance validation.
- Translation model download byte progress, retry queue, installed-model detection, and model removal (the current control only starts preparation and reports busy/success/error).
- RTF document import, embedded-text extraction from PDF (current PDF path uses page rendering + OCR), document layout preservation, and richer document export formats.
- Full remote model catalogue, download byte progress, retry queue, installed-model detection, and model removal.
- Emulator and physical-device acceptance tests for OCR quality, translation quality, latency, memory, battery, and touch behavior.
- PaddleOCR is still planned only and is not integrated. The ML Kit language-specific engines cover their named scripts; they do not provide Arabic OCR.

## User interface\n- The Android home screen uses a dark navy interface with mint/cyan accents, Arabic-first layout, engine selection, language selection, OCR region presets, capture controls, and live OCR/translation previews.\n- The screen has been visually reviewed in Figma; runtime layout and touch behavior still require Android device testing.\n\n## Build and artifact
Open `android/` in Android Studio and run `gradle :app:assembleDebug`. GitHub Actions builds a debug APK artifact on changes to this Android branch. A green CI build confirms compilation/package creation only; it does not prove runtime behavior on a phone.

## Isolation
All Android changes must stay under `android/` on `android/native-foundation`. Do not modify Windows source/workflows or merge into the default branch without explicit approval.

- **Image tools:** the Android tools screen can select an image, run the chosen OCR engine, and translate extracted English text to Arabic. Large images are downsampled to a bounded resolution before OCR. Runtime accuracy and memory use still require device testing.
- **Document tools:** TXT files are read directly, DOCX extracts paragraph text from the Word document XML, and PDF pages are rendered locally and passed through the selected OCR engine. PDF processing is capped at 20 pages and 1800 pixels on the longest side; TXT input is capped at 2 MiB and DOCX document XML at 10 MiB. Extracted text can be translated in bounded chunks, copied, or saved as a TXT file. Scanned PDF OCR, DOCX formatting fidelity, and low-memory behavior still require device testing.
