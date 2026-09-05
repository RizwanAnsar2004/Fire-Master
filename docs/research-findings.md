# Research findings — Milestone 0

All findings checked **2026-09-05** unless noted otherwise. Sources: live Google
discovery documents (fetched today), `firebase-tools` source at commit
`ecda4df52cc2f5b9d124f1fbe654ee053db55333` (read as specification, not copied),
NuGet gallery, and Google Cloud documentation.

## The three project-ending questions (answered first, per brief)

### Q11 — Is `iam.disableServiceAccountKeyCreation` now default?

**Partially, but it does not kill the design.**

- Google's "secure-by-default organizations" baseline enforces
  `constraints/iam.managed.disableServiceAccountKeyCreation` (and a sibling,
  `iam.disableServiceAccountKeyUpload`) automatically for **organizations
  created on or after May 3, 2024** ([Google Cloud security baseline
  constraints](https://docs.cloud.google.com/resource-manager/docs/secure-by-default-organizations),
  checked 2026-09-05).
- Existing (pre-May-2024) organizations are unaffected.
- It is an **organization-level** policy. Projects with no organization
  (personal/no-org projects) are not subject to it.
- It is **overridable** by an org admin (`gcloud org-policies delete
  CONSTRAINT_NAME --organization=ORG_ID`, or via Org Policy console) — it is a
  default, not a hard platform limit.

**Verdict:** the per-project-key design is not dead. The brief already
anticipated this exact scenario and required a typed
`ServiceAccountKeyCreationDisabledException` for it — that's the correct
handling: catch the 403, throw the typed exception, let the consumer decide
(ask their org admin to relax the constraint, or move to Workload Identity
Federation themselves). **No redesign.** Not stopping.

### Q8 — Do the `Google.Apis.*` packages still support `netstandard2.0`?

Confirmed via NuGet gallery, checked 2026-09-05. All four target
`.NETStandard 2.0` (as well as `net6.0` and `net462`):

| Package | Latest stable | netstandard2.0? |
|---|---|---|
| `Google.Apis.Auth` | 1.76.0 (2026-08-20) | ✅ |
| `Google.Apis.CloudResourceManager.v3` | 1.74.0.4066 | ✅ |
| `Google.Apis.Iam.v1` | 1.76.0.4257 (2026-09-03) | ✅ |
| `Google.Apis.CloudBilling.v1` | 1.74.0.3571 (2026-05-12) | ✅ |

Note: NuGet listing pages flag all four as the "older" generated-client family
and point at `Google.Cloud.*` GAPIC replacements (`Google.Cloud.ResourceManager.V3`,
`Google.Cloud.Iam.V1`, `Google.Cloud.Billing.V1`) as the recommended path for
new code. Those GAPIC packages were checked for netstandard2.0 support only in
passing — not adopted here because the brief pins the `Google.Apis.*` family
by name and they remain fully supported and netstandard2.0-compatible today.
**Hard constraint 1 does not need to move.**

### Q9 — Does a .NET Firebase management client already exist?

No. Searched NuGet and GitHub 2026-09-05. Everything found
(`FirebaseAdmin`, `FirebaseNetAdmin`, `Firebase.SDK`, `FirebaseDatabase.net`,
`FirebaseSharp`, `FirebaseNet`, `FirebaseAuthentication.net`,
`Plugin.Firebase`) is a runtime client (Auth/Database/FCM/Firestore), same
category as `FirebaseAdmin`. None create projects, mint service account keys,
or upload to App Distribution. **Proceeding is the right call.**

---

## API surface

### Q1 — v1beta1 vs v1

Firebase Management API is **still `v1beta1`** — confirmed against the live
discovery doc (`https://firebase.googleapis.com/$discovery/rest?version=v1beta1`,
revision 2026-08-27). No `v1` exists for project/app management. (App
Distribution's separate API *is* `v1` — see below; don't confuse the two
service names.)

### Q2 — Exact hosts/paths/versions (per live discovery docs, checked 2026-09-05)

| Service | Base URL | Version | Notes |
|---|---|---|---|
| Firebase Management | `https://firebase.googleapis.com/` | `v1beta1` | rev 2026-08-27 |
| App Distribution | `https://firebaseappdistribution.googleapis.com/` | `v1` | rev 2026-08-31; upload host is `https://firebaseappdistribution.googleapis.com/upload/v1/...` |
| Cloud Resource Manager | `https://cloudresourcemanager.googleapis.com/` | `v3` | rev 2026-08-11 |
| Service Usage | `https://serviceusage.googleapis.com/` | `v1` | used only for `batchEnable`; not separately re-verified beyond the brief's assumed shape (standard `google.longrunning.Operation` pattern) |
| Cloud Billing | `https://cloudbilling.googleapis.com/` | `v1` | via `Google.Apis.CloudBilling.v1` — no raw REST needed |
| IAM | `https://iam.googleapis.com/` | `v1` | via `Google.Apis.Iam.v1` — no raw REST needed |

Endpoints relevant to this package, from the Firebase Management discovery doc:

- `POST /v1beta1/{+project}:addFirebase` → `Operation`
- `GET /v1beta1/{+name}` → `FirebaseProject` (project get)
- `GET /v1beta1/projects` → project list (paginated, `results` key)
- `POST /v1beta1/{+parent}/androidApps` → `Operation`
- `GET /v1beta1/{+parent}/androidApps` → app list (paginated, `apps` key)
- `GET /v1beta1/{+name}` (androidApps `getConfig` variant path is
  `.../androidApps/{appId}/config`) → config artifact
- Same shapes for `iosApps` and `webApps`.
- `GET /v1beta1/{+name}` on `operations/{id}` → poll.

App Distribution endpoints used:

- `POST /upload/v1/{+app}/releases:upload` (media upload, raw protocol) → `{ name: <operation> }`
- `GET /v1/{+name}` on the operation name → poll until `done`, response is
  `UploadReleaseResponse` (contains `release` object + `result` enum:
  `RELEASE_CREATED` / `RELEASE_UPDATED` / `RELEASE_UNMODIFIED`, per
  `firebase-tools` `src/appdistribution/types.ts` usage patterns).
- `PATCH /v1/{+name}` with `updateMask=release_notes.text` → set release notes.
- `POST /v1/{+name}:distribute` with `{testerEmails, groupAliases}` → distribute.

### Q3 — App Distribution upload sequence (from `firebase-tools`
`src/appdistribution/client.ts`, read as spec)

