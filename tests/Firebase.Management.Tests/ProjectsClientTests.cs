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
    }
}
