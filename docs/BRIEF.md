# Agent brief: build the `Firebase.Management` NuGet package

> **Read this first.** This brief was written from documentation and general
> knowledge, not from verified API calls. Treat it as a starting hypothesis,
> not as ground truth. Where any source you find contradicts it, the source
> wins and you record the contradiction. Milestone 0 exists to verify this
> document before you implement it.

## Mission

Build a .NET library that lets one credential provision and manage many Firebase
projects. No such package exists — `FirebaseAdmin` is runtime-only and cannot
create projects, mint keys, or upload builds. You are building the missing
management layer.

Deliverable: a packable `netstandard2.0` library plus unit tests, published as
`Firebase.Management`.

## Non-goals — do not build these

- Do NOT wrap or re-implement `FirebaseAdmin`. Runtime operations (Auth users,
  FCM, Firestore) are out of scope.
- Do NOT build orchestration, state persistence, or a resumable job runner.
  Consumers own their own storage.
- Do NOT add Firestore / RTDB / Hosting provisioning in v1.
- Do NOT accept file paths or raw key strings in the public API.
- Do NOT write a CLI yet.

## Dependency policy

The "do not wrap" rule above applies to `FirebaseAdmin` only. The distinction:

| Situation | Action | Example |
|---|---|---|
| No .NET client exists | Write the REST calls yourself | Firebase Management, App Distribution |
| A client exists, management concern | Depend on it | `Google.Apis.CloudResourceManager.v3`, `Iam.v1`, `CloudBilling.v1` |
| A client exists, runtime concern | Leave it alone entirely | `FirebaseAdmin` |

Depending on `Google.Apis.*` is composition, not wrapping — those are the only
clients for those APIs, and re-implementing them means hand-writing auth
refresh, pagination and retry for three more services. But no `Google.Apis`
type may appear in this package's public surface; map to your own DTOs.

`FirebaseAdmin` is excluded because it operates on a different plane (runtime,
single-project) and already works. Wrapping it gains nothing and pins every
consumer to whatever version this package references, blocking their upgrades.

The one permitted runtime helper is `FirebaseAppRegistry`: a cache returning a
`FirebaseApp` per project id, built from that project's stored key. It returns
`FirebaseApp` instances; it does not wrap their methods. Roughly 40 lines.

## Hard constraints

1. Target `netstandard2.0`. No exceptions.
2. The public API accepts `GoogleCredential` only — never a path, never a JSON
   string. Consumers may be on ADC, metadata server, or Workload Identity.
3. `ManagementApiTransport` is the ONLY file containing raw REST calls or URLs.
   The Firebase Management API is `v1beta1` and will break; changes must touch
   one file.
4. `HttpClient` is constructor-injected into the transport. This is what makes
   the package testable without network access.
5. No public method ever exposes a Google `Operation`. Polling is internal.
   Every public method returns a finished, typed resource.
6. Every public async method takes a `CancellationToken`.
7. List operations return `IAsyncEnumerable<T>` with pagination handled inside.
8. Any type carrying private key material must have `[JsonIgnore]` on the key
   property and a `ToString()` override that never prints it. A leaked key in a
   consumer's logs kills the package.

## Packages to use

- `Google.Apis.Auth` — credentials
- `Google.Apis.CloudResourceManager.v3` — project create, delete, IAM policy
- `Google.Apis.CloudBilling.v1` — billing link
- `Google.Apis.Iam.v1` — service accounts and keys

Firebase Management (`firebase.googleapis.com`) and App Distribution
(`firebaseappdistribution.googleapis.com`) have no usable generated client.
Those go through `HttpClient` in the transport.

## Structure

```
src/Firebase.Management/
  FirebaseManagementClient.cs
  Projects/ProjectsClient.cs
  Apps/AppsClient.cs
  ServiceAccounts/ServiceAccountsClient.cs
  AppDistribution/AppDistributionClient.cs
  Internal/OperationPoller.cs
  Internal/ManagementApiTransport.cs
  Models/
  Exceptions/
tests/Firebase.Management.Tests/
  Fixtures/            <- recorded JSON responses
```

