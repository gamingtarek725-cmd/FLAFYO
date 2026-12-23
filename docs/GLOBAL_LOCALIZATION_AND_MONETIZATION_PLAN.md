# FLAFYO Global Localization and Monetization Plan

Status: partially implemented on the feature branch; release acceptance testing is still pending.

Target branch: `feature/global-localization-monetization`
Baseline: `feature/translation-tools-and-text-stability` at `1a3d2ea66cce5b0343eb598fd6d90ba3b29a4184`.

## 1. Global language support

- Implemented: independent, persisted source/target selectors for 12 initial languages (English, Arabic, Spanish, French, German, Italian, Portuguese, Russian, Japanese, Korean, Simplified Chinese, Turkish).
- Implemented: shared capability catalog maps those languages to NLLB language tokens and Windows OCR locale tags.
- Implemented: NLLB offline routing for listed pairs when the Heavy pack is installed; the smaller Marian pack remains English → Arabic only; unsupported/offline-unavailable pairs route to the online translator.
- Implemented: Windows OCR now requests the selected source-language OCR pack and reports a missing requested pack instead of silently using a different language.
- Implemented: safe removal controls for installed Light and Heavy model packs, disabled while translation is running.
- Implemented: online request chunking respects the provider's UTF-8 byte limit without cutting Unicode code points.
- Not implemented: reliable automatic source-language detection. The current MyMemory REST specification requires a concrete language pair and does not document a supported auto-detect source value; do not expose a fake auto-detect selector.
- Build on the new TranslationLanguageCatalog; use it as the single source for selector entries, engine codes, OCR locale tags, script direction, and future capability expansion.
- Each language entry must declare support separately for OCR, local/offline translation, online translation, UI localization, and text direction.
- Show only capabilities that are actually available for the installed engine/provider. Do not imply that every language pair works offline.
- Partially implemented: Light and Heavy downloadable model packs with compatibility checks and uninstall controls. Resumable model downloads now reject non-HTTPS URLs, embedded credentials, and fragments; version/license metadata, pinned per-file checksums for all packs, and broader language-pack manifest management remain to be completed.
- Preserve game glossary terms and per-game profiles across language changes.
- Initial language rollout should prioritize common game languages and test each language with real screenshots and translation fixtures before marking it supported.
- Support broad multilingual text rendering, Unicode, RTL/LTR mixing, punctuation, and fallback fonts.

## 2. Bilingual application interface

- Add an in-app UI language selector with Arabic and English as the first complete interfaces.
- Move user-visible strings into resource catalogs; do not duplicate business logic or create two separate application builds.
- Arabic interface: right-to-left layout and Arabic typography (existing base UI).
- English interface: left-to-right shell and PlayStation/language controls are partially localized; full translation of every screen, dialog, error, and onboarding string remains pending.
- Persist the selected UI language and apply it consistently after restart.
- Translation source/target language settings must remain independent from the UI language.
- Add localization tests for missing keys, fallback behavior, RTL/LTR layout, and mixed-script text.

## 3. Monetization model

### Free
- Core application and essential screen translation remain usable.
- Free tier limits must be configurable and documented.
- Users may earn temporary access to all Premium features through optional rewarded video ads.

### Premium subscription
- Subscription only; do not introduce a one-time lifetime purchase.
- Monthly and annual plans may be offered.
- All Premium features are included while the subscription is valid.
- Premium subscribers do not need to watch ads and are not subject to the rewarded-access timer cap.
- Egypt must be the lowest-priced market. Use regional price configuration and store-account country/region; do not rely on a user-editable country field.
- Do not publish prices until payment-provider availability, taxes, fees, currency handling, and payout eligibility are verified.

### Rewarded Premium access for Free users
- First successfully completed rewarded ad grants 60 minutes.
- Each subsequent successfully completed rewarded ad grants 30 additional minutes.
- The maximum remaining temporary Premium balance is 180 minutes (3 hours).
- Additional ads cannot increase the balance above 180 minutes.
- The user can watch another ad after consuming time, subject to provider availability and applicable ad frequency rules.
- Ads are optional, clearly identified, and never interrupt gameplay or active translation.
- No reward is granted for a skipped, failed, unverified, or incomplete ad.
- Reward claims must be idempotent to prevent duplicate crediting.
- Use a monotonic timer during a running session and persist a tamper-resistant entitlement record; handle clock changes, restart, offline state, and provider verification explicitly.

## 4. Architecture boundaries

- Keep language capability metadata, UI localization, entitlement decisions, payment integration, and ad integration in separate services.
- Suggested service boundaries: `LanguageCatalog`, `UiLocalizationService`, `EntitlementService`, `SubscriptionService`, and `RewardedAdService`.
- UI must ask the entitlement service whether a feature is available; it must not implement payment or reward logic itself.
- Do not embed payment secrets, ad secrets, or private API keys in the desktop client.
- Select a Windows-compatible rewarded-ad provider only after verifying SDK support, policy compliance, payout eligibility, and real test-ad behavior. If no suitable provider is verified, keep rewarded ads disabled rather than simulating rewards.
- Select a subscription/payment route only after validating Windows distribution requirements and the user's ability to receive payouts in their jurisdiction.

## 5. Current implementation notes

- The initial translation selector currently exposes 12 languages. This is a shortlist for the existing NLLB tokenizer codes and online language codes, not a promise of equal quality for every language pair.
- Offline NLLB requires the Heavy pack (roughly 0.9 GB as currently estimated by the app). Offline Marian is only English → Arabic.
- Windows OCR requires the corresponding Windows OCR language capability to be installed. PP-OCRv5 is Latin-oriented; PP-OCRv6 Small remains experimental and needs game-screenshot validation for each script.
- MyMemory's published request limit is byte-based; the client now splits requests at Unicode scalar boundaries before sending.
- Automatic source-language detection is deliberately absent until a reliable detector is integrated. The current MyMemory REST API spec requires a language pair; it must not be assumed to support an autodetect source.
- Model-pack removal is implemented for Light and Heavy, but pack update/version management is not complete.
- PS Remote Play still relies on a manually selected desktop capture region. Automatic window capture and actual console testing remain pending.

## 6. Acceptance criteria

- Arabic and English UI catalogs cover every visible screen, dialog, notification, and error.
- Switching UI language does not change source/target translation languages or game profiles.
- Every advertised OCR and translation language has a tested capability record; unsupported combinations are clearly disabled or labeled.
- Language pack download, checksum verification, cancellation, update, uninstall, and recovery are tested.
- Reward rules pass deterministic tests for 60-minute first reward, 30-minute additional rewards, 180-minute cap, partial consumption and recharge, duplicate callbacks, failed ads, app restart, clock changes, and paid-subscription precedence.
- Subscription tests cover purchase, renewal, cancellation, expiration, refund/revocation, offline verification, and account/device changes.
- No feature is called complete until automated tests and the applicable manual Windows acceptance tests pass.
- Existing Windows translation reliability, OCR quality settings, profiles, history, and user data must not regress.

## 7. Explicit limitations

- “Any language in any game” is a product direction, not a blanket compatibility guarantee. OCR accuracy depends on script, font, resolution, effects, and rendering; translation quality depends on model/provider and language pair.
- Offline language coverage depends on available, legally distributable model packs and the user's hardware/storage.
- Some Windows ad and payment providers may not support every country, app distribution channel, or rewarded-video format. Integrations must be verified before enabling them.
- Do not merge this branch or alter the existing desktop PR without the user's explicit approval.