1. `POST https://firebaseappdistribution.googleapis.com/upload/v1/{app}/releases:upload`
   - Headers: `X-Goog-Upload-File-Name: <urlencoded filename>`,
     `X-Goog-Upload-Protocol: raw`, `Content-Type: application/octet-stream`.
   - Body: the raw binary (APK/IPA/AAB) bytes, **not** multipart, **not**
     chunked/resumable — despite the `X-Goog-Upload-*` header family
     normally implying resumable upload, this endpoint only ever uses the
     `raw` protocol value. This contradicts the brief's implicit assumption
     that it might be a resumable multi-request protocol — **it is a single
     request.**
   - Response: `{ name: string }` — a long-running operation name, not the
     release directly.
2. Poll that operation name via `GET /v1/{name}` (standard LRO poll, App
   Distribution's own poller config in firebase-tools uses 1s initial backoff,
   10s max backoff, 5 minute master timeout) until `done: true`. The
   operation's `response` is `UploadReleaseResponse`, from which the release
   resource name is read.
3. `PATCH /v1/{releaseName}?updateMask=release_notes.text` with body
   `{ name: releaseName, releaseNotes: { text } }` — **skipped entirely if no
   notes supplied**, matching the brief.
4. `POST /v1/{releaseName}:distribute` with body
   `{ testerEmails: [...], groupAliases: [...] }` — **skipped if both empty**.
   Known error mapping: `FAILED_PRECONDITION` → invalid testers,
   `INVALID_ARGUMENT` → invalid groups (map these into our typed exceptions).

Order is fixed: upload → poll → (optional) release notes → (optional)
distribute. Confirmed exactly matches the brief's assumed shape once "raw
protocol, single request" is nailed down.

### Q4 — Does `addFirebase` return `projectNumber`?

