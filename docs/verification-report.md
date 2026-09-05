# Verification report — `Firebase.Management` vs. `docs/BRIEF.md`

> **Addendum — fixes applied after this audit.** Everything below the summary
> was written during an independent review pass and is left as originally
> written. After it was delivered, the user asked to fix the defects found;
> those fixes are listed here so the report stays an accurate record rather
> than a stale snapshot. This addendum is a self-report of what changed, not a
> second independent audit — treat it with the same skepticism as any other
> self-report.
>
> 1. **Blocking defect #1 (409 conflation) — fixed.**
>    `Internal/ExceptionMapper.cs`'s `Map()` now checks `reason == "ABORTED"`
>    before defaulting a 409 to `ProjectIdUnavailableException`, and
>    `ServiceAccountsClient.GrantProjectRolesAsync`'s retry loop now swallows
>    `Conflict` unconditionally within its own attempt budget (not only when
>    `attempt < Max - 1`), so exhaustion falls through to its own dedicated,
>    correctly-labeled `FirebaseManagementException` instead of the generic
>    409 mapping. New test:
>    `ServiceAccountsClientTests.ProvisionAsync_EtagConflictOnEveryAttempt_ThrowsGenericException_NotProjectIdUnavailable`
>    asserts the thrown exception is **not** `ProjectIdUnavailableException`
>    and that exactly `1 + 5*2 = 11` requests were made. `dotnet test` → 26/26
>    passing (was 21).
> 2. **D1/503 coverage gap — fixed.** Added
>    `ManagementApiTransportTests.GetAsync_RetriesOn503_ThenSucceeds`. Also
>    strengthened `GetAsync_ExhaustsRetries_ThrowsTypedException` with an
>    explicit `Assert.Equal(5, handler.Requests.Count)` (previously the retry
>    cap was only proven implicitly, by the fake handler's queue running out).
> 3. **D2/timeout coverage gap — fixed.** Added
>    `OperationPollerTests.PollJsonOperationAsync_NeverFinishes_GivesUpAfterTimeout`
>    (20 pending responses queued, a 50ms poller timeout, asserts a
>    `FirebaseManagementException` containing "Timed out").
> 4. **Untested billing-link path — fixed.** Added
>    `ProjectsClientTests.CreateAsync_WithBillingAccount_LinksBillingBeforeEnablingServices`,
>    asserting the billing call happens (as request #3, between the CRM
>    create/poll pair and `batchEnable`) when a billing account is supplied.
> 5. **Untested negative-idempotency path — fixed.** Added
>    `ProjectsClientTests.CreateAsync_ProjectIdTakenByAnotherCaller_ThrowsProjectIdUnavailable`,
>    proving a 409 the caller doesn't have access to still throws rather than
>    being swallowed.
> 6. **Blocking defect #3 (stale fixture inventory) — fixed.** Rewrote
>    `docs/research-findings.md`'s "Fixtures captured" section from a fresh
>    `ls` of the fixtures directory: all 15 real files are now listed, the two
>    nonexistent filenames are gone, and the casing typo is corrected.
> 7. **Invented reason string — fixed.** Removed the unsourced
>    `"IAM_PROJECT_ORGANIZATION_POLICY_VIOLATION"` value from
>    `error-key-creation-disabled.json`'s `errors[]` entry (production code
>    never read it — it matches on a message substring — so this only
>    affected the fixture's honesty, not behavior).
> 8. **Not fixed, and not fixable by editing:** F6 (no fixture was ever
>    captured from a real Google response) and F3 (git history is a single
>    commit, so research-before-code ordering still can't be verified from
>    it) — both are limitations of how this session's work was produced, not
>    bugs a code edit can resolve. B6/H2 were reviewed and left as-is: B6
>    because `docs/BRIEF.md` explicitly permits the one `FirebaseAdmin`
>    reference, H2 because there is no real repository URL to put in
>    `RepositoryUrl` without fabricating one.
>
> Re-verify independently before trusting this addendum at face value — in
> particular, D6 and E2 below still read "FAIL"/"PARTIAL" because that's what
> was true *at audit time*; they are believed fixed now, but no one who didn't
> write the fix has confirmed that.

Audited as a reviewer, not the builder: every verdict below is backed by a
command actually run in this session (output pasted, trimmed where long) or a
file path/line actually read in this session. Nothing here is inferred from
commit messages, the prior implementation report, or the README.

## Summary

```
PASS: 28   FAIL: 2   PARTIAL: 9   NOT VERIFIABLE: 1   (40 checks total)
Ship recommendation: no — one real correctness bug reachable from the public
API (mislabeled exception on exhausted etag-conflict retries) and an entirely
hand-authored fixture suite (never validated against a real Google response)
should be addressed first. Nothing found is architecturally disqualifying —
the transport/poller/DI design itself is sound.
```

## Blocking defects

1. **`ServiceAccounts.ProvisionAsync` mislabels an exhausted IAM-policy etag
   conflict as "project id unavailable."**
   `src/Firebase.Management/ServiceAccounts/ServiceAccountsClient.cs:167-184`.
   `ExceptionMapper.Map()` (`src/Firebase.Management/Internal/ExceptionMapper.cs:59-62`)
   maps **every** HTTP 409 to `ProjectIdUnavailableException`, regardless of
   the `status`/`reason` field. On the *last* retry attempt (`attempt == 4`),
   the guard at line 173 (`attempt < MaxPolicyUpdateAttempts - 1`) is false,
   so the unconditional `catch (Google.GoogleApiException ex)` at line 177
   fires and rethrows via `ExceptionMapper.FromGoogleApiException`, which
   returns a `ProjectIdUnavailableException` — even though the actual failure
   is a `setIamPolicy` etag conflict (`status: "ABORTED"`), not a taken
   project id (`status: "ALREADY_EXISTS"`). A consumer catching
   `ProjectIdUnavailableException` to detect "this project id is taken" will
   silently mis-handle a completely different failure. **This also makes the
   "give up" message at lines 183-184 dead code**: the for-loop can only exit
   normally (reach line 183) if every one of the 5 iterations hits the
   line-173 guarded catch, but that guard is false on the 5th iteration by
   construction, so line 177 always throws first — line 183 is unreachable.
   Confirmed by trace, not just reading; no test exercises "conflict on every
   attempt," which is exactly why this went unnoticed. Blocks: correctness of
   the one behavior (D6/#14) the brief calls "the annoying part; hiding it is
   core value."

2. **The exhausted-retry / repeated-conflict path is completely untested**,
   for both the transport's 429 retry and the IAM policy etag-conflict retry.
   `tests/Firebase.Management.Tests/ManagementApiTransportTests.cs` has
   `GetAsync_ExhaustsRetries_ThrowsTypedException` (429 exhausted — present),
   but there is no equivalent for `ServiceAccountsClient`'s policy-update
   retry loop hitting Conflict on *every* attempt. This is precisely the test
   that would have caught defect #1. Blocks: D6/#14 and E2/#19 cannot be
   called fully verified without it.

3. **`docs/research-findings.md`'s "Fixtures captured" section is stale and
   partially wrong**, undermining F6/#23 ("spot-check three fixtures against
   the findings"). It names `project-create-response.json` and
   `retry-429-then-success.json` — **neither file exists on disk**
   (`ls tests/Firebase.Management.Tests/Fixtures/`, evidence below) — and
   spells the actual `set-iam-policy-success.json` as
   `setIamPolicy-success.json`. It also documents only 5 of the 15 fixture
   files that actually exist and that the test suite actually uses (9 files —
   `error-project-id-taken.json`, `get-iam-policy.json`,
   `operation-done-add-firebase.json`, `operation-done-android-app.json`,
   `operation-done-batch-enable.json`, `operation-done-upload-release.json`,
   `service-account.json`, `service-account-key.json`,
   `android-app-config.json` — are undocumented). Blocks: the findings doc can
   no longer be used as a reliable index of what's tested and why; a reader
   trusting it would look for two files that don't exist and miss nine that
   do.

## Non-blocking findings

- **F6, structurally**: every fixture in the repository is hand-authored from
  discovery-document schemas, not captured from a real API response — and
  `docs/research-findings.md` says so plainly ("Real discovery-document
  schema shapes were used to hand-write representative JSON fixtures," line
  256-258). This is honestly disclosed, not hidden, so it is not a FAIL by
  itself, but it means the entire green test suite proves internal
  consistency with the package's own assumptions about API shape, not
  agreement with the real Google APIs. See "Residual doubt" below.
- **E2/Q6 hypotheses, honestly flagged**: `"resource-manager-project-creation-limit"`
  (quota-exceeded reason) and the key-creation-disabled message substring are
  both explicitly marked in `docs/research-findings.md:176-202` as
  "corroborated from secondary sources... not a fixture captured from a live
  403" and "hypothesis, verify against a real fixture before shipping." The
  code's behavior matches what the findings doc says it's doing (message/
  constraint-substring match, not blind trust in a specific reason string),
  so this is a disclosed, not silent, gap — reported here per the audit's
  instruction to weight E2 carefully, not because the code contradicts the
  research.
- **One reason string has no citation at all**: the fixture
  `error-key-creation-disabled.json` sets `"reason": "IAM_PROJECT_ORGANIZATION_POLICY_VIOLATION"`.
  This exact string does not appear anywhere in `docs/research-findings.md`
  (`grep` evidence below) — it was invented for the fixture. Low practical
  risk because the production matcher (`ContainsKeyCreationDisabledMarker`,
  `ExceptionMapper.cs:88-89`) never reads `reason` for this case, only a
  message substring — but it is exactly the failure mode E2 warns about:
  a plausible-looking constant with no source.
- **D9/#9, partial**: `ProjectsClient.ListAsync` and `AppsClient.List{Android,Ios,Web}Async`
  genuinely loop on a page token (`do { ... } while (!string.IsNullOrEmpty(pageToken))`,
  confirmed by reading `ProjectsClient.cs:85-102` and `AppsClient.cs:136-150`,
  and proven by a test asserting 2 HTTP calls for 2 pages). `ServiceAccountsClient.ListKeysAsync`
  (`ServiceAccountsClient.cs:56-77`) makes exactly one call and never checks
  for a next page — but this matches the real API: IAM's
  `ListServiceAccountKeysResponse` (confirmed via reflection during the
  build) has no `NextPageToken` field at all, so there is nothing to
  paginate. Reported as PARTIAL rather than rounded to PASS per the audit's
  own instruction, since literally "fetches one page and returns" is true of
  this one method.
- **D1/#16, partial**: 429 retry is proven by call-count assertion
  (`ManagementApiTransportTests.cs:19-32`, asserts `handler.Requests.Count == 2`).
  503 retry is implemented (`ManagementApiTransport.cs:178`,
  `IsRetryable` checks `HttpStatusCode.ServiceUnavailable`) but has **zero**
  test coverage — no fixture or test ever sends a 503.
- **D2/#17, partial**: the happy-path poll-until-done is proven
  (`OperationPollerTests.cs`). The timeout/give-up path
  (`OperationPoller.cs:45,65`, `_deadline`/`"Timed out after..."`) has no test
  at all.
- **Untested billing-link path**: `ProjectsClient.CreateAsync` correctly
  *skips* `LinkBillingAsync` without throwing when `BillingAccount` is empty
  (proven: the happy-path test supplies no billing account and asserts
  exactly 4 HTTP calls — a 5th billing call would have starved the fake
  handler's queue and failed the test). But no test ever supplies a
  `BillingAccount` and asserts `CloudbillingService.Projects.UpdateBillingInfo`
  was actually called — `grep -n "BillingAccount" tests/**/*.cs` returns
  nothing outside the model itself.
- **Untested negative idempotency path**: `ProjectsClient.CreateOrReuseCloudProjectAsync`
  (`ProjectsClient.cs:138-165`) has a real branch for "409 on create, but the
  project isn't the caller's" (`TryGetOwnCloudProjectAsync` returns false →
  rethrow). No test exercises this; only the "it is the caller's project"
  branch is tested. A regression that always treated any 409 as "ours" would
  not be caught.
- **B6/FirebaseAdmin, literal-vs-intended**: `FirebaseAdmin` **is** referenced
  in `src/Firebase.Management/Firebase.Management.csproj:22`. Read literally,
  the audit's B6/#1 check ("FirebaseAdmin is not referenced") is a FAIL. But
  `docs/BRIEF.md`'s own Dependency Policy section explicitly carves out
  exactly this: *"The one permitted runtime helper is `FirebaseAppRegistry`...
  Roughly 40 lines"* — and `FirebaseAppRegistry.GetApp` (`FirebaseAppRegistry.cs:40-45`)
  returns a bare `FirebaseApp` without wrapping any of its members, matching
  that carve-out exactly. Reported as PASS-against-the-actual-constraint,
  FAIL-against-the-literal-checklist-text — both readings given so the
  reader can judge; not silently rounded either way.
- **H2, package metadata**: id, version, authors, description, license
  expression, and README are all set (`Firebase.Management.csproj:11-18`).
  No `RepositoryUrl`/`PackageProjectUrl` is set — there is no git remote
  configured on this local repository to point at, so this is an honest gap,
  not a fabricated field.
- **F3, git ordering — NOT VERIFIABLE**: `git log --oneline --all` shows
  exactly **one** commit for the entire repository (evidence below). There is
  no incremental history to check "research before code" ordering against.
  Would need either a real incremental commit history or contemporaneous
  timestamped artifacts (neither exists) to verify this.

## Full results

| # | Check | Verdict | Evidence |
|---|---|---|---|
| A1 | Release build, zero warnings | **PASS** | `dotnet build -c Release --no-incremental` → `Build succeeded. 0 Warning(s) 0 Error(s)` |
| A2 | Tests pass | **PASS** | `dotnet test` → `Passed! - Failed: 0, Passed: 21, Skipped: 0, Total: 21` |
| A3 | Tests pass with network blocked | **PASS** (with caveat) | Re-ran with `HTTPS_PROXY=http://127.0.0.1:1 HTTP_PROXY=http://127.0.0.1:1 ALL_PROXY=http://127.0.0.1:1 dotnet test` → identical `Passed! ... Total: 21`, same ~4s duration. This session has no admin rights (`whoami /groups` shows no elevated group; a firewall rule add failed silently), so a true OS-level network cutoff could not be attempted — the dead-proxy method is the strongest available substitute. Supporting evidence: `grep -rn "new HttpClient(" tests/` shows all 20 occurrences construct `HttpClient` with the fake handler, none bare. |
| A4 | Package builds | **PASS** | `dotnet pack -c Release` → `Successfully created package '...\Firebase.Management.0.1.0.nupkg'`; `ls` confirms the file (53,203 bytes) |
| A5 | Target framework is netstandard2.0 | **PASS** | `Firebase.Management.csproj:4`: single `<TargetFramework>netstandard2.0</TargetFramework>`, no multi-targeting |
| B1 | No URLs outside the transport | **PASS** | `grep -rn "https://" src/ --include=*.cs` → all 4 hits in `Internal/ManagementApiTransport.cs` (lines 33/36/39/42); zero elsewhere, including doc comments |
| B2 | No raw REST outside the transport | **PARTIAL** | `grep -rn "HttpClient\|HttpRequestMessage\|SendAsync" src/` also hits `Internal/InjectedHttpClientFactory.cs` and a `new HttpClient()` in `FirebaseManagementClient.cs:61`. Named gap: `InjectedHttpClientFactory.cs` constructs/clones `HttpRequestMessage` and calls `SendAsync`, but only as generic handler-forwarding plumbing (no URL, no endpoint path, no JSON schema knowledge) to bridge the generated Google.Apis clients onto the same injected `HttpClient` — it is not a second REST client. `FirebaseManagementClient.cs:61`'s `new HttpClient()` is the public convenience constructor's default, not inside the transport. Reported literally per the check's own grep, with the distinction spelled out rather than silently passed. |
| B3 | HttpClient constructor-injected | **PASS** | `ManagementApiTransport.cs:58-62`: sole constructor `ManagementApiTransport(HttpClient httpClient, GoogleCredential credential)`, assigns directly; no `new HttpClient()` anywhere in the class |
| B4 | No `Operation` in public surface | **PASS** | `grep -rn "public .*Operation" src/` hits only inside `Internal/Operation.cs` and `Internal/OperationPoller.cs`; both classes are `internal sealed` (`Operation.cs:16`, `OperationPoller.cs:18`), so C# accessibility caps their `public` members at assembly-internal |
| B5 | No `Google.Apis.*` type in public surface | **PASS** | Every constructor/field typed with a `Google.Apis.*` service (`ProjectsClient`, `ServiceAccountsClient`, `AppsClient`, `AppDistributionClient`) is `internal` (grep evidence: `internal ProjectsClient(...)`, `internal ServiceAccountsClient(...)`, etc.); `GoogleCredential` is the sole, brief-mandated exception (constraint 2) |
| B6 | FirebaseAdmin not referenced | **PARTIAL / context-dependent** | `Firebase.Management.csproj:22` references `FirebaseAdmin 3.6.0` directly. See "Non-blocking findings" — `docs/BRIEF.md` explicitly permits this for `FirebaseAppRegistry` alone, and `GetApp` returns a bare `FirebaseApp` without wrapping its members. |
| C1 | `[JsonIgnore]` on key properties | **PASS** | `ServiceAccountKey.cs:36`: `[JsonIgnore] public string PrivateKeyJson`. It's the only key-bearing type (`grep -rln "PrivateKey\|privateKey" src/` — one hit besides the client that produces it); `ServiceAccountKeyMetadata` deliberately carries no key material by design |
| C2 | `ToString()` never prints the key | **PASS** | `ServiceAccountKey.cs:40`: `ToString()` interpolates only `Email`/`KeyName` and the literal text `<redacted>` |
| C3 | No logging call can receive a key | **PASS** | `grep -rn "Console.Write\|ILogger\|Debug.Write\|Trace." src/` — zero hits in any `.cs` file; only hits are in binary `.pdb`/build-cache artifacts (assembly metadata strings, not our code) |
| C4 | Exception messages can't carry key material | **PASS** | Read every `throw`/`.Message` in `ServiceAccountsClient.cs` and `ExceptionMapper.cs`/`OperationPoller.cs` (full listing captured this session): all messages are built from `ex.Error.Message`/`ex.Message` (Google's own *failure* description) or static text with `projectId`/attempt counts — never from `ServiceAccountKey`/`PrivateKeyJson`. A failed `keys.create` call cannot echo key data because the API never generates it on failure. |
| D1 | Retry on 429/503 with call-count proof | **PARTIAL** | 429: **PASS**, `ManagementApiTransportTests.cs:19-32` asserts `handler.Requests.Count == 2`, and the exhaustion test's 5-fixture queue implicitly proves the cap (a 6th attempt would throw a different, unhandled exception type and fail the test). 503: implemented (`ManagementApiTransport.cs:178`) but **zero tests** reference `ServiceUnavailable`/`503` (`grep` confirms) |
| D2 | Poll until done + timeout | **PARTIAL** | Happy path: **PASS** (`OperationPollerTests.PollJsonOperationAsync_PollsUntilDone_ThenReturnsTypedResult`). Timeout/give-up: implemented (`OperationPoller.cs:45,65`) but **no test** exercises it |
| D3 | `CreateAsync` idempotent | **PASS** | `ProjectsClientTests.CreateAsync_ExistingProjectId_IsIdempotentAndDoesNotThrow` — 409-then-get-succeeds fixture sequence, asserts the returned project, no `Assert.Throws` (an uncaught exception would fail the test). Negative branch (409 genuinely not-ours) is untested — see non-blocking findings. |
| D4 | Service account provisioning idempotent | **PASS** | `ServiceAccountsClientTests.ProvisionAsync_ExistingServiceAccount_ReusesIt` |
| D5 | App creation idempotent | **PASS** | `AppsClientTests.CreateAndroidAsync_ExistingPackageName_ReturnsExistingApp` |
| D6 | etag conflict on `setIamPolicy` retried | **FAIL** (success path proven, exhaustion path broken) | Retry-then-succeed: proven, `ServiceAccountsClientTests.ProvisionAsync_RetriesSetIamPolicyOnEtagConflict_ThenSucceeds` asserts exactly 6 requests. But see Blocking defect #1: on exhaustion, the same 409 is mislabeled `ProjectIdUnavailableException` and the dedicated "gave up" message is dead code — untested and, on inspection, actually wrong. |
| D7 | `FirebaseProject`/`AndroidApp` carry `ProjectNumber`; upload doesn't ask for it | **PASS** | `FirebaseProject.cs:21` (`ProjectNumber`), `AndroidApp.cs` (`ProjectNumber` + computed `AppDistributionResourceName`), `AppDistributionClient.UploadAsync(AndroidApp app, ...)` takes only the app object (`AppDistributionClient.cs:44-50`) |
| D8 | `CancellationToken` on every public async method | **PASS** | Enumerated every `public` member in `ProjectsClient`, `AppsClient`, `ServiceAccountsClient`, `AppDistributionClient`, `FirebaseManagementClient` via `grep -n "public "` — every async method has a `CancellationToken` parameter (required or `= default`); none missing |
| D9 | Lists return `IAsyncEnumerable<T>`, paginate internally | **PARTIAL** | `ProjectsClient.ListAsync` and `AppsClient.List{Android,Ios,Web}Async` genuinely loop on `pageToken` (read + proven by test with `handler.Requests.Count == 2` across 2 pages). `ServiceAccountsClient.ListKeysAsync` makes exactly one call — matches the real IAM API shape (no `NextPageToken` field exists on `ListServiceAccountKeysResponse`, confirmed via reflection during build), but is literally "fetch one page and return." |
| E1 | Four exception types, common base | **PASS** | All three (`ProjectQuotaExceededException`, `ProjectIdUnavailableException`, `ServiceAccountKeyCreationDisabledException`) declared `: FirebaseManagementException`, which is `: Exception` and carries `StatusCode`/`Reason` |
| E2 | Reason strings trace to findings | **PARTIAL** | `HttpStatusCode.Conflict` branch (`ExceptionMapper.cs:59-62`) doesn't check `reason`/`status` at all — see Blocking defect #1. Quota/key-disabled matching is honestly flagged in the findings as an unverified hypothesis, matches what the code actually does (message/substring, not blind reason-string trust). One fixture (`error-key-creation-disabled.json`'s `"reason": "IAM_PROJECT_ORGANIZATION_POLICY_VIOLATION"`) has no citation anywhere in the findings — invented, though not load-bearing in production code. |
| E3 | Test replaying the real error payload for each | **PASS** (with F6 caveat) | All four fixture-driven scenarios (quota/429, key-disabled/403, id-taken/409, etag/409) have a passing test; none of the underlying fixtures were captured from a real API response (see F6) |
| F1 | Findings answers every Milestone 0 question | **PASS** | `grep -n "^### Q" docs/research-findings.md` shows Q1–Q12 all present and substantively answered |
| F2 | Every finding cites source + date | **PASS** | Full read of `docs/research-findings.md`: every section cites "checked 2026-09-05" (or an explicit alternate date) and a named source; open items (Q6 quota/key-disabled reasons, Q7, the Service Usage path) are explicitly flagged as unverified rather than silently presented as fact |
| F3 | Three project-ending questions answered before code, per git history | **NOT VERIFIABLE** | `git log --oneline --all` → exactly **one** commit for the whole repository. No incremental history exists to check ordering against. |
| F4 | Every URL in the transport traces to a findings source | **PARTIAL** | `firebase.googleapis.com/v1beta1`, `firebaseappdistribution.googleapis.com/v1` (+ `/upload/v1`) all trace directly to `docs/research-findings.md` Q2/Q3 tables. `serviceusage.googleapis.com/v1/projects/{id}/services:batchEnable`'s specific *path* traces only to the findings doc's own admission that it is "not separately re-verified beyond the brief's assumed shape" — the host is confirmed, the exact path is an inherited, disclosed assumption, not an independently confirmed one. |
| F5 | Contradictions with brief recorded, not silently resolved | **PARTIAL** | The three contradictions the findings doc does record (Operation-shape simplification, upload protocol, reason-string uncertainty) are genuinely recorded. The one real code/brief-adjacent issue found in this audit — the 409-handling conflation in `ExceptionMapper`/`ServiceAccountsClient` — is **not** mentioned anywhere in the findings doc; it's an implementation defect discovered by this audit, not a documented brief deviation, so it doesn't cleanly fall under F5, but it is exactly the kind of gap F5 exists to catch and nothing flagged it. |
| F6 | Fixtures came from real responses | **FAIL** (disclosed, not hidden — see note) | Literally: no. Every fixture is hand-authored from discovery-doc schemas, not captured from a live call; `docs/research-findings.md:256-258` says so explicitly, so this isn't a concealed defect — but the check asks whether fixtures came from real responses, and they didn't, so FAIL is the honest single verdict. Spot-checking 3 files against the doc's own "Fixtures captured" section also surfaced Blocking defect #3: 2 of 5 named files don't exist on disk, and 9 of 15 actual fixture files aren't mentioned in that section at all. See "Residual doubt." |
| G1 | No orchestration/state/job runner | **PASS** | `grep -rni "class.*Repository\|class.*Store\|class.*Queue\|class.*JobRunner\|SqliteConnection\|SqlConnection\|System.Data" src/` → zero hits |
| G2 | No CLI project | **PASS** | `find . -iname "*.csproj"` → only the library and its test project |
| G3 | No Firestore/RTDB/Hosting provisioning | **PASS** | `grep -rni "firestore\|realtimedatabase\|rtdb\|hosting" src/` → one hit, a doc comment on `FirebaseAppRegistry` explicitly stating it does *not* provision these, only names them as runtime SDK examples |
| G4 | Public API matches brief's example | **PASS** | Compiled `docs/BRIEF.md`'s exact "Target public API" code block, unmodified, against the built library in a throwaway console project — `dotnet build` → `Build succeeded, 0 Errors` |
| H1 | XML doc on every public member | **PASS** | Removed the `CS1591` suppression from `Firebase.Management.csproj`, rebuilt (`dotnet build src/Firebase.Management -c Release`) → `0 Warning(s) 0 Error(s)` — no missing-doc warnings surfaced anywhere |
| H2 | Package metadata filled in | **PARTIAL** | Id/version/authors/description/license/readme present (`csproj:11-18`); no `RepositoryUrl`/`PackageProjectUrl` (no git remote configured on this local repo) |
| H3 | README quickstart references real symbols | **PASS** | Compiled `README.md`'s quickstart verbatim (including `FirebaseAppRegistry`) against the built library in a throwaway project → `Build succeeded, 0 Errors` |

