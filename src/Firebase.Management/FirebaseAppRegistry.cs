using System;
using System.Collections.Concurrent;
using Firebase.Management.Internal;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;

namespace Firebase.Management
{
    /// <summary>
    /// Caches one <see cref="FirebaseApp"/> per project id, built from that
    /// project's stored credential. This is the one permitted bridge to
    /// <c>FirebaseAdmin</c> in this package: it hands back a plain
    /// <see cref="FirebaseApp"/> for the caller to invoke runtime SDK methods
    /// on directly (Auth, FCM, Firestore, ...) — it does not wrap or re-expose
    /// any of <see cref="FirebaseApp"/>'s own members, so it never pins
    /// consumers to a particular <c>FirebaseAdmin</c> version beyond whatever
    /// they already reference themselves. Management (this package) and
    /// runtime (<c>FirebaseAdmin</c>) stay on separate planes; this is just the
    /// seam between "many projects, one credential" and "one project, one app
    /// instance," which every multi-tenant consumer needs and would otherwise
    /// have to write itself.
    /// </summary>
    public sealed class FirebaseAppRegistry : IDisposable
    {
        private readonly ConcurrentDictionary<string, FirebaseApp> _apps = new ConcurrentDictionary<string, FirebaseApp>();
        private readonly Func<string, GoogleCredential> _credentialForProject;

        /// <summary>
        /// Creates a registry that builds each project's <see cref="GoogleCredential"/> on
        /// demand via <paramref name="credentialForProject"/> — typically by reading that
        /// project's key (e.g. from a <see cref="Models.ServiceAccountKey"/> minted earlier by
        /// <c>ServiceAccounts.ProvisionAsync</c>) out of your own storage. This package does not
        /// persist keys itself (see "Non-goals": no state persistence) — that storage is yours.
        /// </summary>
        public FirebaseAppRegistry(Func<string, GoogleCredential> credentialForProject)
        {
            _credentialForProject = credentialForProject ?? throw new ArgumentNullException(nameof(credentialForProject));
        }

        /// <summary>Returns the cached <see cref="FirebaseApp"/> for <paramref name="projectId"/>, creating it on first use.</summary>
        public FirebaseApp GetApp(string projectId)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));

            return _apps.GetOrAdd(projectId, id => FirebaseApp.Create(
                new AppOptions { Credential = _credentialForProject(id), ProjectId = id },
                id));
        }

        /// <summary>Deletes every cached <see cref="FirebaseApp"/>.</summary>
        public void Dispose()
        {
            foreach (var app in _apps.Values)
            {
                app.Delete();
            }
            _apps.Clear();
        }
    }
}
