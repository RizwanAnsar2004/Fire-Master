# Test Cases — Firebase.Management (NuGet id `fire_master`)

**Run:** `.system-tester/2026-09-06_01-06-47/`
**Scope:** whole package (`src/Firebase.Management`) — all four clients
(`Projects`, `Apps`, `ServiceAccounts`, `AppDistribution`), the shared
transport/poller/exception-mapping plumbing, `FirebaseAppRegistry`, and every
public model/exception type.
**Environment:** unit-level only, per explicit user choice. No live Google
Cloud calls, no real credentials, no real project/service-account/key
creation. All cases execute against the existing fake-`HttpMessageHandler`
harness (`tests/Firebase.Management.Tests/TestSupport/FakeHttpMessageHandler.cs`).
**System type:** Library / SDK (`references/system-types.md`) whose only I/O
is outbound HTTP to Google Cloud APIs — evidenced by `*.csproj` exporting no
entry point, only a public class surface (`FirebaseManagementClient` +
sub-clients), consumed via `PackageReference`/`dotnet add package`.

## Out of scope / not covered

- Any live call to `firebase.googleapis.com`, `firebaseappdistribution.googleapis.com`,
  `cloudresourcemanager.googleapis.com`, `cloudbilling.googleapis.com`, or
  `iam.googleapis.com` — explicitly excluded by the user's environment choice.
- UI (none exists — library has no entry point or rendered surface).
- Database (none — the library holds no state of its own by design).
- Real performance/load testing (no live endpoint to load; see Phase 11).
- Firestore/RTDB/Hosting provisioning, a CLI, orchestration/job-runner
  behavior — all explicitly out of scope per `docs/BRIEF.md`'s Non-goals, and
  confirmed absent from the codebase during the prior audit
  (`docs/verification-report.md`, checks G1–G3).
- Anything requiring a real Google org (e.g. genuinely observing
  `iam.disableServiceAccountKeyCreation` enforcement) — flagged `NOT VERIFIABLE`
  in the prior audit for the same reason; unchanged here.

---

## Phase 1–3 summary (Discovery / Flow mapping / Risk)

| Module | Purpose | Key dependency | Risk |
|---|---|---|---|
| `Internal.ManagementApiTransport` | Hand-written REST calls (Firebase Management, App Distribution, Service Usage): auth header, retry, error mapping | Injected `HttpClient` | **High** — every other client depends on this |
| `Internal.OperationPoller` | Generic long-running-operation polling, shared by every client | `ManagementApiTransport` / generated clients | **High** — same reason |
| `Internal.ExceptionMapper` | Maps HTTP/Google errors to typed exceptions | — | **High** — was the site of a real bug this run re-verifies the fix for |
| `Internal.InjectedHttpClientFactory` | Bridges generated Google.Apis clients onto the same injected `HttpClient` | `Google.Apis.Http` | **High** — novel, non-standard use of the Google.Apis SDK |
| `Projects.ProjectsClient` | Create/get/list/delete Firebase projects | Resource Manager (generated), Cloud Billing (generated), transport (raw) | **High** — irreversible, quota-limited, idempotency-critical |
| `Apps.AppsClient` | Register Android/iOS/Web apps, download config | transport (raw) | **Medium** |
| `ServiceAccounts.ServiceAccountsClient` | Provision service accounts + keys, rotate keys | IAM (generated), Resource Manager (generated) | **High** — handles private key material |
| `AppDistribution.AppDistributionClient` | Upload builds, set notes, distribute | transport (raw, custom upload protocol) | **Medium** |
| `FirebaseAppRegistry` | Cache one `FirebaseApp` per project id | `FirebaseAdmin` | **Low** — thin, ~25 lines |
| Models/Exceptions | DTOs, typed exceptions | — | **Medium** — secret-handling (`ServiceAccountKey`) is High |

Flows: happy-path project creation → app registration → config download →
service-account provisioning → build upload, all idempotent-retryable; plus
each module's independent error/edge/security paths below.

---

