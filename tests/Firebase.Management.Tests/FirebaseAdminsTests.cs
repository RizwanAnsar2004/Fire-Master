using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Firebase.Management.Models;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    /// <summary>Projects.AddFirebaseAdminsAsync — per-person outcomes, and one bad member never blocking the rest.</summary>
    public sealed class FirebaseAdminsTests
    {
        private static FirebaseManagementClient Client(FakeHttpMessageHandler handler) =>
            new FirebaseManagementClient(GoogleCredential.FromAccessToken("fake-access-token"), new HttpClient(handler));

        private static string Policy(params string[] admins) =>
            "{\"version\":1,\"etag\":\"BwYb=\",\"bindings\":[{\"role\":\"roles/owner\",\"members\":[\"user:owner@acme.example.com\"]}" +
            (admins.Length == 0 ? "" : ",{\"role\":\"roles/firebase.admin\",\"members\":[" + string.Join(",", admins.Select(a => "\"" + a + "\"")) + "]}") +
            "]}";

        private static string Refusal(string message) => "{\"error\":{\"code\":400,\"message\":\"" + message + "\",\"status\":\"INVALID_ARGUMENT\"}}";

        private static readonly CancellationToken None = CancellationToken.None;

        [Fact]
        public async Task Everyone_new_is_added_in_a_single_policy_update()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Policy())
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"));

            var results = await Client(handler).Projects.AddFirebaseAdminsAsync("acme-prod", new[] { "admin@gmail.com", "owner@shop.com" }, None);

            Assert.All(results, r => Assert.Equal(AdminGrantOutcome.Added, r.Outcome));
            Assert.Equal(new[] { "user:admin@gmail.com", "user:owner@shop.com" }, results.Select(r => r.Member));
            Assert.Equal(2, handler.Requests.Count); // one read, one write
        }

        [Fact]
        public async Task People_who_already_are_admins_are_reported_as_such()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Policy("user:admin@gmail.com"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"));

            var results = await Client(handler).Projects.AddFirebaseAdminsAsync("acme-prod", new[] { "admin@gmail.com", "owner@shop.com" }, None);

            Assert.Equal(AdminGrantOutcome.AlreadyAdmin, results.Single(r => r.Member == "user:admin@gmail.com").Outcome);
            Assert.Equal(AdminGrantOutcome.Added, results.Single(r => r.Member == "user:owner@shop.com").Outcome);
        }

        [Fact]
        public async Task Nothing_is_written_when_everyone_already_is_an_admin()
        {
            var handler = new FakeHttpMessageHandler().EnqueueJson(HttpStatusCode.OK, Policy("user:admin@gmail.com"));

            var results = await Client(handler).Projects.AddFirebaseAdminsAsync("acme-prod", new[] { "admin@gmail.com" }, None);

            Assert.Equal(AdminGrantOutcome.AlreadyAdmin, Assert.Single(results).Outcome);
            Assert.Single(handler.Requests);
        }

        [Fact]
        public async Task A_member_who_is_not_a_google_account_is_refused_and_the_others_still_get_in()
        {
            var handler = new FakeHttpMessageHandler()
                // everyone at once: refused because of one person
                .EnqueueJson(HttpStatusCode.OK, Policy())
                .EnqueueJson(HttpStatusCode.BadRequest, Refusal("User owner@no-google.example does not exist."))
                // then one at a time
                .EnqueueJson(HttpStatusCode.OK, Policy())
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"))
                .EnqueueJson(HttpStatusCode.OK, Policy("user:admin@gmail.com"))
                .EnqueueJson(HttpStatusCode.BadRequest, Refusal("User owner@no-google.example does not exist."))
                .EnqueueJson(HttpStatusCode.OK, Policy("user:admin@gmail.com"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"));

            var results = await Client(handler).Projects.AddFirebaseAdminsAsync(
                "acme-prod", new[] { "admin@gmail.com", "owner@no-google.example", "team@gmail.com" }, None);

            Assert.Equal(AdminGrantOutcome.Added, results[0].Outcome);
            Assert.Equal(AdminGrantOutcome.Refused, results[1].Outcome);
            var error = Assert.IsType<MemberNotFoundException>(results[1].Error);
            Assert.Contains("must be a Google account", error.Message);
            Assert.Equal(AdminGrantOutcome.Added, results[2].Outcome);
        }

        [Fact]
        public async Task A_single_refused_member_is_reported_without_a_second_try()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Policy())
                .EnqueueJson(HttpStatusCode.BadRequest, Refusal("One or more users named in the policy do not belong to a permitted customer."));

            var results = await Client(handler).Projects.AddFirebaseAdminsAsync("acme-prod", new[] { "someone@gmail.com" }, None);

            var result = Assert.Single(results);
            Assert.Equal(AdminGrantOutcome.Refused, result.Outcome);
            Assert.IsType<MemberNotAllowedException>(result.Error);
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task A_failure_that_is_not_about_a_member_is_thrown()
        {
            var handler = new FakeHttpMessageHandler().EnqueueJson(HttpStatusCode.Forbidden,
                "{\"error\":{\"code\":403,\"message\":\"Permission 'resourcemanager.projects.getIamPolicy' denied.\",\"status\":\"PERMISSION_DENIED\"}}");

            await Assert.ThrowsAsync<PermissionDeniedException>(() =>
                Client(handler).Projects.AddFirebaseAdminsAsync("acme-prod", new[] { "admin@gmail.com" }, None));
        }

        [Fact]
        public async Task Duplicates_and_blanks_are_ignored()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Policy())
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("set-iam-policy-success.json"));

            var results = await Client(handler).Projects.AddFirebaseAdminsAsync(
                "acme-prod", new[] { "a@gmail.com", " a@gmail.com ", "user:a@gmail.com", "", "  " }, None);

            Assert.Equal("user:a@gmail.com", Assert.Single(results).Member);
            Assert.Empty(await Client(new FakeHttpMessageHandler()).Projects.AddFirebaseAdminsAsync("acme-prod", Array.Empty<string>(), None));
        }

        [Fact]
        public void The_project_does_not_exist_is_not_mistaken_for_a_missing_member()
        {
            var mapped = Internal.ExceptionMapper.FromResponse(HttpStatusCode.NotFound,
                "{\"error\":{\"code\":404,\"message\":\"The project acme-prod does not exist.\",\"status\":\"NOT_FOUND\"}}");
            Assert.IsNotType<MemberNotFoundException>(mapped);
        }
    }
}
