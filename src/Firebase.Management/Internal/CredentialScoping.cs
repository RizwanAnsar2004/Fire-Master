using Google.Apis.Auth.OAuth2;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// A bare service-account credential (e.g. <see cref="GoogleCredential.FromFile(string)"/>
    /// on a downloaded key) carries no OAuth scope and no JWT audience, so every request through
    /// it fails before reaching Google with "Invalid OAuth scope or ID token audience provided."
    /// Application Default Credentials and user credentials already carry scope, so
    /// <see cref="GoogleCredential.IsCreateScopedRequired"/> is false for them and this is a
    /// no-op — only the key-file path needed the fix.
    /// </summary>
    internal static class CredentialScoping
    {
        internal static readonly string[] RequiredScopes = { "https://www.googleapis.com/auth/cloud-platform" };

        public static GoogleCredential EnsureScoped(GoogleCredential credential)
            => credential.IsCreateScopedRequired ? credential.CreateScoped(RequiredScopes) : credential;
    }
}
