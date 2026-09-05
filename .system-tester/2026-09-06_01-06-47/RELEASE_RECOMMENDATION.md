# Release Recommendation — Firebase.Management (`fire_master`) v0.1.0

> **Addendum:** BUG-002 (input validation) was fixed after this recommendation was first written,
> on explicit request. The recommendation below is updated accordingly rather than left stale —
> see BUG_REPORT.md's own addendum for exactly what changed. Full suite is now 93/93 (was 74 at
> the time of the original recommendation, 75 partway through this addendum).

## Recommendation: **GO**

## Justification

**What clears the bar:**
- 93/93 tests pass (74 after the initial pass, +18 for BUG-002's own regression coverage, +1 from
  splitting a theory test), across every module (`ManagementApiTransport`, `OperationPoller`,
  `ProjectsClient`, `AppsClient`, `ServiceAccountsClient`, `AppDistributionClient`,
  `FirebaseAppRegistry` — the last of which had zero coverage before this run).
- Confirmed passing with network access actively blocked (dead-proxy re-run), not just "should
  work offline in theory" — re-confirmed again after the BUG-002 fix.
- `dotnet build -c Release` — zero warnings. `dotnet pack` — produces a valid `.nupkg`, re-verified
  after every round of fixes in this run, not just once at the start.
- All four defects found by actually executing tests (not just reading code) are now fixed and
  re-verified: an exception-message formatting bug (BUG-001), the input-validation gap across ~15
  methods (BUG-002), a raw BCL exception leaking through the public API (BUG-003), and a latent
  thread-safety issue in the recommended-singleton usage pattern (BUG-004).
- The one Critical-severity defect from the *prior* audit (the 409/etag-conflict exception
  mislabeling) is independently re-confirmed fixed by this session's own execution, not merely
  trusted from the earlier report.
- BUG-002's fix was applied carefully, not mechanically: it surfaced and corrected a real C#
  iterator-method gotcha (`ServiceAccountsClient.ListKeysAsync` needed restructuring so its guard
  actually fires at call time instead of being silently deferred until enumeration), and
  deliberately preserved `ProvisionAsync`'s `roles: null` → "grant nothing" contract rather than
  reflexively rejecting it, because that's a tested, intentional behavior, not the same class of
  bug as the string-argument gaps.

**What keeps this from an unqualified GO:**
- **The residual doubt from the prior audit is unchanged by this run**: every fixture in the test
  suite (old and new) is hand-authored from documented API schemas, never captured from a real
  Google API response. This run added meaningful breadth (93 tests vs. 26 at the start) but did
  not add depth against reality — the three items flagged as unverified hypotheses in
  `docs/research-findings.md` (quota-exceeded reason string, key-disabled reason string, the
  Service Usage `batchEnable` path shape) remain exactly as unverified as before. This is squarely
  out of scope for a unit-level-only run, by the user's own explicit choice — recorded here so it
  isn't forgotten, not as a criticism of the choice, and not something a "fix the bugs" pass can
  resolve without live API access.
- **BUG-004's fix is unverified by its own test**: the concurrency test that would have proven (or
  disproven) the `Random` thread-safety race couldn't actually exercise the retry path under real
  concurrency, for reasons explained in BUG_REPORT.md. The fix is correct on code-reading/general-
  principle grounds (a documented anti-pattern, corrected with a standard lock), but "fixed and
  proven by a failing-then-passing test" would be stronger than "fixed and reasoned about."

## What would still be worth doing

1. At some point, spend a pass against a real (disposable, budget-limited) Google Cloud test
   project to convert the research doc's three remaining hypotheses into either confirmed facts
   or documented corrections — explicitly out of scope for every run so far, not forgotten.
2. If genuinely want proof (not just reasoning) that BUG-004's fix works under concurrency,
   that needs a design change (an injectable RNG) rather than a cleverer test against the current
   shape of the code.

## What's weakest despite everything being green

Consistent with the prior audit's own framing: a green unit-test suite here proves the package is
internally consistent with its own assumptions about the shape of Google's APIs. It does not, and
by this run's own explicit scope cannot, prove those assumptions match reality. If something is
still wrong despite 93/93 green, it's almost certainly in that gap — not in the code paths this
run exercised directly.
