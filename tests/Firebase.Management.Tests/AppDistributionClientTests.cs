using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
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

        // TC-POS-023
        [Fact]
        public async Task UploadAsync_NotesOnlyNoGroups_SetsNotesButDoesNotDistribute()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-upload-release.json"))
                .EnqueueJson(HttpStatusCode.OK, "{}"); // set release notes (PATCH) only
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await client.AppDistribution.UploadAsync(FakeApp(), _binaryPath, notes: "build 42", cancellationToken: CancellationToken.None);

            Assert.Equal(2, handler.Requests.Count);
            Assert.Equal(HttpMethod.Patch, handler.Requests[1].Method);
        }

        [Fact]
        public async Task UploadAsync_WithEmailsOnly_DistributesToTesterEmailsWithNoGroups()
        {
            string? distributeBody = null;
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-upload-release.json"))
                .Enqueue(req =>
                {
                    distributeBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                    };
                });
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await client.AppDistribution.UploadAsync(
                FakeApp(), _binaryPath, emails: new[] { "tester@example.com" }, cancellationToken: CancellationToken.None);

            Assert.Equal(2, handler.Requests.Count);
            Assert.EndsWith(":distribute", handler.Requests[1].RequestUri!.ToString());
            var body = JObject.Parse(distributeBody!);
            Assert.Equal(new[] { "tester@example.com" }, body["testerEmails"]!.Select(t => t.ToString()));
            Assert.Empty(body["groupAliases"]!);
        }

        [Fact]
        public async Task UploadAsync_WithGroupsAndEmails_DistributesToBoth()
        {
            string? distributeBody = null;
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-upload-release.json"))
                .Enqueue(req =>
                {
                    distributeBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                    };
                });
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await client.AppDistribution.UploadAsync(
                FakeApp(), _binaryPath, groups: new[] { "qa" }, emails: new[] { "tester@example.com" }, cancellationToken: CancellationToken.None);

            var body = JObject.Parse(distributeBody!);
            Assert.Equal(new[] { "tester@example.com" }, body["testerEmails"]!.Select(t => t.ToString()));
            Assert.Equal(new[] { "qa" }, body["groupAliases"]!.Select(t => t.ToString()));
        }

        // TC-POS-024: only the AndroidApp overload was covered before this run.
        [Fact]
        public async Task UploadAsync_IosAppOverload_UsesRawUploadProtocol()
        {
            var iosApp = new IosApp
            {
                AppId = "1:123456789012:ios:xyz789",
                ProjectId = "acme-prod",
                ProjectNumber = "123456789012",
                BundleId = "com.acme.app",
            };
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-upload-release.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var release = await client.AppDistribution.UploadAsync(iosApp, _binaryPath, cancellationToken: CancellationToken.None);

            Assert.Equal(UploadOutcome.Created, release.Outcome);
            Assert.Contains("/upload/v1/projects/123456789012/apps/1:123456789012:ios:xyz789/releases:upload", handler.Requests.Single().RequestUri!.ToString());
        }

        // TC-NEG-011: originally found UploadAsync leaking a raw FileNotFoundException; fixed
        // during this QA pass (see BUG_REPORT.md) to wrap file I/O failures in the package's own
        // typed exception, consistent with every other failure mode.
        [Fact]
        public async Task UploadAsync_FileDoesNotExist_ThrowsTypedExceptionNotRawFileNotFoundException()
        {
            var missingPath = Path.Combine(Path.GetTempPath(), $"does-not-exist-{Guid.NewGuid():N}.apk");
            var handler = new FakeHttpMessageHandler(); // no response queued: the call should never reach the network
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var ex = await Assert.ThrowsAsync<Firebase.Management.Exceptions.FirebaseManagementException>(() =>
                client.AppDistribution.UploadAsync(FakeApp(), missingPath, cancellationToken: CancellationToken.None));

            Assert.IsType<FileNotFoundException>(ex.InnerException);
            Assert.Contains(missingPath, ex.Message);
            Assert.Empty(handler.Requests); // fails before any HTTP call is attempted
        }

        // TC-EDGE-008
        [Fact]
        public async Task UploadAsync_ZeroByteFile_UploadsEmptyBodyWithoutClientSideException()
        {
            var emptyFilePath = Path.Combine(Path.GetTempPath(), $"empty-{Guid.NewGuid():N}.apk");
            File.WriteAllBytes(emptyFilePath, Array.Empty<byte>());
            try
            {
                long? capturedContentLength = null;
                var handler = new FakeHttpMessageHandler()
                    .Enqueue(req =>
                    {
                        // Read before the transport's `using` block disposes the request.
                        capturedContentLength = req.Content?.Headers.ContentLength;
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(Fixtures.Load("operation-done-upload-release.json"), System.Text.Encoding.UTF8, "application/json"),
                        };
                    });
                var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

                var release = await client.AppDistribution.UploadAsync(FakeApp(), emptyFilePath, cancellationToken: CancellationToken.None);

                Assert.Equal(UploadOutcome.Created, release.Outcome);
                Assert.Equal(0, capturedContentLength);
            }
            finally
            {
                File.Delete(emptyFilePath);
            }
        }

        // TC-SEC-006: confirms the upload filename header is escaped, neutralizing header
        // injection via a crafted file name. NOTE: a real double-quote or CR/LF cannot appear in
        // an actual on-disk filename on Windows (confirmed during execution — the filesystem
        // itself rejects it with IOException before the package's code ever runs), so the
        // originally-planned "quote/CRLF in filename" scenario is not reachable in practice
        // through this code path. Narrowed to filesystem-legal special characters that a real
        // file could plausibly be named, to test the escaping behavior meaningfully.
        [Fact]
        public async Task UploadAsync_FilenameWithSpecialCharacters_IsUrlEncodedInUploadHeader()
        {
            var trickyPath = Path.Combine(Path.GetTempPath(), $"weird #hash & percent%20-{Guid.NewGuid():N}.apk");
            File.WriteAllBytes(trickyPath, new byte[] { 1 });
            try
            {
                HttpRequestMessage? captured = null;
                var handler = new FakeHttpMessageHandler()
                    .Enqueue(req =>
                    {
                        captured = req;
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(Fixtures.Load("operation-done-upload-release.json"), System.Text.Encoding.UTF8, "application/json"),
                        };
                    });
                var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

                await client.AppDistribution.UploadAsync(FakeApp(), trickyPath, cancellationToken: CancellationToken.None);

                var headerValue = captured!.Headers.GetValues("X-Goog-Upload-File-Name").Single();
                var expectedFileName = Path.GetFileName(trickyPath);
                // None of '#', '&', '%', or ' ' should survive unescaped in a header value — and
                // decoding the header must round-trip back to the exact original filename.
                Assert.DoesNotContain(" ", headerValue);
                Assert.Equal(expectedFileName, Uri.UnescapeDataString(headerValue));
            }
            finally
            {
                File.Delete(trickyPath);
            }
        }
    }
}
