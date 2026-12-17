# Firebase.Management

A .NET (`netstandard2.0`) library that lets one credential provision and manage
**many** Firebase projects: create projects, register apps, mint service
account keys, and upload builds to App Distribution. `FirebaseAdmin` is
runtime-only and single-project — it cannot do any of this. `Firebase.Management`
is the missing management layer that sits next to it, not on top of it.

> This is an independent, community project. It is not affiliated with,
> endorsed by, or supported by Google or Firebase. "Firebase" and "Google
> Cloud" are trademarks of Google LLC.

## Install

```
dotnet add package FireMaster.Management
```

The package ID is `FireMaster.Management`; the C# namespace you write
`using` against is `Firebase.Management`.

## Quickstart

```csharp
using Firebase.Management;
using Firebase.Management.Models;
using Google.Apis.Auth.OAuth2;

var firebase = new FirebaseManagementClient(
    GoogleCredential.FromFile("provisioner.json"));

FirebaseProject project = await firebase.Projects.CreateAsync(new CreateProjectRequest
{
    ProjectId      = "acme-prod",
    DisplayName    = "Acme",
    Organization   = "123456789",
    BillingAccount = "01ABCD-234567-89EFAB",
}, cancellationToken);

AndroidApp app = await firebase.Apps.CreateAndroidAsync(
    project.ProjectId, "com.acme.app", "Acme Android", cancellationToken);

byte[] config = await firebase.Apps.GetConfigAsync(app, cancellationToken);

ServiceAccountKey key = await firebase.ServiceAccounts.ProvisionAsync(
    project.ProjectId, "app-admin", new[] { Roles.FirebaseSdkAdmin }, cancellationToken);

await firebase.AppDistribution.UploadAsync(
    app, "./app.apk",
    groups: new[] { "qa" },
    emails: new[] { "tester@example.com" },
    notes: "build 42",
    cancellationToken: cancellationToken);

// A project this credential created is visible only to the credential itself — make people Firebase admins
// of it. Per-person outcome (Added / AlreadyAdmin / Refused + why); one address that is not a Google account
// does not stop the others. Bare emails become user:…; nothing is written when everyone already is an admin.
IReadOnlyList<AdminGrantResult> admins = await firebase.Projects.AddFirebaseAdminsAsync(
    project.ProjectId, new[] { "admin@example.com", "store-owner@example.com" }, cancellationToken);

// Any other role, all-or-nothing:
await firebase.Projects.GrantRoleAsync(project.ProjectId, Roles.FirebaseViewer, new[] { "group:team@example.com" }, cancellationToken);

await foreach (FirebaseProject p in firebase.Projects.ListAsync(cancellationToken))
{
    // ...
}
```

`GoogleCredential` is the only credential type this package ever accepts —
never a file path or a raw key string in any other form. Use whatever
`GoogleCredential` factory fits your environment: a key file, Application
Default Credentials, the GCE/GKE metadata server, or Workload Identity
Federation.

## What this is not

- Not a wrapper around `FirebaseAdmin`. Runtime operations (Auth users, FCM,
  Firestore) are out of scope — use `FirebaseAdmin` for those, on a project
  obtained via `FirebaseAppRegistry` (below) if you're juggling several.
- Not an orchestrator. Project creation is idempotent (`CreateAsync` on an
  existing project id returns the existing project instead of throwing, and
  the same goes for service accounts and apps), so callers can safely retry
  after a partial failure, but this package holds no state of its own —
  consumers own their own storage.
- Not a CLI.

## Security

This package can create Google Cloud projects, mint service account keys, and
grant IAM roles. Whatever credential you hand it can do the same, so treat it
like an admin credential.

- **Give the provisioning credential only the roles it needs.** For example,
  `roles/resourcemanager.projectCreator` on one folder or organization, and
  `roles/billing.user` on one billing account. Don't use an Owner credential.
  Prefer Workload Identity Federation or the metadata server over a key file
  for the provisioner itself.
- **Store the keys it mints like passwords.** `ServiceAccounts.ProvisionAsync`
  returns a long-lived private key. Put it in a secret manager or encrypted
  storage. Never commit it, log it, or send it to a client app. Delete keys
  you no longer use.
- **Expect key creation to be blocked in newer organizations.** Organizations
  created on or after 2024-05-03 enforce `iam.disableServiceAccountKeyCreation`
  by default. When that happens, `ProvisionAsync` throws
  `ServiceAccountKeyCreationDisabledException` (see below) rather than failing
  silently.
- **Check who you grant roles to.** `AddFirebaseAdminsAsync` and
  `GrantRoleAsync` give real access to the project. Validate any email
  addresses that come from user input before passing them in.

