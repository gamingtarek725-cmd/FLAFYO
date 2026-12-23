# Windows development — phases 0 and 1

## Baseline audit

- Development branch: `feature/global-localization-monetization`.
- Baseline commit: `861edcdda7ec308644cc35053b60d0c84337e41a`.
- [Historical run 51051549384](https://github.com/gamingtarek725-cmd/FLAFYO/actions/runs/51051549384) was cancelled and has no artifacts.
- [Baseline run 51351962812](https://github.com/gamingtarek725-cmd/FLAFYO/actions/runs/51351962812) succeeded. Its Windows installer and application artifacts reference the baseline commit.
- [v0.3.21 preview](https://github.com/gamingtarek725-cmd/FLAFYO/releases/tag/v0.3.21) remains available as the last published preview.
- PR #22 is open. It was not merged or modified. The main and Android branches and files are outside this work.

## Existing implementation

The Windows app contains region and screen OCR, Windows OCR and experimental PP-OCR engines, floating overlays, game profiles, dictionaries, history and text/image/document tools. Light and Heavy translation packs, pinned download hashes and model removal are present. The app includes a Remote Play window-status monitor and manual region selection. This does not establish direct WGC capture or console compatibility.

The commerce library contains entitlement rules and signing/storage primitives. Payments, rewarded ads, an authenticated commerce service and the owner dashboard are not live. NLLB's noncommercial license must be resolved before commercial use. The desktop currently stores the user-provided AI API key in settings JSON, so protected credential storage remains a security task. Do not include settings files in bug reports.

## Stability fix

An explicit JSON null for the settings style or glossary list survives deserialization and can break startup. The loader now restores defaults for these two fields while retaining other preferences. A regression test reproduces the null case. A Windows CI startup smoke check now starts the published executable and checks that its process becomes idle and remains running. It does not test visual layout or game capture.

## Remaining acceptance

Check overlay placement at different DPI settings and on multiple monitors, OBS capture modes, real games and PS4/PS5 Remote Play on suitable hardware. WGC, advanced game memory, multi-region work, the subtitle studio, plugin system, provider integrations and the separate owner dashboard require further phases. Review each existing implementation before replacing it. Preserve the published preview and user data during upgrades.
