using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Firebase.Management.Internal;
using Firebase.Management.Models;

namespace Firebase.Management.Apps
{
    /// <summary>
    /// Registers Android, iOS, and web apps under a Firebase project, and
    /// downloads their config artifacts (<c>google-services.json</c>,
    /// <c>GoogleService-Info.plist</c>, or the web config object).
    /// </summary>
    public sealed class AppsClient
    {
        private const string BaseUrl = ManagementApiTransport.FirebaseManagementBaseUrl;

        private readonly ManagementApiTransport _transport;
        private readonly OperationPoller _poller;

        internal AppsClient(ManagementApiTransport transport, OperationPoller poller)
        {
            _transport = transport;
            _poller = poller;
        }

        /// <summary>
        /// Registers an Android app, or returns the existing app if
        /// <paramref name="packageName"/> is already registered under this project.
        /// </summary>
        public async Task<AndroidApp> CreateAndroidAsync(string projectId, string packageName, string? displayName, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            Guard.NotNullOrEmpty(packageName, nameof(packageName));

            var url = $"{BaseUrl}/projects/{projectId}/androidApps";
            var body = new { packageName, displayName };

            try
            {
                var operation = await _transport.PostAsync<Operation>(url, body, cancellationToken).ConfigureAwait(false);
                var app = await _poller.PollJsonOperationAsync<AndroidApp>(_transport, operation, BaseUrl, cancellationToken).ConfigureAwait(false);
                app.ProjectNumber = AppIdParsing.ExtractProjectNumber(app.AppId);
                return app;
            }
            catch (ProjectIdUnavailableException)
            {
                var existing = await FindAsync(ListAndroidAsync(projectId, cancellationToken), a => a.PackageName == packageName).ConfigureAwait(false);
                if (existing == null)
                {
                    throw;
                }
                return existing;
            }
        }

        /// <summary>
        /// Registers an iOS app, or returns the existing app if <paramref name="bundleId"/>
        /// is already registered under this project.
        /// </summary>
        public async Task<IosApp> CreateIosAsync(string projectId, string bundleId, string? displayName, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            Guard.NotNullOrEmpty(bundleId, nameof(bundleId));

            var url = $"{BaseUrl}/projects/{projectId}/iosApps";
            var body = new { bundleId, displayName };

            try
            {
                var operation = await _transport.PostAsync<Operation>(url, body, cancellationToken).ConfigureAwait(false);
                var app = await _poller.PollJsonOperationAsync<IosApp>(_transport, operation, BaseUrl, cancellationToken).ConfigureAwait(false);
                app.ProjectNumber = AppIdParsing.ExtractProjectNumber(app.AppId);
                return app;
            }
            catch (ProjectIdUnavailableException)
            {
                var existing = await FindAsync(ListIosAsync(projectId, cancellationToken), a => a.BundleId == bundleId).ConfigureAwait(false);
                if (existing == null)
                {
                    throw;
                }
                return existing;
            }
        }

        /// <summary>
        /// Registers a web app, or returns the existing app if <paramref name="displayName"/>
        /// is already registered under this project.
        /// </summary>
        /// <remarks>
        /// Unlike Android's <c>packageName</c> or iOS's <c>bundleId</c>, a web app's
        /// <c>displayName</c> is not a uniqueness-enforced key on Google's side — creating two
        /// web apps with the same display name does not 409. So idempotency here can't rely on
        /// catching <see cref="ProjectIdUnavailableException"/> the way <see cref="CreateAndroidAsync"/>
        /// and <see cref="CreateIosAsync"/> do (confirmed against the live API: that catch never
        /// fired, and two identical calls produced two distinct web apps). Instead this lists
        /// existing web apps and reuses a display-name match before creating one. That check is
        /// not atomic with the create, so two callers racing with the same display name can still
        /// both create an app; the exception fallback below stays as a second chance for the rare
        /// case where Google does reject the create.
        /// </remarks>
        public async Task<WebApp> CreateWebAsync(string projectId, string displayName, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            Guard.NotNullOrEmpty(displayName, nameof(displayName));

            var preExisting = await FindAsync(ListWebAsync(projectId, cancellationToken), a => a.DisplayName == displayName).ConfigureAwait(false);
            if (preExisting != null)
            {
                return preExisting;
            }

            var url = $"{BaseUrl}/projects/{projectId}/webApps";
            var body = new { displayName };

            try
            {
                var operation = await _transport.PostAsync<Operation>(url, body, cancellationToken).ConfigureAwait(false);
                return await _poller.PollJsonOperationAsync<WebApp>(_transport, operation, BaseUrl, cancellationToken).ConfigureAwait(false);
            }
            catch (ProjectIdUnavailableException)
            {
                var existing = await FindAsync(ListWebAsync(projectId, cancellationToken), a => a.DisplayName == displayName).ConfigureAwait(false);
                if (existing == null)
                {
                    throw;
                }
                return existing;
            }
        }

