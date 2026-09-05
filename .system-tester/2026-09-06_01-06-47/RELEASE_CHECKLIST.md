# Release Checklist — Firebase.Management (`fire_master`) v0.1.0

**Note on "production" for a library**: there's no server to deploy — "launch"
here means "safe for a consumer to `dotnet add package fire_master` and rely
on in their own production system." Criteria are adapted accordingly.

## Go/No-Go criteria

| # | Criterion | Status | Evidence |
|---|---|---|---|
| 1 | All critical-priority test cases (Phases 5–8) pass | **Pending Stage 2** | — |
| 2 | No open Critical-severity defect | **1 open, believed fixed** | The 409-conflation bug (`docs/verification-report.md` Blocking defect #1) has a code fix + regression test (TC-NEG-013) already in the repo from the prior session, but per that report's own addendum, "no one who didn't write the fix has confirmed it" — Stage 2 of this run re-verifies it independently |
| 3 | Security checks (Phase 8) pass, esp. secret handling | **Pending Stage 2** | Prior audit verified by code reading; this run adds runtime-executed tests (TC-SEC-001, TC-SEC-005) |
| 4 | `dotnet build -c Release` — zero warnings | **PASS (as of last run)** | `docs/verification-report.md` A1; re-confirm in Stage 2 since code changed since |
| 5 | `dotnet test` passes, no network required | **PASS (26/26, as of last run)** | Re-confirm after any new cases are added as real tests |
| 6 | `dotnet pack -c Release` produces a valid `.nupkg` | **PASS** | `fire_master.0.1.0.nupkg` built successfully after the rename |
| 7 | Every public member has an XML doc comment | **PASS** | Verified via `CS1591` in the prior audit |
| 8 | README/integration guide quickstarts compile against the real library | **PASS** | Verified by actually compiling both in the prior audit |
| 9 | Input validation is either present or explicitly documented as absent | **FAIL — gap identified this run** | Most public methods outside `ProjectsClient.CreateAsync` have neither (see TEST_CASES.md Finding 1) |
| 10 | No BCL-raw (untyped) exceptions escape the public API | **FAIL — gap identified this run** | `File.ReadAllBytes` in `AppDistributionClient` (TEST_CASES.md Finding 2) |
| 11 | Thread-safety documented for the recommended singleton usage pattern | **UNKNOWN — flagged this run** | `System.Random` field in `ManagementApiTransport`; needs a concurrency test before this can be marked either way |
| 12 | Backup/rollback | **N/A** | Library, not a deployed service — consumers control their own version pinning via semver |
| 13 | Monitoring/observability | **N/A by design** | Package deliberately has zero logging calls (secret-safety requirement) — consumers instrument at their own call sites |
| 14 | Semver discipline for this and future releases | **Not yet applicable** | v0.1.0 is a pre-1.0 initial release; no prior version to break compatibility with yet |

## Go/No-Go recommendation (pre-Stage-2)

**Not yet gradable — this is the planning checklist.** Two of fourteen
criteria are already known-failing (9, 10) and one is unknown (11); the
remaining criteria depend on Stage 2 execution. A real GO/NO-GO recommendation
will be issued in `RELEASE_RECOMMENDATION.md` once Stage 2 runs, per the
skill's process — this checklist is not it.

---

## Post-Stage-2 outcome (addendum, not a rewrite of the above)

| # | Criterion | Updated status |
|---|---|---|
| 1 | Critical-priority cases pass | **PASS** — 61/65 planned cases executed as real tests, all green; 4 skipped/not-testable with reasons in TEST_EXECUTION_REPORT.md |
| 2 | No open Critical-severity defect | **PASS** — the 409-conflation bug is now independently re-verified (not just self-reported) via TC-NEG-012/013, both green under fresh execution this run |
| 3 | Security checks pass | **PASS** — see SECURITY_REPORT.md; secret-safety is now proven by an executing test (SEC-1), not code reading alone |
| 9 | Input validation present or documented | **PASS (fixed on request, after this checklist was first written)** — BUG-002 (BUG_REPORT.md) is now resolved: explicit guards added across all previously-unvalidated required parameters, with 18 dedicated regression tests |
| 10 | No BCL-raw exceptions escape the public API | **PASS** — BUG-003 fixed this run |
| 11 | Thread-safety of the singleton pattern | **PASS** — BUG-004 (shared `Random`) fixed this run, though see BUG_REPORT.md's note on the limits of the test evidence for this one specifically |

See `RELEASE_RECOMMENDATION.md` for the overall Go/No-Go call.
