# Bug Report — Firebase.Management (`fire_master`)

Four defects found this run. Three fixed during execution (small, self-contained,
low-risk); one left as a recommendation because it's a broader design decision
(input-validation policy across ~15 public methods) that deserves an explicit
choice rather than a silent sweeping change.

---

## BUG-001 — Empty (non-null) error response body produced an empty exception message

- **Severity:** Low · **Priority:** P3 · **Status:** **FIXED**
- **Environment:** unit test, fake handler
- **Preconditions:** A Google API call fails with a non-2xx status and a zero-length body
  (e.g. a proxy/load-balancer 500 with no content, distinct from a JSON error envelope)
- **Steps to reproduce:**
  1. Return HTTP 500 with `Content = new StringContent("")` from the transport's `HttpClient`
  2. Call any `ManagementApiTransport` method against that response
- **Expected result:** Exception message defaults to `"Request failed with status 500."`
- **Actual result (before fix):** Exception message was an empty string
- **Root cause:** `src/Firebase.Management/Internal/ExceptionMapper.cs` (was line 46):
  `string message = parsedMessage ?? errorBody ?? $"Request failed with status {(int)statusCode}.";`
  — `??` only substitutes on `null`. An empty-but-non-null `errorBody` (`""`) short-circuits the
  chain and wins over the intended fallback message.
- **Fix applied:** Replaced the `??` chain with explicit `string.IsNullOrEmpty(...)` checks so an
  empty body is treated the same as a missing one.
- **Regression test:** `ManagementApiTransportTests.GetAsync_EmptyErrorBody_UsesDefaultMessage`
- **Evidence:** test failed before the fix (`Expected: "Request failed with status 500." Actual: ""`),
  passes after — see TEST_EXECUTION_REPORT.md for the exact failure output.

---

## BUG-002 — Null required string arguments are silently omitted from JSON bodies, not validated or sent as `null`

- **Severity:** Medium · **Priority:** P2 · **Status:** **FIXED (addendum below)**
- **Environment:** unit test, fake handler
- **Preconditions:** Call any create-style method with a required string argument set to `null`
  (reproduced concretely for `AppsClient.CreateAndroidAsync`'s `packageName`; the same transport
  behavior applies to every other required-but-unvalidated string parameter across
  `AppsClient`/`ServiceAccountsClient`/`AppDistributionClient` — see TEST_CASES.md Finding 1 for
  the full list of unvalidated parameters)
- **Steps to reproduce:**
  1. `await client.Apps.CreateAndroidAsync("acme-prod", null!, "Acme Android", ct)`
  2. Inspect the actual HTTP request body sent
- **Expected result (one defensible option):** Either a client-side `ArgumentNullException` before
  any network call, or the field sent as literal JSON `null` so the server's own validation error
  clearly names the field
- **Actual result:** The request body is `{"displayName":"Acme Android"}` — the `packageName` key
  is **absent entirely**, not `null`. The real Firebase Management API would very likely reject
  this with a generic "missing required field" error that doesn't point back at the specific
  `null` argument the caller passed.
- **Root cause:** `ManagementApiTransport`'s JSON serializer settings apply
  `NullValueHandling.Ignore` globally (`Internal/ManagementApiTransport.cs`, `SerializerSettings`).
  This is the right behavior for genuinely optional fields (e.g. `displayName`), but the same
  setting silently swallows a caller's mistake on a *required* field with no distinction between
  the two cases anywhere in the call chain.
- **Reproduction test:** `AppsClientTests.CreateAndroidAsync_NullPackageName_OmitsFieldEntirelyRatherThanThrowingClientSide`
  — passes today because it documents the *actual* behavior; it is not a fix.
