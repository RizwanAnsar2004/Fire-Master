using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Firebase.Management.Internal;
using Firebase.Management.Models;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    public class ManagementApiTransportTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        [Fact]
        public async Task GetAsync_RetriesOn429_ThenSucceeds()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.TooManyRequests, Fixtures.Load("error-429-quota.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-add-firebase.json"));
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var operation = await transport.GetAsync<Operation>(
                $"{ManagementApiTransport.FirebaseManagementBaseUrl}/operations/firebase.xyz-999",
                CancellationToken.None);

            Assert.True(operation.Done);
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task GetAsync_RetriesOn503_ThenSucceeds()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.ServiceUnavailable, "{\"error\":{\"code\":503,\"message\":\"backend unavailable\",\"status\":\"UNAVAILABLE\"}}")
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-add-firebase.json"));
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var operation = await transport.GetAsync<Operation>(
                $"{ManagementApiTransport.FirebaseManagementBaseUrl}/operations/firebase.xyz-999",
                CancellationToken.None);

            Assert.True(operation.Done);
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task GetAsync_ExhaustsRetries_ThrowsTypedException()
        {
            var handler = new FakeHttpMessageHandler();
            for (var i = 0; i < 5; i++)
            {
                handler.EnqueueJson(HttpStatusCode.TooManyRequests, Fixtures.Load("error-429-quota.json"));
            }
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            await Assert.ThrowsAsync<ProjectQuotaExceededException>(() =>
                transport.GetAsync<Operation>($"{ManagementApiTransport.FirebaseManagementBaseUrl}/projects/acme-prod", CancellationToken.None));

            // Exactly 5 attempts were made (the fake handler would have thrown "no response
            // queued" on a 6th call, which would have surfaced as a different exception type
            // and failed the ThrowsAsync assertion above) — this makes the retry cap explicit.
            Assert.Equal(5, handler.Requests.Count);
        }

        [Fact]
        public async Task PostAsync_KeyCreationDisabled_ThrowsTypedException()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Forbidden, Fixtures.Load("error-key-creation-disabled.json"));
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var ex = await Assert.ThrowsAsync<ServiceAccountKeyCreationDisabledException>(() =>
                transport.PostAsync<Operation>("https://iam.example/keys", null, CancellationToken.None));

            Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        }

        [Fact]
        public async Task PostAsync_Conflict_ThrowsProjectIdUnavailable()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-project-id-taken.json"));
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            await Assert.ThrowsAsync<ProjectIdUnavailableException>(() =>
                transport.PostAsync<FirebaseProject>("https://firebase.example/projects", new { }, CancellationToken.None));
        }

        // TC-NEG-012: a 409 with status ABORTED (a setIamPolicy-shaped etag conflict) must NOT
        // be reported as "project id unavailable" — regression test for the fix applied this
        // session, isolated at the transport/mapper level rather than through the full
        // ServiceAccountsClient retry loop (see ServiceAccountsClientTests for that variant).
        [Fact]
        public async Task PostAsync_ConflictAborted_ThrowsGenericException_NotProjectIdUnavailable()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-etag-conflict.json"));
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var ex = await Assert.ThrowsAsync<FirebaseManagementException>(() =>
                transport.PostAsync<FirebaseProject>("https://firebase.example/projects", new { }, CancellationToken.None));

            Assert.IsNotType<ProjectIdUnavailableException>(ex);
            Assert.Equal("ABORTED", ex.Reason);
        }

        // TC-POS-002
        [Fact]
        public async Task PostAsync_SerializesBodyAsJson()
        {
            string? capturedContentType = null;
            string? capturedBody = null;
            var handler = new FakeHttpMessageHandler()
                .Enqueue(req =>
                {
                    // Read the request's content *inside* the responder, before ManagementApiTransport's
                    // own `using` block disposes the request once SendAsync returns.
                    capturedContentType = req.Content?.Headers.ContentType?.MediaType;
                    capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
                    };
                });
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            await transport.PostAsync<FirebaseProject>("https://firebase.example/projects", new { projectId = "acme-prod" }, CancellationToken.None);

            Assert.Equal("application/json", capturedContentType);
            Assert.Contains("\"projectId\":\"acme-prod\"", capturedBody);
        }

        // TC-POS-003
        [Fact]
        public async Task PatchAsync_UsesPatchHttpMethod()
        {
            HttpRequestMessage? captured = null;
            var handler = new FakeHttpMessageHandler()
                .Enqueue(req =>
                {
                    captured = req;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
                    };
                });
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            await transport.PatchAsync<FirebaseProject>("https://firebase.example/projects/acme-prod", new { displayName = "x" }, CancellationToken.None);

            Assert.Equal(new HttpMethod("PATCH"), captured!.Method);
        }

        // TC-POS-004
        [Fact]
        public async Task DeleteAsync_EmptyResponseBody_DoesNotThrow()
        {
            var handler = new FakeHttpMessageHandler().EnqueueEmpty(HttpStatusCode.OK);
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var exception = await Record.ExceptionAsync(() =>
                transport.DeleteAsync("https://firebase.example/projects/acme-prod", CancellationToken.None));

            Assert.Null(exception);
        }

        // TC-NEG-002: 400 has no dedicated typed exception (it's a caller-input error, not one
        // of the four named failure modes) — confirm it degrades to the generic base type with
        // status/reason still populated, rather than throwing an unhandled/wrong-typed exception.
        [Fact]
        public async Task GetAsync_BadRequest_ThrowsGenericExceptionWithStatusAndReason()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.BadRequest, "{\"error\":{\"code\":400,\"message\":\"Invalid projectId\",\"status\":\"INVALID_ARGUMENT\"}}");
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var ex = await Assert.ThrowsAsync<FirebaseManagementException>(() =>
                transport.GetAsync<FirebaseProject>("https://firebase.example/projects/bad id", CancellationToken.None));

            Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
            Assert.Equal("INVALID_ARGUMENT", ex.Reason);
            Assert.Contains("Invalid projectId", ex.Message);
        }

        // TC-NEG-003
        [Fact]
        public async Task GetAsync_NonJsonErrorBody_FallsBackToRawBodyAsMessage()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.InternalServerError, "<html><body>502 Bad Gateway from upstream proxy</body></html>");
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var ex = await Assert.ThrowsAsync<FirebaseManagementException>(() =>
                transport.GetAsync<FirebaseProject>("https://firebase.example/projects/acme-prod", CancellationToken.None));

            Assert.Contains("502 Bad Gateway", ex.Message);
        }

        // TC-NEG-004
        [Fact]
        public async Task GetAsync_EmptyErrorBody_UsesDefaultMessage()
        {
            var handler = new FakeHttpMessageHandler()
                .Enqueue(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("") });
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var ex = await Assert.ThrowsAsync<FirebaseManagementException>(() =>
                transport.GetAsync<FirebaseProject>("https://firebase.example/projects/acme-prod", CancellationToken.None));

            Assert.Equal("Request failed with status 500.", ex.Message);
        }

        // TC-EDGE-007: one transport instance (as a consumer would use behind a singleton
        // FirebaseManagementClient) handling many concurrent retrying calls must not crash or
        // hang — exercises the shared Random-based jitter calculation under real concurrency.
        // NOTE ON SCOPE: an earlier version of this test tried to give each of N concurrent
        // calls its own "429 then 200" pair via a single shared strict-FIFO queue. That's an
        // invalid test design, not a product bug: a shared ordered queue consumed by N
        // independently-interleaved concurrent callers cannot guarantee call #7's *own* second
        // dequeue is the 200 meant for it rather than some other call's first attempt. Narrowed
        // to what a strict-order fake queue can actually prove: concurrent calls that each
        // succeed on the first attempt don't corrupt shared state or crash. This does NOT
        // exercise the retry/backoff path concurrently — see BUG_REPORT.md for why the
        // `System.Random` jitter thread-safety question remains genuinely open, not proven safe.
        [Fact]
        public async Task ConcurrentCalls_ShareOneTransportWithoutCorruption()
        {
            const int concurrentCalls = 20;
            var handler = new FakeHttpMessageHandler();
            for (var i = 0; i < concurrentCalls; i++)
            {
                handler.EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-add-firebase.json"));
            }
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());

            var tasks = new Task<Operation>[concurrentCalls];
            for (var i = 0; i < concurrentCalls; i++)
            {
                tasks[i] = transport.GetAsync<Operation>(
                    $"{ManagementApiTransport.FirebaseManagementBaseUrl}/operations/firebase.xyz-999",
                    CancellationToken.None);
            }

            var results = await Task.WhenAll(tasks);

            Assert.Equal(concurrentCalls, handler.Requests.Count);
            Assert.All(results, r => Assert.True(r.Done));
        }
    }
}
