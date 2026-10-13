using System.Net.Http;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Cloudbilling.v1;
using Google.Apis.CloudResourceManager.v3;
using Google.Apis.Http;
using Google.Apis.Iam.v1;
using Google.Apis.Services;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// Builds the generated Google.Apis service clients (Cloud Resource
    /// Manager, Cloud Billing, IAM) so they authenticate with the same
    /// <see cref="GoogleCredential"/> and send requests through the same
    /// constructor-injected <see cref="HttpClient"/> as
    /// <see cref="ManagementApiTransport"/> — see
    /// <see cref="InjectedHttpClientFactory"/> for how that routing works.
    /// </summary>
    internal static class GeneratedClientFactory
    {
        private const string ApplicationName = "Firebase.Management";

        public static CloudResourceManagerService CreateResourceManager(HttpClient httpClient, GoogleCredential credential)
            => new CloudResourceManagerService(Initializer(httpClient, credential));

        public static CloudbillingService CreateBilling(HttpClient httpClient, GoogleCredential credential)
            => new CloudbillingService(Initializer(httpClient, credential));

        public static IamService CreateIam(HttpClient httpClient, GoogleCredential credential)
            => new IamService(Initializer(httpClient, credential));

        private static BaseClientService.Initializer Initializer(HttpClient httpClient, GoogleCredential credential)
            => new BaseClientService.Initializer
            {
                ApplicationName = ApplicationName,
                HttpClientInitializer = new TranslatingCredential(credential),
                HttpClientFactory = new InjectedHttpClientFactory(httpClient),
                DefaultExponentialBackOffPolicy = ExponentialBackOffPolicy.RecommendedOrDefault,
            };
    }
}
