# Commerce and release status

## Implemented

- The desktop Plans and subscription window explains the free tier and planned paid access in Arabic and English.
- The entitlement policy grants 60 minutes for the first verified completion, 30 minutes thereafter and caps the remaining balance at 180 minutes. Duplicate receipts and incomplete or unverified events grant nothing.
- Subscription access takes precedence and does not consume reward time. Expiration and revocation are represented separately. A cancellation should preserve the paid-through date until expiry.
- The server-only commerce library persists an account ledger with exclusive file locking and atomic replacement. This is intended for a single host with private durable storage.
- A server signer and desktop verifier support short-lived, device-bound P-256 signed leases. The desktop contains no private key. A monotonic usage clock is available for session accounting.

## Deployment boundaries

The NLLB model card specifies CC BY-NC 4.0. Commercial use requires separate permission or replacement with a suitably licensed model. Keep monetization disabled until the full product and its model dependencies are cleared. The OPUS-MT base model card lists Apache 2.0. Review the licenses and attribution requirements for each exported artifact as well.

No payment, advertisement, purchase or account service is live. The desktop remains free until a trusted provider and authenticated service are deployed. The commerce library has no public HTTP endpoints and must never be exposed directly to untrusted callers. Provider callbacks must be authenticated and verified server-side, mapped to account IDs and assigned monotonic subscription revisions. Persisted ledgers must stay on protected server storage. Multi-host deployment requires a transactional shared database.

Before enabling Premium, implement authenticated account and device registration, server-side session accounting and bounded lease issuance, provider reconciliation, revocation and replay protection across restarts. The current policy and signer alone do not establish a complete billing system. A local clock or client-reported balance is not authoritative. Configure the trusted public key in the released client and test offline expiry and clock rollback. Do not enable ads during gameplay or translation.

Microsoft Store add-ons support subscription and market pricing configuration. Check publisher eligibility, taxes, fees, payout eligibility and current Store rules before setting prices. Use the Store account market for Egypt pricing. A Windows rewarded-ad SDK exists from Vungle, but approval, eligibility and real test-ad behavior must be verified for this app before enabling it. No prices are published here.

## References

- https://learn.microsoft.com/windows/apps/publish/publish-your-app/add-on/create-app-submission
- https://learn.microsoft.com/windows/apps/publish/publish-your-app/add-on/price-and-availability
- https://learn.microsoft.com/windows/apps/publish/publish-your-app/add-on/market-selection
- https://support.vungle.com/hc/en-us/articles/45026606409371-Integrate-Vungle-SDK-for-Win32-WinUI-3-WinForms-or-WPF
- https://huggingface.co/Xenova/nllb-200-distilled-600M
- https://huggingface.co/Helsinki-NLP/opus-mt-en-ar
- https://creativecommons.org/licenses/by-nc/4.0/

## Windows acceptance

Run the release installer on a clean Windows account. Check Arabic and English navigation, source and target independence, capture selection, overlay positioning, translation start and stop, and update and uninstall behavior. Test windowed and borderless games, visible PS Remote Play and OBS separately. Record capture mode, resolution, OCR language pack, model, timings and failures. Check that free translation remains available without commerce configuration. Real game, console and provider acceptance remains outstanding until tested on suitable hardware and accounts.
