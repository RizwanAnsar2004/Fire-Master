using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Firebase.Management.Internal;
using Firebase.Management.Models;
using Google.Apis.CloudResourceManager.v3;
using Newtonsoft.Json.Linq;
using BillingData = Google.Apis.Cloudbilling.v1.Data;
using CrmData = Google.Apis.CloudResourceManager.v3.Data;

namespace Firebase.Management.Projects
{
    /// <summary>
    /// Creates, lists, and deletes Firebase projects. <see cref="CreateAsync"/> is
    /// the vertical slice every other client in this package follows: a Cloud
    /// Resource Manager project create (generated client), an optional billing
    /// link (generated client), Service Usage's <c>batchEnable</c> and Firebase
    /// Management's <c>addFirebase</c> (both hand-written REST, through
    /// <see cref="Internal.ManagementApiTransport"/>), each polled to completion internally.
    /// </summary>
    public sealed class ProjectsClient
    {
        private readonly ManagementApiTransport _transport;
        private readonly OperationPoller _poller;
        private readonly CloudResourceManagerService _resourceManager;
        private readonly Google.Apis.Cloudbilling.v1.CloudbillingService _billing;

        internal ProjectsClient(
            ManagementApiTransport transport,
            OperationPoller poller,
            CloudResourceManagerService resourceManager,
            Google.Apis.Cloudbilling.v1.CloudbillingService billing)
        {
            _transport = transport;
            _poller = poller;
            _resourceManager = resourceManager;
            _billing = billing;
        }

        /// <summary>
        /// Creates a new Firebase project, or returns the existing one if
        /// <see cref="CreateProjectRequest.ProjectId"/> already belongs to the
        /// caller (project creation is irreversible and quota-limited, so this
        /// call is safe to retry after a partial failure). Performs, in order:
        /// Cloud Resource Manager project creation, an optional billing link,
        /// Service Usage's <c>batchEnable</c> for Firebase Management and App
        /// Distribution, and <c>addFirebase</c> — polling each asynchronous step
        /// internally before returning.
        /// </summary>
        public async Task<FirebaseProject> CreateAsync(CreateProjectRequest request, CancellationToken cancellationToken)
        {
            Guard.NotNull(request, nameof(request));
            Guard.NotNullOrEmpty(request.ProjectId, nameof(request.ProjectId));

            await CreateOrReuseCloudProjectAsync(request, cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(request.BillingAccount))
            {
                await LinkBillingAsync(request.ProjectId, request.BillingAccount!, cancellationToken).ConfigureAwait(false);
            }

            await EnableFirebaseServicesAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);

            return await AddFirebaseAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Grants <paramref name="role"/> on the project to each of <paramref name="members"/> — e.g. making people Firebase
        /// admins of a project this credential created, which otherwise only the credential itself can open. A member is
        /// an IAM principal (<c>user:a@b.com</c>, <c>group:…</c>, <c>serviceAccount:…</c>, <c>domain:…</c>); a bare email
        /// is taken as <c>user:</c>, or <c>serviceAccount:</c> for a <c>*.gserviceaccount.com</c> address. Safe to call on
        /// every build: when everyone already has the role nothing is written. Organizations that restrict members to
        /// their own domain refuse outside accounts with <see cref="Exceptions.PermissionDeniedException"/> or a
        /// <see cref="Exceptions.FirebaseManagementException"/> naming the policy.
        /// </summary>
        /// <returns>Whether the project's IAM policy changed.</returns>
        public Task<bool> GrantRoleAsync(string projectId, string role, IEnumerable<string> members, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            Guard.NotNullOrEmpty(role, nameof(role));
            Guard.NotNull(members, nameof(members));

            var grants = members
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => (role, Principal(m.Trim())))
                .Distinct()
                .ToList();
            return GrantAsync(projectId, grants, cancellationToken);
        }

        private async Task<bool> GrantAsync(string projectId, List<(string Role, string Member)> grants, CancellationToken cancellationToken)
            => (await ProjectIamPolicy.AddAsync(_resourceManager, projectId, grants, skipWhenUnchanged: true, cancellationToken).ConfigureAwait(false)).Count > 0;

