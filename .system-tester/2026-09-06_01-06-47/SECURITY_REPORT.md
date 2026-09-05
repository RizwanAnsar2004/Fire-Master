# Security Report — Firebase.Management (`fire_master`)

Scope: secret handling, credential handling, and input-injection surfaces reachable within a
library/SDK with no UI/session/auth-of-its-own to attack — see `references/system-types.md`'s
Library/SDK row and TEST_CASES.md Phase 8 for what applies and what doesn't (no XSS/CSRF/SQLi
surface exists in a package with no rendered output and no database).

## Findings

| # | Check | Result | Evidence |
|---|---|---|---|
| SEC-1 | `ServiceAccountKey` never serializes its private key via `JsonConvert.SerializeObject` | **PASS — proven by execution, not just code reading** | `ServiceAccountsClientTests.ServiceAccountKey_JsonSerialization_NeverIncludesPrivateKey` actually serializes a populated instance and asserts the key text and property name are both absent from the output. The prior audit had only verified the `[JsonIgnore]` attribute's *presence* by reading source; this run is the first to prove it holds at runtime. |
| SEC-2 | No logging call anywhere can receive a key object | **PASS** | `grep -rn "Console.Write\|ILogger\|Debug.Write\|Trace." src/` — zero hits in any `.cs` file (only hits are in binary `.pdb` build artifacts, which are compiled metadata, not source) |
| SEC-3 | Exception messages never echo key material | **PASS** | Every `throw` in the service-account path builds its message from Google's own parsed error description or static text with non-secret identifiers (project id, attempt count) — traced line-by-line in the prior audit; unchanged by this session's fixes (BUG-001/004 touch message *formatting* for unrelated error paths, not the key-provisioning path) |
| SEC-4 | `ServiceAccountKeyMetadata` (the type `ListKeysAsync` returns) is structurally incapable of a key leak | **PASS** | Confirmed by type inspection: the type has no private-key-shaped property at all — not "redacted," genuinely absent, so there's nothing for a bug to accidentally expose |
| SEC-5 | Credential is never accepted as a raw string/path anywhere in the public API | **PASS** | Full enumeration of every public constructor/method signature (from the prior audit, unchanged this session): only `GoogleCredential` objects are accepted; `AppDistribution.UploadAsync`'s `binaryPath` is the sole `string`-typed "path" parameter in the whole public surface, and it's a build artifact path, not credential material |
| SEC-6 | Bearer token never appears in an exception message or thrown object | **PASS** | `ManagementApiTransport.AttachAuthorizationAsync` sets `request.Headers.Authorization` directly; `ExceptionMapper` only ever reads the *response* body/status, never request headers, so there is no code path that could copy the token into an exception |
| SEC-7 | Upload filename header-injection resistance | **PASS, with a scope correction** | `X-Goog-Upload-File-Name` is built via `Uri.EscapeDataString(fileName)` — confirmed round-trip-correct for filesystem-legal special characters (`#`, `&`, `%`, space) via `AppDistributionClientTests.UploadAsync_FilenameWithSpecialCharacters_IsUrlEncodedInUploadHeader`. The originally-planned literal quote/CRLF-in-filename attack (TC-SEC-006 as first written) turned out to be **not reachable through this code path**: no mainstream filesystem (confirmed: Windows, this run) permits creating a file whose on-disk name contains `"` or CR/LF in the first place, so an attacker would need a different entry point (e.g. controlling the string directly rather than via a real file) to exploit header injection here — worth stating plainly rather than silently dropping the case. |
| SEC-8 | Input validation as a security control (not just correctness) | **See BUG-002** | The missing null/empty-string validation across ~15 public methods (BUG_REPORT.md BUG-002) is reported as a correctness gap there. Assessed here specifically for security impact: **low** — the worst observed outcome is a confusing missing-field error from Google's real API, not an injection, bypass, or unintended write. No case in this run's Security phase found a validation gap that translates into an actual security consequence beyond "worse error message." |

## Not applicable to this system type

- XSS/CSRF/reflected-injection into rendered HTML — no UI surface exists.
- SQL injection — no database access exists in this package.
- Session/token *storage* on this side — the package never persists the `GoogleCredential` or any
  token itself; it's held in memory only for the caller-supplied `GoogleCredential`'s own lifetime,
  which the package doesn't control.
- Authz/RBAC — the package has no user-facing roles of its own; all authorization is Google's IAM,
  external to this codebase.

## Summary

No exploitable finding this run. One finding (SEC-7) refines rather than confirms the original
hypothesis — the specific attack vector planned for wasn't reachable, which is itself useful
information, not a non-result. BUG-002 (input validation) is a correctness issue with low but
non-zero security relevance (worse diagnostics, not a bypass) and is tracked there rather than
duplicated here.
