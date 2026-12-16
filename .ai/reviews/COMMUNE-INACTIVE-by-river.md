# COMMUNE-INACTIVE · Review by River

16/12/2026 · Two independent, ephemeral, read-only runs through Codex CLI 0.170.0, provider `river`, model `deepseek-ai/DeepSeek-V4.1-Flash-1017`, reasoning effort high. Both exited 0. River reviewed the approved scope recorded in `docs/contract-drift.md` and the three pinned diffs below. River performed static review.

| Repository | Fixed base | Reviewed commit |
| --- | --- | --- |
| Backend | `ff320dc839ac68404a343f9a6d118e6a391ed4e0` | `b51cb14e2e07f62be8e80c733f141b0f7858bf8e` |
| Web | `f313ab95774c65cc392578c6bfe84e8004be5d90` | `7e8e079a7f5c6b64bb16fc9c5d25d3dd185c1bb3` |
| Android | `43ab939e0a06c7f51ec506906ac2aea92a8edf76` | `1af210e81a21d08f6464868ff9eafffff738501b` |

Standards session `01a27cd6-ee5f-79e2-a118-fc2666824423`. Spec session `01a27cd6-ee5f-7a10-b2f0-e34499de8ede`.

## Standards

The reported generation concern was checked against the pinned commits. Running the web generator from `7e8e079` with the backend Swagger JSON from `b51cb14` produced `src/types/admin/communes.ts`. The generated file matched the checked-in file byte for byte with `cmp` (exit 0). Both SHA-256 hashes were `ff4365dfc0bf28875897e1612e15fa24a5e26e3ec3c0de6e08738e573ae12482`. The finding is closed.

### River report

- **Low — manually edited generated web DTO.** `luxmap-web/src/types/admin/communes.ts:18,51` adds `is_active` and `UpdateCommuneStatusRequest` directly to a file marked auto-generated. This violates `RULES.md:7` (“`types/`: generated, read-only”), `RULES.md:35` (“must not edit/create types”), and `CLAUDE.md:10`. On the next `npm run gen`, the generator may overwrite the hand edits or produce a different wire shape, causing compile failures or client/server drift. Evidence: the file header and diff. Assumption: the file remains generator-owned. Remediation: regenerate it with `npm run gen` from the updated backend spec and commit the generator output; if generation omits these definitions, fix the OpenAPI spec or generator instead.

No other actionable findings. High-risk paths checked: password/Google verification before inactive-commune rejection; token issuance and refresh-token preservation/reactivation; legacy unassigned and non-field-engineer behavior; status endpoint authorization and idempotence; migration `Up`/`Down`, default value, designer and snapshot parity; admin UI update/confirmation state; Android error-code mapping and the established 403 session-refresh logout path. Review was static as requested; no tests or live services were used.

## Spec


**Low — token issuance can cross a concurrent deactivation**

`src/LuxMap.Modules.Identity/Auth/AuthService.cs:115` checks commune status before opening the token transaction at `:123`. Refresh performs the same check at `:272`, before `RotateAsync` opens its transaction at `:327`. Meanwhile, `CommuneAdminService.UpdateStatusAsync` commits deactivation in a separate transaction (`src/LuxMap.Modules.Admin/Communes/CommuneAdminService.cs:115`, commit at `:228`).

If deactivation commits after the authentication check observes the commune as active but before token issuance commits, password/Google login or refresh still creates a new session for an already-inactive commune. The inverse timing can also briefly reject login after reactivation commits.

- **Impact:** The new-login and refresh prohibition is not atomic with issuance. Existing access JWTs still remaining valid until expiry is explicitly accepted.
- **Evidence:** Reachable ordering under READ COMMITTED; the checks and token transactions are demonstrably separate.
- **Assumption:** No caller-level locking or other mechanism serializes authentication against status updates. The concurrent interleaving was inferred from code, not reproduced in tests.
- **Remediation:** Lock the assigned commune row with a shared lock and perform or repeat the inactive check inside the token transaction immediately before issuance. Deactivation must then serialize wholly before or after session creation.

No other SPEC gaps found. Web status display, stop confirmation, idempotent API usage, and mobile password/Google `403 COMMUNE_INACTIVE` mapping and banner behavior match the approved scope.

The transaction ordering was confirmed in source. It affects requests already in progress while the administrator flips the commune status. A request that checks status after deactivation has committed sees the inactive row. The concurrent sequence was not reproduced in integration tests during this review.

**Summary at review time** — Standards had no outstanding finding. Spec had one Low finding about concurrent token issuance.

### Follow-up · 16/12/2026

The login and refresh transactions now lock the assigned commune with `FOR SHARE` while reading its status and hold that lock through token creation and commit. Four PostGIS integration cases cover login and refresh with each side going first. The cases observe PostgreSQL lock waits before releasing the competing transaction. The existing access-token lifetime and API are unchanged. All 179 selected backend regression tests passed. Replacing `FOR SHARE` with `FOR KEY SHARE` made all four concurrent cases fail. The shared lock was restored before the passing run.
