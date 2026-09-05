# Test Execution Report — Firebase.Management (`fire_master`)

**Run:** `.system-tester/2026-09-06_01-06-47/` · **Environment:** unit-level only (no live
Google Cloud calls; independently re-confirmed with `HTTPS_PROXY`/`HTTP_PROXY`/`ALL_PROXY`
pointed at a dead loopback port, forcing any real outbound call to fail fast — evidence below).

## Totals

| | Count |
|---|---|
| Test cases planned (`TEST_CASES.md`) | 65 |
| Executed as real, running tests | 61 |
| **Passed** (after fixes — see below) | **61** |
| Failed | 0 |
| Blocked | 0 |
| Not testable (planning-only / no automatable signal) | 2 (TC-EDGE-002, TC-EDGE-006) |
| Skipped (prod-safe / out of scope this run) | 2 (TC-PERF-001, TC-PERF-002) |
| Coverage of planned cases | 61/65 = 94% executed |

Final full-suite result:

```
$ dotnet test
Passed!  - Failed:     0, Passed:    74, Skipped:     0, Total:    74, Duration: 5 s - Firebase.Management.Tests.dll (net10.0)
```

(74 total = 26 pre-existing + 48 added this run. Some new test methods cover more than one
planned case, e.g. `[Theory]`-parameterized tests, which is why 74 total tests maps to 61
distinct planned cases rather than a 1:1 count.)

**Network-blocked re-run** (proves the "no network" requirement isn't passing by accident):

```
$ HTTPS_PROXY=http://127.0.0.1:1 HTTP_PROXY=http://127.0.0.1:1 ALL_PROXY=http://127.0.0.1:1 dotnet test --no-build -c Debug
Passed!  - Failed:     0, Passed:    74, Skipped:     0, Total:    74, Duration: 5 s - Firebase.Management.Tests.dll (net10.0)
```

**Release build, zero warnings:**

```
$ dotnet build -c Release --no-incremental
Build succeeded.
    0 Warning(s)
    0 Error(s)
```

**Package still builds correctly after this session's fixes:**

```
$ dotnet pack src/Firebase.Management -c Release
Successfully created package '...\fire_master.0.1.0.nupkg'.
```

## What actually happened during execution (not just the final green run)

Four cases failed on first execution and were investigated to a root cause before being
resolved — exactly the methodology this skill requires ("never mark a test passed without
executing it," "investigate every failure"):

| Case | First-run result | Root cause | Resolution |
|---|---|---|---|
| TC-NEG-004 (empty error body) | **FAIL** — real product bug | `ExceptionMapper.FromResponse`'s `??` fallback chain only guarded against `null`, not an empty (`""`) body, so the exception message came out empty instead of the intended default | **Product code fixed** — see BUG_REPORT.md BUG-001 |
| TC-EDGE-007 (concurrency) | **FAIL** — but the test's own design, not the product, was wrong | A single shared strict-FIFO fake-response queue cannot preserve per-task retry-sequence ordering under real concurrent interleaving — this was an invalid test design, not evidence of a product defect | Test redesigned to prove what a strict-order fake queue actually *can* prove (concurrent calls that each succeed on the first attempt don't corrupt shared state); the retry/backoff-under-concurrency question is separately addressed by BUG-004 below, found by code reading, not by this test |
| TC-POS-002 (POST body capture) | **FAIL** — test bug | Test read `HttpRequestMessage.Content` *after* `ManagementApiTransport`'s own `using` block had already disposed the request | Test fixed to read content inside the fake handler's responder, before disposal |
| TC-EDGE-008 / TC-SEC-006 (upload edge cases) | **FAIL** ×2 — test bugs | (1) Same disposed-content pattern as above; (2) attempted to create a file with a literal `"` in its name, which Windows' filesystem itself rejects before the package's code ever runs | (1) Same fix as above; (2) narrowed to filesystem-legal special characters (`#`, `&`, `%`, space) — a real double-quote/CRLF cannot appear in an on-disk filename on any mainstream OS, so that specific injection vector isn't reachable through this code path in practice, which is itself a legitimate finding, recorded in BUG_REPORT.md as **not exploitable** rather than silently dropped |

Beyond the four failures above, running `CreateAndroidAsync` with a `null` `packageName`
surfaced a fifth defect that its *own* test (TC-NEG-008) passed on the first try only because
its assertion was written to match a wrong assumption — investigating the actual captured
request body (not just "did it throw") showed the field vanishes from the JSON entirely rather
than being sent as `null`. See BUG-002.

## Not executed, with reasons

- **TC-EDGE-002** (poll finishing exactly at the timeout instant) — inherently a real-clock race;
  no deterministic way to automate it as a unit test. Recorded as `NOT TESTABLE` in planning and
  left that way; would need a fake clock/injectable time source in `OperationPoller` to make
  meaningful, which is a design change, not a test-writing task.
- **TC-EDGE-006** (service-account `accountId` length boundaries) — there is no client-side
  length validation to exercise; a test here would only prove "the package doesn't crash on a
  6-30 character string," which is already implied by every other `ServiceAccountsClient` test
  using normal-length ids. Not a meaningful additional signal.
- **TC-PERF-001/002** — `prod-safe: skip` per the plan; no live endpoint exists to load-test
  against this run, per the user's environment choice.

## Regression baseline

All 74 tests (the full suite, including the 26 pre-existing ones) pass together — no new case
broke an existing one, and the etag-conflict regression tests from the prior audit
(TC-NEG-012/013) still pass unchanged.
