# Test Summary — Firebase.Management (`fire_master`)

**Run:** `.system-tester/2026-09-06_01-06-47/` · **Scope:** whole package ·
**Environment:** unit-level only (no live Google Cloud calls this run) ·
**System type:** Library/SDK

## Coverage summary

| Phase | Cases planned | Already covered by existing suite | Net new |
|---|---|---|---|
| 5 — Positive | 27 | 11 | 16 |
| 6 — Negative | 15 | 3 (partial/implicit) | 12 |
| 7 — Edge | 9 | 0 | 9 |
| 8 — Security | 6 | 3 (verified by code reading only, not by a runtime test) | 3 |
| 9 — API/contract | 3 | 0 | 3 |
| 10 — Database | N/A | — | — |
| 11 — Performance | 2 | 0 | 2 (planning only, `prod-safe: skip`) |
| 12 — Regression | 3 | 1 (full existing suite) | 2 |
| **Total** | **65** | **18** | **47** |

The existing suite (26 tests) is real and green, but concentrated on the
happy paths and the specific defects found in the prior audit — it is not
exhaustive against the package's own public surface. `AppsClient`'s iOS/Web
creation and listing methods, `ServiceAccountsClient.ListKeysAsync`/`DeleteKeyAsync`,
`AppDistributionClient`'s `IosApp` overload, and `FirebaseAppRegistry` in its
entirety currently have **zero** direct test coverage.

## Risk assessment

| Area | Risk | Basis |
|---|---|---|
| `ExceptionMapper` / `ServiceAccountsClient` retry loop | **High**, but freshly mitigated | Site of a real, previously-shipped bug (409 conflation) fixed this session; regression coverage (TC-NEG-012/013) is the highest-value new case set in this plan |
| Input validation gaps across `AppsClient`/`ServiceAccountsClient`/`AppDistributionClient` | **Medium** | Confirmed by code reading (this pass): no `ArgumentNullException` guards outside `FirebaseManagementClient`, `FirebaseAppRegistry`, and `ProjectsClient.CreateAsync`. Failure mode on bad input is currently unverified, not necessarily broken |
| `FirebaseAppRegistry` | **Medium** (small surface, but zero tests) | ~25 lines, but it's the one sanctioned bridge to `FirebaseAdmin` and holds a cache — an untested cache is a classic source of subtle bugs (double-creation, stale entries) |
| Thread-safety of `ManagementApiTransport._jitter` (`System.Random`) | **Unknown — flagged, not yet measured** | `System.Random` is documented non-thread-safe; the client is designed to be used as a long-lived singleton, which is exactly the shape that would surface a concurrency bug |
| App Distribution upload of a missing file | **Low** | Surfaces a raw BCL exception instead of a typed one — an API-consistency gap, not a correctness bug |
| Database / persistence | **None** | Package holds no state by design |
| Live-API behavior (real quota errors, real org-policy enforcement, real reason strings) | **Not assessed this run** | Explicitly out of scope per the user's environment choice; unchanged from the prior audit's "Residual doubt" section |

## Recommendations

1. **Execute Phase 6/7/8 new cases first** (negative/edge/security) — they're
   the ones most likely to surface a real defect, per the prior audit's own
   pattern (the one confirmed bug this session came from an edge-of-scope
   interaction, not a happy path).
2. **Add explicit `ArgumentNullException`/`ArgumentException` guards** to the
   methods identified in Finding 1 (TEST_CASES.md), or explicitly document
   that inputs are unvalidated and the failure mode is "whatever the
   downstream call does with it" — right now it's neither validated nor
   documented.
3. **Wrap `File.ReadAllBytes` in `AppDistributionClient.UploadBinaryAsync`**
   to surface a package-typed exception (or explicitly document that BCL
   I/O exceptions pass through unchanged) — currently an unstated
   inconsistency with the rest of the package's all-typed-exceptions design.
4. **Resolve the `System.Random` thread-safety question** before recommending
   this client for concurrent/singleton use in documentation (the README and
   `docs/integration.html` both currently recommend registering
   `FirebaseManagementClient` as a singleton — if the jitter calculation is
   genuinely racy under concurrent retries, that's a direct contradiction
   worth resolving one way or the other, not leaving open).
5. **Add `FirebaseAppRegistry` tests** — it currently has none, and per-project
   caching is exactly the kind of code that looks obviously correct and
   occasionally isn't.

## Launch-readiness status

**Not yet assessed** — this is Stage 1 (planning) only. No case above has
been executed yet. See `RELEASE_CHECKLIST.md` for the Go/No-Go criteria that
Stage 2 will be measured against, and the confirmation gate in this
conversation for whether Stage 2 proceeds.
