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
    }
}
