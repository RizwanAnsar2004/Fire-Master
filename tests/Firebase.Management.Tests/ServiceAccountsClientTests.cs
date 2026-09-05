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

        // TC-SEC-001: runtime proof that [JsonIgnore] actually holds, not just code-reading.
        [Fact]
        public void ServiceAccountKey_JsonSerialization_NeverIncludesPrivateKey()
        {
            var key = new ServiceAccountKey
            {
                Email = "app-admin@acme-prod.iam.gserviceaccount.com",
                KeyName = "projects/acme-prod/serviceAccounts/app-admin@acme-prod.iam.gserviceaccount.com/keys/xyz",
                PrivateKeyJson = "{\"private_key\":\"TOP-SECRET\"}",
            };

            var json = Newtonsoft.Json.JsonConvert.SerializeObject(key);

            Assert.DoesNotContain("TOP-SECRET", json);
            Assert.DoesNotContain("PrivateKeyJson", json);
        }

        // TC-POS-020
        [Fact]
        public async Task ListKeysAsync_ReturnsMetadataOnly()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"keys\":[" +
                    "{\"name\":\"projects/acme-prod/serviceAccounts/app-admin@acme-prod.iam.gserviceaccount.com/keys/k1\",\"keyType\":\"USER_MANAGED\"}," +
                    "{\"name\":\".../keys/k2\",\"keyType\":\"SYSTEM_MANAGED\"}]}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var keys = new System.Collections.Generic.List<ServiceAccountKeyMetadata>();
            await foreach (var k in client.ServiceAccounts.ListKeysAsync("projects/acme-prod/serviceAccounts/app-admin@acme-prod.iam.gserviceaccount.com", CancellationToken.None))
            {
                keys.Add(k);
            }

            Assert.Equal(2, keys.Count);
            Assert.Equal("USER_MANAGED", keys[0].KeyType);
            // ServiceAccountKeyMetadata has no private-key-shaped property at all to assert against —
            // confirmed by type inspection (Models/ServiceAccountKeyMetadata.cs), which is itself the
            // control that makes a key-material leak here structurally impossible, not just avoided.
        }

        // TC-POS-021
        [Fact]
        public async Task DeleteKeyAsync_Succeeds()
        {
            var handler = new FakeHttpMessageHandler().EnqueueJson(HttpStatusCode.OK, "{}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var exception = await Record.ExceptionAsync(() =>
                client.ServiceAccounts.DeleteKeyAsync("projects/acme-prod/serviceAccounts/app-admin@acme-prod.iam.gserviceaccount.com/keys/k1", CancellationToken.None));

            Assert.Null(exception);
        }

        // TC-NEG-009: confirms the actual, previously-unverified contract for a null roles list —
        // silent success with zero roles granted, not a validation error.
        [Fact]
        public async Task ProvisionAsync_NullRoles_SkipsPolicyUpdateAndStillMintsKey()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account-key.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var key = await client.ServiceAccounts.ProvisionAsync("acme-prod", "app-admin", null!, CancellationToken.None);

            Assert.NotNull(key);
            // Only 2 calls (create + keys.create) — no getIamPolicy/setIamPolicy at all, confirming
            // roles: null silently grants nothing rather than throwing or defaulting to some role.
            Assert.Equal(2, handler.Requests.Count);
        }

        // TC-NEG-010: explicit empty array must behave identically to null (it does).
        [Fact]
        public async Task ProvisionAsync_EmptyRolesArray_SkipsPolicyUpdateAndStillMintsKey()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account-key.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var key = await client.ServiceAccounts.ProvisionAsync("acme-prod", "app-admin", System.Array.Empty<string>(), CancellationToken.None);

            Assert.NotNull(key);
            Assert.Equal(2, handler.Requests.Count);
        }

        // TC-NEG-014: the SA-level analogue of ProjectsClientTests.CreateAsync_ProjectIdTakenByAnotherCaller —
        // a 409 on create followed by a failed reuse-lookup must surface, not be silently swallowed.
        [Fact]
        public async Task ProvisionAsync_ServiceAccountConflictButReuseLookupFails_ThrowsRatherThanSwallowing()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-project-id-taken.json")) // create -> 409
                .EnqueueJson(HttpStatusCode.Forbidden, "{\"error\":{\"code\":403,\"message\":\"no access\",\"status\":\"PERMISSION_DENIED\"}}"); // get -> not accessible
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var ex = await Record.ExceptionAsync(() =>
                client.ServiceAccounts.ProvisionAsync("acme-prod", "app-admin", new[] { Roles.FirebaseSdkAdmin }, CancellationToken.None));

            Assert.NotNull(ex);
            Assert.IsAssignableFrom<Firebase.Management.Exceptions.FirebaseManagementException>(ex);
            Assert.Equal(2, handler.Requests.Count);
        }
    }
}