## Target public API

Consumers should learn only this:

```csharp
var firebase = new FirebaseManagementClient(
    GoogleCredential.FromFile("provisioner.json"));

FirebaseProject project = await firebase.Projects.CreateAsync(new CreateProjectRequest {
    ProjectId      = "acme-prod",
    DisplayName    = "Acme",
    Organization   = "123456789",
    BillingAccount = "01ABCD-...",
}, ct);

AndroidApp app = await firebase.Apps.CreateAndroidAsync(
    project.ProjectId, "com.acme.app", "Acme Android", ct);

byte[] config = await firebase.Apps.GetConfigAsync(app, ct);

ServiceAccountKey key = await firebase.ServiceAccounts.ProvisionAsync(
    project.ProjectId, "app-admin", new[] { Roles.FirebaseSdkAdmin }, ct);

await firebase.AppDistribution.UploadAsync(
    app, "./app.apk", groups: new[] { "qa" }, notes: "build 42", ct);

await foreach (FirebaseProject p in firebase.Projects.ListAsync(ct)) { }
```

## Behaviour requirements

**`Projects.CreateAsync`** performs four API calls behind one method:
1. `POST cloudresourcemanager.googleapis.com/v3/projects` → poll operation
2. `PUT cloudbilling.googleapis.com/v1/projects/{id}/billingInfo` (skip if no
   billing account supplied; do not throw)
3. `POST serviceusage.googleapis.com/v1/projects/{id}/services:batchEnable`
   for `firebase.googleapis.com` and `firebaseappdistribution.googleapis.com`
   → poll
4. `POST firebase.googleapis.com/v1beta1/projects/{id}:addFirebase` → poll

The returned `FirebaseProject` MUST carry `ProjectNumber` as well as
`ProjectId`. App Distribution needs the number and nothing else surfaces it
cheaply.

**`Apps.CreateAndroidAsync`** returns an `AndroidApp` that internally carries
`ProjectNumber`, so `UploadAsync(app, ...)` never asks the consumer to know
about the id-versus-number distinction. This is a deliberate API affordance.

**`ServiceAccounts.ProvisionAsync`** is a three-step sequence:
1. `iam.projects.serviceAccounts.create`
2. `getIamPolicy` → append binding → `setIamPolicy`, retrying on 409 etag
   conflict with backoff (this is the annoying part; hiding it is core value)
3. `keys.create`, base64-decode `privateKeyData`

**Idempotency is required.** Project creation is irreversible and consumes a
scarce quota; every later step is retryable. So:
- `CreateAsync` on an existing project id returns the existing project rather
  than throwing.
- `ProvisionAsync` on an existing service account reuses it.
- `CreateAndroidAsync` with an existing package name returns the existing app.

This gives consumers resumability without the package owning any state.

**Retry policy** lives in the transport, not scattered per call. Exponential
backoff with jitter on 429 and 503. Cap attempts; surface the final failure.

## Typed exceptions

Parse the Google error payload and throw something catchable. At minimum:

- `ProjectQuotaExceededException`
- `ProjectIdUnavailableException` (409 on create — ids are globally unique)
- `ServiceAccountKeyCreationDisabledException` (the
  `iam.disableServiceAccountKeyCreation` org policy — expect this, name it)
- `FirebaseManagementException` as the base, carrying status code and the
  Google error `reason`.

## Testing

Unit tests use a fake `HttpMessageHandler` replaying JSON fixtures. No network
in CI, ever. Required fixtures:

- a pending `Operation`, then the same operation `done: true`
- a completed project create response
- a 429 followed by success (proves retry works)
- a 403 with the key-creation-disabled reason
- a 409 etag conflict on `setIamPolicy` followed by success

