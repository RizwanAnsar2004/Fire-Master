using System.Security.Cryptography;
using Firebase.Management.Internal;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    // Regression coverage for the live-API finding: a credential built from a downloaded
    // service-account key file (GoogleCredential.FromFile/FromJson) carries no OAuth scope,
    // so every request through it used to fail before ever reaching Google with "Invalid
    // OAuth scope or ID token audience provided." Application Default Credentials never hit
    // this because they already carry scope — which is exactly why the gap went unnoticed
    // until a real key file was tried.
    public class CredentialScopingTests
    {
        private static string FakeServiceAccountJson()
        {
            using var rsa = RSA.Create(2048);
            var privateKeyPem = rsa.ExportPkcs8PrivateKeyPem();
            var escapedKey = privateKeyPem.Replace("\r\n", "\\n").Replace("\n", "\\n");

            return "{"
                + "\"type\":\"service_account\","
                + "\"project_id\":\"fake-project\","
                + "\"private_key_id\":\"fake-key-id\","
                + "\"private_key\":\"" + escapedKey + "\","
                + "\"client_email\":\"fake@fake-project.iam.gserviceaccount.com\","
                + "\"client_id\":\"123456789\","
                + "\"token_uri\":\"https://oauth2.googleapis.com/token\""
                + "}";
        }

        // GoogleCredential.FromJson is obsolete in favor of CredentialFactory, but that API
        // has no equivalent for "parse this in-memory JSON string" — only files/streams — so
        // this stays the simplest way to build a credential object for the assertions below
        // without touching disk.
#pragma warning disable CS0618
        private static GoogleCredential FakeUnscopedCredential() => GoogleCredential.FromJson(FakeServiceAccountJson());
#pragma warning restore CS0618

        [Fact]
        public void EnsureScoped_BareServiceAccountKey_ReceivesCloudPlatformScope()
        {
            var unscoped = FakeUnscopedCredential();
            Assert.True(unscoped.IsCreateScopedRequired);

            var scoped = CredentialScoping.EnsureScoped(unscoped);

            Assert.False(scoped.IsCreateScopedRequired);
        }

        [Fact]
        public void EnsureScoped_AlreadyScopedCredential_ReturnsSameInstanceUnchanged()
        {
            var alreadyScoped = GoogleCredential.FromAccessToken("fake-access-token");
            Assert.False(alreadyScoped.IsCreateScopedRequired);

            var result = CredentialScoping.EnsureScoped(alreadyScoped);

            Assert.Same(alreadyScoped, result);
        }

        [Fact]
        public void FirebaseManagementClient_AcceptsBareServiceAccountKey_WithoutThrowing()
        {
            var unscoped = FakeUnscopedCredential();

            // Construction must not throw even though the raw key carries no scope — scoping
            // happens internally. This is purely about the constructor succeeding; no request
            // is sent.
            var client = new Firebase.Management.FirebaseManagementClient(unscoped, new System.Net.Http.HttpClient());

            Assert.NotNull(client.Projects);
        }
    }
}