        /// <summary>Lists every Android app registered under a project, paginating internally.</summary>
        public IAsyncEnumerable<AndroidApp> ListAndroidAsync(string projectId, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            return ListAppsAsync<AndroidApp>($"{BaseUrl}/projects/{projectId}/androidApps", cancellationToken);
        }

        /// <summary>Lists every iOS app registered under a project, paginating internally.</summary>
        public IAsyncEnumerable<IosApp> ListIosAsync(string projectId, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            return ListAppsAsync<IosApp>($"{BaseUrl}/projects/{projectId}/iosApps", cancellationToken);
        }

        /// <summary>Lists every web app registered under a project, paginating internally.</summary>
        public IAsyncEnumerable<WebApp> ListWebAsync(string projectId, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            return ListAppsAsync<WebApp>($"{BaseUrl}/projects/{projectId}/webApps", cancellationToken);
        }

        /// <summary>Downloads the <c>google-services.json</c> artifact for an Android app.</summary>
        public Task<byte[]> GetConfigAsync(AndroidApp app, CancellationToken cancellationToken)
        {
            Guard.NotNull(app, nameof(app));
            return GetConfigAsync($"{BaseUrl}/projects/{app.ProjectId}/androidApps/{app.AppId}/config", cancellationToken);
        }

        /// <summary>Downloads the <c>GoogleService-Info.plist</c> artifact for an iOS app.</summary>
        public Task<byte[]> GetConfigAsync(IosApp app, CancellationToken cancellationToken)
        {
            Guard.NotNull(app, nameof(app));
            return GetConfigAsync($"{BaseUrl}/projects/{app.ProjectId}/iosApps/{app.AppId}/config", cancellationToken);
        }

        /// <summary>Downloads the web config artifact for a web app.</summary>
        public Task<byte[]> GetConfigAsync(WebApp app, CancellationToken cancellationToken)
        {
            Guard.NotNull(app, nameof(app));
            return GetConfigAsync($"{BaseUrl}/projects/{app.ProjectId}/webApps/{app.AppId}/config", cancellationToken);
        }

        private async Task<byte[]> GetConfigAsync(string url, CancellationToken cancellationToken)
        {
            var response = await _transport.GetAsync<AppConfigResponse>(url, cancellationToken).ConfigureAwait(false);
            return Convert.FromBase64String(response.ConfigFileContentsBase64 ?? "");
        }

        private async IAsyncEnumerable<TApp> ListAppsAsync<TApp>(string baseUrl, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            string? pageToken = null;
            do
            {
                var url = $"{baseUrl}?pageSize=1000" + (pageToken != null ? $"&pageToken={Uri.EscapeDataString(pageToken)}" : "");
                var page = await _transport.GetAsync<ListAppsResponse<TApp>>(url, cancellationToken).ConfigureAwait(false);

                foreach (var app in page.Apps ?? new List<TApp>())
                {
                    yield return app;
                }

                pageToken = page.NextPageToken;
            }
            while (!string.IsNullOrEmpty(pageToken));
        }

        private static async Task<TApp?> FindAsync<TApp>(IAsyncEnumerable<TApp> apps, Func<TApp, bool> predicate) where TApp : class
        {
            await foreach (var app in apps)
            {
                if (predicate(app))
                {
                    return app;
                }
            }
            return null;
        }
    }
}
