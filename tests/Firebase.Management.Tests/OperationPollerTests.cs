using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Internal;
using Firebase.Management.Models;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    public class OperationPollerTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        [Fact]
        public async Task PollJsonOperationAsync_PollsUntilDone_ThenReturnsTypedResult()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-pending.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-add-firebase.json"));
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());
            var poller = new OperationPoller(pollInterval: System.TimeSpan.FromMilliseconds(1));

            var url = $"{ManagementApiTransport.FirebaseManagementBaseUrl}/operations/firebase.xyz-999";
            var project = await poller.PollJsonOperationAsync<FirebaseProject>(transport, url, CancellationToken.None);

            Assert.Equal("acme-prod", project.ProjectId);
            Assert.Equal("123456789012", project.ProjectNumber);
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task PollJsonOperationAsync_FromInitialOperation_SkipsPollWhenAlreadyDone()
        {
            var handler = new FakeHttpMessageHandler();
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());
            var poller = new OperationPoller();

            var json = Fixtures.Load("operation-done-add-firebase.json");
            var initialOperation = Newtonsoft.Json.JsonConvert.DeserializeObject<Operation>(json)!;

            var project = await poller.PollJsonOperationAsync<FirebaseProject>(
                transport, initialOperation, ManagementApiTransport.FirebaseManagementBaseUrl, CancellationToken.None);

            Assert.Equal("acme-prod", project.ProjectId);
            Assert.Empty(handler.Requests); // no GET needed: the initial operation was already done.
        }

        [Fact]
        public async Task PollJsonOperationAsync_NeverFinishes_GivesUpAfterTimeout()
        {
            // Every poll comes back pending, forever. A poller with a short timeout must
            // give up rather than loop indefinitely.
            var handler = new FakeHttpMessageHandler();
            for (var i = 0; i < 20; i++)
            {
                handler.EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-pending.json"));
            }
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());
            var poller = new OperationPoller(pollInterval: TimeSpan.FromMilliseconds(5), timeout: TimeSpan.FromMilliseconds(50));

            var url = $"{ManagementApiTransport.FirebaseManagementBaseUrl}/operations/firebase.xyz-999";
            var ex = await Assert.ThrowsAsync<Firebase.Management.Exceptions.FirebaseManagementException>(() =>
                poller.PollJsonOperationAsync<FirebaseProject>(transport, url, CancellationToken.None));

            Assert.Contains("Timed out", ex.Message);
        }

        // TC-EDGE-001
        [Fact]
        public async Task PollJsonOperationAsync_CancelledMidPoll_ThrowsOperationCanceledPromptly()
        {
            var handler = new FakeHttpMessageHandler();
            for (var i = 0; i < 1000; i++)
            {
                handler.EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-pending.json"));
            }
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());
            var poller = new OperationPoller(pollInterval: TimeSpan.FromMilliseconds(5), timeout: TimeSpan.FromSeconds(30));
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

            var url = $"{ManagementApiTransport.FirebaseManagementBaseUrl}/operations/firebase.xyz-999";
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                poller.PollJsonOperationAsync<FirebaseProject>(transport, url, cts.Token));

            stopwatch.Stop();
            // Cancellation must be observed promptly — not by waiting out the 30s poll timeout
            // or exhausting all 1000 queued responses.
            Assert.True(stopwatch.ElapsedMilliseconds < 5000, $"Expected prompt cancellation, took {stopwatch.ElapsedMilliseconds}ms");
        }

        [Fact]
        public async Task PollAsync_OperationError_ThrowsFirebaseManagementException()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"name\":\"operations/x\",\"done\":true,\"error\":{\"code\":13,\"message\":\"internal error\"}}");
            var transport = new ManagementApiTransport(new HttpClient(handler), FakeCredential());
            var poller = new OperationPoller();

            var url = $"{ManagementApiTransport.FirebaseManagementBaseUrl}/operations/x";
            var ex = await Assert.ThrowsAsync<Firebase.Management.Exceptions.FirebaseManagementException>(() =>
                poller.PollJsonOperationAsync<FirebaseProject>(transport, url, CancellationToken.None));

            Assert.Contains("internal error", ex.Message);
        }
    }
}