Found a security problem in this package? Please report it privately through
GitHub's "Report a vulnerability" on the
[repository's Security tab](https://github.com/RizwanAnsar2004/Fire-Master/security)
instead of opening a public issue.

## `FirebaseAppRegistry`

The one permitted bridge to `FirebaseAdmin`: a small cache that returns one
`FirebaseApp` per project id, built from that project's credential, so a
multi-tenant consumer doesn't have to write that plumbing itself. It hands
back a plain `FirebaseApp` — it never wraps or re-exposes `FirebaseApp`'s own
methods, so it doesn't pin you to a `FirebaseAdmin` version beyond whatever you
already reference.

```csharp
var registry = new FirebaseAppRegistry(projectId => LoadStoredCredential(projectId));
FirebaseApp app = registry.GetApp("acme-prod");
// app.* — regular FirebaseAdmin usage from here.
```

## Design notes

- Every public async method takes a `CancellationToken`; every list operation
  returns `IAsyncEnumerable<T>` with pagination handled internally.
- No public method ever returns a Google long-running `Operation` — polling
  happens inside the package; every public method returns a finished, typed
  resource.
- Google's own .NET support for this is scattered across separate low-level,
  generated clients, one per API: Cloud Resource Manager, Cloud Billing, IAM,
  Firebase Management, App Distribution. Each has its own long-running
  operations, error format and retry needs. This package puts them behind one
  client and one credential.
- `Google.Apis.CloudResourceManager.v3`, `Google.Apis.Iam.v1`, and
  `Google.Apis.CloudBilling.v1` are used internally, but none of their types
  appear in this package's public surface — everything is mapped to this
  package's own DTOs. The Firebase Management, App Distribution and Service
  Usage calls go through a small hand-written REST transport
  (`ManagementApiTransport`, internal) instead of Google's generated clients
  for those APIs — the only place in the codebase with a raw URL, so when
  any of those APIs changes, one file changes.
- `ServiceAccountKey` never serializes or prints its private key material
  (`[JsonIgnore]` + a `ToString()` override) — this package does not persist
  keys for you (see "What this is not"); read `PrivateKeyJson` explicitly and
  store it yourself.
- Retries (429/503, exponential backoff with jitter) live in the transport,
  not scattered per call. `ServiceAccounts.ProvisionAsync`'s IAM policy update
  additionally retries on the 409 etag conflict that read-modify-write IAM
  policy updates are prone to under concurrent writers.

See `docs/research-findings.md` for the live API research this package's
design is based on (hosts, versions, error shapes, quotas — dated, with
sources).

## Typed exceptions

`FirebaseManagementException` is the base type, carrying the HTTP status code
and Google's error `reason` where one could be parsed. More specific,
catchable exceptions:

- `ProjectQuotaExceededException` — project-creation quota exhausted.
- `ProjectIdUnavailableException` — the requested project id is taken (ids are
  globally unique across all of Google Cloud).
- `ProjectParentRequiredException` — Google refused to create a project with no
  parent. A service account can only create projects inside an organization or
  folder: set `CreateProjectRequest.Organization` (and `OrganizationIsFolder`) to
  one the credential holds `roles/resourcemanager.projectCreator` on.
- `CredentialRejectedException` — Google would not accept the credential at all:
  its token endpoint refused it (`invalid_grant: account not found` — a disabled
  or deleted service account; `Invalid JWT Signature` — a deleted or revoked key)
  or an API answered 401. Raised the same way from every client.
- `PermissionDeniedException` — authenticated, but missing a role (any other
  403). `Permission` names the missing IAM permission when Google says which.
- `ApiNotEnabledException` — an API the call needs is not enabled in the project
  the credential's requests are billed to (`SERVICE_DISABLED`).
- `MemberNotFoundException` — granting a role was refused because Google has no
  account for the member (an email address that is not a Google account).
- `MemberNotAllowedException` — granting a role was refused because the member is
  outside the organization's allowed domains (`iam.allowedPolicyMemberDomains`),
  typically a personal Gmail account.
- `ServiceAccountKeyCreationDisabledException` — the
  `iam.disableServiceAccountKeyCreation` organization policy is enforced for
  the target project (the default for organizations created on or after
  2024-05-03). Either have an org admin relax the constraint, or move that
  workload to Workload Identity Federation instead of per-project keys.

## Testing

Unit tests replay recorded JSON fixtures through a fake `HttpMessageHandler` —
no network access, ever, including for the generated Google.Apis clients
(they're routed through the same constructor-injected `HttpClient` as the
hand-written REST calls). There are no integration tests against real Google
endpoints in this repository yet; if added later, they belong in a separate
project, gated behind an explicit opt-in environment variable, and excluded
from CI — they would permanently consume real project quota (see
docs/research-findings.md, Q10).

## License

Licensed under the [Apache License, Version 2.0](LICENSE).