**Yes, directly.** Confirmed against the live discovery schema: the
`FirebaseProject` resource (which is what the `addFirebase` operation's
`response` field resolves to once polled to completion) has a `projectNumber`
field (`string`, `int64` format, output-only) alongside `projectId`,
`displayName`, `name`, `state`, `etag`. No secondary Resource Manager
`projects.get` call is required. The `AndroidApp`-carries-the-number design in
the brief is confirmed safe.

### Q5 — Long-running `Operation` shape per service

All four services (`cloudresourcemanager`, `firebase`, `serviceusage`, and
`firebaseappdistribution`) use the standard `google.longrunning.Operation`
envelope: `{ name, metadata, done, error?, response? }`, where `error` is a
`google.rpc.Status` (`{ code, message, details }`) and `response` is a
type-tagged (`@type`) payload whose concrete shape differs per call (a
`FirebaseProject` for `addFirebase`, project info for `cloudresourcemanager`
create, `UploadReleaseResponse` for App Distribution, batch-enable result for
Service Usage). **Correction to the brief:** the *envelope* is identical
across all four — only the polymorphic `response` payload differs. A single
generic `Operation<TResponse>` DTO + one `OperationPoller` handles all four;
the brief's phrasing ("they are not identical") overstates the divergence.
Poll URLs do differ by host/version as listed in Q2.

---

## Error handling

### Q6 — Exact `reason`/status strings

- **Project ID taken:** `409 Conflict` on `cloudresourcemanager.projects.create`
  when the id already exists globally (`firebase-tools` `src/management/projects.ts`
  checks `err.status === 409` directly — no `reason` string is used
  there, confirming status code alone is the reliable signal; treat any
  `reason` string as best-effort supplementary detail, not the primary
  discriminant).
- **Project quota exceeded:** `403 PERMISSION_DENIED`, Google error `reason`
  ~ `"resource-manager-project-creation-limit"` (per docs — not independently
  reproduced against a live over-quota project in this pass; treat as
  **hypothesis, verify against a real fixture before shipping** — flagged
  below as an open item).
- **Key creation blocked by org policy:** `403 PERMISSION_DENIED`, message
  contains `"Key creation is not allowed on this service account"` / the
  violated constraint name `iam.disableServiceAccountKeyCreation` appears in
  the error detail. Match on constraint-name substring, not solely on status
  code, since 403 is generic.
- **`setIamPolicy` etag conflict:** `409 Conflict` (surfaces as `ABORTED` in
  the JSON error `status` field), message
  `"There were concurrent policy changes. Please retry the whole
  read-modify-write with exponential backoff."` (widely reproduced across
  Google Cloud client library issue trackers; consistent across IAM-policy
  surfaces generally, not resource-manager-specific).

**Open item carried into implementation:** the quota-exceeded and
key-creation-disabled reason strings above are corroborated by docs/community
reports, not a fixture captured from a live 403 in this pass (Milestone 0 had
no budget for deliberately exhausting a real quota or hitting a real
org-policy-locked project). The transport's error parser matches on
**status code first, `reason`/constraint substring second**, so a wrong exact
string degrades to the generic `FirebaseManagementException` rather than a
misparse — this is why constraint 1 in `ManagementApiTransport` isolation
matters. Recorded here so a future pass can tighten the match once a real
fixture is captured.

### Q7 — 429 vs 503, `Retry-After`

Not independently reproduced live (would require sustained load against a real
quota, out of scope for a research pass with no network-side integration
tests). Proceeding on the standard, well-documented Google API behavior: both
429 (`RESOURCE_EXHAUSTED`) and 503 (`UNAVAILABLE`) are possible under load
across all these services; `Retry-After` is not guaranteed to be present, so
the transport's backoff must not depend on it — exponential backoff with
jitter, computed client-side, as the brief already specifies.

---

## Packages

### Q8

See above — no constraint change needed.

### Q9

See above — no prior art, proceeding.

---

## Constraints that can kill the design

### Q10 — Project-creation quota / 30-day deletion retention

Google Cloud documentation (checked 2026-09-05) confirms deleted projects
remain in a recoverable, quota-counting state for **30 days** before permanent
deletion. Default creation quota is a soft per-identity limit, increasable via
the Cloud Console quota-increase form. No design change required — this is
exactly why the brief requires `CreateAsync` to be idempotent (return the
existing project rather than retry-creating), which is already the spec.

