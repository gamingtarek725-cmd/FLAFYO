# Phase 3 — OCR and translation foundation

## Change

- PP-OCRv5 and PP-OCRv6 Small remain the selected primary OCR engines when chosen.
- If the selected PP-OCR engine throws during region or screen recognition, the session switches once to Windows OCR when the matching Windows OCR language pack is available. Later frames continue through Windows OCR rather than repeatedly retrying a broken primary engine.
- Cancellation does not activate the fallback. When a Windows OCR language pack is unavailable, the selected engine remains active and its error is allowed to reach the existing pipeline diagnostics.
- The app reports when fallback happens. It does not change the user's saved OCR selection.

## Regression coverage

- Verify the fallback runs after a primary error and remains active for subsequent frames.
- Verify screen layout results can use the fallback.
- Verify cancellation does not trigger fallback.

## Acceptance still needed

- Build and run the Windows CI suite for this change.
- Compare PP-OCR and Windows OCR on representative game screenshots, including small, stylized, and multilingual text.
- Check latency and memory cost on low-resource hardware. This fallback does not prove either PP-OCR model is more accurate than Windows OCR.

