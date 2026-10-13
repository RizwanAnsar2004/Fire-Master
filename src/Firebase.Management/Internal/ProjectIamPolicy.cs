using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Firebase.Management.Exceptions;
using Google.Apis.CloudResourceManager.v3;
using CrmData = Google.Apis.CloudResourceManager.v3.Data;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// Read-modify-write of a project's IAM policy, adding role bindings. IAM policy updates are optimistic (etag), so a
    /// concurrent writer makes setIamPolicy answer 409 — re-read and retry a bounded number of times.
    /// </summary>
    internal static class ProjectIamPolicy
    {
        private const int MaxAttempts = 5;

        /// <returns>The grants that were not there before (empty when every grant was already in place).</returns>
        public static async Task<IReadOnlyCollection<(string Role, string Member)>> AddAsync(
            CloudResourceManagerService resourceManager,
            string projectId,
            IReadOnlyCollection<(string Role, string Member)> grants,
            bool skipWhenUnchanged,
            CancellationToken cancellationToken)
        {
            if (grants.Count == 0)
            {
                return Array.Empty<(string, string)>();
            }

            var resource = $"projects/{projectId}";
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                if (attempt > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * Math.Pow(2, attempt - 1)), cancellationToken).ConfigureAwait(false);
                }

                CrmData.Policy policy;
                try
                {
                    policy = await resourceManager.Projects.GetIamPolicy(new CrmData.GetIamPolicyRequest(), resource).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Google.GoogleApiException ex)
                {
                    throw ExceptionMapper.FromGoogleApiException(ex);
                }

                policy.Bindings ??= new List<CrmData.Binding>();
                var added = new List<(string Role, string Member)>();
                foreach (var (role, member) in grants)
                {
                    var binding = policy.Bindings.FirstOrDefault(b => b.Role == role);
                    if (binding == null)
                    {
                        binding = new CrmData.Binding { Role = role, Members = new List<string>() };
                        policy.Bindings.Add(binding);
                    }
                    binding.Members ??= new List<string>();
                    if (!binding.Members.Contains(member))
                    {
                        binding.Members.Add(member);
                        added.Add((role, member));
                    }
                }

                if (added.Count == 0 && skipWhenUnchanged)
                {
                    return added;
                }

                try
                {
                    await resourceManager.Projects.SetIamPolicy(new CrmData.SetIamPolicyRequest { Policy = policy }, resource)
                        .ExecuteAsync(cancellationToken).ConfigureAwait(false);
                    return added;
                }
                catch (Google.GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.Conflict)
                {
                    // "There were concurrent policy changes" (etag mismatch) — re-read, re-append, retry. Swallowed on every
                    // attempt: the loop is the retry budget, and the dedicated exception below keeps exhaustion distinguishable
                    // from the generic Conflict mapping (which means "id already taken" for creates).
                }
                catch (Google.GoogleApiException ex)
                {
                    throw ExceptionMapper.FromGoogleApiException(ex);
                }
            }

            throw new FirebaseManagementException(
                $"Failed to update the IAM policy for project '{projectId}' after {MaxAttempts} attempts due to repeated concurrent-update (etag) conflicts.");
        }
    }
}