## Residual doubt

Every check above passed or was resolved with cited evidence, but the parts
of this report I'd trust *least* if I had to bet on where a real defect is
still hiding:

1. **The whole test suite rests on hand-authored fixtures, never on a byte
   captured from a live Google API call.** The research is honest about this,
   and the *shapes* were built from live discovery documents (themselves
   verified this session), but a discovery document describes the schema, not
   every real-world quirk (extra fields, actual error message wording,
   ordering of `bindings` in a real IAM policy, etc.). A genuinely different
   real response — especially for the three "hypothesis, not verified" items
   the findings doc itself flags (quota-exceeded reason string, key-disabled
   reason string, the Service Usage `batchEnable` path shape) — could still
   break the mapper in production despite 21/21 green.
2. **The `Google.Apis.*` bridge (`InjectedHttpClientFactory`) is the least
   battle-tested piece of plumbing in the package**, precisely because it's
   novel (not a documented Google.Apis pattern) and only exercised by this
   package's own tests. The request-cloning fix found during this same
   implementation effort is exactly the kind of subtlety this class of code
   tends to hide; the fact that this audit found the etag-conflict mislabeling
   bug *next to it* (same 409-handling machinery) rather than *inside* it is
   somewhat reassuring, but not proof there's nothing else in there.
3. **Any behavior only reachable after a real quota/policy/error condition
   from Google is entirely unverified against production** — 429/503 retry
   cap, quota-exceeded, key-creation-disabled — all correct by construction
   and unit-tested against invented data, none confirmed against a real
   Google response in this session or (per the findings doc) in the original
   research pass either.
