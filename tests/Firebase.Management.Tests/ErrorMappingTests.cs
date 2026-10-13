using System;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Firebase.Management.Models;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Http;
using Xunit;

namespace Firebase.Management.Tests
{
    /// <summary>
    /// The failures a caller can actually act on each arrive as their own type, with a message that says what to do —
    /// whether they come from the generated Google clients, the hand-written REST transport, or Google's token endpoint.
    /// </summary>
    public sealed class ErrorMappingTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        private static string Error(int code, string status, string message, string? detailReason = null) =>
            "{\"error\":{\"code\":" + code + ",\"message\":\"" + message + "\",\"status\":\"" + status + "\"" +
            (detailReason == null ? "" : ",\"details\":[{\"@type\":\"type.googleapis.com/google.rpc.ErrorInfo\",\"reason\":\"" + detailReason + "\"}]") +
            "}}";

        private static Task CreateProject(FirebaseManagementClient client) =>
            client.Projects.CreateAsync(new CreateProjectRequest { ProjectId = "acme-prod" }, CancellationToken.None);

        [Theory]
        [InlineData(HttpStatusCode.BadRequest, "FAILED_PRECONDITION")]
        [InlineData(HttpStatusCode.Forbidden, "PERMISSION_DENIED")]
        public async Task A_service_account_creating_a_project_without_a_parent_is_told_to_set_an_organization(HttpStatusCode status, string googleStatus)
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(status, Error((int)status, googleStatus, "Service accounts cannot create projects without a parent."));
            var client = new FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var error = await Assert.ThrowsAsync<ProjectParentRequiredException>(() => CreateProject(client));

