# Release Recommendation — Firebase.Management (`fire_master`) v0.1.0

## Recommendation: **GO WITH RISKS**

## Justification

**What clears the bar:**
- 74/74 tests pass, including 48 net-new tests added this run across every module
  (`ManagementApiTransport`, `OperationPoller`, `ProjectsClient`, `AppsClient`,
  `ServiceAccountsClient`, `AppDistributionClient`, `FirebaseAppRegistry` — the last of which had
  zero coverage before this run).
- Confirmed passing with network access actively blocked (dead-proxy re-run), not just "should
  work offline in theory."
- `dotnet build -c Release` — zero warnings. `dotnet pack` — produces a valid `.nupkg`.
- Of four defects found by actually executing tests (not just reading code), three were fixed and
  re-verified this session: an exception-message formatting bug (BUG-001), a raw BCL exception
  leaking through the public API (BUG-003), and a latent thread-safety issue in the
  recommended-singleton usage pattern (BUG-004).
- The one Critical-severity defect from the *prior* audit (the 409/etag-conflict exception
  mislabeling) is independently re-confirmed fixed by this session's own execution, not merely
  trusted from the earlier report.

**What keeps this from a clean GO:**
- **BUG-002 is open by choice, not by oversight**: most public methods outside
  `ProjectsClient.CreateAsync` accept `null`/empty strings with no validation and no documented
  contract for what happens next. The concrete, confirmed consequence (a required field silently
  vanishing from a JSON body rather than being sent as `null` or rejected client-side) is a real
  usability rough edge for any consumer who makes this mistake — not a crash, not data corruption,
  but a genuinely confusing failure mode. This should be resolved (either direction — validate, or
  document the absence of validation) before this leaves pre-1.0 territory, but it does not block
  a v0.1.0 pre-release.
- **The residual doubt from the prior audit is unchanged by this run**: every fixture in the test
  suite (old and new) is hand-authored from documented API schemas, never captured from a real
  Google API response. This run added meaningful breadth (74 tests vs. 26) but did not add depth
  against reality — the three items flagged as unverified hypotheses in
  `docs/research-findings.md` (quota-exceeded reason string, key-disabled reason string, the
  Service Usage `batchEnable` path shape) remain exactly as unverified as before. This is squarely
  out of scope for a unit-level-only run, by the user's own explicit choice — recorded here so it
  isn't forgotten, not as a criticism of the choice.
- **BUG-004's fix is unverified by its own test**: the concurrency test that would have proven (or
  disproven) the `Random` thread-safety race couldn't actually exercise the retry path under real
  concurrency, for reasons explained in BUG_REPORT.md. The fix is correct on code-reading/general-
  principle grounds (a documented anti-pattern, corrected with a standard lock), but "fixed and
  proven by a failing-then-passing test" would be stronger than "fixed and reasoned about."

## What would move this to a clean GO

1. Resolve BUG-002 one way or the other (validate the inputs, or explicitly document that they
   aren't validated) — this is the only *open* item from this run.
2. At some point, spend a pass against a real (disposable, budget-limited) Google Cloud test
   project to convert the research doc's three remaining hypotheses into either confirmed facts
   or documented corrections — this was explicitly out of scope this run, not forgotten.
3. If genuinely want proof (not just reasoning) that BUG-004's fix works under concurrency,
   that needs a design change (an injectable RNG) rather than a cleverer test against the current
   shape of the code.

## What's weakest despite everything being green

Consistent with the prior audit's own framing: a green unit-test suite here proves the package is
internally consistent with its own assumptions about the shape of Google's APIs. It does not, and
by this run's own explicit scope cannot, prove those assumptions match reality. If something is
still wrong despite 74/74 green, it's almost certainly in that gap — not in the code paths this
run exercised directly.
