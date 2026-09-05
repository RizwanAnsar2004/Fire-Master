using System;
using Google.Apis.Auth.OAuth2;
using Xunit;

namespace Firebase.Management.Tests
{
    // FirebaseAppRegistry had zero test coverage before this QA run (TEST_CASES.md TC-POS-025/026).
    // FirebaseApp names are global to the process (FirebaseAdmin keeps its own static registry),
    // so every test here uses a fresh Guid-based project id and disposes its registry, to avoid
    // colliding with other tests or other runs in the same process.
    public class FirebaseAppRegistryTests
    {
        private static GoogleCredential FakeCredential() => GoogleCredential.FromAccessToken("fake-access-token");

        // TC-POS-025
        [Fact]
        public void GetApp_CalledTwiceForSameProject_ReturnsTheSameCachedInstance()
        {
            var projectId = $"p-{Guid.NewGuid():N}";
            using var registry = new FirebaseAppRegistry(_ => FakeCredential());

            var first = registry.GetApp(projectId);
            var second = registry.GetApp(projectId);

            Assert.Same(first, second);
        }

        // TC-POS-026
        [Fact]
        public void GetApp_CalledForTwoDifferentProjects_ReturnsDistinctInstances()
        {
            var projectId1 = $"p-{Guid.NewGuid():N}";
            var projectId2 = $"p-{Guid.NewGuid():N}";
            using var registry = new FirebaseAppRegistry(_ => FakeCredential());

            var app1 = registry.GetApp(projectId1);
            var app2 = registry.GetApp(projectId2);

            Assert.NotSame(app1, app2);
            Assert.Equal(projectId1, app1.Options.ProjectId);
            Assert.Equal(projectId2, app2.Options.ProjectId);
        }

        [Fact]
        public void GetApp_UsesTheCredentialFactoryForTheRequestedProjectId()
        {
            var projectId = $"p-{Guid.NewGuid():N}";
            string? requestedProjectId = null;
            using var registry = new FirebaseAppRegistry(id =>
            {
                requestedProjectId = id;
                return FakeCredential();
            });

            registry.GetApp(projectId);

            Assert.Equal(projectId, requestedProjectId);
        }

        [Fact]
        public void GetApp_CredentialFactoryCalledOnlyOncePerProject_NotOncePerGetAppCall()
        {
            var projectId = $"p-{Guid.NewGuid():N}";
            var callCount = 0;
            using var registry = new FirebaseAppRegistry(_ =>
            {
                callCount++;
                return FakeCredential();
            });

            registry.GetApp(projectId);
            registry.GetApp(projectId);
            registry.GetApp(projectId);

            Assert.Equal(1, callCount); // cache hit on 2nd/3rd call — factory not re-invoked
        }

        [Fact]
        public void Constructor_NullCredentialFactory_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new FirebaseAppRegistry(null!));
        }

        [Fact]
        public void Dispose_DeletesAllCachedApps_SoTheSameProjectIdCanBeUsedAgainInANewRegistry()
        {
            var projectId = $"p-{Guid.NewGuid():N}";
            var registry = new FirebaseAppRegistry(_ => FakeCredential());
            registry.GetApp(projectId);

            registry.Dispose();

            // If Dispose() didn't actually call FirebaseApp.Delete() internally, creating a new
            // registry and asking for the same project id again would throw ("app already exists").
            using var secondRegistry = new FirebaseAppRegistry(_ => FakeCredential());
            var exception = Record.Exception(() => secondRegistry.GetApp(projectId));

            Assert.Null(exception);
        }
    }
}