            Assert.Contains("Service accounts cannot create projects without a parent.", error.Message); // Google's words kept
            Assert.Contains("CreateProjectRequest.Organization", error.Message);                       // and what to do
            Assert.Contains("roles/resourcemanager.projectCreator", error.Message);
        }

        [Fact]
        public async Task A_missing_role_is_a_permission_error_that_names_the_permission()
        {
            var handler = new FakeHttpMessageHandler().EnqueueJson(HttpStatusCode.Forbidden,
                Error(403, "PERMISSION_DENIED", "Permission 'resourcemanager.projects.create' denied on resource (or it may not exist)."));
            var client = new FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var error = await Assert.ThrowsAsync<PermissionDeniedException>(() => CreateProject(client));

            Assert.Equal("resourcemanager.projects.create", error.Permission);
            Assert.Contains("missing a role", error.Message);
        }

        [Fact]
        public async Task A_permission_error_from_the_rest_transport_is_typed_the_same_way()
        {
            var handler = new FakeHttpMessageHandler().EnqueueJson(HttpStatusCode.Forbidden,
                Error(403, "PERMISSION_DENIED", "The caller does not have permission"));
            var client = new FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var error = await Assert.ThrowsAsync<PermissionDeniedException>(() =>
                client.Apps.CreateAndroidAsync("acme-prod", "com.acme.app", "Acme", CancellationToken.None));

            Assert.Null(error.Permission); // Google did not name one this time
        }

        [Theory]
        [InlineData("Cloud Resource Manager API has not been used in project 123 before or it is disabled.", null)]
        [InlineData("Request blocked.", "SERVICE_DISABLED")]
        public async Task An_api_that_is_not_enabled_is_its_own_error(string message, string? detailReason)
        {
            var handler = new FakeHttpMessageHandler().EnqueueJson(HttpStatusCode.Forbidden, Error(403, "PERMISSION_DENIED", message, detailReason));
            var client = new FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await Assert.ThrowsAsync<ApiNotEnabledException>(() =>
                client.Apps.CreateAndroidAsync("acme-prod", "com.acme.app", "Acme", CancellationToken.None));
        }

        [Fact]
        public async Task A_401_from_an_api_means_the_credential_was_rejected()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Unauthorized, Error(401, "UNAUTHENTICATED", "Request had invalid authentication credentials."))
                .EnqueueJson(HttpStatusCode.Unauthorized, Error(401, "UNAUTHENTICATED", "Request had invalid authentication credentials."));
            var client = new FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var error = await Assert.ThrowsAsync<CredentialRejectedException>(() =>
                client.Apps.CreateAndroidAsync("acme-prod", "com.acme.app", "Acme", CancellationToken.None));
            Assert.Contains("disabled or deleted", error.Message);
        }

        // ---- the token endpoint refusing a real service-account key ---------------------------------------------------

        /// <summary>Points a service-account credential's token requests at a scripted handler instead of Google.</summary>
        private sealed class ScriptedHttpClientFactory : HttpClientFactory
        {
            private readonly HttpMessageHandler _handler;
            public ScriptedHttpClientFactory(HttpMessageHandler handler) => _handler = handler;
            protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => _handler;
        }

        private static GoogleCredential RejectedServiceAccount(string error, string description)
        {
            var tokenEndpoint = new FakeHttpMessageHandler();
            for (var i = 0; i < 10; i++)
            {
                tokenEndpoint.EnqueueJson(HttpStatusCode.BadRequest, "{\"error\":\"" + error + "\",\"error_description\":\"" + description + "\"}");
            }
            using var rsa = RSA.Create(2048);
            var initializer = new ServiceAccountCredential.Initializer("tester@acme-prod.iam.gserviceaccount.com")
            {
                HttpClientFactory = new ScriptedHttpClientFactory(tokenEndpoint),
            }.FromPrivateKey(rsa.ExportPkcs8PrivateKeyPem());
            return new ServiceAccountCredential(initializer).ToGoogleCredential();
        }

        [Fact]
        public async Task A_disabled_service_account_surfaces_as_credential_rejected_from_the_generated_clients()
        {
            var api = new FakeHttpMessageHandler(); // never reached: the token request fails first
            var client = new FirebaseManagementClient(
                RejectedServiceAccount("invalid_grant", "Invalid grant: account not found"), new HttpClient(api));

            var error = await Assert.ThrowsAsync<CredentialRejectedException>(() => CreateProject(client)); // Cloud Resource Manager (generated)

            Assert.Contains("account not found", error.Message);
            Assert.Contains("disabled or deleted", error.Message);
            Assert.Equal("invalid_grant", error.Reason);
            Assert.Empty(api.Requests);
        }

        [Fact]
        public async Task A_revoked_key_surfaces_as_credential_rejected_from_the_rest_transport()
        {
            var api = new FakeHttpMessageHandler();
            var client = new FirebaseManagementClient(
                RejectedServiceAccount("invalid_grant", "Invalid JWT Signature."), new HttpClient(api));

            var error = await Assert.ThrowsAsync<CredentialRejectedException>(() =>
                client.Apps.CreateAndroidAsync("acme-prod", "com.acme.app", "Acme", CancellationToken.None)); // hand-written REST

            Assert.Contains("Invalid JWT Signature", error.Message);
            Assert.Empty(api.Requests);
        }

        [Fact]
        public async Task A_rejected_key_is_rejected_by_the_iam_and_billing_clients_too()
        {
            var client = new FirebaseManagementClient(
                RejectedServiceAccount("invalid_grant", "Invalid grant: account not found"), new HttpClient(new FakeHttpMessageHandler()));

            await Assert.ThrowsAsync<CredentialRejectedException>(() =>
                client.ServiceAccounts.ProvisionAsync("acme-prod", "app-admin", Array.Empty<string>(), CancellationToken.None));
            await Assert.ThrowsAsync<CredentialRejectedException>(() =>
                client.Projects.CreateAsync(new CreateProjectRequest { ProjectId = "acme-prod", BillingAccount = "01AB-CD" }, CancellationToken.None));
        }

        // ---- the existing typed errors are untouched ----------------------------------------------------------------

        [Fact]
        public async Task Key_creation_disabled_still_wins_over_the_generic_permission_error()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account.json"))
                .EnqueueJson(HttpStatusCode.Forbidden, Fixtures.Load("error-key-creation-disabled.json"));
            var client = new FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await Assert.ThrowsAsync<ServiceAccountKeyCreationDisabledException>(() =>
                client.ServiceAccounts.ProvisionAsync("acme-prod", "app-admin", Array.Empty<string>(), CancellationToken.None));
        }

        [Theory]
        [InlineData(HttpStatusCode.BadRequest, "FAILED_PRECONDITION")]
        [InlineData(HttpStatusCode.Forbidden, "PERMISSION_DENIED")]
        public async Task Googles_live_key_creation_refusal_wording_is_recognised(HttpStatusCode status, string googleStatus)
        {
            // The exact message a real secure-by-default organization returned — it does not name the constraint.
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("service-account.json"))
                .EnqueueJson(status, Error((int)status, googleStatus, "Key creation is not allowed on this service account."));
            var client = new FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var error = await Assert.ThrowsAsync<ServiceAccountKeyCreationDisabledException>(() =>
                client.ServiceAccounts.ProvisionAsync("acme-prod", "app-admin", Array.Empty<string>(), CancellationToken.None));

            Assert.Contains("Key creation is not allowed on this service account.", error.Message);
            Assert.Contains("iam.disableServiceAccountKeyCreation", error.Message);
        }

        [Fact]
        public void Every_new_error_is_still_a_FirebaseManagementException()
        {
            foreach (var type in new[] { typeof(ProjectParentRequiredException), typeof(CredentialRejectedException), typeof(PermissionDeniedException), typeof(ApiNotEnabledException) })
            {
                Assert.True(typeof(FirebaseManagementException).IsAssignableFrom(type), type.Name);
            }
        }
    }
}
