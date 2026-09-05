# Performance Report — Firebase.Management (`fire_master`)

**Status: out of scope this run, by the user's own environment choice (unit-level only, no live
Google Cloud calls).** Recorded per the skill's required deliverable list, not because
measurement was attempted.

## Why performance testing doesn't apply meaningfully here

This package's performance characteristics are dominated by network latency to Google's APIs
(project creation alone chains 4 sequential API calls, each individually polled) — there is no
in-process computational hot path worth profiling in isolation. A fake `HttpMessageHandler` that
returns instantly makes every unit test complete in milliseconds regardless of the real package's
performance, so timing numbers from this run would measure the test double, not the product.

## What was observed, incidentally

- Full 74-test suite: ~5 seconds wall-clock, entirely dominated by two intentional real-time waits
  (`OperationPollerTests.PollJsonOperationAsync_NeverFinishes_GivesUpAfterTimeout`'s 50ms timeout
  and `ManagementApiTransportTests.GetAsync_ExhaustsRetries_ThrowsTypedException`'s real
  exponential backoff across 5 attempts, ~4s of actual `Task.Delay`). Not a meaningful performance
  signal about the package itself.
- No memory, CPU, or allocation profiling was performed.

## What a real performance pass would need (not done this run)

1. A live or realistically-scaled Google Cloud test project (see TC-PERF-001/002 in
   TEST_CASES.md), to measure actual end-to-end latency for `Projects.CreateAsync` (4 chained
   calls + polling) and `AppDistribution.UploadAsync` (binary upload + poll + 2 more calls).
2. A concurrency/load harness to determine whether the `System.Random` jitter fix (BUG-004) has
   any observable throughput impact under the lock (expected: negligible — the critical section is
   a single `Next()` call — but not measured).
3. Large-`IAsyncEnumerable` pagination behavior (TC-PERF-001) against a project/service-account
   with hundreds or thousands of real items, to confirm no unbounded memory growth in the
   paginating loops (`ProjectsClient.ListAsync`, `AppsClient.List*Async`) — the implementation
   yields per-item rather than buffering a full page-of-pages, which is structurally sound, but
   this was verified by reading the code (Milestone 2 review), not by measurement.

**Recommendation:** if/when a real GCP test project becomes available for this package (see the
"Depth" question this run was gated behind), performance testing should be revisited as its own
scoped pass rather than folded into a unit-level QA run.
