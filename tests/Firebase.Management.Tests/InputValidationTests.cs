using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Models;
using Firebase.Management.Tests.TestSupport;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    // Regression coverage for BUG-002 (.system-tester/2026-09-06_01-06-47/BUG_REPORT.md): every
    // public method that previously accepted null/empty strings with no guard now throws
    // immediately, before any HTTP call, rather than silently sending malformed requests or
    // omitting required fields. One file so the fix's full scope is visible in one place, rather
    // than scattered one-off additions across each client's own test file.
    public class InputValidationTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        private static Firebase.Management.FirebaseManagementClient Client(out FakeHttpMessageHandler handler)
        {
            handler = new FakeHttpMessageHandler();
            return new Firebase.Management.FirebaseManagementClient(FakeCredential(), new HttpClient(handler));
        }

        [Fact]
        public async Task Projects_DeleteAsync_NullProjectId_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() => client.Projects.DeleteAsync(null!, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Apps_CreateIosAsync_NullBundleId_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                client.Apps.CreateIosAsync("acme-prod", null!, "Acme iOS", CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Apps_CreateWebAsync_EmptyDisplayName_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                client.Apps.CreateWebAsync("acme-prod", "", CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Apps_ListAndroidAsync_NullProjectId_ThrowsBeforeEnumeration()
        {
            var client = Client(out var handler);

            // The guard must fire when ListAndroidAsync is *called*, not deferred until the
            // caller starts enumerating — that's exactly the C#-iterator gotcha this fix avoids.
            var exception = Record.Exception(() => client.Apps.ListAndroidAsync(null!, CancellationToken.None));

            Assert.IsType<ArgumentNullException>(exception);
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Apps_ListIosAsync_NullProjectId_ThrowsBeforeEnumeration()
        {
            var client = Client(out var handler);
            var exception = Record.Exception(() => client.Apps.ListIosAsync(null!, CancellationToken.None));
            Assert.IsType<ArgumentNullException>(exception);
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Apps_ListWebAsync_NullProjectId_ThrowsBeforeEnumeration()
        {
            var client = Client(out var handler);
            var exception = Record.Exception(() => client.Apps.ListWebAsync(null!, CancellationToken.None));
            Assert.IsType<ArgumentNullException>(exception);
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Apps_GetConfigAsync_NullAndroidApp_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                client.Apps.GetConfigAsync((AndroidApp)null!, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Apps_GetConfigAsync_NullIosApp_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                client.Apps.GetConfigAsync((IosApp)null!, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task Apps_GetConfigAsync_NullWebApp_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                client.Apps.GetConfigAsync((WebApp)null!, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task ServiceAccounts_ProvisionAsync_NullProjectId_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                client.ServiceAccounts.ProvisionAsync(null!, "app-admin", new[] { Roles.FirebaseSdkAdmin }, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task ServiceAccounts_ProvisionAsync_EmptyAccountId_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                client.ServiceAccounts.ProvisionAsync("acme-prod", "", new[] { Roles.FirebaseSdkAdmin }, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public void ServiceAccounts_ListKeysAsync_NullServiceAccountName_ThrowsBeforeEnumeration()
        {
            var client = Client(out var handler);
            var exception = Record.Exception(() => client.ServiceAccounts.ListKeysAsync(null!, CancellationToken.None));
            Assert.IsType<ArgumentNullException>(exception);
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task ServiceAccounts_DeleteKeyAsync_NullKeyName_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() => client.ServiceAccounts.DeleteKeyAsync(null!, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task AppDistribution_UploadAsync_NullAndroidApp_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                client.AppDistribution.UploadAsync((AndroidApp)null!, "./app.apk", cancellationToken: CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task AppDistribution_UploadAsync_NullIosApp_Throws()
        {
            var client = Client(out var handler);
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                client.AppDistribution.UploadAsync((IosApp)null!, "./app.ipa", cancellationToken: CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task AppDistribution_UploadAsync_EmptyBinaryPath_ThrowsBeforeFileAccess()
        {
            var app = new AndroidApp { AppId = "1:1:android:a", ProjectId = "p", ProjectNumber = "1", PackageName = "com.a" };
            var client = Client(out var handler);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                client.AppDistribution.UploadAsync(app, "", cancellationToken: CancellationToken.None));
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public void FirebaseAppRegistry_GetApp_NullProjectId_Throws()
        {
            using var registry = new Firebase.Management.FirebaseAppRegistry(_ => FakeCredential());
            Assert.Throws<ArgumentNullException>(() => registry.GetApp(null!));
        }

        [Fact]
        public void FirebaseAppRegistry_GetApp_EmptyProjectId_Throws()
        {
            using var registry = new Firebase.Management.FirebaseAppRegistry(_ => FakeCredential());
            Assert.Throws<ArgumentException>(() => registry.GetApp(""));
        }
    }
}
