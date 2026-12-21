# FLAFYO Global Localization and Monetization Plan

Status: approved product requirements; implementation and acceptance testing are pending.

Target branch: `feature/global-localization-monetization`
Baseline: `feature/translation-tools-and-text-stability` at `1a3d2ea66cce5b0343eb598fd6d90ba3b29a4184`.

## 1. Global language support

- Keep source language and target language independently selectable.
- Add automatic source-language detection only for OCR/translation providers that expose reliable detection; allow manual override.
- Build a language capability registry rather than hard-coding language lists in UI.
- Each language entry must declare support separately for OCR, local/offline translation, online translation, UI localization, and text direction.
- Show only capabilities that are actually available for the installed engine/provider. Do not imply that every language pair works offline.
- Add downloadable, versioned language/model packs with disk-size, source, license, checksum, compatibility, and uninstall metadata.
- Preserve game glossary terms and per-game profiles across language changes.
- Initial language rollout should prioritize common game languages and test each language with real screenshots and translation fixtures before marking it supported.
- Support broad multilingual text rendering, Unicode, RTL/LTR mixing, punctuation, and fallback fonts.

## 2. Bilingual application interface

- Add an in-app UI language selector with Arabic and English as the first complete interfaces.
- Move user-visible strings into resource catalogs; do not duplicate business logic or create two separate application builds.
- Arabic interface: right-to-left layout and Arabic typography.
- English interface: left-to-right layout and natural English labels, navigation, dialogs, errors, and onboarding.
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

## 5. Acceptance criteria

- Arabic and English UI catalogs cover every visible screen, dialog, notification, and error.
- Switching UI language does not change source/target translation languages or game profiles.
- Every advertised OCR and translation language has a tested capability record; unsupported combinations are clearly disabled or labeled.
- Language pack download, checksum verification, cancellation, update, uninstall, and recovery are tested.
- Reward rules pass deterministic tests for 60-minute first reward, 30-minute additional rewards, 180-minute cap, partial consumption and recharge, duplicate callbacks, failed ads, app restart, clock changes, and paid-subscription precedence.
- Subscription tests cover purchase, renewal, cancellation, expiration, refund/revocation, offline verification, and account/device changes.
- No feature is called complete until automated tests and the applicable manual Windows acceptance tests pass.
- Existing Windows translation reliability, OCR quality settings, profiles, history, and user data must not regress.

## 6. Explicit limitations

- “Any language in any game” is a product direction, not a blanket compatibility guarantee. OCR accuracy depends on script, font, resolution, effects, and rendering; translation quality depends on model/provider and language pair.
- Offline language coverage depends on available, legally distributable model packs and the user's hardware/storage.
- Some Windows ad and payment providers may not support every country, app distribution channel, or rewarded-video format. Integrations must be verified before enabling them.
- Do not merge this branch or alter the existing desktop PR without the user's explicit approval.