Integration tests against real Google endpoints go in a separate project, are
skipped unless an environment variable is set, and never run in CI. They
permanently consume project quota.

The Firebase Local Emulator Suite is NOT usable here — it emulates runtime
services only and has no management API. Do not attempt to test against it.

## Milestone 0 — research phase (do this first, before any code)

This brief was written from documentation and general knowledge. Parts of it
are wrong or stale. Your first job is to verify it, not implement it. Several
findings below can change the design, so writing code before this is finished
wastes work.

Deliverable: `docs/research-findings.md`, committed, structured as one section
per question below with the answer, the source, and the date you checked.

### Questions you must answer

**API surface**
1. Is the Firebase Management API still `v1beta1`, or has a `v1` shipped? If
   `v1` exists, use it and note which endpoints moved.
2. Exact host, path, and version for every endpoint in this brief. Cross-check
   each against the live discovery documents:
   `https://firebase.googleapis.com/$discovery/rest?version=v1beta1` and the
   equivalents for `firebaseappdistribution`, `cloudresourcemanager`,
   `serviceusage`, `cloudbilling`, `iam`.
3. The full App Distribution upload sequence: required `X-Goog-Upload-*`
   headers, whether it is a raw or resumable protocol, the response shape, and
   the exact ordering of upload → set release notes → distribute. This is the
   least documented part of the whole package.
4. Does `addFirebase` return `projectNumber` directly, or must it be read from
   the Resource Manager project resource? Confirm — the whole
   `AndroidApp`-carries-the-number design depends on it.
5. What is the real shape of a Google long-running `Operation` for each of the
   four services? They are not identical. Poll URLs differ by service.

**Error handling**
6. The exact `reason` strings and status codes Google returns for: project
   quota exhausted, project id taken, key creation blocked by org policy,
   etag conflict on `setIamPolicy`. Your typed exceptions must match these
   strings, so guessing is not acceptable.
7. Which of these endpoints return 429 versus 503 under load, and whether any
   send `Retry-After`.

**Packages**
8. Current stable versions of `Google.Apis.CloudResourceManager.v3`,
   `Google.Apis.Iam.v1`, `Google.Apis.CloudBilling.v1`, `Google.Apis.Auth`.
   Confirm each still supports `netstandard2.0` — if any dropped it, report
   before proceeding, because constraint 1 may have to change.
9. Search NuGet and GitHub for prior art: has anyone already built a Firebase
   management client for .NET? If something close exists, report it rather
   than duplicating the work.

**Constraints that can kill the design**
10. Current default project-creation quota behaviour and how increases are
    requested. Confirm deleted projects still count for 30 days.
11. Whether `iam.disableServiceAccountKeyCreation` is now enforced by default
    on new organisations. If it is, the per-project-key design needs replacing
    with Workload Identity Federation and the API surface changes.
12. Hard caps to encode as validation: keys per service account, service
    accounts per project, App Distribution tester and group limits, max binary
    size.

### Three questions that can end the project

Answer these first. Each one, answered badly, invalidates work you would
otherwise have already done:

- **Q11** — if key creation is now blocked by default on new organisations,
  the per-project-key design is dead and the entire public API changes shape
  around Workload Identity Federation instead.
- **Q8** — if any `Google.Apis.*` package has dropped `netstandard2.0`, hard
  constraint 1 has to move, and that decision is the user's to make, not yours.
- **Q9** — if a usable .NET Firebase management client already exists, the
  cheapest correct outcome is to report it and stop.

Report on these three before answering the rest.

### Sources, in order of trust

1. **`firebase-tools`** (github.com/firebase/firebase-tools, Apache-2.0,
   TypeScript) — calls these exact APIs and is tested against production daily.
   The most accurate source for anything undocumented. Read
   `src/appdistribution/`, `src/management/projects.ts`, `src/management/apps.ts`,
   `src/apiv2.ts`, `src/api.ts`. Note the commit you read.
