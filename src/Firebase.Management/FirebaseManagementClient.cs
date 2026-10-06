using System;
using System.Net.Http;
using Firebase.Management.Apps;
using Firebase.Management.AppDistribution;
using Firebase.Management.Internal;
using Firebase.Management.Projects;
using Firebase.Management.ServiceAccounts;
using Google.Apis.Auth.OAuth2;

namespace Firebase.Management
{
    /// <summary>
    /// Entry point for provisioning and managing Firebase projects: creating
    /// projects, registering apps, minting service account keys, and
    /// distributing builds — everything <c>FirebaseAdmin</c> (runtime-only,
    /// single-project) cannot do. One credential can manage as many projects as
    /// it has access to.
    /// </summary>
    /// <example>
    /// <code>
    /// var firebase = new FirebaseManagementClient(GoogleCredential.FromFile("provisioner.json"));
    ///
    /// FirebaseProject project = await firebase.Projects.CreateAsync(new CreateProjectRequest {
    ///     ProjectId      = "acme-prod",
    ///     DisplayName    = "Acme",
    ///     Organization   = "123456789",
    ///     BillingAccount = "01ABCD-234567-89EFAB",
    /// }, ct);
    ///
    /// AndroidApp app = await firebase.Apps.CreateAndroidAsync(project.ProjectId, "com.acme.app", "Acme Android", ct);
    /// byte[] config = await firebase.Apps.GetConfigAsync(app, ct);
    ///
    /// ServiceAccountKey key = await firebase.ServiceAccounts.ProvisionAsync(
    ///     project.ProjectId, "app-admin", new[] { Roles.FirebaseSdkAdmin }, ct);
    ///
    /// await firebase.AppDistribution.UploadAsync(app, "./app.apk", groups: new[] { "qa" }, emails: new[] { "tester@example.com" }, notes: "build 42", cancellationToken: ct);
    /// </code>
    /// </example>
    public sealed class FirebaseManagementClient
    {
        /// <summary>Creates, lists, and deletes Firebase projects.</summary>
        public ProjectsClient Projects { get; }

        /// <summary>Registers and configures Android, iOS, and web apps within a project.</summary>
        public AppsClient Apps { get; }

        /// <summary>Provisions service accounts and their keys, and manages key rotation.</summary>
        public ServiceAccountsClient ServiceAccounts { get; }

        /// <summary>Uploads builds to Firebase App Distribution and distributes them to testers.</summary>
        public AppDistributionClient AppDistribution { get; }

        /// <summary>
        /// Creates a client that authenticates with <paramref name="credential"/> using a
        /// new, dedicated <see cref="HttpClient"/>. <paramref name="credential"/> may come from
        /// a file, Application Default Credentials, the metadata server, or Workload Identity
        /// Federation — this package only ever accepts the resulting <see cref="GoogleCredential"/>,
        /// never a path or raw key string.
        /// </summary>
        public FirebaseManagementClient(GoogleCredential credential)
            : this(credential, new HttpClient())
        {
        }

        /// <summary>
        /// Creates a client that authenticates with <paramref name="credential"/> and sends every
        /// request — including the generated Cloud Resource Manager, Cloud Billing, and IAM client
        /// calls — through <paramref name="httpClient"/>. Inject a fake <see cref="HttpMessageHandler"/>-backed
        /// client in tests to run with no network access at all.
        /// </summary>
        public FirebaseManagementClient(GoogleCredential credential, HttpClient httpClient)
        {
            if (credential == null)
            {
                throw new ArgumentNullException(nameof(credential));
            }
            if (httpClient == null)
            {
                throw new ArgumentNullException(nameof(httpClient));
            }

            credential = CredentialScoping.EnsureScoped(credential);

            var transport = new ManagementApiTransport(httpClient, credential);
            var poller = new OperationPoller();
            var resourceManager = GeneratedClientFactory.CreateResourceManager(httpClient, credential);
            var billing = GeneratedClientFactory.CreateBilling(httpClient, credential);
            var iam = GeneratedClientFactory.CreateIam(httpClient, credential);

            Projects = new ProjectsClient(transport, poller, resourceManager, billing);
            Apps = new AppsClient(transport, poller);
            ServiceAccounts = new ServiceAccountsClient(iam, resourceManager);
            AppDistribution = new AppDistributionClient(transport, poller);
        }
    }
}