        /// <summary>
        /// Makes each member a Firebase admin (<see cref="Roles.FirebaseAdmin"/>) of the project and reports, per member,
        /// whether they were added, already were one, or were refused. One bad member — an address that is not a Google
        /// account (<see cref="Exceptions.MemberNotFoundException"/>) or outside the organization's allowed domains
        /// (<see cref="Exceptions.MemberNotAllowedException"/>) — does not stop the others: everyone is tried in one policy
        /// update first, and only if Google refuses a member is each tried on their own. Failures that are not about a
        /// member (no permission on the project, a rejected credential) are thrown as usual. Members are written as for
        /// <see cref="GrantRoleAsync"/>; nothing is written when everyone already is an admin.
        /// </summary>
        public async Task<IReadOnlyList<AdminGrantResult>> AddFirebaseAdminsAsync(string projectId, IEnumerable<string> members, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            Guard.NotNull(members, nameof(members));

            var principals = members.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => Principal(m.Trim())).Distinct().ToList();
            if (principals.Count == 0)
            {
                return Array.Empty<AdminGrantResult>();
            }

            try
            {
                var added = await ProjectIamPolicy.AddAsync(
                    _resourceManager, projectId, principals.Select(p => (Roles.FirebaseAdmin, p)).ToList(), skipWhenUnchanged: true, cancellationToken).ConfigureAwait(false);
                return principals
                    .Select(p => new AdminGrantResult(p, added.Any(a => a.Member == p) ? AdminGrantOutcome.Added : AdminGrantOutcome.AlreadyAdmin))
                    .ToList();
            }
            catch (FirebaseManagementException ex) when (IsAboutAMember(ex))
            {
                if (principals.Count == 1)
                {
                    return new[] { new AdminGrantResult(principals[0], AdminGrantOutcome.Refused, ex) };
                }
            }

