using System.Linq;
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
    public class ProjectsClientTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        [Fact]
        public async Task CreateAsync_HappyPath_RunsAllFourStepsAndReturnsFirebaseProject()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-pending.json"))          // CRM projects.create
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-project.json"))     // CRM operations.get
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-batch-enable.json")) // serviceusage batchEnable
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-add-firebase.json")); // firebase addFirebase
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var project = await client.Projects.CreateAsync(new CreateProjectRequest
            {
                ProjectId = "acme-prod",
                DisplayName = "Acme",
            }, CancellationToken.None);

            Assert.Equal("acme-prod", project.ProjectId);
            Assert.Equal("123456789012", project.ProjectNumber);
            Assert.Equal(4, handler.Requests.Count);
        }

        [Fact]
        public async Task CreateAsync_ExistingProjectId_IsIdempotentAndDoesNotThrow()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-project-id-taken.json")) // CRM projects.create -> 409
                .EnqueueJson(HttpStatusCode.OK, "{\"name\":\"projects/123456789012\",\"projectId\":\"acme-prod\",\"displayName\":\"Acme\",\"state\":\"ACTIVE\"}") // CRM projects.get proves it's ours
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-batch-enable.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-add-firebase.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var project = await client.Projects.CreateAsync(new CreateProjectRequest { ProjectId = "acme-prod" }, CancellationToken.None);

            Assert.Equal("acme-prod", project.ProjectId);
        }

        [Fact]
        public async Task CreateAsync_FirebaseAlreadyAdded_FallsBackToGet()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-pending.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-project.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-batch-enable.json"))
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-project-id-taken.json"))
                .EnqueueJson(HttpStatusCode.OK, "{\"projectId\":\"acme-prod\",\"projectNumber\":\"123456789012\",\"displayName\":\"Acme\",\"name\":\"projects/acme-prod\",\"state\":\"ACTIVE\"}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var project = await client.Projects.CreateAsync(new CreateProjectRequest { ProjectId = "acme-prod" }, CancellationToken.None);

            Assert.Equal("acme-prod", project.ProjectId);
            Assert.Equal("123456789012", project.ProjectNumber);
        }

        [Fact]
        public async Task CreateAsync_WithBillingAccount_LinksBillingBeforeEnablingServices()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-pending.json"))          // CRM projects.create
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-project.json"))     // CRM operations.get
                .EnqueueJson(HttpStatusCode.OK, "{\"name\":\"projects/acme-prod/billingInfo\",\"projectId\":\"acme-prod\",\"billingAccountName\":\"billingAccounts/01ABCD-234567-89EFAB\",\"billingEnabled\":true}") // CloudBilling updateBillingInfo
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-batch-enable.json")) // serviceusage batchEnable
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-add-firebase.json")); // firebase addFirebase
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var project = await client.Projects.CreateAsync(new CreateProjectRequest
            {
                ProjectId = "acme-prod",
                BillingAccount = "01ABCD-234567-89EFAB",
            }, CancellationToken.None);

            Assert.Equal("acme-prod", project.ProjectId);
            Assert.Equal(5, handler.Requests.Count);
            // The billing call is the 3rd request, between the CRM create/poll pair and batchEnable.
            Assert.Contains("billingInfo", handler.Requests[2].RequestUri!.ToString());
        }

        [Fact]
        public async Task CreateAsync_ProjectIdTakenByAnotherCaller_ThrowsProjectIdUnavailable()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-project-id-taken.json")) // CRM projects.create -> 409
                .EnqueueJson(HttpStatusCode.Forbidden, "{\"error\":{\"code\":403,\"message\":\"The caller does not have permission\",\"status\":\"PERMISSION_DENIED\"}}"); // CRM projects.get -> not ours
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await Assert.ThrowsAsync<Firebase.Management.Exceptions.ProjectIdUnavailableException>(() =>
                client.Projects.CreateAsync(new CreateProjectRequest { ProjectId = "acme-prod" }, CancellationToken.None));

            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task ListAsync_PaginatesInternally()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"results\":[{\"projectId\":\"p1\",\"projectNumber\":\"1\"}],\"nextPageToken\":\"page2\"}")
                .EnqueueJson(HttpStatusCode.OK, "{\"results\":[{\"projectId\":\"p2\",\"projectNumber\":\"2\"}]}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var projects = new System.Collections.Generic.List<FirebaseProject>();
            await foreach (var project in client.Projects.ListAsync(CancellationToken.None))
            {
                projects.Add(project);
            }

            Assert.Equal(new[] { "p1", "p2" }, projects.Select(p => p.ProjectId));
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task DeleteAsync_PollsUntilOperationDone()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-pending.json"))
                .EnqueueJson(HttpStatusCode.OK, "{\"name\":\"operations/abf.aaaa-bbbb-cccc\",\"done\":true}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await client.Projects.DeleteAsync("acme-prod", CancellationToken.None);

            Assert.Equal(2, handler.Requests.Count);
        }

        // TC-POS-010
        [Fact]
        public async Task GetAsync_ReturnsProject()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"projectId\":\"acme-prod\",\"projectNumber\":\"123456789012\"}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var project = await client.Projects.GetAsync("acme-prod", CancellationToken.None);

            Assert.Equal("acme-prod", project.ProjectId);
            Assert.Contains("/projects/acme-prod", handler.Requests[0].RequestUri!.ToString());
        }

        // TC-POS-011
        [Fact]
        public async Task ListAsync_SinglePage_MakesExactlyOneCall()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"results\":[{\"projectId\":\"p1\",\"projectNumber\":\"1\"}]}"); // no nextPageToken
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var projects = new System.Collections.Generic.List<FirebaseProject>();
            await foreach (var project in client.Projects.ListAsync(CancellationToken.None))
            {
                projects.Add(project);
            }

            Assert.Single(projects);
            Assert.Single(handler.Requests);
        }

        // TC-EDGE-003
        [Fact]
        public async Task ListAsync_ThreePages_YieldsAllItemsInOrder()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"results\":[{\"projectId\":\"p1\"}],\"nextPageToken\":\"t2\"}")
                .EnqueueJson(HttpStatusCode.OK, "{\"results\":[{\"projectId\":\"p2\"}],\"nextPageToken\":\"t3\"}")
                .EnqueueJson(HttpStatusCode.OK, "{\"results\":[{\"projectId\":\"p3\"}]}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var projects = new System.Collections.Generic.List<FirebaseProject>();
            await foreach (var project in client.Projects.ListAsync(CancellationToken.None))
            {
                projects.Add(project);
            }

            Assert.Equal(new[] { "p1", "p2", "p3" }, projects.Select(p => p.ProjectId));
            Assert.Equal(3, handler.Requests.Count);
        }

        // TC-EDGE-004
        [Fact]
        public async Task ListAsync_ResultsFieldExplicitlyNull_DoesNotThrow()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"results\":null}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var projects = new System.Collections.Generic.List<FirebaseProject>();
            await foreach (var project in client.Projects.ListAsync(CancellationToken.None))
            {
                projects.Add(project);
            }

            Assert.Empty(projects);
        }

        // TC-NEG-005
        [Fact]
        public async Task CreateAsync_NullRequest_ThrowsArgumentNullException()
        {
            var handler = new FakeHttpMessageHandler();
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await Assert.ThrowsAsync<System.ArgumentNullException>(() =>
                client.Projects.CreateAsync(null!, CancellationToken.None));
        }

        // TC-NEG-006
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task CreateAsync_MissingProjectId_ThrowsArgumentException(string? projectId)
        {
            var handler = new FakeHttpMessageHandler();
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await Assert.ThrowsAsync<System.ArgumentException>(() =>
                client.Projects.CreateAsync(new CreateProjectRequest { ProjectId = projectId! }, CancellationToken.None));
        }

        // TC-NEG-007 (gap finding, not a fix): GetAsync has no null guard. Documents the actual,
        // previously-unverified behavior rather than assuming one.
        [Fact]
        public async Task GetAsync_NullProjectId_SendsMalformedUrlRatherThanThrowingClientSide()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.NotFound, "{\"error\":{\"code\":404,\"message\":\"Not found\",\"status\":\"NOT_FOUND\"}}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var ex = await Assert.ThrowsAsync<Firebase.Management.Exceptions.FirebaseManagementException>(() =>
                client.Projects.GetAsync(null!, CancellationToken.None));

            // String interpolation of a null string is silently "", not a thrown NullReferenceException —
            // the request goes out with a trailing-slash URL and only fails once the (fake/real) server
            // rejects it. See BUG_REPORT.md: no client-side validation exists for this parameter.
            Assert.EndsWith("/projects/", handler.Requests[0].RequestUri!.ToString());
            Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
        }
    }
}