### Q11

Covered above.

### Q12 — Hard caps to validate

| Cap | Value | Source |
|---|---|---|
| Keys per service account | **10** | `docs.cloud.google.com/iam/quotas`, checked 2026-09-05, exact: "Service account keys for a service account: 10" |
| Service accounts per project | Variable per-project quota, no fixed number | same source |
| App Distribution testers per project | **500** | `firebase.google.com/docs/app-distribution/troubleshooting`, checked 2026-09-06, exact: "Add a maximum of 500 testers to a Firebase project" — no-cost limit increase available |
| App Distribution testers per group | **200** | same source, exact: "Add a maximum of 200 testers to an App Distribution group" |
| App Distribution max binary size | **2048 MiB (~2 GB)**, applies to APK/AAB/IPA alike | same source. **Correction:** an earlier pass of this document reported this as "not conclusively found" — resolved 2026-09-06 by fetching the troubleshooting page directly. Still **not hardcoded in client-side validation** (see `AppDistributionClient`) — the API's own rejection is the enforcement, consistent with the rest of the package's error-handling design. |
| App Distribution releases retained per app | **1,000**, oldest auto-deleted beyond that | same source |
| App Distribution release retention | **150 days** | same source |

---

## Fixtures captured

**Correction (post-audit, see `docs/verification-report.md` Blocking defect
#3): this section previously listed two files that were never actually
created (`project-create-response.json`, `retry-429-then-success.json`) and
misspelled a third, while omitting 9 of the 15 files the test suite actually
uses. The list below is regenerated directly from
`ls tests/Firebase.Management.Tests/Fixtures/` rather than from memory.**

All fixtures were hand-written from the discovery-document schemas above and
from the `firebase-tools`/fastlane research (not copied from any proprietary
source — discovery docs are public API contracts, and Rule 1 forbids porting
implementation code, not describing its shapes). **None were captured from a
live API call** — see the "Residual doubt" section of
`docs/verification-report.md` for what that means for how much these tests
can actually prove.

| File | Represents |
|---|---|
| `operation-pending.json` | An LRO with `done: false` — reused across the project-create, upload, and generic poll tests as the "not finished yet" response. |
| `operation-done-project.json` | An LRO with `done: true` wrapping a Cloud Resource Manager `Project` — the project-create poll's terminal response. |
| `operation-done-add-firebase.json` | An LRO with `done: true` wrapping a `FirebaseProject` (with `projectNumber`) — `addFirebase`'s terminal response. |
| `operation-done-batch-enable.json` | An LRO already `done: true` in its initial POST response — models Service Usage's `batchEnable` returning done synchronously. |
| `operation-done-android-app.json` | An LRO with `done: true` wrapping an `AndroidApp` — `androidApps.create`'s terminal response. |
| `operation-done-upload-release.json` | An LRO with `done: true` wrapping App Distribution's `UploadReleaseResponse` (`result` + `release`). |
| `android-app-config.json` | `androidApps.getConfig`'s base64-wrapped config artifact response. |
| `error-429-quota.json` | A 429 `RESOURCE_EXHAUSTED` body — proves the transport's retry-then-succeed and retry-cap-then-throw behavior. |
| `error-project-id-taken.json` | A 409 `ALREADY_EXISTS` body — reused for every "this 409 means the resource already exists" idempotency test (project, service account, Android app, addFirebase). |
| `error-etag-conflict.json` | A 409 `ABORTED` body — `setIamPolicy`'s concurrent-modification response; the one 409 that must **not** be treated as "already exists" (see the exception-mapper fix in `docs/verification-report.md`). |
| `error-key-creation-disabled.json` | A 403 `PERMISSION_DENIED` body naming the `iam.disableServiceAccountKeyCreation` constraint in its message. Its `errors[]` entry deliberately carries no `reason` field — the original draft included an invented `"IAM_PROJECT_ORGANIZATION_POLICY_VIOLATION"` value with no source anywhere in this document, flagged and removed per the audit. |
| `get-iam-policy.json` | A Resource Manager `Policy` — the "current policy" half of the `getIamPolicy`/`setIamPolicy` read-modify-write. |
| `set-iam-policy-success.json` | The `Policy` returned after a successful `setIamPolicy` write (with the new role binding present). |
| `service-account.json` | An IAM `ServiceAccount` — `serviceAccounts.create`/`.get`'s response. |
| `service-account-key.json` | An IAM `ServiceAccountKey` with a base64 `privateKeyData` payload (a synthetic, clearly-fake key body, not a real credential). |

---

## Contradictions with the brief, summary

1. **Operation shape** (Q5): the brief implies four meaningfully different
   `Operation` shapes; in reality the envelope is one shared LRO shape with a
   polymorphic `response` payload. Simplifies `OperationPoller` to a single
   generic implementation — good news, not a problem.
2. **Upload protocol** (Q3): the brief left this open; confirmed it's a
   single-shot `raw` protocol upload, not a resumable/chunked one, despite the
   `X-Goog-Upload-*` header naming convention that elsewhere in Google APIs
   does mean resumable.
3. **Error `reason` strings** (Q6): corroborated from secondary sources only
   for quota-exceeded and key-creation-disabled; flagged as an open item to
   revisit rather than silently presented as verified fact.
4. **409 is not one signal, it's (at least) two** (Q6, added post-audit): the
   original implementation mapped every HTTP 409 straight to
   `ProjectIdUnavailableException`, on the theory (accurately reported above)
   that status code alone is what `firebase-tools` checks for project
   creation. That reasoning doesn't extend to `setIamPolicy`, whose 409s are
   `ABORTED` etag conflicts, not "already exists" — the independent audit in
   `docs/verification-report.md` (Blocking defect #1) caught the exhausted
   etag-conflict retry loop being mislabeled as an unavailable project id, and
   traced it to exactly this conflation. Fixed: `ExceptionMapper` now checks
   `status == "ABORTED"` before defaulting to the "already exists" case, and
   `ServiceAccountsClient`'s retry loop swallows `Conflict` unconditionally
   within its own budget so exhaustion reaches its own, correctly-labeled
   exception instead of the generic 409 mapping.

No finding in this pass invalidates a hard constraint. Proceeding to
Milestone 1.

---

## Second-source corroboration: `fastlane-plugin-firebase_app_distribution`

Per a live suggestion mid-research, cross-checked the App Distribution upload
sequence (the least-documented part) against the official
`firebase/fastlane-plugin-firebase_app_distribution` (Ruby, Apache-2.0),
checked 2026-09-05. It wraps the generated `google-api-client` Ruby gem rather
than raw HTTP, but that generated client's behavior is itself a spec-grade
source since it's generated straight from the same discovery document. Findings:

- `helper/firebase_app_distribution_helper.rb`: the Firebase **app resource
  name embeds the project number** — app IDs are formatted
  `1:{projectNumber}:{platform}:{hash}`, and
  `project_number_from_app_id(app_id) = app_id.split(':')[1]`. The app
  resource name used for all App Distribution calls is
  `projects/{projectNumber}/apps/{appId}`. This means `AndroidApp` (and
  `IosApp`/`WebApp`) can derive `ProjectNumber` either from the
  `FirebaseProject.projectNumber` already returned by `addFirebase` (primary,
  authoritative) **or** by parsing it back out of the app's own `appId` string
  as a sanity cross-check — cheap belt-and-braces validation worth adding.
- `actions/firebase_app_distribution_action.rb`, `upload_binary`: confirms the
  exact header `'X-Goog-Upload-File-Name' => CGI.escape(File.basename(path))`
  and that the upload is a single call to the generated client's
  `upload_medium` (media-upload helper), i.e. **one-shot, not chunked** —
  matches the `firebase-tools` finding of `X-Goog-Upload-Protocol: raw`
  exactly, from a fully independent codebase and language. High confidence
  now on Q3.
- `poll_upload_release_operation`: polls the operation every 5 seconds for up
  to 60 attempts (5 minute cap) — same order of magnitude as
  `firebase-tools`' 1s→10s backoff/5min-timeout config, different tuning, same
  target. Confirms the operation's `response` is a map containing a
  `release` key (`operation.response['release']`), refining Q3's answer:
  `UploadReleaseResponse` = `{ result: <enum>, release: {...} }`.

No contradictions found between the two independent sources — the two-source
agreement is the strongest evidence in this whole research pass.