2. **Live discovery documents** — machine-readable, always current, definitive
   for request and response schemas.
3. **Official Google docs** — good for concepts and quotas, sometimes stale on
   endpoint detail.
4. **`firebase-tools --debug`** — prints actual HTTP calls. If your sandbox
   allows running it, this captures real request/response pairs far faster than
   reading TypeScript. Best single source for question 3.
5. Blog posts and Stack Overflow — last resort, and only to find leads you then
   verify against 1–3.

### Rules

1. Read source as **specification, not as code to translate**. Extract URLs,
   methods, headers, schemas, status codes, intervals. Do not port their
   implementation — that creates a licensing question on a package you intend
   to publish.
2. Save every real response you find as a JSON fixture in
   `tests/Firebase.Management.Tests/Fixtures/`. These become the unit tests, so
   this work is not overhead.
3. **Where a source contradicts this brief, the source wins.** Record the
   contradiction explicitly in the findings document.
4. Date every finding. A reader six months from now needs to know how stale it is.
5. If questions 8, 11 or 12 come back in a way that breaks a hard constraint,
   **stop and report before writing code**. Do not silently redesign.

Checkpoint: `docs/research-findings.md` exists, every question above has an
answer with a source, and any contradictions with this brief are flagged.

## Build order

Do not build breadth-first. `OperationPoller` and `ManagementApiTransport` are
used by every other method, so a design error there propagates everywhere.

**Milestone 1 — foundations**
```
dotnet new sln -n Firebase.Management
dotnet new classlib -f netstandard2.0 -o src/Firebase.Management
dotnet new xunit -o tests/Firebase.Management.Tests
dotnet sln add src/Firebase.Management tests/Firebase.Management.Tests
dotnet add tests/Firebase.Management.Tests reference src/Firebase.Management
```
Implement `ManagementApiTransport` (injected `HttpClient`, auth header, retry,
error parsing to typed exceptions) and `OperationPoller`. Write the fake
handler and the fixture tests for both.

Checkpoint: `dotnet test` green, with a test proving retry-on-429 and a test
proving poll-until-done.

**Milestone 2 — one full vertical slice**
Implement `Projects.CreateAsync` end to end, including the idempotent
existing-project path, plus `Projects.ListAsync` and `Projects.DeleteAsync`.

Checkpoint: `dotnet test` green. Every other client is a variation on this
pattern — do not proceed until it is clean.

**Milestone 3 — apps**
`Apps.CreateAndroidAsync`, `CreateIosAsync`, `CreateWebAsync`, `GetConfigAsync`,
`ListAsync`.

**Milestone 4 — service accounts**
`ServiceAccounts.ProvisionAsync` with the etag retry loop, plus `ListKeysAsync`
and `DeleteKeyAsync` (consumers need these for rotation — note the hard cap of
10 keys per service account).

**Milestone 5 — app distribution**
`UploadAsync` using the `/upload/` host and project *number*, then PATCH release
notes, then `:distribute` to tester groups.

Build this from your Milestone 0 findings on the upload sequence, not from
this brief. The description above is the shape, not the specification — header
names, upload protocol and the operation response must come from research.

**Milestone 6 — packaging**
Fill in package metadata, XML doc comments on every public member, a README
with the quickstart above.
```
dotnet pack -c Release
```

## Definition of done

- `dotnet build -c Release` produces zero warnings.
- `dotnet test` passes with no network access available.
- `dotnet pack -c Release` produces a `.nupkg`.
- Every public member has an XML doc comment.
- Grep the source: no URL string outside `ManagementApiTransport.cs`.
- Grep the source: no `Console.WriteLine` or logging call that could receive a
  key object.

## Report back after each milestone

State which milestone completed, what the checkpoint command output was, and
any place where the real API behaviour differed from this brief. Do not skip
ahead to a later milestone if an earlier checkpoint is red.
