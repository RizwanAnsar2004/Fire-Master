using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Models;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Firebase.Management.Tests
{
    public class AppDistributionClientTests : IDisposable
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        private readonly string _binaryPath = Path.Combine(Path.GetTempPath(), $"fake-app-{Guid.NewGuid():N}.apk");

        public AppDistributionClientTests()
        {
            File.WriteAllBytes(_binaryPath, new byte[] { 1, 2, 3, 4 });
        }

        public void Dispose()
        {
            if (File.Exists(_binaryPath))
            {
                File.Delete(_binaryPath);
            }
        }

        private static AndroidApp FakeApp() => new AndroidApp
        {
            AppId = "1:123456789012:android:abcdef123456",
            ProjectId = "acme-prod",
            ProjectNumber = "123456789012",
            PackageName = "com.acme.app",
        };

        [Fact]
        public async Task UploadAsync_UsesRawUploadProtocolAndPollsToCompletion()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-upload-release.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var release = await client.AppDistribution.UploadAsync(FakeApp(), _binaryPath, cancellationToken: CancellationToken.None);

            Assert.Equal(UploadOutcome.Created, release.Outcome);
            Assert.Equal("1.2.3", release.DisplayVersion);

            var uploadRequest = handler.Requests.Single();
            Assert.Contains("/upload/v1/projects/123456789012/apps/1:123456789012:android:abcdef123456/releases:upload", uploadRequest.RequestUri!.ToString());
            Assert.Equal("raw", uploadRequest.Headers.GetValues("X-Goog-Upload-Protocol").Single());
            Assert.Equal("application/octet-stream", uploadRequest.Content!.Headers.ContentType!.MediaType);
        }

        [Fact]
        public async Task UploadAsync_WithNotesAndGroups_SetsReleaseNotesThenDistributes()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-upload-release.json"))
                .EnqueueJson(HttpStatusCode.OK, "{}")   // set release notes (PATCH)
                .EnqueueJson(HttpStatusCode.OK, "{}");  // distribute (POST)
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await client.AppDistribution.UploadAsync(FakeApp(), _binaryPath, groups: new[] { "qa" }, notes: "build 42", cancellationToken: CancellationToken.None);

            Assert.Equal(3, handler.Requests.Count);
            Assert.Equal(HttpMethod.Patch, handler.Requests[1].Method);
            Assert.EndsWith(":distribute", handler.Requests[2].RequestUri!.ToString());
        }
    }
}