## Phase 5 — Positive

| ID | Module | Feature | Priority | Preconditions | Steps | Expected Result |
|---|---|---|---|---|---|---|
| TC-POS-001 | Transport | GET success | Critical | Fake handler queues 200+JSON | Call `ManagementApiTransport.GetAsync<T>` | Deserialized `T` returned; 1 request sent | *(exists: `ManagementApiTransportTests`)* |
| TC-POS-002 | Transport | POST with body success | Critical | as above | `PostAsync<T>` with a body | Body serialized as JSON, `Content-Type: application/json`, response deserialized | **new** |
| TC-POS-003 | Transport | PATCH success | High | as above | `PatchAsync<T>` | HTTP method is literally `PATCH` | **new** |
| TC-POS-004 | Transport | DELETE success, empty body | High | 200 with empty body queued | `DeleteAsync` | Completes without throwing on empty response body | **new** |
| TC-POS-005 | Transport | Upload with custom headers | Critical | 200 queued | `UploadAsync` with `X-Goog-Upload-*` headers dict | Headers attached verbatim; body sent as `ByteArrayContent` | *(exists: `AppDistributionClientTests`)* |
| TC-POS-006 | Poller | Poll pending → done | Critical | 2 responses queued | `PollJsonOperationAsync` | Returns typed result after 2 polls | *(exists)* |
| TC-POS-007 | Poller | Already-done initial operation | High | — | Pass a `done:true` operation directly | Zero extra HTTP calls | *(exists)* |
| TC-POS-008 | Projects | `CreateAsync` full happy path, no billing | Critical | 4 responses queued | Call with no `BillingAccount` | 4 calls total, billing step skipped, `FirebaseProject` with `ProjectNumber` returned | *(exists)* |
| TC-POS-009 | Projects | `CreateAsync` with billing account | Critical | 5 responses queued | Call with `BillingAccount` set | Billing call is request #3, between create/poll and batchEnable | *(exists, added this session)* |
| TC-POS-010 | Projects | `GetAsync` | High | 1 response queued | `GetAsync("acme-prod", ct)` | Returns `FirebaseProject` | **new** |
| TC-POS-011 | Projects | `ListAsync` single page | High | 1 page, no `nextPageToken` | Enumerate | All items yielded, exactly 1 HTTP call | **new** |
| TC-POS-012 | Projects | `ListAsync` multi-page | Critical | 2 pages queued | Enumerate | Items from both pages, in order, exactly 2 calls | *(exists)* |
| TC-POS-013 | Projects | `DeleteAsync` polls to done | High | pending→done queued | `DeleteAsync` | Completes, 2 calls | *(exists)* |
| TC-POS-014 | Apps | `CreateAndroidAsync` happy path | Critical | 1 done-operation queued | Call | `AndroidApp` returned with `ProjectNumber` parsed from `AppId` | *(exists)* |
| TC-POS-015 | Apps | `CreateIosAsync` happy path | High | analogous fixture | Call | `IosApp` returned with `ProjectNumber` populated | **new** (no existing test for iOS create) |
| TC-POS-016 | Apps | `CreateWebAsync` happy path | Medium | analogous fixture | Call | `WebApp` returned | **new** (no existing test) |
| TC-POS-017 | Apps | `ListAndroidAsync`/`ListIosAsync`/`ListWebAsync` multi-page | Medium | 2 pages each | Enumerate each | Pagination works for all three, not just Android | **new** (only Android pagination is directly tested; List helper is shared generic code, but no test exercises iOS/Web through their own public methods) |
| TC-POS-018 | Apps | `GetConfigAsync` for iOS/Web | Medium | config fixture | Call each overload | Correct base64 decode for all three platforms, not just Android | **new** (only Android `GetConfigAsync` is tested) |
| TC-POS-019 | ServiceAccounts | `ProvisionAsync` happy path (no conflicts) | Critical | create+policy+key queued | Call | `ServiceAccountKey` returned with decoded `PrivateKeyJson` | *(exists, via the etag-retry test's non-conflict half is implied but no dedicated "clean happy path" test exists)* |
| TC-POS-020 | ServiceAccounts | `ListKeysAsync` returns metadata, no key material | High | keys-list fixture | Enumerate | `ServiceAccountKeyMetadata` items, no private key field exists on the type at all | **new** |
| TC-POS-021 | ServiceAccounts | `DeleteKeyAsync` | Medium | 200 queued | Call | Completes | **new** |
| TC-POS-022 | AppDistribution | Upload, no notes/groups | Critical | upload-done fixture | Call with only required args | Exactly 1 HTTP call (upload only; notes/distribute skipped) | **new** (existing test always supplies notes+groups in the "full" case, or neither in the protocol-check case — worth an explicit assertion that omitting both skips exactly those 2 calls) |
| TC-POS-023 | AppDistribution | Upload with notes only (no groups) | Medium | upload+patch fixtures | Call with `notes` set, `groups` omitted | 2 calls: upload, then PATCH; no `:distribute` call | **new** |
| TC-POS-024 | AppDistribution | Upload for `IosApp` | Medium | upload-done fixture | Call `UploadAsync(IosApp, ...)` | Same behavior as Android overload | **new** (only the `AndroidApp` overload is tested) |
| TC-POS-025 | FirebaseAppRegistry | `GetApp` caches per project id | High | valid fake credential factory | Call `GetApp("p1")` twice | Same `FirebaseApp` instance both times (cache hit, no duplicate `FirebaseApp.Create`) | **new** — registry has zero test coverage today |
| TC-POS-026 | FirebaseAppRegistry | `GetApp` for two different project ids | Medium | as above | Call with `"p1"`, `"p2"` | Two distinct `FirebaseApp` instances, both retrievable independently | **new** |
| TC-POS-027 | Models | `ServiceAccountKey.ToString()` never contains key | Critical | — | Construct with a fake `PrivateKeyJson`, call `.ToString()` | Output contains `<redacted>`, never the fake key text | *(exists)* |

## Phase 6 — Negative

| ID | Module | Feature | Priority | Steps | Expected Result |
|---|---|---|---|---|---|
| TC-NEG-001 | Transport | 5xx exhausts retries | Critical | Queue 5× 503 | Throws after exactly 5 attempts | *(exists, added this session for 503; 429 variant pre-existing)* |
| TC-NEG-002 | Transport | 400 Bad Request | High | Queue a 400 with an arbitrary body | `ExceptionMapper` has **no explicit branch for 400** — falls through to the generic `FirebaseManagementException`. Confirm this is deliberate (it is: 400 is a caller-input error, no typed exception is warranted) and that `StatusCode`/`Reason` are still populated correctly | **new** — 400 is completely untested today |
| TC-NEG-003 | Transport | Malformed (non-JSON) error body | Medium | Queue a 500 with a plain-text body, e.g. an upstream proxy error page | `ExceptionMapper.FromResponse` catches the `JsonException` internally and falls back to the raw body as the message, without throwing a *second*, masking exception | **new** |
| TC-NEG-004 | Transport | Empty error body | Medium | Queue a 500 with zero-length body | Message defaults to `"Request failed with status 500."`, no `NullReferenceException` | **new** |
| TC-NEG-005 | Projects | `CreateAsync(null, ct)` | High | Pass `request: null` | Throws `ArgumentNullException` | *(exists — verified by reading code; confirm there's an explicit test, not just inspection)* |
| TC-NEG-006 | Projects | `CreateAsync` with empty `ProjectId` | High | `new CreateProjectRequest { ProjectId = "" }` | Throws `ArgumentException` | **new** (code path exists, no test) |
| TC-NEG-007 | Projects | `GetAsync(null, ct)` | Medium | Pass `projectId: null` | **No guard exists.** Currently would build a URL like `".../projects/"` (empty segment) or throw an unhandled `ArgumentNullException` from string interpolation of a null — need to observe actual behavior and decide if it's acceptable | **new — gap, see Findings** |
| TC-NEG-008 | Apps | `CreateAndroidAsync` with null `packageName` | Medium | Pass `packageName: null` | **No guard exists** — request body would serialize `"packageName": null`; behavior depends entirely on what the fake/real API does with it, not on package-level validation | **new — gap** |
| TC-NEG-009 | ServiceAccounts | `ProvisionAsync` with `roles: null` | Medium | Pass `roles: null` | Confirmed by reading code: treated as empty list, `GrantProjectRolesAsync` returns immediately without calling `getIamPolicy`/`setIamPolicy` at all, key is still minted with **no roles granted**. Confirm this silent success is the intended contract, not a footgun | **new** |
| TC-NEG-010 | ServiceAccounts | `ProvisionAsync` with `roles: []` (empty, not null) | Low | Pass an empty array | Same as above — explicit empty vs. null should behave identically | **new** |
| TC-NEG-011 | AppDistribution | `UploadAsync` with a nonexistent file path | High | Pass a path that doesn't exist on disk | `File.ReadAllBytes` throws a raw `System.IO.FileNotFoundException` — **not** a package-specific exception type, so callers catching `FirebaseManagementException` won't catch this | **new — gap, see Findings** |
| TC-NEG-012 | ExceptionMapper | 409 `ABORTED` maps to base exception, not `ProjectIdUnavailableException` | Critical | Queue a 409 with `status: "ABORTED"` directly through the transport (bypassing the service-account retry loop) | Returns/throws `FirebaseManagementException`, explicitly **not** `ProjectIdUnavailableException` | **new** — direct transport-level regression test for the fix applied this session (existing coverage is only via the full `ServiceAccountsClient` retry-exhaustion path; a transport-level test isolates the mapper itself) |
| TC-NEG-013 | ServiceAccounts | Etag conflict exhausted (every attempt conflicts) | Critical | 1 create + 5×(getPolicy+conflict) queued | Throws `FirebaseManagementException` containing "after 5 attempts", explicitly not `ProjectIdUnavailableException`; exactly 11 requests | *(exists, added this session — this is the regression test for Blocking defect #1)* |
| TC-NEG-014 | ServiceAccounts | `CreateOrReuseServiceAccountAsync` — 409 but not the caller's SA | Medium | Queue 409 on create, then a non-2xx (e.g. 403) on the reuse `Get` | Should surface a typed exception rather than silently pretending reuse succeeded | **new** — the SA-level analogue of the project-level "genuine conflict" test added this session; not yet mirrored here |
| TC-NEG-015 | Apps | `CreateAndroidAsync` — 409 but app truly isn't found on reuse-list | Medium | Queue 409 on create, then a 200 empty-list on the reuse list-and-search | Original exception (`ProjectIdUnavailableException`) is rethrown rather than swallowed | *(exists — implicit in the current implementation's `if (existing == null) { throw; }`, but no test exercises the "search finds nothing" branch specifically)* |

## Phase 7 — Edge

| ID | Module | Feature | Priority | Steps | Expected Result |
|---|---|---|---|---|---|
| TC-EDGE-001 | Poller | Poll interval vs. cancellation | High | Start a poll against a never-finishing operation, cancel the `CancellationToken` mid-poll | `OperationCanceledException` propagates promptly rather than waiting out the full timeout | **new** |
| TC-EDGE-002 | Poller | Timeout boundary — finishes exactly at the deadline | Low | Contrive an operation that becomes `done:true` on the poll issued right at the timeout instant | Documented as a known race (real-clock timing); not practical to assert deterministically — record as `NOT PRACTICAL TO AUTOMATE`, note in report | **new** |
| TC-EDGE-003 | Projects | `ListAsync` — 1000+ items across many pages | Medium | 3+ pages queued | All items surfaced in order, pagination doesn't stop early or loop infinitely | **new** (only 2-page case exists) |
| TC-EDGE-004 | Projects | `ListAsync` — server returns `"results": null` (field present but null, not absent) | Low | Craft that exact JSON | No `NullReferenceException` (code already does `page.Results ?? new List<>()`) | **new** |
| TC-EDGE-005 | Apps | Package name / bundle id with unicode or unusual characters | Low | e.g. `"com.acme.日本"` | Value round-trips through the URL/JSON without corruption (no manual escaping is done on path segments today — confirm whether that's a real gap for ids containing `/` or `?`) | **new — gap, see Findings** |
| TC-EDGE-006 | ServiceAccounts | `accountId` at the boundary (5, 6, 30, 31 chars) | Low | No client-side length validation exists | Confirm the package does not falsely reject valid lengths (it can't, since it does no validation) and does not silently truncate | **new** |
| TC-EDGE-007 | Transport | Concurrent calls sharing one `ManagementApiTransport`/one `HttpClient` | High | Fire N concurrent `GetAsync` calls against one transport instance | No shared mutable state corruption (the class has no per-call mutable fields besides the injected `HttpClient`/credential and a single `Random` — `System.Random` is **not thread-safe**, is this a real race?) | **new — gap, see Findings** |
| TC-EDGE-008 | AppDistribution | Binary file of 0 bytes | Low | Empty file at the given path | Uploads a zero-length body; confirm no exception is thrown client-side before the API gets a chance to reject it | **new** |
| TC-EDGE-009 | AppIdParsing | App id with fewer than 2 colon-segments | Low | `"malformed"` (no colons) | `ExtractProjectNumber` returns `""` rather than throwing an `IndexOutOfRangeException` | **new** — direct unit test for a small pure function that currently has no dedicated test |

## Phase 8 — Security

| ID | Module | Feature | Priority | Steps | Expected Result |
|---|---|---|---|---|---|
| TC-SEC-001 | Secrets | `ServiceAccountKey` never serializes `PrivateKeyJson` via `JsonConvert.SerializeObject` | Critical | Serialize a populated instance | `PrivateKeyJson` absent from the JSON output | **new** — `[JsonIgnore]` is read in code (verified in the prior audit) but never exercised by an actual serialization call in a test |
| TC-SEC-002 | Secrets | No logging call anywhere can receive a key object | Critical | Static analysis | `grep -rn "Console.Write\|ILogger\|Debug.Write\|Trace." src/` — zero hits in `.cs` files | *(verified in the prior audit; re-run as part of this pass, see evidence)* |
| TC-SEC-003 | Secrets | Exception messages never echo key material | Critical | Trigger a failure from `CreateKeyAsync` | Exception message contains only Google's own failure description, never `PrivateKeyData`/`PrivateKeyJson` | *(verified by code reading in the prior audit — no dedicated runtime test exists that actually triggers this failure and inspects the message)* |
| TC-SEC-004 | Auth | Credential is never accepted as a raw string/path anywhere in the public API | High | Enumerate every public constructor/method signature | Only `GoogleCredential` object accepted; `AppDistribution.UploadAsync`'s `binaryPath` is the sole `string` "path"-shaped parameter, and it isn't credential material | *(verified in prior audit)* |
| TC-SEC-005 | Transport | Bearer token never appears in an exception message or thrown object | High | Trigger a 401/403 and inspect the resulting exception | Only the response body's parsed message/reason appear; the `Authorization` header value is never captured into any exception | **new** |
| TC-SEC-006 | Input | JSON/header injection via `binaryPath`'s filename | Medium | A filename containing `"` or CRLF, e.g. `evil".apk\r\nX-Injected: 1` | `X-Goog-Upload-File-Name` is `Uri.EscapeDataString`-encoded before being set — confirm this actually neutralizes header-injection characters | **new** |

## Phase 9 — API (per public method, contract-level)

For each public async method: input validation, return/throw semantics,
cancellation propagation. Table below records **only the gaps** beyond what
Phases 5–8 already cover; every method not listed here has no additional
contract-level case beyond its positive/negative/security rows above.

| ID | Module.Method | Gap |
|---|---|---|
| TC-API-001 | All list methods | Confirm `CancellationToken.None`/omitted default doesn't accidentally suppress iteration (i.e. the default-valued `CancellationToken cancellationToken = default` parameters actually get threaded into every HTTP call inside the iterator, not dropped) | **new** |
| TC-API-002 | `AppsClient.GetConfigAsync` (all 3 overloads) | Confirm overload resolution picks the correct one at compile time when called with each of `AndroidApp`/`IosApp`/`WebApp` — a C#-level sanity check, not a runtime behavior | **new** |
| TC-API-003 | `ServiceAccountsClient.ProvisionAsync` | Confirm the returned `ServiceAccountKey.KeyName` is usable directly as input to `DeleteKeyAsync` without transformation (documented contract, not yet asserted end-to-end in one test) | **new** |

## Phase 10 — Database

N/A — this package holds no database or persisted state of its own by
design (`docs/BRIEF.md` Non-goals: "no state persistence").

## Phase 11 — Performance

Planning only; `prod-safe: skip` for all — there is no live endpoint to load,
and the user's environment choice excludes live calls entirely this run.

| ID | Feature | Note |
|---|---|---|
| TC-PERF-001 | `ListAsync` over a very large number of pages (1000s) | Only measurable meaningfully against a real API or a purpose-built huge fake-page-count harness; flag as a candidate for a future dedicated perf pass, not this run. `prod-safe: skip` |
| TC-PERF-002 | Concurrent `FirebaseManagementClient` usage under load | Same — needs a real or realistically-scaled fake backend to be meaningful. `prod-safe: skip` |

## Phase 12 — Regression

| ID | Feature | Why it's a regression risk |
|---|---|---|
| TC-REG-001 | The etag-conflict/409 exception-mapping fix (this session) | Directly re-run TC-NEG-012 and TC-NEG-013 every future change to `ExceptionMapper` or the IAM policy retry loop — this is exactly the kind of change that silently regressed once already |
| TC-REG-002 | All 26 existing tests in `tests/Firebase.Management.Tests` | Full existing suite, re-run as the regression baseline for this pass |
| TC-REG-003 | `InjectedHttpClientFactory`'s request-cloning fix | The generated-client bridge crashed with "message already sent" before this fix; any change to `HttpClientForwardingHandler`/`InjectedHttpClientFactory` must re-prove this against at least one generated-client retry scenario |

---

## Findings surfaced during planning (not yet executed — see TEST_SUMMARY.md)

1. **Several public methods accept `null`/empty strings with no guard** (TC-NEG-007, TC-NEG-008,
   and by extension most single-string-argument methods across `AppsClient`/`ServiceAccountsClient`).
   Not necessarily wrong for a thin API wrapper, but currently undocumented and untested — the
   actual failure mode (URL malformation vs. `NullReferenceException` vs. a clean Google 400) is
   unverified.
2. **`AppDistribution.UploadAsync` surfaces a raw `System.IO.FileNotFoundException`** for a missing
   file (TC-NEG-011) rather than a package-typed exception — inconsistent with every other failure
   mode in the package being a `FirebaseManagementException` subtype.
3. **`ManagementApiTransport`'s `_jitter` field is a single `System.Random` instance shared across
   all calls** (TC-EDGE-007). `System.Random` is documented as not thread-safe. A
   `FirebaseManagementClient` (and therefore one transport) shared across concurrent requests —
   the normal, recommended usage pattern for a singleton client — could theoretically corrupt
   `Random`'s internal state under concurrent retry-backoff calculations. Needs a concurrency test
   to determine if this is theoretical or observable.
4. **No test actually calls `JsonConvert.SerializeObject` on a `ServiceAccountKey`** (TC-SEC-001).
   The `[JsonIgnore]` attribute's presence was verified by reading the source in the prior audit,
   but never exercised by a real serialization round-trip in a test — the attribute could in
   principle be silently defeated by a serializer setting that isn't in play today (e.g. a custom
   contract resolver) without any test noticing.
