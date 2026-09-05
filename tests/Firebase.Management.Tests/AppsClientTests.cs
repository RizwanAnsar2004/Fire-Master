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
    }
}
