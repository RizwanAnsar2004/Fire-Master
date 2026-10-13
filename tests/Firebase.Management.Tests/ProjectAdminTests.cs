using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    /// <summary>Projects.GrantRoleAsync — giving people access to a project the credential created.</summary>
    public sealed class ProjectAdminTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        private static FirebaseManagementClient Client(FakeHttpMessageHandler handler) => new FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

        private static string Policy(params (string Role, string Member)[] bindings) =>
            "{\"version\":1,\"etag\":\"BwYb=\",\"bindings\":[" +
            string.Join(",", bindings.GroupBy(b => b.Role).Select(g => "{\"role\":\"" + g.Key + "\",\"members\":[" + string.Join(",", g.Select(b => "\"" + b.Member + "\"")) + "]}")) +
            "]}";

        /// <summary>The generated Google clients gzip request bodies.</summary>
        private static async Task<string> Body(HttpRequestMessage request)
        {
            var bytes = await request.Content!.ReadAsByteArrayAsync();
            if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return System.Text.Encoding.UTF8.GetString(bytes);
            using var gzip = new System.IO.Compression.GZipStream(new System.IO.MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
            using var reader = new System.IO.StreamReader(gzip);
            return await reader.ReadToEndAsync();
        }

        [Fact]
        public async Task New_members_are_added_and_existing_bindings_are_kept()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"));

            var changed = await Client(handler).Projects.GrantRoleAsync("acme-prod", "roles/firebase.admin",
                new[] { "admin@gmail.com", "group:team@acme.com", "ci@acme-prod.iam.gserviceaccount.com" }, CancellationToken.None);

            Assert.True(changed);
            var sent = await Body(handler.Requests[1]);
            Assert.Contains("\"user:admin@gmail.com\"", sent);                                  // bare email -> user:
            Assert.Contains("\"group:team@acme.com\"", sent);                                   // explicit principal kept
            Assert.Contains("\"serviceAccount:ci@acme-prod.iam.gserviceaccount.com\"", sent);   // service account recognised
            Assert.Contains("\"user:owner@acme.example.com\"", sent);                           // nobody removed
            Assert.Contains("roles/firebase.admin", sent);
        }

        [Fact]
        public async Task Nothing_is_written_when_everyone_already_has_the_role()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Policy(("roles/firebase.admin", "user:admin@gmail.com")));

            var changed = await Client(handler).Projects.GrantRoleAsync("acme-prod", "roles/firebase.admin", new[] { "admin@gmail.com" }, CancellationToken.None);

            Assert.False(changed);
            Assert.Single(handler.Requests); // read only — safe to call on every build
        }

        [Fact]
        public async Task A_concurrent_policy_change_is_retried()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-etag-conflict.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"));

            Assert.True(await Client(handler).Projects.GrantRoleAsync("acme-prod", "roles/firebase.admin", new[] { "admin@gmail.com" }, CancellationToken.None));
            Assert.Equal(4, handler.Requests.Count);
        }

        [Fact]
        public async Task An_outside_account_refused_by_the_organization_is_its_own_error()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("get-iam-policy.json"))
                .EnqueueJson(HttpStatusCode.BadRequest,
                    "{\"error\":{\"code\":400,\"message\":\"One or more users named in the policy do not belong to a permitted customer.\",\"status\":\"FAILED_PRECONDITION\"}}");

            var error = await Assert.ThrowsAsync<MemberNotAllowedException>(() =>
                Client(handler).Projects.GrantRoleAsync("acme-prod", "roles/firebase.admin", new[] { "admin@gmail.com" }, CancellationToken.None));
            Assert.Contains("iam.allowedPolicyMemberDomains", error.Message);
        }

        [Fact]
        public async Task An_empty_or_blank_member_list_does_nothing()
        {
            var handler = new FakeHttpMessageHandler();
            Assert.False(await Client(handler).Projects.GrantRoleAsync("acme-prod", "roles/firebase.admin", new[] { "", "  " }, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Missing_arguments_are_refused()
        {
            var client = Client(new FakeHttpMessageHandler());
            await Assert.ThrowsAnyAsync<ArgumentException>(() => client.Projects.GrantRoleAsync("", "roles/firebase.admin", new[] { "a@b.com" }, CancellationToken.None));
            await Assert.ThrowsAnyAsync<ArgumentException>(() => client.Projects.GrantRoleAsync("p", "", new[] { "a@b.com" }, CancellationToken.None));
            await Assert.ThrowsAnyAsync<ArgumentException>(() => client.Projects.GrantRoleAsync("p", "roles/firebase.admin", null!, CancellationToken.None));
        }
    }
}
