# PlayStation Remote Play Translation — Implementation Plan

## Goal

Let a player use FLAFYO on Windows to translate visible in-game text from a PS4 or PS5 session displayed on the same PC. The first supported route is the official PlayStation Remote Play application; FLAFYO remains a companion overlay/OCR tool and does not modify the console.

## Supported connection model

1. Install and sign in to the official PlayStation Remote Play app on Windows using the user's own PlayStation account.
2. Pair/connect the PS4 or PS5 using Sony's supported Remote Play flow.
3. Start the game and keep the Remote Play window visible on the PC.
4. In FLAFYO, choose the PlayStation/Remote Play capture source and select the game-picture region (not the Remote Play controls or desktop).
5. Reuse FLAFYO's existing screen capture → OCR → translation → overlay pipeline. The user can choose source language, target language, OCR engine, translation provider, update interval, and overlay placement.
6. Stop capture from FLAFYO without disconnecting Remote Play.

This is a screen-capture workflow, not direct console pairing. No jailbreak, console modification, credential collection, DRM/HDCP circumvention, or unsupported network protocol is required.

## Capture implementation

### Phase 1 — Region-based Remote Play capture
- Reuse the existing `IScreenGrabber`, `ScreenPipeline`, and overlay abstractions.
- Let the user select the Remote Play game viewport with the existing region selector.
- Persist a named capture profile (PlayStation Remote Play) separately from normal PC-game profiles.
- Add a capture-source state: `DesktopRegion`, `PlayStationRemotePlayRegion`.
- Validate the selected region is on a visible monitor and warn when the Remote Play window is minimized, covered, or moved.
- Do not claim reliable capture for every fullscreen mode; test windowed/borderless modes first.

### Phase 2 — Window-aware capture
- Add Windows Graphics Capture (WGC) support to capture the Remote Play window directly, so moving/resizing the app does not invalidate the selected area.
- Enumerate visible windows and let the user explicitly select the Remote Play window.
- Keep a manual region fallback for compatibility.
- Handle capture denial, window closure, resolution changes, and protected/blank frames with clear user-facing status messages.

### Phase 3 — Optional HDMI capture device
- Consider an external capture-card source only after compatibility and latency tests.
- This is optional and must not depend on bypassing HDCP or any console protection. If a device or game outputs a protected/blank frame, explain the limitation rather than attempting circumvention.

## UX requirements

- Add a dedicated “PlayStation” source tile in Live Translation.
- Show a short setup checklist and a link to Sony's official Remote Play instructions/download page.
- Provide explicit PS4 and PS5 labels; do not imply that FLAFYO itself performs account pairing.
- Buttons: “I opened Remote Play”, “Select game area”, “Start translation”, “Stop”.
- Display connection/capture state separately: Remote Play not detected, waiting for game window, capturing, paused, capture unavailable.
- Keep the translation overlay click-through/positionable where supported and never steal controller input.
- Reuse language/model-pack selectors and existing OCR/translation settings.

## Performance and quality

- Use frame-change detection and OCR throttling; do not OCR every duplicate frame.
- Keep capture, OCR, and translation off the UI thread.
- Deduplicate unchanged text and cache translations.
- Expose a performance preset (low latency / balanced / quality) without promising a fixed latency.
- Preserve the original image and allow a user-selected OCR region to reduce false positives.
- Support subtitles/dialogue first; stylized fonts, small UI text, motion blur, and low-resolution streams may reduce OCR accuracy.
- Do not promise voice/audio translation as part of this feature unless the separate audio path is implemented and validated.

## Privacy and account safety

- FLAFYO must never ask for PlayStation Network credentials or store them.
- Authentication and console pairing remain entirely inside Sony's official Remote Play app.
- Process captured frames locally when using local OCR/translation. Clearly disclose when an online translation provider receives recognized text.
- Do not record or upload gameplay frames by default.

## Acceptance tests before marking the feature complete

- PS4 Remote Play window: capture region, OCR subtitle, translate, show overlay.
- PS5 Remote Play window: same workflow.
- Test Arabic RTL overlay and at least one LTR target language.
- Test windowed and borderless modes, window movement, resolution change, minimization, and disconnect/reconnect.
- Verify overlay does not intercept controller input.
- Measure capture-to-overlay latency on representative low/medium/high PC hardware; publish measured results rather than a generic “instant” claim.
- Confirm no PSN credentials are requested, stored, or transmitted by FLAFYO.
- Verify graceful handling of blank/protected frames and unsupported capture conditions.

## Current implementation status

A first Windows UI integration has been added on the feature branch:
- A dedicated PlayStation panel is available in the Live Translation screen.
- The panel opens Sony's official Remote Play setup guide.
- A lightweight process check looks for the Remote Play desktop process.
- A background status monitor now distinguishes a visible client window, a running-but-unavailable/minimized window, and a missing process; status changes are shown in the PlayStation panel without repeatedly overwriting the user's message.
- The user can select and save the game-picture region using FLAFYO's existing region selector.
- The selected PlayStation mode is persisted in the user's FLAFYO settings and can be turned off.
- Starting translation reuses the existing screen-region capture, OCR, translation, and overlay pipeline.

Still not implemented or validated:
- Direct window-handle capture / automatic window selection.
- More robust window identity/client-viewport detection across Remote Play versions and unusual multi-window states.
- Automatic reconnection. The current status monitor only reports window/process availability; it does not reconnect Remote Play or guarantee the stream is live.
- Real PS4 and PS5 end-to-end testing on physical consoles.
- Measured capture-to-overlay latency and controller-input pass-through testing.

This is a preliminary companion workflow, not direct console pairing. Do not label the feature fully supported until the acceptance tests pass.

## Validation without a physical PlayStation

A physical PS4/PS5 is not required to validate the desktop-side capture and translation pipeline. Until hardware is available, use a clearly labelled simulated Remote Play session:

1. Open a local sample gameplay video or a static game-screen fixture in a normal desktop window. Use a legally obtained or self-created sample; do not use protected capture paths.
2. Keep the sample window visible and unminimized. In FLAFYO, select the game-picture rectangle with the existing region selector.
3. Run OCR and translation against known fixture text. Include at least one Arabic/RTL case and one Latin/LTR case, plus a low-contrast or small-text case.
4. Move and resize the sample window, cover it, minimize it, and close it. Record whether the selected desktop rectangle remains correct and whether FLAFYO gives a clear status.
5. Repeat with the supported capture modes and record CPU/GPU usage and capture-to-overlay timing on the test PC.

This validates FLAFYO's generic desktop-region capture, OCR, translation, and overlay behavior only. It does **not** validate Sony Remote Play pairing, console compatibility, protected-frame behavior, controller pass-through, or end-to-end PS4/PS5 latency.

## Hardware-independent automated test coverage

Before requesting console hardware validation, CI should cover:
- Saved/restored PlayStation mode and capture-region settings.
- Region-selection cancel and success paths.
- Missing/closed/minimized capture-window status transitions.
- OCR fixture recognition and translation output with fixed expected text.
- Arabic RTL and English LTR overlay layout.
- Duplicate-frame/text de-duplication and translation-cache behavior.
- Graceful failure when a capture source becomes unavailable.

Do not mark PS4/PS5 support fully verified based only on these tests. Keep a separate hardware-validation checklist for a later tester with access to each console generation.
