using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Firebase.Management.Internal;
using Firebase.Management.Models;
using Google.Apis.CloudResourceManager.v3;
using Google.Apis.Iam.v1;
using CrmData = Google.Apis.CloudResourceManager.v3.Data;
using IamData = Google.Apis.Iam.v1.Data;

namespace Firebase.Management.ServiceAccounts
{
    /// <summary>
    /// Provisions service accounts and their keys. <see cref="ProvisionAsync"/>
    /// is a three-step sequence — create the service account, grant it project
    /// roles (a getIamPolicy → append → setIamPolicy read-modify-write, retried
    /// on etag conflict), then mint a key — with the read-modify-write retry
    /// loop being the part worth having a package for.
    /// </summary>
    public sealed class ServiceAccountsClient
    {

        private readonly IamService _iam;
        private readonly CloudResourceManagerService _resourceManager;

        internal ServiceAccountsClient(IamService iam, CloudResourceManagerService resourceManager)
        {
            _iam = iam;
            _resourceManager = resourceManager;
        }

        /// <summary>
        /// Creates a service account named <paramref name="accountId"/> under
        /// <paramref name="projectId"/> (or reuses it if it already exists),
        /// grants it <paramref name="roles"/> on the project, and mints a new
        /// key for it. Google caps user-managed keys at 10 per service account
        /// (see docs/research-findings.md, Q12) — use <see cref="ListKeysAsync"/>
        /// and <see cref="DeleteKeyAsync"/> to rotate out old keys before that
        /// limit is hit.
        /// </summary>
        public async Task<ServiceAccountKey> ProvisionAsync(string projectId, string accountId, IEnumerable<string> roles, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(projectId, nameof(projectId));
            Guard.NotNullOrEmpty(accountId, nameof(accountId));
            // roles may legitimately be null or empty — that's the documented "grant nothing,
            // just create the account and key" contract (see ProvisionAsync_NullRoles_* /
            // ProvisionAsync_EmptyRolesArray_* tests), not a caller mistake to reject.

            var serviceAccount = await CreateOrReuseServiceAccountAsync(projectId, accountId, cancellationToken).ConfigureAwait(false);
            await GrantProjectRolesAsync(projectId, serviceAccount.Email, roles, cancellationToken).ConfigureAwait(false);
            return await CreateKeyAsync(serviceAccount, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Lists metadata for every key on a service account (never the private key material — see <see cref="ServiceAccountKeyMetadata"/>).</summary>
        public IAsyncEnumerable<ServiceAccountKeyMetadata> ListKeysAsync(string serviceAccountName, CancellationToken cancellationToken = default)
        {
            // Validated eagerly, here, rather than inside the iterator below: an async iterator
            // method's body (including any validation) doesn't run at all until the caller starts
            // enumerating (first MoveNextAsync), so a guard placed directly in an iterator method
            // would silently defer the exception instead of throwing when ListKeysAsync is called.
            Guard.NotNullOrEmpty(serviceAccountName, nameof(serviceAccountName));
            return ListKeysCoreAsync(serviceAccountName, cancellationToken);
        }

        private async IAsyncEnumerable<ServiceAccountKeyMetadata> ListKeysCoreAsync(string serviceAccountName, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            IamData.ListServiceAccountKeysResponse response;
            try
            {
                response = await _iam.Projects.ServiceAccounts.Keys.List(serviceAccountName).ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Google.GoogleApiException ex)
            {
                throw ExceptionMapper.FromGoogleApiException(ex);
            }

            foreach (var key in response.Keys ?? new List<IamData.ServiceAccountKey>())
            {
                yield return new ServiceAccountKeyMetadata
                {
                    Name = key.Name,
                    KeyType = key.KeyType,
                    ValidAfterTime = key.ValidAfterTimeDateTimeOffset,
                    ValidBeforeTime = key.ValidBeforeTimeDateTimeOffset,
                };
            }
        }

        /// <summary>Deletes a service account key, e.g. as part of rotation after provisioning a replacement.</summary>
        public async Task DeleteKeyAsync(string keyName, CancellationToken cancellationToken)
        {
            Guard.NotNullOrEmpty(keyName, nameof(keyName));

            try
            {
                await _iam.Projects.ServiceAccounts.Keys.Delete(keyName).ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Google.GoogleApiException ex)
            {
                throw ExceptionMapper.FromGoogleApiException(ex);
            }
        }

        private async Task<IamData.ServiceAccount> CreateOrReuseServiceAccountAsync(string projectId, string accountId, CancellationToken cancellationToken)
        {
            var request = new IamData.CreateServiceAccountRequest
            {
                AccountId = accountId,
                ServiceAccount = new IamData.ServiceAccount { DisplayName = accountId },
            };

            try
            {
                return await _iam.Projects.ServiceAccounts.Create(request, $"projects/{projectId}").ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Google.GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.Conflict)
            {
                var resourceName = $"projects/{projectId}/serviceAccounts/{accountId}@{projectId}.iam.gserviceaccount.com";
                try
                {
                    return await _iam.Projects.ServiceAccounts.Get(resourceName).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Google.GoogleApiException getEx)
                {
                    throw ExceptionMapper.FromGoogleApiException(getEx);
                }
            }
            catch (Google.GoogleApiException ex)
            {
                throw ExceptionMapper.FromGoogleApiException(ex);
            }
        }

        private async Task GrantProjectRolesAsync(string projectId, string serviceAccountEmail, IEnumerable<string> roles, CancellationToken cancellationToken)
        {
            var member = $"serviceAccount:{serviceAccountEmail}";
            var grants = (roles ?? Enumerable.Empty<string>()).Select(role => (role, member)).ToList();
            await ProjectIamPolicy.AddAsync(_resourceManager, projectId, grants, skipWhenUnchanged: false, cancellationToken).ConfigureAwait(false);
        }

        private async Task<ServiceAccountKey> CreateKeyAsync(IamData.ServiceAccount serviceAccount, CancellationToken cancellationToken)
        {
            try
            {
                var key = await _iam.Projects.ServiceAccounts.Keys
                    .Create(new IamData.CreateServiceAccountKeyRequest(), serviceAccount.Name)
                    .ExecuteAsync(cancellationToken).ConfigureAwait(false);

                var privateKeyJsonBytes = Convert.FromBase64String(key.PrivateKeyData);

                return new ServiceAccountKey
                {
                    Email = serviceAccount.Email,
                    ServiceAccountName = serviceAccount.Name,
                    KeyName = key.Name,
                    PrivateKeyJson = Encoding.UTF8.GetString(privateKeyJsonBytes),
                };
            }
            catch (Google.GoogleApiException ex)
            {
                throw ExceptionMapper.FromGoogleApiException(ex);
            }
        }
    }
}
