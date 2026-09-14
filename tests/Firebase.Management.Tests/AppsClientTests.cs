using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    public class AppsClientTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        [Fact]
        public async Task CreateAndroidAsync_HappyPath_PopulatesProjectNumberFromAppId()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-android-app.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var app = await client.Apps.CreateAndroidAsync("acme-prod", "com.acme.app", "Acme Android", CancellationToken.None);

            Assert.Equal("com.acme.app", app.PackageName);
            Assert.Equal("123456789012", app.ProjectNumber);
            Assert.Equal("projects/123456789012/apps/1:123456789012:android:abcdef123456", app.AppDistributionResourceName);
        }

        [Fact]
        public async Task CreateAndroidAsync_ExistingPackageName_ReturnsExistingApp()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-project-id-taken.json")) // create -> already registered
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[{\"appId\":\"1:123456789012:android:abcdef123456\",\"packageName\":\"com.acme.app\",\"projectId\":\"acme-prod\"}]}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var app = await client.Apps.CreateAndroidAsync("acme-prod", "com.acme.app", "Acme Android", CancellationToken.None);

            Assert.Equal("com.acme.app", app.PackageName);
        }

        [Fact]
        public async Task GetConfigAsync_DecodesBase64ConfigContents()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("operation-done-android-app.json"))
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("android-app-config.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var app = await client.Apps.CreateAndroidAsync("acme-prod", "com.acme.app", "Acme Android", CancellationToken.None);
            var config = await client.Apps.GetConfigAsync(app, CancellationToken.None);

            Assert.Equal("{\"hello\":\"world\"}", Encoding.UTF8.GetString(config));
        }

        // TC-POS-015: no existing test exercised the iOS create path at all before this run.
        [Fact]
        public async Task CreateIosAsync_HappyPath_PopulatesProjectNumberFromAppId()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK,
                    "{\"name\":\"operations/ios-1\",\"done\":true,\"response\":{" +
                    "\"appId\":\"1:123456789012:ios:xyz789\"," +
                    "\"name\":\"projects/123456789012/iosApps/1:123456789012:ios:xyz789\"," +
                    "\"projectId\":\"acme-prod\",\"bundleId\":\"com.acme.app\",\"displayName\":\"Acme iOS\"}}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var app = await client.Apps.CreateIosAsync("acme-prod", "com.acme.app", "Acme iOS", CancellationToken.None);

            Assert.Equal("com.acme.app", app.BundleId);
            Assert.Equal("123456789012", app.ProjectNumber);
            Assert.Equal("projects/123456789012/apps/1:123456789012:ios:xyz789", app.AppDistributionResourceName);
        }

        // TC-POS-016: no existing test exercised the web create path at all before this run.
        [Fact]
        public async Task CreateWebAsync_HappyPath()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[]}") // pre-check list: no existing app
                .EnqueueJson(HttpStatusCode.OK,
                    "{\"name\":\"operations/web-1\",\"done\":true,\"response\":{" +
                    "\"appId\":\"1:123456789012:web:abc\"," +
                    "\"name\":\"projects/123456789012/webApps/1:123456789012:web:abc\"," +
                    "\"projectId\":\"acme-prod\",\"displayName\":\"Acme Web\"}}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var app = await client.Apps.CreateWebAsync("acme-prod", "Acme Web", CancellationToken.None);

            Assert.Equal("Acme Web", app.DisplayName);
            Assert.Equal("acme-prod", app.ProjectId);
        }

        // Regression test for the live-API finding: CreateWebAsync used to rely solely on
        // catching a 409 that Google never sends for a duplicate displayName (it's not a
        // uniqueness-enforced key like Android's packageName/iOS's bundleId), so identical
        // calls silently created duplicate web apps. It must now find the existing app itself
        // and issue no create call at all.
        [Fact]
        public async Task CreateWebAsync_ExistingDisplayName_ReturnsExistingAppWithoutCreatingDuplicate()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[{\"appId\":\"1:123456789012:web:abc\",\"displayName\":\"Acme Web\",\"projectId\":\"acme-prod\"}]}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var app = await client.Apps.CreateWebAsync("acme-prod", "Acme Web", CancellationToken.None);

            Assert.Equal("1:123456789012:web:abc", app.AppId);
            Assert.Single(handler.Requests);
            Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        }

        // Belt-and-suspenders: if Google ever does reject a duplicate web app create with a
        // conflict, the fallback lookup must still resolve it rather than surfacing the error.
        [Fact]
        public async Task CreateWebAsync_ConflictOnCreate_FallsBackToExistingApp()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[]}") // pre-check list: none yet
                .EnqueueJson(HttpStatusCode.Conflict, Fixtures.Load("error-project-id-taken.json")) // create -> conflict
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[{\"appId\":\"1:123456789012:web:abc\",\"displayName\":\"Acme Web\",\"projectId\":\"acme-prod\"}]}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var app = await client.Apps.CreateWebAsync("acme-prod", "Acme Web", CancellationToken.None);

            Assert.Equal("1:123456789012:web:abc", app.AppId);
        }

        // TC-POS-017: only Android pagination was covered before this run; the List helper is
        // shared generic code, but each public method needs its own confirmation.
        [Fact]
        public async Task ListIosAsync_PaginatesInternally()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[{\"appId\":\"1:1:ios:a\",\"bundleId\":\"a\"}],\"nextPageToken\":\"p2\"}")
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[{\"appId\":\"1:1:ios:b\",\"bundleId\":\"b\"}]}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var apps = new System.Collections.Generic.List<Firebase.Management.Models.IosApp>();
            await foreach (var app in client.Apps.ListIosAsync("acme-prod", CancellationToken.None))
            {
                apps.Add(app);
            }

            Assert.Equal(new[] { "a", "b" }, apps.Select(a => a.BundleId));
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task ListWebAsync_PaginatesInternally()
        {
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[{\"appId\":\"1:1:web:a\",\"displayName\":\"A\"}],\"nextPageToken\":\"p2\"}")
                .EnqueueJson(HttpStatusCode.OK, "{\"apps\":[{\"appId\":\"1:1:web:b\",\"displayName\":\"B\"}]}");
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var apps = new System.Collections.Generic.List<Firebase.Management.Models.WebApp>();
            await foreach (var app in client.Apps.ListWebAsync("acme-prod", CancellationToken.None))
            {
                apps.Add(app);
            }

            Assert.Equal(new[] { "A", "B" }, apps.Select(a => a.DisplayName));
            Assert.Equal(2, handler.Requests.Count);
        }

        // TC-POS-018: only the AndroidApp GetConfigAsync overload was covered before this run.
        [Fact]
        public async Task GetConfigAsync_IosOverload_DecodesBase64ConfigContents()
        {
            var app = new Firebase.Management.Models.IosApp { AppId = "1:1:ios:a", ProjectId = "acme-prod" };
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("android-app-config.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var config = await client.Apps.GetConfigAsync(app, CancellationToken.None);

            Assert.Equal("{\"hello\":\"world\"}", Encoding.UTF8.GetString(config));
            Assert.Contains("/iosApps/1:1:ios:a/config", handler.Requests[0].RequestUri!.ToString());
        }

        [Fact]
        public async Task GetConfigAsync_WebOverload_DecodesBase64ConfigContents()
        {
            var app = new Firebase.Management.Models.WebApp { AppId = "1:1:web:a", ProjectId = "acme-prod" };
            var handler = new FakeHttpMessageHandler()
                .EnqueueJson(HttpStatusCode.OK, Fixtures.Load("android-app-config.json"));
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            var config = await client.Apps.GetConfigAsync(app, CancellationToken.None);

            Assert.Equal("{\"hello\":\"world\"}", Encoding.UTF8.GetString(config));
            Assert.Contains("/webApps/1:1:web:a/config", handler.Requests[0].RequestUri!.ToString());
        }

        // TC-NEG-008: BUG-002 fixed — CreateAndroidAsync now guards against null/empty
        // packageName instead of silently omitting it from the request body (see BUG_REPORT.md;
        // the omission-not-validation behavior this test used to document was the bug).
        [Fact]
        public async Task CreateAndroidAsync_NullPackageName_ThrowsArgumentNullExceptionBeforeAnyHttpCall()
        {
            var handler = new FakeHttpMessageHandler();
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await Assert.ThrowsAsync<System.ArgumentNullException>(() =>
                client.Apps.CreateAndroidAsync("acme-prod", null!, "Acme Android", CancellationToken.None));

            Assert.Empty(handler.Requests);
        }

        // TC-EDGE-005
        [Fact]
        public async Task CreateAndroidAsync_UnicodePackageName_RoundTripsThroughRequestBody()
        {
            const string unicodePackageName = "com.acme.日本語アプリ";
            string? capturedBody = null;
            var handler = new FakeHttpMessageHandler()
                .Enqueue(req =>
                {
                    capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(Fixtures.Load("operation-done-android-app.json"), Encoding.UTF8, "application/json"),
                    };
                });
            var client = new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));

            await client.Apps.CreateAndroidAsync("acme-prod", unicodePackageName, "Acme", CancellationToken.None);

            // JSON.NET escapes non-ASCII by default unless configured otherwise; either raw or
            // \uXXXX-escaped is correct as long as it round-trips — decode and compare.
            var deserialized = Newtonsoft.Json.Linq.JObject.Parse(capturedBody!);
            Assert.Equal(unicodePackageName, (string?)deserialized["packageName"]);
        }
    }
}