- **Fix recommendation (pick one, don't do both without deciding which fits the package's design philosophy):**
  1. Add explicit `ArgumentNullException`/`ArgumentException` guards to the affected parameters
     across all three clients, matching the pattern already used in
     `FirebaseManagementClient`'s constructors and `ProjectsClient.CreateAsync`. Most consistent
     with "fail fast, typed exceptions everywhere," but touches ~15 method signatures.
  2. Leave client-side validation out deliberately, but document it explicitly in each method's
     XML doc comment ("no client-side validation; invalid input surfaces as whatever error the
     API returns") so the current behavior is a stated contract rather than an undiscovered gap.
  Not applied this session because it's a scope decision across the whole public surface, not a
  narrow, self-contained fix like BUG-001/003/004.

### Addendum — fixed on explicit request

Option 1 above was applied: a shared `Internal.Guard` helper
(`NotNullOrEmpty`/`NotNull`) now backs explicit guards on every previously-unvalidated required
parameter across `ProjectsClient` (`GetAsync`, `DeleteAsync`), `AppsClient` (`CreateIosAsync`,
`CreateWebAsync`, `ListAndroidAsync`/`ListIosAsync`/`ListWebAsync`, all three `GetConfigAsync`
overloads), `ServiceAccountsClient` (`ProvisionAsync`'s `projectId`/`accountId` — `roles` stays
deliberately unvalidated; see below — `ListKeysAsync`, `DeleteKeyAsync`), `AppDistributionClient`
(both `UploadAsync` overloads' `app`/`binaryPath`), and `FirebaseAppRegistry.GetApp`.

One subtlety found while applying the fix: `ServiceAccountsClient.ListKeysAsync` and
`AppsClient`'s `List*Async` methods are `IAsyncEnumerable`-returning iterator methods in C# —
validation code placed directly inside an iterator method's body doesn't run until the caller
starts enumerating (first `MoveNextAsync`), not when the method is called. `AppsClient` already
avoided this by keeping its public `List*Async` methods as plain (non-iterator) wrappers around a
private iterator; `ServiceAccountsClient.ListKeysAsync` did not, and was restructured the same way
(split into a validating public wrapper + a private `ListKeysCoreAsync` iterator) so the guard
actually fires eagerly, at call time, matching the rest of the package.

`ServiceAccounts.ProvisionAsync`'s `roles` parameter was deliberately left unvalidated: `null`/
empty is a tested, intentional contract ("create the account and key, grant nothing") documented
by `ProvisionAsync_NullRoles_*`/`ProvisionAsync_EmptyRolesArray_*` — not the same class of bug as
the string parameters above.

**Regression tests:** `tests/Firebase.Management.Tests/InputValidationTests.cs` (18 new tests,
one per guarded call site) plus updates to the three pre-existing tests that had documented the
old, unguarded behavior on purpose (`ProjectsClientTests.GetAsync_NullProjectId_*`,
`AppsClientTests.CreateAndroidAsync_NullPackageName_*`, and the `CreateAsync_MissingProjectId_*`
theory, which now expects `ArgumentException` inclusively via `ThrowsAnyAsync` since `null` throws
the more specific `ArgumentNullException` while `""` throws the base type). Full suite: 93/93
passing (was 75 before this addendum), including a network-blocked re-run.

---

## BUG-003 — `AppDistribution.UploadAsync` leaked a raw `FileNotFoundException`/`IOException` instead of a typed package exception

- **Severity:** Low · **Priority:** P3 · **Status:** **FIXED**
- **Environment:** unit test, fake handler
- **Preconditions:** Call `UploadAsync` with a `binaryPath` that doesn't exist or isn't readable
- **Steps to reproduce:** `await client.AppDistribution.UploadAsync(app, "/path/does/not/exist.apk", ...)`
- **Expected result:** A `FirebaseManagementException` (or subtype), consistent with every other
  failure mode in the package
- **Actual result (before fix):** A raw `System.IO.FileNotFoundException` — a consumer catching
  `FirebaseManagementException` (the package's documented catch-all, per `docs/integration.html`'s
  own error-handling reference table) would not catch this
- **Root cause:** `src/Firebase.Management/AppDistribution/AppDistributionClient.cs`,
  `UploadBinaryAsync` called `File.ReadAllBytes(binaryPath)` with no exception translation
- **Fix applied:** Wrapped the read in a `try`/`catch` for `IOException`/`UnauthorizedAccessException`,
  rethrown as `FirebaseManagementException` with the original exception attached as `InnerException`
  and the path in the message.
- **Regression test:** `AppDistributionClientTests.UploadAsync_FileDoesNotExist_ThrowsTypedExceptionNotRawFileNotFoundException`
  (renamed from its pre-fix form, which asserted the old leaky behavior on purpose)

---

## BUG-004 — Shared `System.Random` in the retry-jitter calculation is not thread-safe

- **Severity:** Medium (latent — no crash observed, but a known-bad pattern in code explicitly
  designed for singleton/concurrent use) · **Priority:** P2 · **Status:** **FIXED**
- **Environment:** code reading, corroborated by a concurrency test that could not, by its own
  test-harness limits, conclusively prove or disprove the race (see note below)
- **Preconditions:** One `ManagementApiTransport` (i.e., one `FirebaseManagementClient`, the
  documented recommended usage as a singleton) handling concurrent calls that both need to retry
  at the same time
- **Root cause:** `src/Firebase.Management/Internal/ManagementApiTransport.cs`, `BackoffDelay`
  called `_jitter.Next(...)` on a single shared `System.Random` instance with no synchronization.
  `System.Random` is documented as not thread-safe; concurrent unsynchronized access is a known
  anti-pattern that can produce incorrect/duplicate sequences and, in older runtime versions,
  corrupt internal state.
- **Fix applied:** Wrapped the `Next()` call in a `lock (_jitter)`. `netstandard2.0` has no
  `Random.Shared` (that's .NET 6+ only), so a lock is the correct minimal fix for this target.
- **Note on test evidence:** `ManagementApiTransportTests.ConcurrentCalls_ShareOneTransportWithoutCorruption`
  exercises 20 concurrent calls but — after TC-EDGE-007's own test-design flaw was corrected (see
  TEST_EXECUTION_REPORT.md) — deliberately avoids the retry path entirely, so it does not exercise
  `BackoffDelay` under concurrency at all. **This fix was applied on code-reading grounds and
  general correctness principle, not because a test caught the race in the act.** Proving the race
  conclusively would need an injectable/mockable RNG seam (a design change) or a stress test long
  enough to statistically detect duplicate jitter sequences — neither was in scope for this pass.