            // Google refused the batch because of somebody in it: find out who, one at a time.
            var results = new List<AdminGrantResult>();
            foreach (var principal in principals)
            {
                try
                {
                    var added = await ProjectIamPolicy.AddAsync(
                        _resourceManager, projectId, new[] { (Roles.FirebaseAdmin, principal) }, skipWhenUnchanged: true, cancellationToken).ConfigureAwait(false);
                    results.Add(new AdminGrantResult(principal, added.Count > 0 ? AdminGrantOutcome.Added : AdminGrantOutcome.AlreadyAdmin));
                }
                catch (FirebaseManagementException ex) when (IsAboutAMember(ex))
                {
                    results.Add(new AdminGrantResult(principal, AdminGrantOutcome.Refused, ex));
                }
            }
            return results;
        }

        private static bool IsAboutAMember(FirebaseManagementException ex) => ex is MemberNotFoundException || ex is MemberNotAllowedException;

        private static string Principal(string member) =>
            member.Contains(":") ? member
            : member.EndsWith(".gserviceaccount.com", StringComparison.OrdinalIgnoreCase) ? "serviceAccount:" + member
            : "user:" + member;

        /// <summary>Retrieves a single Firebase project by id.</summary>
        public Task<FirebaseProject> GetAsync(string projectId, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));

            var url = $"{ManagementApiTransport.FirebaseManagementBaseUrl}/projects/{projectId}";
            return _transport.GetAsync<FirebaseProject>(url, cancellationToken);
        }

        /// <summary>Lists every Firebase project the caller can access, paginating internally.</summary>
        public async IAsyncEnumerable<FirebaseProject> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            string? pageToken = null;
            do
            {
                var url = $"{ManagementApiTransport.FirebaseManagementBaseUrl}/projects?pageSize=1000"
                    + (pageToken != null ? $"&pageToken={Uri.EscapeDataString(pageToken)}" : "");
                var page = await _transport.GetAsync<ListProjectsResponse>(url, cancellationToken).ConfigureAwait(false);

                foreach (var project in page.Results ?? new List<FirebaseProject>())
                {
                    yield return project;
                }

                pageToken = page.NextPageToken;
            }
            while (!string.IsNullOrEmpty(pageToken));
        }

        /// <summary>Deletes a Firebase project. This is irreversible after Google's 30-day recovery window (see docs/research-findings.md, Q10).</summary>
        public async Task DeleteAsync(string projectId, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));

            try
            {
                var operation = await _resourceManager.Projects.Delete($"projects/{projectId}").ExecuteAsync(cancellationToken).ConfigureAwait(false);
                await _poller.PollAsync<CrmData.Operation, JObject>(
                    ct => _resourceManager.Operations.Get(operation.Name).ExecuteAsync(ct),
                    op => op.Done ?? false,
                    op => op.Error?.Message,
                    op => op.Response == null ? new JObject() : DeserializeGeneratedResponse<JObject>(op.Response),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Google.GoogleApiException ex)
            {
                throw ExceptionMapper.FromGoogleApiException(ex);
            }
        }

        private async Task CreateOrReuseCloudProjectAsync(CreateProjectRequest request, CancellationToken cancellationToken)
        {
            var project = new CrmData.Project
            {
                ProjectId = request.ProjectId,
                DisplayName = request.DisplayName ?? request.ProjectId,
            };

            if (!string.IsNullOrEmpty(request.Organization))
            {
                project.Parent = request.OrganizationIsFolder ? $"folders/{request.Organization}" : $"organizations/{request.Organization}";
            }

            try
            {
                var operation = await _resourceManager.Projects.Create(project).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                await _poller.PollAsync<CrmData.Operation, CrmData.Project>(
                    ct => _resourceManager.Operations.Get(operation.Name).ExecuteAsync(ct),
                    op => op.Done ?? false,
                    op => op.Error?.Message,
                    op => DeserializeGeneratedResponse<CrmData.Project>(op.Response),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Google.GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.Conflict)
            {
                var isCallersOwnProject = await TryGetOwnCloudProjectAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);
                if (!isCallersOwnProject)
                {
                    // The id is taken by someone else entirely — a real conflict, not our idempotent case.
                    throw ExceptionMapper.FromGoogleApiException(ex);
                }
                // Else: it's the caller's own project from a previous attempt. Fall through and
                // continue the pipeline — billing link, batchEnable, and addFirebase are all
                // themselves safe to repeat.
            }
            catch (Google.GoogleApiException ex)
            {
                throw ExceptionMapper.FromGoogleApiException(ex);
            }
        }

        private async Task<bool> TryGetOwnCloudProjectAsync(string projectId, CancellationToken cancellationToken)
        {
            try
            {
                await _resourceManager.Projects.Get($"projects/{projectId}").ExecuteAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Google.GoogleApiException)
            {
                return false;
            }
        }

        private async Task LinkBillingAsync(string projectId, string billingAccount, CancellationToken cancellationToken)
        {
            try
            {
                var billingInfo = new BillingData.ProjectBillingInfo
                {
                    BillingAccountName = $"billingAccounts/{billingAccount}",
                };
                await _billing.Projects.UpdateBillingInfo(billingInfo, $"projects/{projectId}").ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Google.GoogleApiException ex)
            {
                throw ExceptionMapper.FromGoogleApiException(ex);
            }
        }

        private async Task EnableFirebaseServicesAsync(string projectId, CancellationToken cancellationToken)
        {
            var url = $"{ManagementApiTransport.ServiceUsageBaseUrl}/projects/{projectId}/services:batchEnable";
            var body = new { serviceIds = new[] { "firebase.googleapis.com", "firebaseappdistribution.googleapis.com" } };
            var operation = await _transport.PostAsync<Operation>(url, body, cancellationToken).ConfigureAwait(false);
            await _poller.PollJsonOperationAsync<JObject>(_transport, operation, ManagementApiTransport.ServiceUsageBaseUrl, cancellationToken).ConfigureAwait(false);
        }

        private async Task<FirebaseProject> AddFirebaseAsync(string projectId, CancellationToken cancellationToken)
        {
            var url = $"{ManagementApiTransport.FirebaseManagementBaseUrl}/projects/{projectId}:addFirebase";
            try
            {
                var operation = await _transport.PostAsync<Operation>(url, null, cancellationToken).ConfigureAwait(false);
                return await _poller.PollJsonOperationAsync<FirebaseProject>(_transport, operation, ManagementApiTransport.FirebaseManagementBaseUrl, cancellationToken).ConfigureAwait(false);
            }
            catch (ProjectIdUnavailableException)
            {
                // Firebase was already added to this project by a previous attempt — idempotent no-op.
                return await GetAsync(projectId, cancellationToken).ConfigureAwait(false);
            }
        }

        private static T? DeserializeGeneratedResponse<T>(IDictionary<string, object>? response) where T : class
        {
            if (response == null)
            {
                return null;
            }
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(response);
            return Newtonsoft.Json.JsonConvert.DeserializeObject<T>(json);
        }
    }
}
