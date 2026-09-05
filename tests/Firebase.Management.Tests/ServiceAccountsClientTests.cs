using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Models;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    public class ServiceAccountsClientTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        [Fact]
        public async Task ProvisionAsync_RetriesSetIamPolicyOnEtagConflict_ThenSucceeds()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account.json"))       // serviceAccounts.create
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))        // getIamPolicy (1st read)
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-etag-conflict.json")) // setIamPolicy -> 409 etag conflict
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))        // getIamPolicy (re-read after conflict)
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json")) // setIamPolicy -> succeeds
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account-key.json"));   // keys.create
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var key = await client.ServiceAccounts.ProvisionAsync(
                "acme-prod", "app-admin", new[] { Roles.FirebaseSdkAdmin }, CancellationToken.None);

            Assert.Equal("app-admin@acme-prod.iam.gserviceaccount.com", key.Email);
            Assert.Contains("service_account", key.PrivateKeyJson);
            Assert.Equal(6, handler.Requests.Count);
        }

        [Fact]
        public async Task ProvisionAsync_ExistingServiceAccount_ReusesIt()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-project-id-taken.json")) // create -> already exists
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account.json"))               // get -> reuse
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account-key.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var key = await client.ServiceAccounts.ProvisionAsync(
                "acme-prod", "app-admin", new[] { Roles.FirebaseSdkAdmin }, CancellationToken.None);

            Assert.Equal("app-admin@acme-prod.iam.gserviceaccount.com", key.Email);
        }

        [Fact]
        public async Task ProvisionAsync_EtagConflictOnEveryAttempt_ThrowsGenericException_NotProjectIdUnavailable()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account.json")); // serviceAccounts.create
            for (var i = 0; i < 5; i++)
            {
                handler
                    .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))
                    .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-etag-conflict.json"));
            }
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var ex = await Assert.ThrowsAsync<Firebase.Management.Exceptions.FirebaseManagementException>(() =>
                client.ServiceAccounts.ProvisionAsync("acme-prod", "app-admin", new[] { Roles.FirebaseSdkAdmin }, CancellationToken.None));

            // The bug this test guards against: an exhausted etag-conflict retry must not be
            // reported as "project id unavailable" — that's a different, unrelated failure.
            Assert.IsNotType<Firebase.Management.Exceptions.ProjectIdUnavailableException>(ex);
            Assert.Contains("after 5 attempts", ex.Message);
            Assert.Equal(1 + 5 * 2, handler.Requests.Count);
        }

        [Fact]
        public async Task ProvisionAsync_KeyCreationDisabled_ThrowsTypedException()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"))
                .EnqueueJson(HttpStatusCode.Forbidden, Fixtures.Load("error-key-creation-disabled.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await Assert.ThrowsAsync<Firebase.Management.Exceptions.ServiceAccountKeyCreationDisabledException>(() =>
                client.ServiceAccounts.ProvisionAsync("acme-prod", "app-admin", new[] { Roles.FirebaseSdkAdmin }, CancellationToken.None));
        }

        [Fact]
        public void ServiceAccountKey_ToString_NeverPrintsPrivateKey()
        {
            var key = new ServiceAccountKey
            {
                Email = "app-admin@acme-prod.iam.gserviceaccount.com",
                KeyName = "projects/acme-prod/serviceAccounts/app-admin@acme-prod.iam.gserviceaccount.com/keys/xyz",
                PrivateKeyJson = "{\"private_key\":\"TOP-SECRET\"}",
            };

            Assert.DoesNotContain("TOP-SECRET", key.ToString());
        }
    }
}
