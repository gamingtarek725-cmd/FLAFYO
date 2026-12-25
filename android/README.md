# FLAFYO GAME TRANSLATOR — Android Edition

Native Android project isolated under `/android`. Windows source and Windows workflows are intentionally untouched.

## Project
- Repository: `gamingtarek725-cmd/FLAFYO`
- Android branch: `android/native-foundation`
- Kotlin + Jetpack Compose; Java 17; minimum Android API 26
- Application ID: `com.flafyo.gametranslator`
- Current development version: `0.2.0-dev`

## OCR engines
- **Google ML Kit Latin:** integrated for Latin-script text. Model availability depends on Google Play services.
- **Tesseract 5:** integrated for local OCR. Arabic and English require `ara.traineddata` and `eng.traineddata` in app-private storage.
- **Local language-pack import:** choose a matching `.traineddata` file through Android's document picker. The app copies it into private storage, validates the filename and size, reports copy progress, and supports removing installed packs. Tesseract validates the actual data format when initialized.
- **ML Kit Chinese, Japanese, Korean, and Devanagari:** script-specific recognizers are included.
- **PaddleOCR:** planned only; not integrated or selectable.

No remote Tesseract language-pack catalogue is shipped yet. This avoids offering downloads without verified source URLs and pinned integrity metadata. ML Kit script-specific recognizers do not provide Arabic OCR; use Tesseract with the Arabic language pack.

## Screen translation
- User-consented MediaProjection foreground service captures the screen.
- OCR is throttled and single-flight; unchanged frames can be skipped using a sampled luminance comparison.
- Full-screen, centered, and free-form crop selection are implemented in code.
- A non-touchable floating overlay displays recognized or translated text.
- **English-to-Arabic translation:** ML Kit on-device translation, with first-use model preparation. Internet is needed to download the model; subsequent translation is intended to run locally.
- Resolver order: user glossary, built-in game glossary, persistent translation cache, then ML Kit translation.
- User glossary supports up to 300 local terms with add, edit, and delete controls.
- Translation cache is capped at 500 entries.
- Recent OCR/translation history is stored privately on-device (up to 100 entries).

Capture, crop alignment, touch passthrough, overlay placement, model download, OCR quality, translation quality, latency, battery use, and memory use still require emulator or physical-device acceptance testing.

## Image, text, and document tools
- Select an image, run the selected OCR engine, and translate extracted English text to Arabic.
- Enter text directly and translate it.
- TXT files are read directly (2 MiB cap).
- DOCX extracts paragraph text from the document XML (10 MiB XML cap); rich formatting and table fidelity are not preserved.
- PDF pages are rendered locally and OCRed (maximum 20 pages; longest side capped at 1800 px). Embedded PDF text extraction is not implemented.
- Extracted document text can be translated in bounded chunks, copied, or saved as TXT.
- RTF import and richer export formats are not implemented.

Large image inputs are downsampled before OCR to reduce memory pressure. Runtime accuracy and low-memory behavior remain to be tested on target devices.

## Remaining desktop-parity work
- Port the Windows OPUS-MT English-to-Arabic ONNX model and tokenizer to Android.
- Add model download byte progress, retry, installed-state detection, and model removal.
- Add a verified remote Tesseract language-pack catalogue.
- Add glossary import/export.
- Add an optional online translation provider with explicit privacy controls.
- Improve the capture pipeline with bounded latest-frame back-pressure and cancellation.
- Position the overlay relative to the selected crop and investigate capture exclusion where Android permits it.
- Add device-aware CPU and resolution tuning, plus translation-latency diagnostics.
- Add RTF import and PDF embedded-text extraction.
- Complete emulator and physical-device acceptance tests.

## Build and tests
Open `android/` in Android Studio, or run:

```bash
gradle :app:testDebugUnitTest
gradle :app:assembleDebug
```

GitHub Actions runs unit tests before packaging the debug APK. A green CI run confirms unit-test and build success; it does not prove runtime behavior on a phone.

Latest Android CI run: https://github.com/gamingtarek725-cmd/FLAFYO/actions/runs/51603753488

## Isolation and release rules
- Keep all Android changes under `android/` on `android/native-foundation`.
- Do not modify Windows source/workflows or merge branches without explicit approval.
- Do not describe a feature as device-verified until it has passed physical-device or emulator acceptance tests.
- Debug APKs are for testing, not production distribution. A signed release build and release-key management are still required.
